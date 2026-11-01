# 낙상 판단 모델 4가지 비교: Random Forest / XGBoost / LSTM / TCN
#   실행: .venv\Scripts\python.exe fall_compare.py [build | eval | all] [모델 ...]
#     build : fall_ml.py 와 똑같은 장면으로 fall_seq.npz 만들기 (특징값 13개 + 판단 순간까지 8초 시간열)
#     eval  : 네 모델을 똑같은 묶음 나누기로 시험 -> 점수 표, 동작 종류별, 추적이 끊긴 장면 따로
#     all   : 둘 다 (기본)
#     train : XGBoost 를 fall_dataset.npz 전부로 학습 -> models/fall_xgb.joblib (fall_detect.py FALL_JUDGE = "xgb" 가 씀)
#     모델  : rf xgb lstm tcn 중 골라서 (안 주면 전부). 예) fall_compare.py eval rf xgb
#   필요: uv pip install xgboost   (torch, scikit-learn 은 이미 있음)
#
# 로봇이 쓰는 RF(fall_ml.py, models/fall_rf.joblib)는 건드리지 않음. train 은 XGBoost 파일만 따로 만듦
#   RF, XGBoost : 판단 순간의 특징값 13개 (fall_ml.py 와 같은 값)
#   LSTM, TCN   : 판단 순간까지 8초를 0.1초 간격 80칸으로 맞춘 시간열 (엉덩이 높이, 기울기 등 + "보였나" 표시)
#   시험 방법   : fall_ml.py evaluate 와 같음. 묶음(기록 세션 / 합성 5묶음) 하나씩 빼고 나머지로 학습
import glob
import json
import os
import sys
import time

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import fall_ml as ml  # noqa: E402

SEQ_DATASET = os.path.join(HERE, "fall_seq.npz")
RESULT = os.path.join(HERE, "fall_compare_result.json")
STEP, STEPS = 0.1, 80                # 시간열: 0.1초 간격 80칸 = 판단 순간까지 8초 (HISTORY_SEC_3D)
SEEN_GAP = 0.2                       # 이보다 가까운 기록이 없으면 그 칸은 "안 보임" (추적 끊김)
CHANNELS = ["hip_h", "hip_rel", "com_h", "top_h", "tilt", "p40", "pca", "seen"]
HOLDOUT = ("20261028_140335",)       # fall_dataset.npz 를 만든 뒤에 생긴 기록 -> 학습에 안 쓰고 마지막 시험용
NN_SEEDS = (0, 1, 2)                 # LSTM / TCN 은 시작값마다 결과가 조금 달라서 3번 학습해 평균
MODELS = ("rf", "xgb", "lstm", "tcn")
XGB_MODEL = os.path.join(HERE, "models", "fall_xgb.joblib")


# ---------------- 시간열 만들기 ----------------

def to_sequence(hist, base_h):
    """판단 순간의 기록(hist) -> (STEPS, 채널) 배열. 비어 있는 칸은 앞의 값을 이어 쓰고 seen=0"""
    ts = np.array([t for t, _ in hist])
    vals = np.array([[f["hip_h"], f["hip_h"] - base_h, f["com_h"], f["top_h"], f["angle"] / 90.0,
                      f["p40"], f["pca"]] for _, f in hist], np.float32)
    grid = ts[-1] - STEP * np.arange(STEPS - 1, -1, -1)
    idx = np.clip(np.searchsorted(ts, grid + 1e-6) - 1, 0, len(ts) - 1)     # 그 칸 시각까지의 마지막 기록
    near = np.min(np.abs(ts[None, :] - grid[:, None]), axis=1)
    seen = (near <= SEEN_GAP).astype(np.float32)
    return np.concatenate([vals[idx], seen[:, None]], axis=1)


class _Row(list):
    """특징값 13개 그대로 + 시간열을 붙여 둠 (fall_ml 의 장면 순서를 그대로 따라가려고)"""
    seq = None


def _scene_with_seq(t_low, info, hist):
    row = _Row(_orig_scene_features(t_low, info, hist))
    row.seq = to_sequence(hist, info["from"])
    return row


_orig_scene_features = ml.scene_features


