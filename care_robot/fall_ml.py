# 낙상 판단 학습 (Random Forest): 조건문(FallRules3D) 대신 기록에서 배운 모델로 "넘어짐 / 일부러 누움" 가르기
#   실행: .venv\Scripts\python.exe fall_ml.py [build | eval | train | all]
#     build : Unity 기록(fall_logs) + 합성 동작(막대 인형) -> 장면마다 특징값 -> fall_dataset.npz
#     eval  : Unity 기록 묶음 하나씩 빼고 학습 -> 뺀 묶음으로 시험 (조건문과 같은 장면으로 비교)
#     train : 전부로 학습 -> models/fall_rf.joblib
#     all   : 셋 다 (기본)
#
# 장면 하나 = 서 있다가 "누움" 이 0.25초 이어진 순간 (조건문이 판단하는 바로 그 순간)
#   정답: Unity 는 F(넘어지기) = 낙상, L(천천히 눕기) = 낙상 아님. 합성 동작은 동작 이름으로 정함
#   Unity N 키(자동 만들기) 기록은 동작 이름도 있어서 종류별로 따로 보여 줌 (U:KneelCollapse 등)
import glob
import json
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import fall_detect as fd  # noqa: E402
import fall_sim_test as sim  # noqa: E402
from depth3d import DepthView  # noqa: E402

DATASET = os.path.join(HERE, "fall_dataset.npz")
MODEL = os.path.join(HERE, "models", "fall_rf.joblib")
SKIP_LOGS = ("20261026_035759",)   # CareFall/CareDepth 고치기 전 기록 (누워도 몸이 떠 있고 바닥을 몸으로 잡음)
SCENE_GAP = 2.0
SIM_PER_KIND = 40
SEED = 0

FEATURES, NAMES = fd.RF_FEATURES, fd.RF_NAMES      # 특징값 계산은 fall_detect.py (로봇도 같은 식으로 씀)
scene_features = fd.scene_features


class _Probe(fd.FallRules3D):
    """조건문을 그대로 돌리면서, 판단하는 순간(_descent)의 기록을 붙잡아 둠"""

    def __init__(self):
        super().__init__()
        self.use_rf = False          # 데이터 만들기는 늘 조건문으로 (판단 순간 = 조건문이 판단하는 순간)
        self.caught = None

    def _descent(self, t_low):
        info = super()._descent(t_low)
        if info is not None:
            self.caught = (t_low, info, list(self.hist))
        return info


def rule_says_fall(x):
    """조건문이 판단 순간에 '낙상 후보' 로 보는지 (FallRules3D 와 같은 식)"""
    d = dict(zip(NAMES, x))
    return d["descent"] <= fd.FAST_SEC_3D and d["speed"] >= fd.FALL_SPEED_MS and d["stage"] < fd.STAGE_SEC_3D


# ---------------- Unity 기록 ----------------

def unity_scenes(folder):
    """기록 한 묶음 -> [(동작 F/L/S, 특징값, 조건문 최종 낙상 여부)], 판단 순간이 없었던 F/L 장면 수"""
    rows, missing = [], {"F": 0, "L": 0}
    rules = _Probe()
    last_t, prev, cur = None, None, None
    for path in sorted(glob.glob(os.path.join(folder, "*.npz"))):
        z = np.load(path)
        t, lab = float(z["t"]), str(z["label"])
        meta = json.loads(str(z["meta"]))
        view = DepthView(z["depth"].astype(np.float32), meta, meta["img_w"], meta["img_h"], meta["vfov"])
        f = fd.features3d(z["box"].tolist(), z["kp"], z["conf"], view)
        if last_t is not None and t - last_t > SCENE_GAP:
            rules.reset()
            rules.caught = None
        if lab in ("Falling", "Lying") and prev not in ("Falling", "Lying"):
            if cur is not None and cur["x"] is None:
                missing[cur["act"]] += 1
            motion = str(z["motion"]) if "motion" in z.files else ""     # N 키 자동 만들기 동작 이름
            cur = {"act": "F" if lab == "Falling" else "L", "kind": "U:" + motion if motion else "", "x": None, "fall": False}
            rows.append(cur)
        last_t, prev = t, lab
        ev = rules.update(t, f)
        if rules.caught is not None:
            x = scene_features(*rules.caught)
            rules.caught = None
            if lab == "Stand" or cur is None:
                rows.append({"act": "S", "x": x, "fall": False})     # 서 있는데 '누움' 이 잡힌 장면 (낙상 아님)
            elif cur["x"] is None:
                cur["x"] = x
        if ev and cur is not None and lab != "Stand":
            cur["fall"] = True
    if cur is not None and cur["x"] is None:
        missing[cur["act"]] += 1
    return [r for r in rows if r["x"] is not None], missing


