from __future__ import annotations

import argparse
import html
import io
import json
import logging
import os
import threading
import time
import wave
import re
from array import array
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any

import psutil
import torch


VERSION = "1.1.0"
MODEL_NAME = "silero_v5_5_ru"
DEFAULT_VOICE = "xenia"
SAMPLE_RATE = 24_000
MAX_TEXT_LENGTH = 1_000
MAX_BODY_BYTES = 65_536
SPEED_RATES = {0.6: "x-slow", 0.8: "slow", 1.0: "medium", 1.25: "fast", 1.5: "x-fast"}
PITCHES = {"low", "medium", "high"}
DEFAULT_SETTINGS = {"speed": 1.0, "pitch": "medium"}


class ApiError(Exception):
    def __init__(self, status: int, code: str, message: str) -> None:
        super().__init__(message)
        self.status = status
        self.code = code
        self.message = message


class SileroService:
    def __init__(self, model_path: Path, settings_path: Path) -> None:
        self.model_path = model_path
        self.settings_path = settings_path
        self._load_lock = threading.Lock()
        self._synthesis_lock = threading.Lock()
        self._model: Any | None = None
        self._model_file: Any | None = None
        self._speakers: tuple[str, ...] = ()
        self.load_seconds: float | None = None
        torch.set_grad_enabled(False)
        torch.set_num_threads(max(1, min(4, os.cpu_count() or 1)))
        self.settings = self._read_settings()

    @property
    def loaded(self) -> bool:
        return self._model is not None

    @property
    def speakers(self) -> tuple[str, ...]:
        return self._speakers

    def _read_settings(self) -> dict[str, Any]:
        settings = DEFAULT_SETTINGS.copy()
        if self.settings_path.exists():
            try:
                value = json.loads(self.settings_path.read_text(encoding="utf-8"))
                settings.update(self.validate_settings(value))
            except Exception as exc:
                logging.warning("Ignoring invalid settings file: %s", exc)
        return settings

    @staticmethod
    def validate_settings(value: Any) -> dict[str, Any]:
        if not isinstance(value, dict):
            raise ApiError(400, "invalid_settings", "Settings must be a JSON object")
        result: dict[str, Any] = {}
        if "speed" in value:
            try:
                speed = float(value["speed"])
            except (TypeError, ValueError) as exc:
                raise ApiError(400, "invalid_speed", "Speed must be a number") from exc
            if speed < 0.6 or speed > 1.5:
                raise ApiError(400, "invalid_speed", "Speed must be between 0.6 and 1.5")
            result["speed"] = min(SPEED_RATES, key=lambda candidate: abs(candidate - speed))
        if "pitch" in value:
            pitch = str(value["pitch"]).lower()
            if pitch not in PITCHES:
                raise ApiError(400, "invalid_pitch", "Pitch must be low, medium, or high")
            result["pitch"] = pitch
        return result

    def save_settings(self, value: Any) -> dict[str, Any]:
        updated = self.settings.copy()
        updated.update(self.validate_settings(value))
        self.settings_path.parent.mkdir(parents=True, exist_ok=True)
        temporary = self.settings_path.with_suffix(".tmp")
        temporary.write_text(json.dumps(updated, ensure_ascii=False, indent=2), encoding="utf-8")
        temporary.replace(self.settings_path)
        self.settings = updated
        return updated.copy()

    def ensure_loaded(self) -> float:
        if self._model is not None:
            return self.load_seconds or 0.0
        with self._load_lock:
            if self._model is not None:
                return self.load_seconds or 0.0
            if not self.model_path.is_file():
                raise ApiError(503, "model_missing", "The configured Silero model is missing")
            started = time.perf_counter()
            model_file = self.model_path.open("rb")
            try:
                importer = torch.package.PackageImporter(model_file)
                model = importer.load_pickle("tts_models", "model")
                model.to(torch.device("cpu"))
                speakers = tuple(str(speaker) for speaker in model.speakers)
                if DEFAULT_VOICE not in speakers:
                    raise RuntimeError("Required voice xenia is absent from the model")
            except Exception:
                model_file.close()
                raise
            self._model_file = model_file
            self._model = model
            self._speakers = speakers
            self.load_seconds = time.perf_counter() - started
            logging.info("Model loaded in %.3f seconds; voices=%s", self.load_seconds, ", ".join(speakers))
            return self.load_seconds

    def available_voices(self) -> tuple[str, ...]:
        self.ensure_loaded()
        return self.speakers

    def synthesize(self, payload: Any) -> tuple[bytes, dict[str, float | str]]:
        if not isinstance(payload, dict):
            raise ApiError(400, "invalid_request", "Request must be a JSON object")
        text = payload.get("text")
        if not isinstance(text, str) or not text.strip():
            raise ApiError(400, "invalid_text", "Text must be a non-empty string")
        text = text.strip()
        if len(text) > MAX_TEXT_LENGTH:
            raise ApiError(413, "text_too_long", f"Text is limited to {MAX_TEXT_LENGTH} characters")
        if re.search(r"[A-Za-z]", text):
            raise ApiError(400, "unsupported_characters", "Russian Silero voice does not support Latin letters")
        voice = payload.get("voice", DEFAULT_VOICE)
        if not isinstance(voice, str):
            raise ApiError(400, "invalid_voice", "Voice must be a string")
        options = self.settings.copy()
        options.update(self.validate_settings(payload))
        if not self._synthesis_lock.acquire(blocking=False):
            raise ApiError(429, "busy", "The synthesizer is processing another request")
        try:
            self.ensure_loaded()
            if voice not in self.speakers:
                raise ApiError(400, "unsupported_voice", f"Voice {voice} is not available in this model")
            safe_text = html.escape(text, quote=False)
            ssml = (
                f'<speak><prosody rate="{SPEED_RATES[options["speed"]]}" '
                f'pitch="{options["pitch"]}">{safe_text}</prosody></speak>'
            )
            process = psutil.Process()
            rss_before = process.memory_info().rss
            cpu_before = process.cpu_times()
            started = time.perf_counter()
            with torch.inference_mode():
                audio = self._model.apply_tts(ssml_text=ssml, speaker=voice, sample_rate=SAMPLE_RATE)
                pcm = array("h", audio.detach().cpu().clamp(-1, 1).mul(32767).to(torch.int16).tolist())
            elapsed = time.perf_counter() - started
            cpu_after = process.cpu_times()
            buffer = io.BytesIO()
            with wave.open(buffer, "wb") as wav_file:
                wav_file.setnchannels(1)
                wav_file.setsampwidth(2)
                wav_file.setframerate(SAMPLE_RATE)
                wav_file.writeframes(pcm.tobytes())
            audio_seconds = len(pcm) / SAMPLE_RATE
            metrics: dict[str, float | str] = {
                "voice": voice,
                "speed": float(options["speed"]),
                "pitch": str(options["pitch"]),
                "generation_seconds": elapsed,
                "audio_seconds": audio_seconds,
                "rtf": elapsed / audio_seconds if audio_seconds else 0.0,
                "process_cpu_seconds": (cpu_after.user + cpu_after.system) - (cpu_before.user + cpu_before.system),
                "rss_before_mb": rss_before / 1_048_576,
                "rss_after_mb": process.memory_info().rss / 1_048_576,
            }
            logging.info("Synthesized chars=%d seconds=%.3f audio=%.3f rtf=%.3f", len(text), elapsed, audio_seconds, metrics["rtf"])
            return buffer.getvalue(), metrics
        finally:
            self._synthesis_lock.release()

    def close(self) -> None:
        with self._load_lock:
            self._model = None
            self._model_file = None
        logging.shutdown()