def _cached(key, fn):
    """BUILD_CACHE 폴더가 있으면 부분 결과를 저장해 두고 다시 씀 (오래 걸리는 기록을 나눠 돌릴 때)"""
    cache = os.environ.get("BUILD_CACHE")
    if not cache:
        return fn()
    import pickle
    path = os.path.join(cache, key + ".pkl")
    if os.path.exists(path):
        with open(path, "rb") as fp:
            return pickle.load(fp)
    out = fn()
    os.makedirs(cache, exist_ok=True)
    with open(path, "wb") as fp:
        pickle.dump(out, fp)
    return out


def _unity_rows(folder):
    rows, miss = ml.unity_scenes(folder)
    return [{"x": list(r["x"]), "seq": r["x"].seq, "act": r["act"], "kind": r.get("kind") or ""} for r in rows], miss


def _sim_rows():
    out = []
    rng = np.random.default_rng(ml.SEED)
    for name, make in ml._sim_kinds(rng).items():
        for i in range(ml.SIM_PER_KIND):
            is_fall, total, timeline = make()
            x, _ = ml.sim_scene(timeline, total, ml._sim_cam(rng), rng)
            if x is not None:
                out.append({"x": list(x), "seq": x.seq, "y": is_fall, "group": "sim%d" % (i % 5), "kind": name})
    return out


def build():
    ml.scene_features = _scene_with_seq        # fall_ml 이 장면을 잡을 때 시간열도 같이 만들게 함
    X, S, y, src, group, kind = [], [], [], [], [], []
    hold = {"X": [], "S": [], "y": [], "kind": []}
    print("== Unity 기록")
    for folder in sorted(glob.glob(os.path.join(HERE, "fall_logs", "*"))):
        name = os.path.basename(folder)
        if name in ml.SKIP_LOGS:
            continue
        rows, miss = _cached(name, lambda: _unity_rows(folder))
        if name in HOLDOUT:
            for r in rows:
                hold["X"].append(r["x"]), hold["S"].append(r["seq"])
                hold["y"].append(r["act"] == "F"), hold["kind"].append(r["kind"] or r["act"])
            print("  %s: 장면 %d개 -> 마지막 시험용 (학습에 안 씀)" % (name, len(rows)))
            continue
        for i, r in enumerate(rows):
            g = "%s#%d" % (name, i % 5) if r["kind"] else name
            X.append(r["x"]), S.append(r["seq"]), y.append(r["act"] == "F")
            src.append("unity"), group.append(g), kind.append(r["kind"] or r["act"])
        print("  %s: 장면 %d개 (판단 순간이 없던 장면 F %d, L %d)" % (name, len(rows), miss["F"], miss["L"]))
    print("== 합성 동작")
    for r in _cached("sim", _sim_rows):
        X.append(r["x"]), S.append(r["seq"]), y.append(r["y"])
        src.append("sim"), group.append(r["group"]), kind.append(r["kind"])
    ml.scene_features = _orig_scene_features
    X = np.array(X, np.float32)
    # fall_ml.py 로 만든 fall_dataset.npz 와 장면이 똑같은지 확인 (RF 점수를 그대로 비교하려고)
    # 같은 장면이면 특징값도 fall_dataset.npz 것을 그대로 씀 (합성 동작은 컴퓨터마다 소수점 끝자리가 조금 달라짐)
    same = False
    if os.path.exists(ml.DATASET):
        old = np.load(ml.DATASET)
        same = old["X"].shape == X.shape and (old["group"] == np.array(group)).all() and \
            (old["y"] == np.array(y)).all() and (old["kind"] == np.array(kind)).all()
        if same:
            diff = np.abs(old["X"] - X).max(1)
            print("fall_dataset.npz 와 같은 장면: 예 (특징값이 0.0001 넘게 다른 장면 %d개 -> fall_dataset.npz 값을 씀)"
                  % (diff > 1e-4).sum())
            X = old["X"].astype(np.float32)
    if not same:
        print("fall_dataset.npz 와 같은 장면: 아니오 (fall_ml.py build 를 다시 돌린 뒤 비교하세요)")
    np.savez(SEQ_DATASET, X=X, S=np.array(S, np.float32), y=np.array(y), src=np.array(src),
             group=np.array(group), kind=np.array(kind), names=np.array(ml.NAMES), channels=np.array(CHANNELS),
             hX=np.array(hold["X"], np.float32).reshape(-1, X.shape[1]),
             hS=np.array(hold["S"], np.float32).reshape(-1, STEPS, len(CHANNELS)),
             hy=np.array(hold["y"], bool), hkind=np.array(hold["kind"]))
    print("저장:", SEQ_DATASET, "장면 %d개 + 마지막 시험용 %d개" % (len(X), len(hold["X"])))


