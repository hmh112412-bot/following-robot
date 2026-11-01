# 낙상 규칙 오프라인 시험 (Unity 없이): 막대 인형을 깊이 영상으로 그려서 3D 규칙과 예전 2D 규칙을 비교
#   실행: .venv\Scripts\python.exe fall_sim_test.py      (-v 를 붙이면 매 장면 숫자도 보여 줌)
#   OK = 기대대로 (낙상은 잡고, 앉기/눕기/걷기는 안 잡음)
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fall_detect as fd  # noqa: E402
from depth3d import DepthView  # noqa: E402

W, H, VFOV = 640, 480, 60.0
DW, DH = 80, 60


def rot_x(a):
    c, s = math.cos(a), math.sin(a)
    return np.array([[1, 0, 0], [0, c, -s], [0, s, c]])


def rot_y(a):
    c, s = math.cos(a), math.sin(a)
    return np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])


def rot_z(a):
    c, s = math.cos(a), math.sin(a)
    return np.array([[c, -s, 0], [s, c, 0], [0, 0, 1]])


class Cam:
    def __init__(self, pos, yaw=0.0, pitch=-12.0):
        # Unity: pitch positive = look down about +x; here negative pitch value = look down
        self.pos = np.array(pos, float)
        self.R = rot_y(math.radians(yaw)) @ rot_x(math.radians(-pitch))
        self.tv = math.tan(math.radians(VFOV) / 2)
        self.th = self.tv * W / H

    def project(self, p):
        l = self.R.T @ (np.asarray(p) - self.pos)
        if l[2] <= 0:
            return None
        u = (l[0] / l[2] / self.th + 1) / 2 * W
        v = (1 - l[1] / l[2] / self.tv) / 2 * H
        return np.array([u, v])

    def render(self, spheres, floor=0.0, wall_z=6.0):
        i = (np.arange(DW) + 0.5) / DW
        j = (np.arange(DH) + 0.5) / DH
        xl = (2 * i - 1) * self.th
        yl = (1 - 2 * j) * self.tv
        dl = np.stack(np.broadcast_arrays(xl[None, :], yl[:, None], np.ones((1, 1))), -1)  # z=1
        dw = dl @ self.R.T          # world direction with local z = 1
        best = np.full((DH, DW), np.inf)  # parameter s along dw (= z-depth)
        # floor y = floor
        with np.errstate(divide="ignore", invalid="ignore"):
            s = (floor - self.pos[1]) / dw[..., 1]
        best = np.where((s > 0), np.minimum(best, s), best)
        with np.errstate(divide="ignore", invalid="ignore"):
            s = (wall_z - self.pos[2]) / dw[..., 2]
        best = np.where((s > 0), np.minimum(best, s), best)
        for c, r in spheres:
            oc = self.pos - c
            a = (dw * dw).sum(-1)
            b = 2 * (dw * oc).sum(-1)
            cc = (oc * oc).sum() - r * r
            disc = b * b - 4 * a * cc
            ok = disc >= 0
            s = np.where(ok, (-b - np.sqrt(np.where(ok, disc, 0))) / (2 * a), np.inf)
            s = np.where(s > 0, s, np.inf)
            best = np.minimum(best, s)
        d = np.where(np.isfinite(best) & (best < 8), best, 0).astype(np.float16).astype(np.float32)
        meta = {"w": DW, "h": DH, "floor": floor, "pos": self.pos.tolist(), "rot": self.R.reshape(-1).tolist()}
        return DepthView(d, meta, W, H, VFOV)


# body joints in body frame (feet at origin, y up, facing -z toward camera by default)
def body(hip_h=0.85, torso_tilt=0.0, knee_bend=0.0):
    """returns dict of COCO-ish joints (local frame, pivot at feet)."""
    shin, thigh, torso, neck = 0.45, 0.42, 0.52, 0.18
    # legs: knees forward (-z) by bend
    k = math.radians(knee_bend)
    ank = np.array([0, 0.05, 0])
    knee = ank + np.array([0, shin * math.cos(k * 0.5), -shin * math.sin(k * 0.5)])
    hip = np.array([0, hip_h, 0])
    t = math.radians(torso_tilt)
    sh = hip + np.array([0, torso * math.cos(t), -torso * math.sin(t)])
    head = sh + np.array([0, neck * math.cos(t), -neck * math.sin(t)])
    J = {}
    for side, x in (("L", -0.1), ("R", 0.1)):
        off = np.array([x, 0, 0])
        J["ank" + side] = ank + off
        J["knee" + side] = knee + off
        J["hip" + side] = hip + off
        J["sh" + side] = sh + off * 1.8
    J["head"] = head
    return J


SEGS = [("ankL", "kneeL", 0.06), ("ankR", "kneeR", 0.06), ("kneeL", "hipL", 0.08), ("kneeR", "hipR", 0.08),
        ("hipL", "shL", 0.14), ("hipR", "shR", 0.14), ("shL", "shR", 0.1), ("head", "head", 0.11)]
COCO = {0: "head", 5: "shL", 6: "shR", 11: "hipL", 12: "hipR", 13: "kneeL", 14: "kneeR", 15: "ankL", 16: "ankR"}


def place(J, pos, R):
    return {k: R @ v + pos for k, v in J.items()}


