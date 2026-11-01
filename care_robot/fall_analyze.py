# 낙상 장면 기록 분석: fall_logs/<시각>/*.npz -> 규칙 판단 이유, 로봇과의 거리/놓친 구간, F·L 특징 비교
#   실행: .venv\Scripts\python.exe fall_analyze.py [모드] [기록 폴더 ...]
#     notes : 동작(F, L)마다 규칙이 왜 그렇게 판단했는지 (내려간 시간, 속도, 받치는 단계)
#     dist  : 동작이 바뀔 때 카메라~엉덩이 거리, 사람 네모, 2초 넘게 기록이 빈 곳 (어르신을 놓친 곳)
#     feat  : F, L 장면마다 엉덩이 높이가 0.3/0.6/1.0초 안에 가장 많이 내려간 양, 가장 낮은 몸 높이
#     all   : 셋 다 (기본)
#   폴더를 안 주면 가장 최근 기록
import glob
import json
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import fall_detect as fd  # noqa: E402
from depth3d import DepthView  # noqa: E402

SCENE_GAP = 2.0           # 이보다 오래 기록이 비면 다른 장면


def load(folder):
    """기록 한 장씩: (t, 동작, meta, view, features3d 결과, npz)"""
    for path in sorted(glob.glob(os.path.join(folder, "*.npz"))):
        with np.load(path) as zf:      # 바로 닫음 (자동 만들기 기록은 1만 장이 넘어 파일을 열어 두면 오류)
            z = {k: zf[k] for k in zf.files}
        meta = json.loads(str(z["meta"]))
        view = DepthView(z["depth"].astype(np.float32), meta, meta["img_w"], meta["img_h"], meta["vfov"])
        f = fd.features3d(z["box"].tolist(), z["kp"], z["conf"], view)
        yield float(z["t"]), str(z["label"]), meta, view, f, z


def notes(frames):
    print("== notes: 규칙 판단 이유")
    rules = fd.FallRules3D()
    orig = rules._descent

    def spy(t_low):
        info = orig(t_low)
        print("   내려감:", {k: (round(v, 2) if isinstance(v, float) else v) for k, v in (info or {}).items()})
        return info
    rules._descent = spy
    last_t, last_note, prev_lab, nones = None, "", None, 0
    act, judged = None, {}          # 지금 장면의 테스트 동작 (F / L), 장면마다 낙상으로 판단했는지
    scenes = []
    for t, lab, meta, _, f, _ in frames:
        if last_t is not None and t - last_t > SCENE_GAP:
            print("  -- 기록 빔 %.1f초 (%s -> %s)" % (t - last_t, prev_lab, lab))
            rules.reset()
        if lab in ("Falling", "Lying") and prev_lab not in ("Falling", "Lying"):
            act = "F" if lab == "Falling" else "L"
            scenes.append({"act": act, "fall": False, "seen": False})
        last_t, prev_lab = t, lab
        nones += f is None
        ev = rules.update(t, f)
        if scenes and lab != "Stand" and f is not None:
            scenes[-1]["seen"] |= f["posture"] == "low"
        if ev and scenes:
            scenes[-1]["fall"] = True
        if lab != "Stand" and (rules.note != last_note or ev):
            print("%.2f [%s] %-9s 바닥 %.2f  %s %s" % (t, act or "-", lab, meta["floor"], rules.note, "<- 낙상!" if ev else ""))
        last_note = rules.note
    for a in ("F", "L"):
        ss = [s for s in scenes if s["act"] == a]
        if ss:
            print("%s %d번: 낙상으로 판단 %d번 (누운 모습을 못 본 장면 %d번)" % (
                "F(넘어지기)" if a == "F" else "L(천천히 눕기)", len(ss), sum(s["fall"] for s in ss),
                sum(not s["seen"] for s in ss)))
    ts = np.array([x[0] for x in frames])
    dt = np.diff(ts)
    dt = dt[dt < SCENE_GAP]
    print("깊이로 못 본 장: %d,  사진 간격 가운데 %.3f초 (90%% %.3f초)" % (nones, np.median(dt), np.percentile(dt, 90)))