class ApiHandler(BaseHTTPRequestHandler):
    server_version = "UNDERMINI-TTS/1.0"

    @property
    def service(self) -> SileroService:
        return self.server.service  # type: ignore[attr-defined]

    def log_message(self, fmt: str, *args: Any) -> None:
        logging.info("HTTP %s - %s", self.client_address[0], fmt % args)

    def _json(self, status: int, value: Any) -> None:
        body = json.dumps(value, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    def _payload(self) -> Any:
        content_type = self.headers.get_content_type()
        if content_type != "application/json":
            raise ApiError(415, "unsupported_media_type", "Content-Type must be application/json")
        try:
            length = int(self.headers.get("Content-Length", "0"))
        except ValueError as exc:
            raise ApiError(400, "invalid_content_length", "Invalid Content-Length") from exc
        if length <= 0 or length > MAX_BODY_BYTES:
            raise ApiError(413, "request_too_large", f"Request body is limited to {MAX_BODY_BYTES} bytes")
        try:
            return json.loads(self.rfile.read(length).decode("utf-8"))
        except (UnicodeDecodeError, json.JSONDecodeError) as exc:
            raise ApiError(400, "invalid_json", "Request body must contain valid UTF-8 JSON") from exc

    def _dispatch(self) -> None:
        path = self.path.split("?", 1)[0].rstrip("/") or "/"
        if self.command == "GET" and path == "/health":
            self._json(200, {"status": "ready", "model_loaded": self.service.loaded})
            return
        if self.command == "GET" and path == "/v1/info":
            self._json(200, {"service": "UNDERMINI TTS", "version": VERSION, "model": MODEL_NAME, "default_voice": DEFAULT_VOICE, "voices": list(self.service.speakers), "sample_rate": SAMPLE_RATE, "format": "wav", "model_loaded": self.service.loaded, "load_seconds": self.service.load_seconds, "limits": {"max_text_characters": MAX_TEXT_LENGTH, "max_body_bytes": MAX_BODY_BYTES, "concurrency": 1}, "settings": self.service.settings})
            return
        if self.command == "GET" and path == "/v1/voices":
            self._json(200, {"default_voice": DEFAULT_VOICE, "voices": list(self.service.available_voices())})
            return
        if self.command == "GET" and path == "/v1/settings":
            self._json(200, self.service.settings)
            return
        if self.command == "PUT" and path == "/v1/settings":
            self._json(200, self.service.save_settings(self._payload()))
            return
        if self.command == "POST" and path == "/v1/warmup":
            self._json(200, {"status": "ready", "model_loaded": True, "load_seconds": self.service.ensure_loaded()})
            return
        if self.command == "POST" and path == "/v1/synthesize":
            wav, metrics = self.service.synthesize(self._payload())
            self.send_response(200)
            self.send_header("Content-Type", "audio/wav")
            self.send_header("Content-Length", str(len(wav)))
            self.send_header("Cache-Control", "no-store")
            self.send_header("X-UNDERMINI-TTS-Metrics", json.dumps(metrics, separators=(",", ":")))
            self.end_headers()
            self.wfile.write(wav)
            return
        raise ApiError(404, "not_found", "Endpoint not found")

    def do_GET(self) -> None:
        self._handle()

    def do_POST(self) -> None:
        self._handle()

    def do_PUT(self) -> None:
        self._handle()

    def _handle(self) -> None:
        try:
            self._dispatch()
        except ApiError as exc:
            self._json(exc.status, {"error": {"code": exc.code, "message": exc.message}})
        except Exception:
            logging.exception("Unhandled request error")
            self._json(500, {"error": {"code": "internal_error", "message": "Synthesis failed"}})


class TtsHttpServer(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = True

    def __init__(self, address: tuple[str, int], service: SileroService) -> None:
        self.service = service
        super().__init__(address, ApiHandler)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=8794)
    parser.add_argument("--model", type=Path, required=True)
    parser.add_argument("--settings", type=Path, required=True)
    parser.add_argument("--log", type=Path, required=True)
    args = parser.parse_args()
    if args.host not in {"127.0.0.1", "::1"}:
        raise SystemExit("UNDERMINI TTS may only bind to loopback")
    args.log.parent.mkdir(parents=True, exist_ok=True)
    logging.basicConfig(filename=args.log, level=logging.INFO, encoding="utf-8", format="%(asctime)s %(levelname)s %(message)s")
    service = SileroService(args.model, args.settings)
    server = TtsHttpServer((args.host, args.port), service)
    logging.info("Starting UNDERMINI TTS %s on %s:%d (lazy model load)", VERSION, args.host, args.port)
    try:
        server.serve_forever(poll_interval=0.5)
    finally:
        server.server_close()
        service.close()


if __name__ == "__main__":
    main()