def frame(cam, Jw):
    spheres = []
    for a, b, r in SEGS:
        pa, pb = Jw[a], Jw[b]
        n = max(2, int(np.linalg.norm(pb - pa) / 0.05) + 1)
        for x in np.linspace(0, 1, n):
            spheres.append((pa + (pb - pa) * x, r))
    view = cam.render(spheres)
    kp = np.zeros((17, 2))
    conf = np.zeros(17)
    uv = []
    for i, name in COCO.items():
        p = cam.project(Jw[name])
        if p is not None and 0 <= p[0] < W and 0 <= p[1] < H:
            kp[i] = p
            conf[i] = 0.9
            uv.append(p)
    uv = np.array(uv)
    box = [uv[:, 0].min() - 15, uv[:, 1].min() - 25, uv[:, 0].max() + 15, uv[:, 1].max() + 10]
    return box, kp, conf, view


def run(name, timeline, cam_fn, fps=10, total=6.0, expect=None, verbose=False):
    rules = fd.FallRules3D()
    rules2d = fd.FallRules()
    events, events2d = [], []
    for n in range(int(total * fps)):
        t = n / fps
        pos, R, J = timeline(t)
        Jw = place(J, pos, R)
        cam = cam_fn(t)
        box, kp, conf, view = frame(cam, Jw)
        f = fd.features3d(box, kp, conf, view)
        ev = rules.update(t, f)
        if rules2d.update(t, fd.features(box, kp, conf)):
            events2d.append(t)
        if verbose:
            print("  t=%.1f %s %3d° hip %.2f top %.2f state %s" % (t, f["posture"], f["angle"], f["hip_h"], f["top_h"], rules.state))
        if ev:
            events.append((t, ev["reason"]))
    ok = (len(events) > 0) == expect
    ok2d = (len(events2d) > 0) == expect
    print("3D %-4s 2D %-4s %-30s %s" % ("OK" if ok else "FAIL", "OK" if ok2d else "FAIL", name,
                                        events[0][1] if events else rules.note or "-"))
    return ok


def smooth(x):
    x = min(max(x, 0.0), 1.0)
    return x * x * (3 - 2 * x)


def fall_side(t, t0=1.0, dur=0.9, axis="side"):
    """stand, then knees buckle and body rotates about feet to ~88 deg"""
    x = (t - t0) / dur
    p = min(max(x, 0), 1) ** 2  # accelerating
    roll = math.radians(88) * p
    bend = 40 * smooth(x * 2)
    J = body(hip_h=0.85 - 0.12 * smooth(x * 2), knee_bend=bend)
    R = rot_z(roll) if axis == "side" else rot_x(-roll if axis == "toward" else roll)
    lift = np.array([0, 0.12 * p, 0])   # body thickness when lying
    return np.array([0, 0, 0.0]) + lift, R, J


def lie_slow(t):
    # 0-1.5 kneel (hip 0.85 -> 0.5, torso upright), hold to 2.6, then roll slowly to 85 deg by 5.0
    if t < 1.0:
        return np.zeros(3), np.eye(3), body()
    t -= 1.0
    if t < 2.6:
        h = 0.85 - 0.35 * smooth(t / 1.5)
        return np.zeros(3), np.eye(3), body(hip_h=h, knee_bend=90 * smooth(t / 1.5), torso_tilt=10)
    x = smooth((t - 2.6) / 2.4)
    roll = math.radians(85) * x
    J = body(hip_h=0.5, knee_bend=90, torso_tilt=10)
    return np.array([0, 0.1 * x, 0]), rot_z(roll), J


def sit_chair(t):
    x = smooth((t - 1.0) / 1.0)
    return np.zeros(3), np.eye(3), body(hip_h=0.85 - 0.4 * x, knee_bend=90 * x, torso_tilt=15 * x)


def stoop_walk(t):
    return np.array([0.3 * math.sin(t), 0, 0]), np.eye(3), body(hip_h=0.83, torso_tilt=25)


def plop_floor(t):
    # fast sit down onto floor (0.6s), torso stays fairly upright (intentional, not lying)
    x = smooth((t - 1.0) / 0.6)
    return np.zeros(3), np.eye(3), body(hip_h=0.85 - 0.7 * x, knee_bend=100 * x, torso_tilt=20 * x)


fixed = lambda t: Cam([0, 1.0, -3.0])
moving = lambda t: Cam([0.4 * math.sin(t * 2), 1.0, -3.0 + 0.3 * t], yaw=8 * math.sin(t * 3), pitch=-12 + 4 * math.sin(t * 2))
side_cam = lambda t: Cam([-2.6, 1.0, 0.3], yaw=90, pitch=-12)

if __name__ == "__main__":
    v = "-v" in sys.argv
    res = [
        run("fall sideways, fixed cam", lambda t: fall_side(t), fixed, expect=True, verbose=v),
        run("fall TOWARD camera", lambda t: fall_side(t, axis="toward"), fixed, expect=True, verbose=v),
        run("fall away from camera", lambda t: fall_side(t, axis="away"), fixed, expect=True, verbose=v),
        run("fall sideways, robot moving", lambda t: fall_side(t), moving, expect=True, verbose=v),
        run("fall seen from side camera", lambda t: fall_side(t, axis="toward"), side_cam, expect=True, verbose=v),
        run("slow lie with kneel stage", lie_slow, fixed, total=7.0, expect=False, verbose=v),
        run("sit on chair", sit_chair, fixed, expect=False, verbose=v),
        run("stooped walk, robot moving", stoop_walk, moving, expect=False, verbose=v),
        run("quick sit on floor", plop_floor, fixed, expect=False, verbose=v),
    ]
    print("3D 규칙: %d/%d 통과" % (sum(res), len(res)))