def dist(frames):
    print("== dist: 카메라~엉덩이 거리 (동작이 바뀔 때, 기록이 빌 때)")
    rows = []
    for t, lab, meta, view, _, z in frames:
        kp, conf = z["kp"], z["conf"]
        hips = [view.point(*kp[i]) for i in (fd.L_HIP, fd.R_HIP) if conf[i] >= fd.KP_CONF]
        hips = [h for h in hips if h is not None]
        d = np.hypot(hips[0][0] - meta["pos"][0], hips[0][2] - meta["pos"][2]) if hips else float("nan")
        rows.append((t, lab, d, z["box"]))
    for k, (t, lab, d, box) in enumerate(rows):
        nxt = rows[k + 1][0] if k + 1 < len(rows) else t
        prv = rows[k - 1][1] if k else None
        if lab != prv or nxt - t > SCENE_GAP:
            print("%.2f %-9s 거리 %.2fm 네모 %s%s" % (t, lab, d, [int(b) for b in box],
                  "  <기록 빔 %.1f초>" % (nxt - t) if nxt - t > SCENE_GAP else ""))


def feat(frames):
    print("== feat: F, L 장면별 특징")
    scenes, cur, last_t, stand = [], None, 0.0, None
    for t, lab, _, _, f, _ in frames:
        if lab in ("GettingUp", "Stand"):
            cur = None
        if lab in ("Falling", "Lying") and (cur is None or cur["kind"] != lab or t - last_t > SCENE_GAP):
            cur = {"kind": lab, "pts": [], "pre": [stand] if stand else []}
            scenes.append(cur)
        if cur is not None and lab in ("Falling", "Lying", "Down") and f is not None and t - last_t <= SCENE_GAP:
            cur["pts"].append((t, f["hip_h"], f["top_h"]))
        if lab == "Stand" and f is not None and f["posture"] == "upright":
            stand = (t, f["hip_h"], f["top_h"])
        last_t = t
    for s in scenes:
        pts = s["pre"] + s["pts"]
        if len(pts) < 3:
            print("  %-7s 장 수가 너무 적음 (%d)" % (s["kind"], len(pts)))
            continue
        ts = np.array([p[0] for p in pts])
        hs = np.array([p[1] for p in pts])
        best = {0.3: 0.0, 0.6: 0.0, 1.0: 0.0}
        for a in range(len(ts)):
            for b in range(a + 1, len(ts)):
                for w in best:
                    if ts[b] - ts[a] <= w + 0.05:
                        best[w] = max(best[w], hs[a] - hs[b])
        tops = [p[2] for p in s["pts"]]
        print("  %-7s %2d장 %.1f초  엉덩이 %.2f->%.2f  0.3초 안 %.2f  0.6초 안 %.2f  1.0초 안 %.2f  몸 가장 낮음 %.2f" % (
            s["kind"], len(ts), ts[-1] - ts[0], hs[0], hs.min(), best[0.3], best[0.6], best[1.0],
            min(tops) if tops else -1))


MODES = {"notes": notes, "dist": dist, "feat": feat}


def main(args):
    mode = args[0] if args and args[0] in list(MODES) + ["all"] else "all"
    folders = [a for a in args if a not in MODES and a != "all"]
    if not folders:
        found = sorted(glob.glob(os.path.join(HERE, "fall_logs", "*")))
        if not found:
            print("기록이 없습니다: fall_logs")
            return
        folders = found[-1:]
    for folder in folders:
        print("####", os.path.basename(os.path.normpath(folder)))
        frames = list(load(folder))
        if not frames:
            print("기록이 없습니다:", folder)
            continue
        for name, fn in MODES.items():
            if mode in (name, "all"):
                fn(frames)


if __name__ == "__main__":
    main(sys.argv[1:])
