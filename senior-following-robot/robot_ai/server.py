import asyncio
from contextlib import asynccontextmanager
import json
import time
import uuid

import cv2
import numpy as np
from fastapi import FastAPI, File, Form, HTTPException, UploadFile
from pydantic import BaseModel, Field, ConfigDict, ValidationError

from .state import DoorMonitor
from .vision import Detector, ground_point

class CameraCalibration(BaseModel):
    model_config = ConfigDict(allow_inf_nan=False)
    position: list[float] = Field(min_length=3, max_length=3)
    forward: list[float] = Field(min_length=3, max_length=3)
    right: list[float] = Field(min_length=3, max_length=3)
    up: list[float] = Field(min_length=3, max_length=3)
    fov: float = Field(ge=20, le=120)

@asynccontextmanager
async def lifespan(app):
    app.state.detector = await asyncio.to_thread(Detector)
    app.state.monitor = DoorMonitor()
    app.state.session = str(uuid.uuid4())
    app.state.last_seq = -1
    app.state.lock = asyncio.Lock()
    yield

app = FastAPI(title="Senior Following Robot", lifespan=lifespan)

@app.get("/health")
def health():
    return {"status": "ok", "model": str(app.state.detector.path), "session": app.state.session}

@app.post("/reset")
async def reset():
    async with app.state.lock:
        app.state.monitor = DoorMonitor()
        app.state.detector.previous = None
        app.state.session = str(uuid.uuid4())
        app.state.last_seq = -1
        return {"session": app.state.session}

@app.get("/state")
def state():
    return {**app.state.monitor.snapshot(time.monotonic()), "session": app.state.session}

@app.post("/frame")
async def frame(image: UploadFile = File(...), camera: str = Form(...), session: str = Form(...), sequence: int = Form(...)):
    try:
        calibration = CameraCalibration.model_validate_json(camera)
    except ValidationError as e:
        raise HTTPException(422, "Invalid camera calibration") from e
    data = await image.read(2_000_001)
    if len(data) > 2_000_000:
        raise HTTPException(413, "Frame too large")
    pixels = cv2.imdecode(np.frombuffer(data, np.uint8), cv2.IMREAD_COLOR)
    if pixels is None or pixels.shape[0] > 1080 or pixels.shape[1] > 1920:
        raise HTTPException(422, "Invalid frame")
    async with app.state.lock:
        if session != app.state.session or sequence <= app.state.last_seq:
            raise HTTPException(409, "Stale session or frame")
        app.state.last_seq = sequence
        start = time.monotonic()
        detection = await asyncio.to_thread(app.state.detector.detect, pixels)
        point = ground_point(detection[0], calibration, pixels.shape[1], pixels.shape[0]) if detection else None
        now = time.monotonic()
        app.state.monitor.observe(point, now)
        return {**app.state.monitor.snapshot(now), "session": session, "sequence": sequence,
                "detected": point is not None, "x": point[0] if point else 0.0, "z": point[1] if point else 0.0,
                "bbox": detection[0] if detection else [], "confidence": detection[1] if detection else 0.0,
                "inference_ms": round((now-start)*1000, 1)}