# ---------------- 모델 ----------------

def _xgb(seed=0):
    from xgboost import XGBClassifier
    return XGBClassifier(n_estimators=300, max_depth=4, learning_rate=0.05, subsample=0.8, colsample_bytree=0.8,
                         min_child_weight=2, eval_metric="logloss", random_state=seed, n_jobs=2)


class _Tab:
    """RF / XGBoost: 특징값 13개"""

    def __init__(self, kind, seed=0):
        self.kind = kind
        self.m = ml._rf() if kind == "rf" else _xgb(seed)

    def fit(self, X, S, y):
        w = None
        if self.kind == "xgb":           # XGBoost 는 class_weight 가 없어서 무게로 맞춤 (RF 의 balanced 와 같게)
            w = np.where(y, 0.5 / max(y.mean(), 1e-6), 0.5 / max(1 - y.mean(), 1e-6))
        self.m.fit(X, y, sample_weight=w)
        return self

    def proba(self, X, S):
        return self.m.predict_proba(X)[:, 1]


def _torch_net(kind, n_in):
    import torch.nn as nn

    class LSTMNet(nn.Module):
        def __init__(self):
            super().__init__()
            self.rnn = nn.LSTM(n_in, 32, num_layers=1, batch_first=True)
            self.head = nn.Linear(32, 1)

        def forward(self, x):                     # x: (배치, 80, 채널)
            out, _ = self.rnn(x)
            return self.head(out[:, -1]).squeeze(1)

    class TCNBlock(nn.Module):
        def __init__(self, c_in, c_out, dil):
            super().__init__()
            self.pad = (3 - 1) * dil              # 과거만 보는 (causal) 합성곱
            self.c1 = nn.Conv1d(c_in, c_out, 3, dilation=dil)
            self.c2 = nn.Conv1d(c_out, c_out, 3, dilation=dil)
            self.act, self.drop = nn.ReLU(), nn.Dropout(0.1)
            self.skip = nn.Conv1d(c_in, c_out, 1) if c_in != c_out else nn.Identity()

        def forward(self, x):
            import torch.nn.functional as F
            h = self.drop(self.act(self.c1(F.pad(x, (self.pad, 0)))))
            h = self.drop(self.act(self.c2(F.pad(h, (self.pad, 0)))))
            return self.act(h + self.skip(x))

    class TCNNet(nn.Module):
        def __init__(self):
            super().__init__()
            # 팽창 1,2,4,8 -> 마지막 칸이 보는 범위 61칸 (6.1초)
            self.blocks = nn.Sequential(TCNBlock(n_in, 32, 1), TCNBlock(32, 32, 2), TCNBlock(32, 32, 4),
                                        TCNBlock(32, 32, 8))
            self.head = nn.Linear(32, 1)

        def forward(self, x):
            h = self.blocks(x.transpose(1, 2))
            return self.head(h[:, :, -1]).squeeze(1)

    return LSTMNet() if kind == "lstm" else TCNNet()


