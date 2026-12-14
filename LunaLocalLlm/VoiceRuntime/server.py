# SPDX-License-Identifier: GPL-3.0-or-later
"""BrainBox's single-voice, offline Piper adapter. No model downloads."""
from __future__ import annotations

import argparse
import ctypes
import io
import json
import math
import os
from pathlib import Path
import re
import time
import wave
from http.server import BaseHTTPRequestHandler, HTTPServer

MODEL_HASH = "f643559aabacfba8fd9339c8b27983c9cebaacac56cf3b2a7d7671e123ec4120"
CONFIG_HASH = "be53b1ffad293c979818a8e7a96e42e56b243a2e075689eca877e8feed2fc138"


def memory_mib():
    class Counters(ctypes.Structure):
        _fields_ = [("cb", ctypes.c_ulong), ("faults", ctypes.c_ulong)] + [(n, ctypes.c_size_t) for n in ("peak", "working", "pool_peak", "pool", "nonpaged_peak", "nonpaged", "pagefile", "pagefile_peak")]
    counters = Counters()
    counters.cb = ctypes.sizeof(counters)
    get_process = ctypes.windll.kernel32.GetCurrentProcess
    get_process.restype = ctypes.c_void_p
    get_memory = ctypes.windll.psapi.GetProcessMemoryInfo
    get_memory.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_ulong]
    if not get_memory(get_process(), ctypes.byref(counters), counters.cb):
        raise ctypes.WinError()
    return {"working_mib": round(counters.working / 1048576, 2), "peak_working_mib": round(counters.peak / 1048576, 2)}


def espeak_path(path):
    # eSpeak's Windows narrow-char bridge needs an ASCII data directory.
    if str(path).isascii():
        return path
    buffer = ctypes.create_unicode_buffer(32768)
    if ctypes.windll.kernel32.GetShortPathNameW(str(path), buffer, len(buffer)) and buffer.value.isascii():
        return Path(buffer.value)
    raise RuntimeError("eSpeak data path requires ASCII/Windows short-path support. Extract BrainBox into an ASCII-only path.")


def chunks(text, limit=450):
    text = text.strip()
    while len(text) > limit:
        cut = max(text.rfind(mark, 0, limit + 1) for mark in (". ", "! ", "? ", "; ", ", ", " ", "\n"))
        cut = cut + 1 if cut > limit // 3 else limit
        yield text[:cut].strip()
        text = text[cut:].lstrip()
    if text:
        yield text


