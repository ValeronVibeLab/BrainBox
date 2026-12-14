"""Integration checks against the packaged private Python, no downloads or installs."""
import io
import json
from pathlib import Path
import subprocess
import sys
import unittest
import urllib.request
import urllib.error
import wave

ROOT = Path(sys.argv.pop(1)).resolve()


class RuntimeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.process = subprocess.Popen([str(ROOT / "runtime/python.exe"), "-I", "-B", str(ROOT / "server.py"), "--model", str(ROOT / "models/lira-v4-70000.onnx"), "--config", str(ROOT / "models/lira-v4-70000.onnx.json"), "--session", "integration-test"], stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8")
        line = cls.process.stdout.readline()
        if not line:
            raise RuntimeError(cls.process.stderr.read())
        cls.ready = json.loads(line)
        cls.url = f'http://127.0.0.1:{cls.ready["port"]}'

    @classmethod
    def tearDownClass(cls):
        cls.process.terminate()
        cls.process.wait(timeout=10)
        cls.process.stdout.close()
        cls.process.stderr.close()

    def get(self, path):
        with urllib.request.urlopen(self.url + path, timeout=30) as response:
            return json.load(response)

    def synth(self, text, speed=1, voice="lira"):
        request = urllib.request.Request(self.url + "/v1/synthesize", data=json.dumps({"text": text, "speed": speed, "voice": voice}).encode(), headers={"Content-Type": "application/json"})
        with urllib.request.urlopen(request, timeout=30) as response:
            data = response.read()
        with wave.open(io.BytesIO(data), "rb") as wav:
            self.assertEqual((wav.getnchannels(), wav.getsampwidth(), wav.getframerate()), (1, 2, 22050))
            self.assertGreater(wav.getnframes(), 0)
            return wav.getnframes()

    def test_health_and_only_voice(self):
        health = self.get("/health")
        self.assertTrue(health["model_loaded"])
        self.assertEqual(health["session"], "integration-test")
        self.assertEqual(self.get("/v1/voices")["voices"], ["lira"])

    def test_reuse(self):
        before = self.get("/health")["calls"]
        self.synth("Привет! Проверка повторного использования модели.")
        self.synth("Вторая фраза.")
        self.assertEqual(self.get("/health")["calls"], before + 2)

    def test_speed(self):
        text = "Мы проверяем изменение скорости речи."
        slow = self.synth(text, .6)
        fast = self.synth(text, 1.5)
        self.assertGreater(slow, fast * 1.5)

    def test_reject_other_voice(self):
        with self.assertRaises(urllib.error.HTTPError) as error:
            self.synth("Проверка", voice="xenia")
        self.assertEqual(error.exception.code, 400)
        error.exception.close()

    def test_long_unpunctuated(self):
        self.synth("проверка длинной строки без точки " * 35)

    def test_invalid_speed(self):
        with self.assertRaises(urllib.error.HTTPError) as error:
            self.synth("Проверка", speed=0)
        self.assertEqual(error.exception.code, 400)
        error.exception.close()


unittest.main()