class _Seq:
    """LSTM / TCN: 시간열 80칸. 채널마다 학습 데이터 기준으로 크기를 맞춘 뒤 학습"""
    EPOCHS, BATCH, LR = 60, 32, 3e-3

    def __init__(self, kind, seed=0):
        self.kind, self.seed = kind, seed

    def fit(self, X, S, y):
        import torch
        torch.manual_seed(self.seed)
        torch.set_num_threads(2)
        self.mu = S.reshape(-1, S.shape[2]).mean(0)
        self.sd = S.reshape(-1, S.shape[2]).std(0) + 1e-6
        self.mu[-1], self.sd[-1] = 0.0, 1.0       # seen(0/1)은 그대로
        xs = torch.tensor((S - self.mu) / self.sd, dtype=torch.float32)
        ys = torch.tensor(y, dtype=torch.float32)
        self.net = _torch_net(self.kind, S.shape[2])
        opt = torch.optim.Adam(self.net.parameters(), lr=self.LR, weight_decay=1e-4)
        pos = max(float(ys.mean()), 1e-3)
        loss_fn = torch.nn.BCEWithLogitsLoss(pos_weight=torch.tensor((1 - pos) / pos))
        g = torch.Generator().manual_seed(self.seed)
        self.net.train()
        for _ in range(self.EPOCHS):
            for b in torch.randperm(len(xs), generator=g).split(self.BATCH):
                opt.zero_grad()
                loss_fn(self.net(xs[b]), ys[b]).backward()
                opt.step()
        return self

    def proba(self, X, S):
        import torch
        self.net.eval()
        with torch.no_grad():
            return torch.sigmoid(self.net(torch.tensor((S - self.mu) / self.sd, dtype=torch.float32))).numpy()


def make_model(kind, seed=0):
    return _Tab(kind, seed) if kind in ("rf", "xgb") else _Seq(kind, seed)


# ---------------- 시험 ----------------

def _counts(y, p):
    tp, fn = int(np.sum(p & y)), int(np.sum(~p & y))
    fp, tn = int(np.sum(p & ~y)), int(np.sum(~p & ~y))
    return {"tp": tp, "fn": fn, "fp": fp, "tn": tn, "acc": (tp + tn) / max(len(y), 1),
            "recall": tp / max(tp + fn, 1), "fpr": fp / max(fp + tn, 1),
            "f1": 2 * tp / max(2 * tp + fp + fn, 1)}


def _auc(y, s):
    pos, neg = s[y], s[~y]
    if not len(pos) or not len(neg):
        return float("nan")
    return float((np.sum(pos[:, None] > neg[None, :]) + 0.5 * np.sum(pos[:, None] == neg[None, :])) /
                 (len(pos) * len(neg)))


def _line(name, c, auc):
    print("  %-6s 낙상 잡음 %3d/%-3d (%5.1f%%)  오경보 %3d/%-3d  정확도 %5.1f%%  F1 %.3f  AUC %.3f" % (
        name, c["tp"], c["tp"] + c["fn"], 100 * c["recall"], c["fp"], c["fp"] + c["tn"], 100 * c["acc"],
        c["f1"], auc))


