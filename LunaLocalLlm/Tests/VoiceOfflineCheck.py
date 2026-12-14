"""Direct offline synthesis: fail on any Python socket connection."""
import importlib.util
from pathlib import Path
import socket
import sys
from unittest.mock import patch

root = Path(sys.argv[1]).resolve()
spec = importlib.util.spec_from_file_location("lira_adapter", root / "server.py")
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
with patch.object(socket.socket, "connect", side_effect=AssertionError("Network forbidden in offline check")), patch.object(socket.socket, "connect_ex", side_effect=AssertionError("Network forbidden in offline check")):
    voice = module.Lira(root / "models/lira-v4-70000.onnx", root / "models/lira-v4-70000.onnx.json")
    data, metrics = voice.synthesize("Лира работает локально, без обращения к сети.")
    assert data[:4] == b"RIFF" and len(data) > 44
    assert "torch" not in sys.modules
    print("PASS offline synthesis / no Python network connections / no torch", metrics)