# ---------------- 합성 동작 (막대 인형 + 깊이 영상) ----------------

def _kneel_then(t, rng_p, collapse):
    """무릎 꿇고 잠깐 멈춘 뒤 옆으로 눕기. collapse=True 면 갑자기 쓰러짐 (낙상), 아니면 천천히"""
    t0, kneel, hold, roll = rng_p
    if t < t0:
        return np.zeros(3), np.eye(3), sim.body()
    t -= t0
    if t < kneel + hold:
        h = 0.85 - 0.35 * sim.smooth(t / kneel)
        return np.zeros(3), np.eye(3), sim.body(hip_h=h, knee_bend=90 * sim.smooth(t / kneel), torso_tilt=10)
    x = (t - kneel - hold) / roll
    p = min(max(x, 0), 1) ** 2 if collapse else sim.smooth(x)
    J = sim.body(hip_h=0.5, knee_bend=90, torso_tilt=10)
    return np.array([0, 0.1 * p, 0]), sim.rot_z(math.radians(85) * p), J


def _bottom_then(t, rng_p, fall):
    """엉덩이로 바닥에 앉은 뒤 뒤로 눕기. fall=True 면 엉덩방아 + 뒤로 넘어감 (낙상), 아니면 천천히 앉아 천천히 누움"""
    t0, sit, hold, back = rng_p
    if t < t0:
        return np.zeros(3), np.eye(3), sim.body()
    t -= t0
    x = min(t / sit, 1.0)
    s = x ** 2 if fall else sim.smooth(x)
    h = 0.85 - 0.68 * s
    if t < sit + hold:
        return np.zeros(3), np.eye(3), sim.body(hip_h=h, knee_bend=100 * s, torso_tilt=-10 * s)
    y = (t - sit - hold) / back
    q = min(max(y, 0), 1) ** 2 if fall else sim.smooth(y)
    return np.zeros(3), np.eye(3), sim.body(hip_h=0.17, knee_bend=100 - 60 * q, torso_tilt=-10 - 78 * q)


def _sim_kinds(rng):
    """동작 종류: (이름, 낙상인지, 길이(초), 시간 -> 자세)"""
    axis = ["side", "toward", "away"]
    return {
        "fall": lambda: (True, 6.0, (lambda a, d, t0: (lambda t: sim.fall_side(t, t0=t0, dur=d, axis=a)))(
            rng.choice(axis), rng.uniform(0.5, 1.3), rng.uniform(1.0, 2.0))),
        "kneel_collapse": lambda: (True, 7.5, (lambda p: (lambda t: _kneel_then(t, p, True)))(
            (rng.uniform(1.0, 1.5), rng.uniform(1.0, 1.6), rng.uniform(0.3, 1.5), rng.uniform(0.4, 0.8)))),
        "bottom_fall": lambda: (True, 6.0, (lambda p: (lambda t: _bottom_then(t, p, True)))(
            (rng.uniform(1.0, 1.5), rng.uniform(0.35, 0.6), rng.uniform(0.0, 0.3), rng.uniform(0.4, 0.9)))),
        "kneel_lie": lambda: (False, 9.0, (lambda p: (lambda t: _kneel_then(t, p, False)))(
            (rng.uniform(1.0, 1.5), rng.uniform(1.0, 1.8), rng.uniform(0.3, 1.5), rng.uniform(1.5, 3.0)))),
        "sit_lie": lambda: (False, 10.0, (lambda p: (lambda t: _bottom_then(t, p, False)))(
            (rng.uniform(1.0, 1.5), rng.uniform(1.5, 2.5), rng.uniform(0.3, 1.5), rng.uniform(1.5, 3.0)))),
    }


