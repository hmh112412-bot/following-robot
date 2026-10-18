"""Check installed dependencies without downloading model weights."""
import importlib
import os
from pathlib import Path
import sys

os.environ.setdefault("YOLO_CONFIG_DIR", str(Path(__file__).resolve().parents[1] / ".ultralytics"))
os.environ.setdefault("YOLO_AUTOINSTALL", "false")

print(f"Python: {sys.version.split()[0]}")
print(f"Executable: {sys.executable}")
for name in ("torch", "torchvision", "cv2", "numpy", "lap", "ultralytics", "fastapi", "uvicorn", "pydantic", "python_multipart", "httpx", "pytest"):
    module = importlib.import_module(name)
    print(f"{name}: {getattr(module, '__version__', 'import OK')}")

import cv2
import numpy as np
import torch
from torchvision.ops import nms
from fastapi import FastAPI
from fastapi.testclient import TestClient
from ultralytics.trackers.byte_tracker import BYTETracker

assert (torch.ones(2, 2) @ torch.ones(2, 2)).sum().item() == 8
assert nms(torch.tensor([[0., 0., 10., 10.], [1., 1., 9., 9.]]), torch.tensor([0.9, 0.8]), 0.5).tolist() == [0]
ok, encoded = cv2.imencode(".jpg", np.zeros((64, 64, 3), dtype=np.uint8))
assert ok and cv2.imdecode(encoded, cv2.IMREAD_COLOR).shape == (64, 64, 3)
app = FastAPI()
@app.get("/health")
def health():
    return {"status": "ok"}
with TestClient(app) as client:
    response = client.get("/health")
    assert response.status_code == 200 and response.json() == {"status": "ok"}
print("PASS: CPU tensor operations, torchvision NMS, JPEG codec, tracker import, HTTP API")