def evaluate(models):
    d = np.load(SEQ_DATASET)
    X, S, y, src, group, kind = d["X"], d["S"], d["y"].astype(bool), d["src"], d["group"], d["kind"]
    seen = S[:, :, -1]
    # 추적 상태: 판단 순간 앞 3초 중 보인 칸 비율 (넘어지는 장면을 얼마나 봤나)
    cover = seen[:, -30:].mean(1)
    probs, secs = {}, {}
    for mk in models:
        seeds = NN_SEEDS if mk in ("lstm", "tcn") else (0,)
        p = np.zeros((len(seeds), len(y)))
        t0 = time.time()
        for si, seed in enumerate(seeds):
            for g in sorted(set(group)):          # fall_ml.evaluate 와 같은 묶음 나누기
                test = group == g
                p[si, test] = make_model(mk, seed).fit(X[~test], S[~test], y[~test]).proba(X[test], S[test])
        probs[mk], secs[mk] = p, time.time() - t0
        print("  %s 끝 (%.0f초)" % (mk, secs[mk]))

    res = {"models": list(models), "n": int(len(y)), "parts": {}, "kinds": {}, "cover": {}, "seed_spread": {},
           "holdout": {}}
    for part, m in (("Unity 기록", src == "unity"), ("합성 동작", src == "sim"), ("전체", np.ones(len(y), bool))):
        print("== %s (학습에 안 쓴 묶음으로 시험, 장면 %d개)" % (part, m.sum()))
        res["parts"][part] = {}
        for mk in models:
            pm = probs[mk].mean(0)
            c = _counts(y[m], pm[m] >= 0.5)
            c["auc"] = _auc(y[m], pm[m])
            res["parts"][part][mk] = c
            _line(mk, c, c["auc"])
    if any(mk in ("lstm", "tcn") for mk in models):
        print("== LSTM / TCN 시작값 3번의 Unity 정확도 (흔들림)")
        for mk in models:
            if mk in ("lstm", "tcn"):
                u = src == "unity"
                accs = [_counts(y[u], probs[mk][si][u] >= 0.5)["acc"] for si in range(len(NN_SEEDS))]
                res["seed_spread"][mk] = accs
                print("  %-5s %s" % (mk, "  ".join("%.1f%%" % (100 * a) for a in accs)))
    print("== 동작 종류별: 낙상으로 판단한 수 / 장면 수")
    print("  %-16s %-8s" % ("", "") + "".join("%-9s" % mk for mk in models))
    order = ["F", "L", "S"] + [k for k in dict.fromkeys(kind) if k not in ("F", "L", "S")]
    for k in order:
        m = kind == k
        if not m.any():
            continue
        row = {mk: int((probs[mk].mean(0)[m] >= 0.5).sum()) for mk in models}
        res["kinds"][k] = {"n": int(m.sum()), "fall": bool(y[m][0]), **row}
        print("  %-16s %-8s" % (k, "낙상" if y[m][0] else "낙상 아님") +
              "".join("%3d/%-5d" % (row[mk], m.sum()) for mk in models))
    print("== Unity 기록, 넘어지는 장면을 얼마나 봤나 (판단 앞 3초 중 보인 비율)")
    u = src == "unity"
    for lab, m in (("잘 봄 (90% 이상)", u & (cover >= 0.9)), ("중간 (60~90%)", u & (cover >= 0.6) & (cover < 0.9)),
                   ("많이 놓침 (60% 미만)", u & (cover < 0.6))):
        if not m.any():
            continue
        res["cover"][lab] = {"n": int(m.sum())}
        print("  %s 장면 %d개 (낙상 %d)" % (lab, m.sum(), y[m].sum()))
        for mk in models:
            c = _counts(y[m], probs[mk].mean(0)[m] >= 0.5)
            res["cover"][lab][mk] = c
            print("    %-5s 정확도 %5.1f%%  놓친 낙상 %d  오경보 %d" % (mk, 100 * c["acc"], c["fn"], c["fp"]))
    if len(d["hy"]):
        hy = d["hy"].astype(bool)
        print("== 마지막 시험: %s (학습에 전혀 안 쓴 새 기록, 장면 %d개, 낙상 %d)" % (HOLDOUT[0], len(hy), hy.sum()))
        for mk in models:
            seeds = NN_SEEDS if mk in ("lstm", "tcn") else (0,)
            p = np.mean([make_model(mk, s).fit(X, S, y).proba(d["hX"], d["hS"]) for s in seeds], axis=0)
            c = _counts(hy, p >= 0.5)
            c["auc"] = _auc(hy, p)
            res["holdout"][mk] = c
            _line(mk, c, c["auc"])
    res["train_sec"] = secs
    with open(RESULT, "w", encoding="utf-8") as fp:
        json.dump(res, fp, ensure_ascii=False, indent=1)
    print("저장:", RESULT)


def train_xgb():
    """RF 와 같은 데이터(fall_dataset.npz 전부)로 XGBoost 학습 -> 로봇이 읽는 모양으로 저장"""
    import joblib
    d = ml._load()
    X, y = d["X"], d["y"].astype(bool)
    m = _Tab("xgb").fit(X, None, y).m
    os.makedirs(os.path.dirname(XGB_MODEL), exist_ok=True)
    joblib.dump({"model": m, "names": ml.NAMES}, XGB_MODEL)
    print("== 특징 중요도 (XGBoost)")
    for i in np.argsort(-m.feature_importances_):
        print("  %5.1f%%  %-10s %s" % (100 * m.feature_importances_[i], ml.NAMES[i], dict(ml.FEATURES)[ml.NAMES[i]]))
    print("저장:", XGB_MODEL, " -> fall_detect.py 에서 FALL_JUDGE = \"xgb\" 로 바꾸면 로봇이 씀")


if __name__ == "__main__":
    args = sys.argv[1:]
    if args and args[0] == "train":
        train_xgb()
        sys.exit()
    mode = args[0] if args and args[0] in ("build", "eval", "all") else "all"
    chosen = [a for a in args if a in MODELS] or list(MODELS)
    if mode in ("build", "all"):
        build()
    if mode in ("eval", "all"):
        evaluate(chosen)