def _sim_cam(rng):
    dist, side = rng.uniform(1.6, 3.4), rng.uniform(-0.8, 0.8)
    yaw = math.degrees(math.atan2(-side, dist)) + rng.uniform(-6, 6)
    pitch = -rng.uniform(10, 30)
    moving = rng.random() < 0.4
    sway, ph = rng.uniform(0.1, 0.4), rng.uniform(0, 6.28)
    if not moving:
        return lambda t: sim.Cam([side, 1.0, -dist], yaw=yaw, pitch=pitch)
    return lambda t: sim.Cam([side + sway * math.sin(t * 2 + ph), 1.0, -dist + 0.15 * t],
                             yaw=yaw + 6 * math.sin(t * 3 + ph), pitch=pitch + 3 * math.sin(t * 2))


def sim_scene(timeline, total, cam_fn, rng):
    rules = _Probe()
    t, out = 0.0, None
    fall = False
    while t < total:
        pos, R, J = timeline(t)
        try:
            box, kp, conf, view = sim.frame(cam_fn(t), sim.place(J, pos, R))
            kp = kp + rng.normal(0, 2.0, kp.shape) * (conf[:, None] > 0)     # 관절 위치 흔들림 (픽셀)
            f = fd.features3d(box, kp, conf, view)
        except IndexError:          # 관절이 하나도 화면에 없음 (어르신을 놓침)
            f = None
        if rules.update(t, f):
            fall = True
        if rules.caught is not None and out is None:
            out = scene_features(*rules.caught)
        rules.caught = None
        t += rng.uniform(0.10, 0.15)       # Unity 사진 간격 0.12초 안팎
    return out, fall


# ---------------- 데이터 만들기 / 시험 / 학습 ----------------

def build():
    X, y, src, group, kind, rule_final = [], [], [], [], [], []
    print("== Unity 기록")
    for folder in sorted(glob.glob(os.path.join(HERE, "fall_logs", "*"))):
        name = os.path.basename(folder)
        if name in SKIP_LOGS:
            print("  %s 건너뜀 (고치기 전 기록)" % name)
            continue
        rows, miss = unity_scenes(folder)
        for i, r in enumerate(rows):
            # N 키 자동 만들기 기록은 한 묶음이 너무 큼 -> 장면 순서대로 5묶음으로 나눠 시험
            g = "%s#%d" % (name, i % 5) if r.get("kind") else name
            X.append(r["x"]), y.append(r["act"] == "F"), src.append("unity"), group.append(g)
            kind.append(r.get("kind") or r["act"]), rule_final.append(r["fall"])
        print("  %s: F %d, L %d, 서 있는데 누움 %d  (판단 순간이 없던 장면 F %d, L %d)" % (
            name, sum(r["act"] == "F" for r in rows), sum(r["act"] == "L" for r in rows),
            sum(r["act"] == "S" for r in rows), miss["F"], miss["L"]))
    print("== 합성 동작 (종류마다 %d번)" % SIM_PER_KIND)
    rng = np.random.default_rng(SEED)
    for name, make in _sim_kinds(rng).items():
        got, is_fall = 0, None
        for i in range(SIM_PER_KIND):
            is_fall, total, timeline = make()
            x, fall = sim_scene(timeline, total, _sim_cam(rng), rng)
            if x is None:
                continue
            got += 1
            X.append(x), y.append(is_fall), src.append("sim"), group.append("sim%d" % (i % 5))
            kind.append(name), rule_final.append(fall)
        print("  %-15s %s  판단 순간 있음 %d/%d" % (name, "낙상" if is_fall else "낙상 아님", got, SIM_PER_KIND))
    np.savez(DATASET, X=np.array(X, np.float32), y=np.array(y), src=np.array(src), group=np.array(group),
             kind=np.array(kind), rule_final=np.array(rule_final), names=np.array(NAMES))
    print("저장:", DATASET, "장면 %d개" % len(X))


def _load():
    d = np.load(DATASET)
    return {k: d[k] for k in d.files}


def _rf():
    from sklearn.ensemble import RandomForestClassifier
    return RandomForestClassifier(n_estimators=300, min_samples_leaf=2, class_weight="balanced", random_state=SEED)


