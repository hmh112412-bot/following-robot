from pathlib import Path
import os
import math
import numpy as np

ROOT = Path(__file__).resolve().parents[1]
os.environ.setdefault("YOLO_CONFIG_DIR", str(ROOT / ".ultralytics"))
os.environ.setdefault("YOLO_AUTOINSTALL", "false")


def ground_point(box, camera, width, height):
    """Bottom-center camera pixel -> ground-plane ray. Unity +Z is forward.
    Uses only camera calibration and an image detection, never avatar coordinates.
    """
    u, v = (box[0] + box[2]) / 2, box[3]
    f = height / (2 * math.tan(math.radians(camera.fov) / 2))
    direction = np.array(camera.forward) + (u - width / 2) / f * np.array(camera.right) - (v - height / 2) / f * np.array(camera.up)
    origin = np.array(camera.position)
    if direction[1] >= -0.025:
        return None
    t = -origin[1] / direction[1]
    p = origin + t * direction
    if t <= 0 or np.linalg.norm(p - origin) > 13 or not (-5 <= p[0] <= 5 and -4.5 <= p[2] <= 4.5):
        return None
    return float(p[0]), float(p[2])


class Detector:
    def __init__(self, weights=None):
        import torch
        from ultralytics import YOLO
        torch.set_num_threads(min(4, os.cpu_count() or 2))
        path = Path(weights or os.environ.get("ROBOT_MODEL", ROOT / "models" / "elder.pt"))
        if not path.is_file():
            raise FileNotFoundError(f"Model missing: {path}. Run scripts/train_model.py after Unity dataset export.")
        self.model = YOLO(str(path))
        self.path = path
        self.previous = None
        self.misses = 0

    def detect(self, image):
        result = self.model.predict(image, imgsz=320, conf=0.35, verbose=False, device="cpu")[0]
        candidates = [(b.xyxy[0].cpu().numpy().tolist(), float(b.conf[0])) for b in result.boxes if int(b.cls[0]) == 0]
        if not candidates:
            self.misses += 1
            if self.misses > 8:
                self.previous = None
            return None
        # Single occupant: match detection center to previous image track when possible.
        if self.previous is not None:
            px, py = self.previous
            candidates.sort(key=lambda bc: ((bc[0][0] + bc[0][2]) / 2 - px)**2 + ((bc[0][1] + bc[0][3]) / 2 - py)**2)
        else:
            candidates.sort(key=lambda bc: bc[1], reverse=True)
        box, confidence = candidates[0]
        self.previous = ((box[0]+box[2])/2, (box[1]+box[3])/2)
        self.misses = 0
        return box, confidence