class Lira:
    def __init__(self, model, config):
        import hashlib
        import onnxruntime as ort
        ort.disable_telemetry_events()
        from piper import PiperVoice
        from piper.config import PiperConfig
        from piper.phonemize_espeak import ESPEAK_DATA_DIR
        for path, digest in ((model, MODEL_HASH), (config, CONFIG_HASH)):
            if hashlib.sha256(path.read_bytes()).hexdigest() != digest:
                raise ValueError(f"Lira voice checksum mismatch: {path.name}")
        started = time.perf_counter()
        settings = ort.SessionOptions()
        settings.intra_op_num_threads = 2
        settings.inter_op_num_threads = 1
        self.voice = PiperVoice(config=PiperConfig.from_dict(json.loads(config.read_text(encoding="utf-8"))), session=ort.InferenceSession(str(model), sess_options=settings, providers=["CPUExecutionProvider"]), espeak_data_dir=espeak_path(ESPEAK_DATA_DIR))
        self.load_seconds = time.perf_counter() - started
        self.calls = 0
        # Initialize phonemizer before claiming readiness.
        self.voice.phonemize("Лира готова.")

    def synthesize(self, text, speed=1.0):
        from piper import SynthesisConfig
        import numpy as np
        if not isinstance(text, str) or not text.strip() or len(text) > 100_000:
            raise ValueError("Text must contain 1–100000 characters")
        if not math.isfinite(speed) or not 0.6 <= speed <= 1.5:
            raise ValueError("Speed must be between 0.6 and 1.5")
        settings = SynthesisConfig(length_scale=1 / speed, noise_scale=0.667, noise_w_scale=0.8, normalize_audio=False)
        started = time.perf_counter()
        result = io.BytesIO()
        frames = peak = 0
        with wave.open(result, "wb") as wav:
            wav.setnchannels(1)
            wav.setsampwidth(2)
            wav.setframerate(self.voice.config.sample_rate)
            for part in chunks(text):
                for audio in self.voice.synthesize(part, syn_config=settings):
                    samples = audio.audio_int16_array
                    frames += len(samples)
                    peak = max(peak, int(np.max(np.abs(samples.astype(np.int32)))))
                    wav.writeframes(samples.tobytes())
        if not frames or not peak:
            raise RuntimeError("Lira produced no audible samples")
        self.calls += 1
        elapsed = time.perf_counter() - started
        duration = frames / self.voice.config.sample_rate
        return result.getvalue(), {"generation_seconds": round(elapsed, 3), "audio_seconds": round(duration, 3), "rtf": round(elapsed / duration, 3), "sample_rate": self.voice.config.sample_rate, "peak": peak, "calls": self.calls, **memory_mib()}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--model", type=Path, required=True)
    parser.add_argument("--config", type=Path, required=True)
    parser.add_argument("--port", type=int, default=0)
    parser.add_argument("--session", default="test")
    parser.add_argument("--samples", type=Path)
    args = parser.parse_args()
    lira = Lira(args.model, args.config)
    if args.samples:
        args.samples.mkdir(parents=True, exist_ok=True)
        tests = [
            ("01-short", "Здравствуйте! Я Лира. Теперь я могу озвучивать ответы в BrainBox.", 1.0),
            ("02-numbers", "Сегодня четырнадцатое декабря. На часах 12:45. Цена — 1250 рублей 50 копеек. Дважды два равно четырём. Температура минус пять градусов.", 1.0),
            ("03-stress", "На двери висит замок, а на холме стоит старинный замок. Я плачу за билет и не плачу. Красивее, звонит, договор, каталог. Ёжик живёт под ёлкой.", 1.0),
            ("04-punctuation", "Первая мысль. Вторая мысль! Вы меня слышите? Да, конечно: всё работает; можно продолжать... API, Windows и Python.", 1.0),
            ("05-long", "Мы проверяем длинный ответ нейросети. Важно сохранить слова, знаки препинания и естественные паузы. Программа должна читать текст последовательно и прекращать речь по кнопке остановки. " * 8, 1.0),
            ("06-slow", "Скорость речи можно уменьшить, чтобы каждое слово звучало отчётливее.", 0.8),
            ("07-fast", "Скорость речи можно увеличить для быстрого прослушивания длинных ответов.", 1.25),
        ]
        metrics = []
        for name, text, speed in tests:
            data, info = lira.synthesize(text, speed)
            (args.samples / f"{name}.wav").write_bytes(data)
            metrics.append({"name": name, "text": text, "speed": speed, **info})
            print(json.dumps({"name": name, **info}), flush=True)
        (args.samples / "metrics.json").write_text(json.dumps({"load_seconds": lira.load_seconds, "samples": metrics}, ensure_ascii=False, indent=2), encoding="utf-8")
        return

    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *_):
            pass  # Never log spoken user text.

        def json(self, code, data):
            self.respond(code, json.dumps(data).encode(), "application/json")

        def respond(self, code, data, kind):
            self.send_response(code)
            self.send_header("Content-Type", kind)
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            try:
                self.wfile.write(data)
            except (BrokenPipeError, ConnectionResetError, ConnectionAbortedError):
                pass

        def do_GET(self):
            if self.path == "/health":
                self.json(200, {"status": "ready", "model_loaded": True, "voice": "lira", "session": args.session, "calls": lira.calls, **memory_mib()})
            elif self.path == "/v1/voices":
                self.json(200, {"voices": ["lira"]})
            else:
                self.json(404, {"error": "not_found"})

        def do_POST(self):
            if self.path != "/v1/synthesize":
                self.json(404, {"error": "not_found"})
                return
            try:
                size = int(self.headers.get("Content-Length", "0"))
                if not 0 < size <= 1_000_000:
                    raise ValueError("Invalid request size")
                value = json.loads(self.rfile.read(size))
                if value.get("voice", "lira") != "lira":
                    raise ValueError("Only the lira voice is available")
                audio, _ = lira.synthesize(value.get("text"), float(value.get("speed", 1)))
                self.respond(200, audio, "audio/wav")
            except (ValueError, TypeError, json.JSONDecodeError):
                self.json(400, {"error": "invalid_synthesis_request"})
            except Exception as error:
                print(f"Synthesis failed: {type(error).__name__}", flush=True)
                self.json(500, {"error": "synthesis_failed"})

    server = HTTPServer(("127.0.0.1", args.port), Handler)
    print(json.dumps({"ready": True, "port": server.server_port, "session": args.session}), flush=True)
    server.serve_forever()


if __name__ == "__main__":
    main()
