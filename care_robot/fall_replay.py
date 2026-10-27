# 낙상 장면 기록 다시 보기: fall_logs/<시각>/*.npz -> 장마다 자세, 높이, 규칙 상태
#   실행: .venv\Scripts\python.exe fall_replay.py fall_logs\20261025_190000
#   (규칙 숫자를 fall_detect.py 에서 바꾼 뒤 다시 돌려 보면 Unity 없이 결과를 비교할 수 있음)
import glob
import json
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fall_detect as fd  # noqa: E402
from depth3d import DepthView  # noqa: E402


def main(folder):
    files = sorted(glob.glob(os.path.join(folder, "*.npz")))
    if not files:
        print("기록이 없습니다:", folder)
        return
    rules = fd.FallRules3D()
    last_t = None
    for path in files:
        z = np.load(path)
        t = float(z["t"])
        if last_t is not None and t - last_t > 2.0:
            rules.reset()                       # 다른 장면
            print("-" * 70)
        last_t = t
        meta = json.loads(str(z["meta"]))
        view = DepthView(z["depth"].astype(np.float32), meta, meta["img_w"], meta["img_h"], meta["vfov"])
        f = fd.features3d(z["box"].tolist(), z["kp"], z["conf"], view)
        ev = rules.update(t, f)
        if f is None:
            print("%8.2f %-9s (깊이로 못 봄)" % (t, str(z["label"])))
            continue
        print("%8.2f %-9s %-7s %3d° 엉덩이 %.2f 몸 %.2f 가운데 %.2f | %-8s %s" % (
            t, str(z["label"]), f["posture"], f["angle"], f["hip_h"], f["top_h"], f["com_h"], rules.state,
            ("<- 낙상! " + ev["reason"]) if ev else ""))
    print("마지막 판단:", rules.note)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else sorted(glob.glob(os.path.join(os.path.dirname(os.path.abspath(__file__)), "fall_logs", "*")))[-1])