def _score(name, y, p):
    tp, fn = int(np.sum(p & y)), int(np.sum(~p & y))
    fp, tn = int(np.sum(p & ~y)), int(np.sum(~p & ~y))
    print("  %-26s 낙상 잡음 %3d/%-3d  오경보 %3d/%-3d  정확도 %.1f%%" % (
        name, tp, tp + fn, fp, fp + tn, 100.0 * (tp + tn) / max(len(y), 1)))


def evaluate():
    d = _load()
    X, y, src, group, kind = d["X"], d["y"].astype(bool), d["src"], d["group"], d["kind"]
    rule = np.array([rule_says_fall(x) for x in X])
    pred_u, pred_us = np.zeros(len(y), bool), np.zeros(len(y), bool)
    # Unity: 묶음(세션) 하나씩 빼고 학습. ① Unity 만 ② Unity + 합성
    for g in sorted(set(group[src == "unity"])):
        test = group == g
        for out, train in ((pred_u, (src == "unity") & ~test), (pred_us, ~test)):
            m = _rf().fit(X[train], y[train])
            out[test] = m.predict(X[test])
    # 합성: 5묶음으로 나눠 하나씩 빼고 학습 (Unity 는 늘 학습에 포함)
    for g in sorted(set(group[src == "sim"])):
        test = group == g
        m = _rf().fit(X[~test], y[~test])
        pred_us[test] = m.predict(X[test])
        pred_u[test] = _rf().fit(X[src == "unity"], y[src == "unity"]).predict(X[test])
    u = src == "unity"
    print("== Unity 기록 (학습에 안 쓴 묶음으로 시험)")
    _score("조건문", y[u], rule[u])
    _score("RF (Unity 로 학습)", y[u], pred_u[u])
    _score("RF (Unity + 합성으로 학습)", y[u], pred_us[u])
    s = src == "sim"
    print("== 합성 동작 (학습에 안 쓴 묶음으로 시험)")
    _score("조건문", y[s], rule[s])
    _score("RF (Unity 로 학습)", y[s], pred_u[s])
    _score("RF (Unity + 합성으로 학습)", y[s], pred_us[s])
    print("== 동작 종류별: 낙상으로 판단한 수 / 장면 수   (조건문 | RF Unity | RF Unity+합성)")
    for k in ["F", "L", "S"] + [k for k in dict.fromkeys(kind) if k not in ("F", "L", "S")]:
        m = kind == k
        if m.any():
            print("  %-15s %-8s %3d/%-3d | %3d/%-3d | %3d/%-3d" % (
                k, "낙상" if y[m][0] else "낙상 아님", rule[m].sum(), m.sum(), pred_u[m].sum(), m.sum(),
                pred_us[m].sum(), m.sum()))
    wrong = np.where((pred_us != y) | (rule != y))[0]
    if len(wrong):
        print("== 틀린 장면 (조건문 또는 RF Unity+합성)")
        for i in wrong:
            v = dict(zip(NAMES, X[i]))
            print("  %-8s %-15s 정답 %-4s 조건문 %-4s RF %-4s | 걸린 %.2f초 속도 %.2f 받침 %.2f 0.3초 %.2f 직전1초 %.2f" % (
                group[i], kind[i], "낙상" if y[i] else "-", "낙상" if rule[i] else "-", "낙상" if pred_us[i] else "-",
                v["descent"], v["speed"], v["stage"], v["drop03"], v["last1"]))


def train():
    import joblib
    d = _load()
    m = _rf().fit(d["X"], d["y"].astype(bool))
    os.makedirs(os.path.dirname(MODEL), exist_ok=True)
    joblib.dump({"model": m, "names": NAMES}, MODEL)
    print("== 특징 중요도 (전부로 학습한 모델)")
    for i in np.argsort(-m.feature_importances_):
        print("  %5.1f%%  %-10s %s" % (100 * m.feature_importances_[i], NAMES[i], dict(FEATURES)[NAMES[i]]))
    print("저장:", MODEL)


if __name__ == "__main__":
    mode = sys.argv[1] if len(sys.argv) > 1 else "all"
    if mode in ("build", "all"):
        build()
    if mode in ("eval", "all"):
        evaluate()
    if mode in ("train", "all"):
        train()
