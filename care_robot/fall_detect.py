# 낙상 감지: 로봇 카메라 사진 -> YOLO 포즈(관절 17개) -> 몇 초 동안의 움직임으로 판단
#
#   3D (Unity 깊이 영상이 올 때, 기본): 관절 + 깊이 -> 바닥에서 몇 m, 몇 m/s 로 판단 (FallRules3D)
#       로봇이 움직이거나 어르신이 카메라 쪽으로 넘어져도 높이가 그대로 맞음
#   2D (깊이가 없을 때): 사진 속 픽셀 위치로 판단 (FallRules, 예전 방식)
#   3D 의 마지막 판단(넘어짐 / 일부러 누움)은 FALL_JUDGE: 학습한 Random Forest(기본) 또는 조건문
#
#   낙상            : 서 있다가 짧은 시간(FAST_SEC) 안에 몸이 눕혀지고, 떨어지는 속도가 빠르고,
#                     그대로 바닥에 머묾(CONFIRM_SEC)
#   일부러 앉기/눕기 : 천천히 내려가거나, 무릎 꿇기/쪼그려 앉기처럼 중간에 멈춰 몸을 받치는 단계가 있음
#                     -> 경보 안 함 (낙상도 무릎이 꺾이지만 멈추지 않고 그대로 쓰러짐)
#   허리 굽은 걸음   : 몸통 기울기는 "평소 기울기" 를 기준으로 봄 -> 굽은 채 걸어도 낙상 아님
#   오래 바닥에 있음 : 천천히 누웠어도 LONG_LOW_SEC 넘게 일어나지 않으면 낙상처럼 확인 시작
#
# 2D 는 길이를 "서 있을 때 키(사람 네모 높이)" 로 나눠서 봄, 3D 는 실제 m
# 관절 찾기: yolov8n-pose.pt (손짓과 같은 모델, 처음 실행할 때 자동으로 내려받음)

import json
import math
import os
import threading
import time
from collections import deque

import numpy as np

from depth3d import pca_axis, tilt_from_up

# ============================================================
# 설정값 (테스트하면서 조절)
# ============================================================
MODEL_NAME = "yolov8n-pose.pt"
KP_CONF = 0.35            # 관절 점수가 이보다 낮으면 못 본 것으로 침

UPRIGHT_ANGLE = 35        # 몸통 기울기(도)가 이보다 작으면 "서 있음" (허리 굽은 걸음 포함)
LOW_ANGLE = 55            # 이보다 크면 "누움"
STILL_ANGLE = 12          # 움직이기 시작한 순간을 찾을 때: 평소 기울기 + 이 값까지는 가만히 있는 것
LOW_ASPECT = 1.2          # 사람 네모 가로/세로가 이보다 크면 누운 것으로 봄 (관절이 안 보일 때)

FAST_SEC = 1.0            # 움직이기 시작해서 누울 때까지 이보다 빠르면 낙상 후보
FALL_SPEED = 0.35         # 엉덩이가 내려가는 가장 빠른 속도 (키 / 초) 가 이 이상이어야 낙상
CONFIRM_SEC = 1.0         # 누운 상태가 이만큼 이어져야 낙상 확정 (곧바로 일어나면 휘청임으로 봄)
STAGE_DROP = 0.15         # 엉덩이가 키의 이만큼 내려갔는데 몸통은 아직 서 있으면 "받치는 단계" (무릎 꿇기 등)
STAGE_SEC = 0.5           # 받치는 단계가 이만큼 이어지면 일부러 앉거나 눕는 것
LONG_LOW_SEC = 60         # 천천히 누웠어도 이만큼 지나면 확인 시작
LOST_SEC = 1.5            # 이보다 오래 못 보면 기록을 비움
HISTORY_SEC = 4.0

# ---- 3D (바닥 기준, m) ----  어르신 키 1.7m 기준. 서 있을 때 엉덩이 약 0.85m
UPRIGHT_HIP = 0.62        # 엉덩이가 이보다 높고 몸통이 UPRIGHT_ANGLE 보다 곧으면 "서 있음"
LOW_TOP = 0.68            # 몸에서 높은 곳(위 5%)이 이보다 낮으면 "누움" (Unity 기록: 옆으로 누우면 0.56~0.60m)
LOW_HIP = 0.50            # 또는 몸통이 LOW_ANGLE 보다 눕고 엉덩이가 이보다 낮으면 "누움" (기록: 옆으로 누우면 0.42~0.55m)
FALL_SPEED_MS = 0.5       # 엉덩이가 내려가는 가장 빠른 속도 (m/초). 기록: F 0.5~1.2, L 0.6~0.7 -> 속도만으로는 못 가름
SPEED_SPAN = 0.2          # 속도를 잴 때 이만큼(초) 떨어진 두 장으로 (관절 흔들림 줄이기)
FAST_SEC_3D = 1.8         # 움직이기 시작해서 누울 때까지 이보다 빠르면 낙상 후보 (기록: F 1.2~1.5초, L 2.7~3.2초)
STAGE_DROP_M = 0.25       # 엉덩이가 이만큼(m) 내려간 채로
PAUSE_SPEED = 0.3         # 이보다 느리게(m/초) 머물면 "받치는 단계" (무릎 꿇기, 손 짚기). 넘어질 때는 멈추지 않음
STAGE_SEC_3D = 1.0        # 받치는 단계가 이만큼 이어지면 일부러 앉거나 눕는 것 (기록: F 도 0.6~0.8초 나올 때가 있음)
HIP_RADIUS = 0.3          # 엉덩이 높이 = 엉덩이 관절 둘레 이 거리(m) 안 몸 점들의 가운데 높이 (관절 한 점보다 덜 튐)
STILL_DROP_M = 0.05       # 움직이기 시작한 순간 찾기: 서 있을 때 엉덩이 높이에서 이만큼까지는 가만히 있는 것
LOW_MIN_SEC = 0.25        # "누움" 이 이만큼 이어져야 판단 시작 (한 장만 튀는 값 무시. 기록에서 서 있는데 0.05m 가 한 장씩 나옴)
LOW_GAP = 0.5             # 낙상 확정 대기/누워 있는 중에 "누움" 이 이보다 오래 끊기면 누운 시간을 처음부터
HISTORY_SEC_3D = 8.0      # 이만큼 거슬러 봄. L(천천히 눕기)은 5초쯤 걸림 -> 4초면 서 있던 모습이 기록에서 빠져
                          # 무릎 꿇은 채 몸통이 곧은 장면을 출발점으로 잡아 "0.5초 만에 쓰러짐" 으로 오판했음

# ---- 학습한 모델로 판단 (fall_ml.py 로 만듦) ----
# "rf"    : 서 있다가 누운 순간, 특징값 13개를 Random Forest 에 넣어 낙상인지 판단 (models/fall_rf.joblib)
#           Unity 기록 255장면 시험: 조건문 81.6% -> RF 93.7% (무릎 꿇다 쓰러짐 1/20 -> 12/20)
# "xgb"   : 같은 특징값 13개를 XGBoost 에 넣어 판단 (models/fall_xgb.joblib, fall_compare.py train 으로 만듦)
#           같은 시험에서 92.9% (RF 와 1~2장면 차이). 비교용
# "rules" : 예전 조건문 (FAST_SEC_3D, FALL_SPEED_MS, STAGE_SEC_3D). 모델 파일이 없거나 못 읽어도 이걸로
FALL_JUDGE = "rf"
RF_MODEL = os.path.join(os.path.dirname(os.path.abspath(__file__)), "models", "fall_rf.joblib")
XGB_MODEL = os.path.join(os.path.dirname(os.path.abspath(__file__)), "models", "fall_xgb.joblib")
JUDGE_NAME = {"rf": "RF", "xgb": "XGBoost"}.get(FALL_JUDGE, "RF")      # 판단 이유에 보이는 모델 이름
RF_THRESHOLD = 0.5        # 낙상 확률이 이 이상이면 낙상

# ---- 낙상 장면 기록 (규칙 맞추기용) ----
# Unity 테스트 동작(F, L) 중인 사진마다 깊이 + 관절 + 특징을 care_robot/fall_logs/<시각>/ 에 저장 (앞 3초 포함)
# 다시 보기: python fall_replay.py fall_logs\<시각>
# 분석 (판단 이유, 로봇 거리/놓친 구간, F·L 특징): python fall_analyze.py [notes|dist|feat] fall_logs\<시각>
RECORD = True
RECORD_PRE = 30           # 동작 시작 전 몇 장을 같이 저장
RECORD_POST_SEC = 3.0     # 동작이 끝난 뒤 몇 초 더 저장
RECORD_MAX = 30000        # 한 번 실행에 최대 몇 장 (한 장 약 7KB. Unity N 키 자동 만들기 200번 = 약 15000장)

# COCO 관절 번호
L_SH, R_SH = 5, 6
L_HIP, R_HIP = 11, 12
L_KNEE, R_KNEE = 13, 14
L_ANK, R_ANK = 15, 16


def _iou(a, b):
    x1, y1 = max(a[0], b[0]), max(a[1], b[1])
    x2, y2 = min(a[2], b[2]), min(a[3], b[3])
    inter = max(0.0, x2 - x1) * max(0.0, y2 - y1)
    ua = (a[2] - a[0]) * (a[3] - a[1]) + (b[2] - b[0]) * (b[3] - b[1]) - inter
    return inter / ua if ua > 0 else 0.0


def _mid(kp, conf, i, j):
    """두 관절의 가운데 (둘 다 보일 때), 하나만 보이면 그것"""
    a, b = conf[i] >= KP_CONF, conf[j] >= KP_CONF
    if a and b:
        return (kp[i] + kp[j]) / 2
    if a:
        return kp[i]
    if b:
        return kp[j]
    return None


def _knee_angle(kp, conf):
    """엉덩이-무릎-발목 각도 (180 = 쭉 편 다리). 안 보이면 None"""
    best = None
    for hip, knee, ank in ((L_HIP, L_KNEE, L_ANK), (R_HIP, R_KNEE, R_ANK)):
        if min(conf[hip], conf[knee], conf[ank]) < KP_CONF:
            continue
        v1, v2 = kp[hip] - kp[knee], kp[ank] - kp[knee]
        n = np.linalg.norm(v1) * np.linalg.norm(v2)
        if n < 1e-6:
            continue
        ang = math.degrees(math.acos(float(np.clip(np.dot(v1, v2) / n, -1, 1))))
        best = ang if best is None else min(best, ang)
    return best


def features(box, kp, conf):
    """사람 한 명 -> 몸통 기울기, 엉덩이 높이, 무릎 각도, 가로/세로 비율"""
    x1, y1, x2, y2 = box
    w, h = max(x2 - x1, 1.0), max(y2 - y1, 1.0)
    aspect = w / h
    sh = _mid(kp, conf, L_SH, R_SH)
    hip = _mid(kp, conf, L_HIP, R_HIP)
    if sh is not None and hip is not None and np.linalg.norm(sh - hip) > 3:
        dx, dy = abs(sh[0] - hip[0]), abs(sh[1] - hip[1])
        angle = math.degrees(math.atan2(dx, dy))       # 0 = 똑바로 섬, 90 = 옆으로 누움
    else:
        angle = 90.0 if aspect >= LOW_ASPECT else (0.0 if aspect < 0.6 else 45.0)
    hip_y = float(hip[1]) if hip is not None else (y1 + y2) / 2
    if angle < UPRIGHT_ANGLE and aspect < 0.9:
        posture = "upright"
    elif angle > LOW_ANGLE or aspect > LOW_ASPECT:
        posture = "low"
    else:
        posture = "mid"
    return {"angle": angle, "hip_y": hip_y, "box_h": h, "aspect": aspect,
            "knee": _knee_angle(kp, conf), "posture": posture}


class FallRules:
    """몇 초 동안의 자세 기록을 보고 낙상인지 판단 (모델 없이 숫자만 넣어도 동작 -> 테스트 쉬움)"""

    def __init__(self):
        self.hist = deque()          # (t, features)
        self.ref_h = None            # 서 있을 때 키 (픽셀)
        self.state = "stand"         # stand / falling(낙상 확정 대기) / down(낙상) / resting(일부러 누움)
        self.low_since = None
        self.pending = None          # 낙상 후보 정보
        self.last_seen = 0.0
        self.note = ""

    def reset(self):
        self.__init__()

    def update(self, t, f):
        """f: features() 결과 또는 None(못 봄). 반환: 새 사건 dict 또는 None"""
        if f is None:
            if t - self.last_seen > LOST_SEC and self.state == "stand":
                self.hist.clear()
            return None
        self.last_seen = t
        self.hist.append((t, f))
        while self.hist and t - self.hist[0][0] > HISTORY_SEC:
            self.hist.popleft()
        if f["posture"] == "upright":
            self.ref_h = f["box_h"] if self.ref_h is None else 0.8 * self.ref_h + 0.2 * f["box_h"]

        if f["posture"] == "upright":
            # 다시 섰음 -> 처음 상태로
            if self.state != "stand":
                self.note = "다시 일어섬"
            self.state, self.low_since, self.pending = "stand", None, None
            return None

        if f["posture"] != "low":
            return None

        if self.low_since is None:
            self.low_since = t

        if self.state == "stand":
            info = self._descent(t)
            if info is None:
                # 서 있는 모습을 못 보고 바로 누운 모습만 봄 -> 판단 보류, 오래 누워 있는지만 봄
                self.state = "resting"
                self.note = "누워 있는 모습 (넘어지는 순간은 못 봄)"
                return None
            fast = info["descent"] <= FAST_SEC and info["speed"] >= FALL_SPEED
            if fast and not info["prep"]:
                self.state, self.pending = "falling", info
            else:
                self.state = "resting"
                why = "무릎 꿇기/앉기로 몸을 받침 %.1f초" % info["stage"] if info["prep"] else "천천히 내려감"
                self.note = "일부러 앉거나 누움 (%s, %.1f초) -> 낙상 아님" % (why, info["descent"])
            return None

        if self.state == "falling" and t - self.low_since >= CONFIRM_SEC:
            self.state = "down"
            ev = dict(self.pending, type="fall", reason="빠르게 쓰러짐 (%.1f초, 속도 %.1f)" %
                      (self.pending["descent"], self.pending["speed"]))
            self.note = ev["reason"]
            return ev

        if self.state == "resting" and t - self.low_since >= LONG_LOW_SEC:
            self.state = "down"
            self.note = "%d초 넘게 바닥에 있음" % LONG_LOW_SEC
            return {"type": "fall", "reason": self.note, "descent": 0.0, "speed": 0.0, "prep": False, "stage": 0.0}
        return None

    def _descent(self, t_low):
        """누운 순간 바로 전, 언제부터 움직이기 시작했고 얼마나 빨리 내려왔는지"""
        frames = list(self.hist)
        ref = self.ref_h
        ups = [i for i, (_, f) in enumerate(frames) if f["posture"] == "upright"]
        if not ups or not ref:
            return None
        # 마지막으로 "가만히 똑바로 서 있던" 순간 = 내려가기 시작한 때
        # (몸통이 곧고 엉덩이도 서 있을 때 높이 그대로인 마지막 사진. 무릎 굽히기도 움직임으로 셈)
        base_angle = float(np.median([frames[i][1]["angle"] for i in ups]))   # 평소 기울기 (허리 굽음)
        still = [i for i in ups if frames[i][1]["angle"] <= base_angle + STILL_ANGLE]
        if not still:
            still = ups
        stand_y = min(frames[i][1]["hip_y"] for i in still)      # 화면 위쪽일수록 y 가 작음
        still = [i for i in still if frames[i][1]["hip_y"] - stand_y < 0.05 * ref] or still
        start = still[-1]
        base_y = frames[start][1]["hip_y"]
        t0 = frames[start][0]
        seg = frames[start:]
        speed = 0.0
        for (ta, fa), (tb, fb) in zip(seg, seg[1:]):
            if tb - ta > 1e-3:
                speed = max(speed, (fb["hip_y"] - fa["hip_y"]) / ref / (tb - ta))
        drop = (seg[-1][1]["hip_y"] - base_y) / ref
        # 받치는 단계: 엉덩이는 내려갔는데 몸통은 아직 서 있는 사진들이 이어진 시간
        stage = 0.0
        for (ta, fa), (tb, _) in zip(seg, seg[1:]):
            if (fa["posture"] != "low" and fa["angle"] < UPRIGHT_ANGLE + 5 and
                    (fa["hip_y"] - base_y) / ref >= STAGE_DROP):
                stage += tb - ta
        prep = stage >= STAGE_SEC
        return {"descent": t_low - t0, "speed": speed, "drop": drop, "prep": prep, "stage": stage}


def features3d(box, kp, conf, view):
    """사람 한 명 + 깊이 -> 바닥 기준 엉덩이 높이, 몸 높이, 몸통 기울기 (m, 도). 깊이로 못 보면 None"""
    def p3(i):
        return view.point(kp[i][0], kp[i][1]) if conf[i] >= KP_CONF else None

    def mean(ps):
        ps = [p for p in ps if p is not None]
        return np.mean(ps, axis=0) if ps else None

    hip = mean([p3(L_HIP), p3(R_HIP)])
    sh = mean([p3(L_SH), p3(R_SH)])
    anchor = hip if hip is not None else sh
    if anchor is None:
        anchor = view.point((box[0] + box[2]) / 2, (box[1] + box[3]) / 2)
    pts = view.cloud(box, anchor)
    if len(pts) < 10 and hip is None:
        return None
    heights = pts[:, 1] if len(pts) else np.array([anchor[1]])
    top_h = float(np.percentile(heights, 95))
    com_h = float(np.median(heights))
    hip_h = com_h
    if hip is not None and len(pts):
        near = (pts[:, 0] - hip[0]) ** 2 + (pts[:, 2] - hip[2]) ** 2 < HIP_RADIUS ** 2
        hip_h = float(np.median(heights[near])) if near.sum() >= 5 else float(hip[1])
    elif hip is not None:
        hip_h = float(hip[1])
    p40 = float(np.mean(heights < 0.40))

    # 몸통 기울기: 어깨-엉덩이 3D 선이 있으면 그것, 없으면 몸 점들이 길게 퍼진 방향 (참고 프로젝트 PCA)
    axis, ratio = pca_axis(pts)
    tilt = None
    if hip is not None and sh is not None and np.linalg.norm(sh - hip) > 0.15:
        tilt = tilt_from_up(sh - hip)
    if tilt is None and axis is not None:
        tilt = tilt_from_up(axis)
    if tilt is None:
        tilt = 0.0 if top_h > 1.0 else 90.0

    if top_h < LOW_TOP or (tilt > LOW_ANGLE and hip_h < LOW_HIP):
        posture = "low"
    elif tilt < UPRIGHT_ANGLE and hip_h > UPRIGHT_HIP:
        posture = "upright"
    else:
        posture = "mid"
    return {"angle": tilt, "hip_h": hip_h, "com_h": com_h, "top_h": top_h, "p40": p40,
            "pca": ratio or 0.0, "posture": posture}


RF_FEATURES = [
    ("descent", "서 있다가 누울 때까지 걸린 시간 (초)"),
    ("speed", "엉덩이가 내려간 가장 빠른 속도 (m/초, 0.2초 구간)"),
    ("drop", "엉덩이가 내려간 양 (m)"),
    ("from", "서 있을 때 엉덩이 높이 (m)"),
    ("stage", "받치는 단계 시간 (초)"),
    ("drop03", "0.3초 안에 가장 많이 내려간 양 (m)"),
    ("drop06", "0.6초 안에 가장 많이 내려간 양 (m)"),
    ("drop10", "1.0초 안에 가장 많이 내려간 양 (m)"),
    ("last1", "누움 직전 1초 동안 내려간 양 (m)"),
    ("tilt_rate", "몸통이 가장 빨리 기운 속도 (도/초, 0.2초 구간)"),
    ("hip_now", "판단할 때 엉덩이 높이 (m)"),
    ("top_now", "판단할 때 몸 꼭대기 높이 (m)"),
    ("tilt_now", "판단할 때 몸통 기울기 (도)"),
]
RF_NAMES = [k for k, _ in RF_FEATURES]


def _max_drop(ts, hs, win):
    best = 0.0
    for a in range(len(ts)):
        for b in range(a + 1, len(ts)):
            if ts[b] - ts[a] > win + 0.05:
                break
            best = max(best, hs[a] - hs[b])
    return best


def scene_features(t_low, info, hist):
    """판단 순간의 특징값 13개 (RF_NAMES 순서). info = FallRules3D._descent 결과, hist = 최근 기록"""
    t0 = t_low - info["descent"]
    seg = [(t, f) for t, f in hist if t >= t0 - 1e-3]
    ts = np.array([t for t, _ in seg])
    raw = np.array([f["hip_h"] for _, f in seg])
    hs = np.array([np.median(raw[max(k - 1, 0):k + 2]) for k in range(len(raw))])
    tilt = np.array([f["angle"] for _, f in seg])
    rate = 0.0
    for a in range(len(ts)):
        for b in range(a + 1, len(ts)):
            if ts[b] - ts[a] >= SPEED_SPAN:
                rate = max(rate, (tilt[b] - tilt[a]) / (ts[b] - ts[a]))
                break
    before = [h for t, h in zip(ts, hs) if t <= t_low - 1.0]
    at_low = [h for t, h in zip(ts, hs) if t <= t_low + 1e-3]
    last1 = (before[-1] if before else hs[0]) - (at_low[-1] if at_low else hs[-1])
    now = hist[-1][1]
    v = dict(info, drop03=_max_drop(ts, hs, 0.3), drop06=_max_drop(ts, hs, 0.6), drop10=_max_drop(ts, hs, 1.0),
             last1=last1, tilt_rate=rate, hip_now=now["hip_h"], top_now=now["top_h"], tilt_now=now["angle"])
    return [float(v[k]) for k in RF_NAMES]


_rf = None


def _rf_model():
    """FALL_JUDGE 의 모델 파일(fall_rf / fall_xgb)을 한 번만 읽음. 없거나 특징값 순서가 다르면 None (조건문으로 판단)"""
    global _rf
    if _rf is None:
        _rf = False
        try:
            import joblib
            path = XGB_MODEL if FALL_JUDGE == "xgb" else RF_MODEL
            saved = joblib.load(path)
            if list(saved["names"]) != RF_NAMES:
                print("[fall] 모델의 특징값이 달라서 조건문으로 판단합니다. 모델을 다시 학습하세요")
            else:
                _rf = saved["model"]
                print("[fall] 낙상 판단: %s (%s)" % ("XGBoost" if FALL_JUDGE == "xgb" else "Random Forest", path))
        except Exception as e:
            print("[fall] 낙상 판단 모델을 못 읽어서 조건문으로 판단합니다:", e)
    return _rf or None


class FallRules3D:
    """FallRules 와 같은 흐름을 바닥 기준 실제 높이(m)로 판단"""

    def __init__(self):
        self.hist = deque()          # (t, features3d)
        self.stand_hip = None        # 서 있을 때 엉덩이 높이 (m)
        self.state = "stand"         # stand / falling / down / resting
        self.low_since = None
        self.last_low = None
        self.pending = None
        self.last_seen = 0.0
        self.note = ""
        self.use_rf = FALL_JUDGE in ("rf", "xgb")

    def reset(self):
        use_rf = self.use_rf
        self.__init__()
        self.use_rf = use_rf

    def update(self, t, f):
        if f is None:
            if t - self.last_seen > LOST_SEC and self.state == "stand":
                self.hist.clear()
            return None
        self.last_seen = t
        self.hist.append((t, f))
        while self.hist and t - self.hist[0][0] > HISTORY_SEC_3D:
            self.hist.popleft()

        if f["posture"] == "upright" and self.stand_hip is not None and \
                f["hip_h"] < self.stand_hip - STAGE_DROP_M:
            f = dict(f, posture="mid")      # 몸통은 곧지만 엉덩이가 많이 내려감 (무릎 꿇기) -> 서 있음 아님
            self.hist[-1] = (t, f)

        if f["posture"] == "upright":
            h = f["hip_h"]
            if self.stand_hip is None:
                self.stand_hip = h
            elif h >= self.stand_hip - STILL_DROP_M:      # 내려가는 중인 값은 기준에 섞지 않음
                self.stand_hip = 0.8 * self.stand_hip + 0.2 * h
            if self.state != "stand":
                self.note = "다시 일어섬"
            self.state, self.low_since, self.pending = "stand", None, None
            return None

        if f["posture"] != "low":
            if self.state == "stand" or (self.last_low is not None and t - self.last_low > LOW_GAP):
                self.low_since = None        # 누움이 끊김 (튀는 값이었거나 몸을 일으킴)
                if self.state == "falling":
                    self.state, self.pending = "stand", None
            return None

        if self.low_since is None:
            self.low_since = t
        self.last_low = t

        if self.state == "stand":
            if t - self.low_since < LOW_MIN_SEC:
                return None
            info = self._descent(self.low_since)
            if info is None:
                self.state = "resting"
                self.note = "누워 있는 모습 (넘어지는 순간은 못 봄)"
                return None
            model = _rf_model() if self.use_rf else None
            if model is not None:
                p = float(model.predict_proba([scene_features(self.low_since, info, list(self.hist))])[0][1])
                info = dict(info, p=p)
                is_fall = p >= RF_THRESHOLD
            else:
                is_fall = info["descent"] <= FAST_SEC_3D and info["speed"] >= FALL_SPEED_MS and not info["prep"]
            if is_fall:
                self.state, self.pending = "falling", info
            elif model is not None:
                self.state = "resting"
                self.note = "일부러 앉거나 누움 (%s 낙상 확률 %d%%, %.1f초) -> 낙상 아님" % (
                    JUDGE_NAME, round(100 * info["p"]), info["descent"])
            else:
                self.state = "resting"
                why = "무릎 꿇기/앉기로 몸을 받침 %.1f초" % info["stage"] if info["prep"] else \
                    "천천히 내려감 %.1fm/s" % info["speed"]
                self.note = "일부러 앉거나 누움 (%s, %.1f초) -> 낙상 아님" % (why, info["descent"])
            return None

        if self.state == "falling" and t - self.low_since >= CONFIRM_SEC:
            self.state = "down"
            ev = dict(self.pending, type="fall", reason="빠르게 쓰러짐 (%.1f초, 엉덩이 %.1fm/s, %.2fm -> %.2fm)" %
                      (self.pending["descent"], self.pending["speed"], self.pending["from"], f["hip_h"]))
            if "p" in self.pending:
                ev["reason"] = "낙상 (%s 확률 %d%%, %.1f초 만에 누움, %.2fm -> %.2fm)" % (
                    JUDGE_NAME, round(100 * self.pending["p"]), self.pending["descent"], self.pending["from"], f["hip_h"])
            self.note = ev["reason"]
            return ev

        if self.state == "resting" and t - self.low_since >= LONG_LOW_SEC:
            self.state = "down"
            self.note = "%d초 넘게 바닥에 있음" % LONG_LOW_SEC
            return {"type": "fall", "reason": self.note, "descent": 0.0, "speed": 0.0, "prep": False, "stage": 0.0}
        return None

    def _descent(self, t_low):
        """누운 순간 바로 전, 언제부터 내려가기 시작했고 엉덩이가 몇 m/s 로 떨어졌는지"""
        frames = list(self.hist)
        ups = [i for i, (_, f) in enumerate(frames) if f["posture"] == "upright"]
        if not ups or self.stand_hip is None:
            return None
        base_angle = float(np.median([frames[i][1]["angle"] for i in ups]))   # 평소 기울기 (허리 굽음)
        still = [i for i in ups if frames[i][1]["angle"] <= base_angle + STILL_ANGLE and
                 frames[i][1]["hip_h"] >= self.stand_hip - STILL_DROP_M]
        # 가만히 서 있던 장면이 기록에 없음 = 기록 맨 앞보다 먼저 내려가기 시작함 (천천히) -> 맨 앞부터 잼
        start = still[-1] if still else 0
        t0, base_h = frames[start][0], frames[start][1]["hip_h"]
        seg = frames[start:]
        ts = [x[0] for x in seg]
        raw = [x[1]["hip_h"] for x in seg]
        # 3장 가운데값으로 한 장만 튀는 값 없애기
        hs = [float(np.median(raw[max(k - 1, 0):k + 2])) for k in range(len(raw))]
        speed = 0.0
        for a in range(len(seg)):
            for b in range(a + 1, len(seg)):
                dt = ts[b] - ts[a]
                if dt >= SPEED_SPAN:
                    speed = max(speed, (hs[a] - hs[b]) / dt)
                    break
        if speed == 0.0 and len(seg) >= 2 and ts[-1] - ts[0] > 1e-3:
            speed = (hs[0] - hs[-1]) / (ts[-1] - ts[0])
        # 받치는 단계: 엉덩이가 내려간 채로 잠깐 멈춤 (몸통 기울기와 상관없이. 손 짚을 때는 몸통이 숙여짐)
        stage = 0.0
        for k in range(len(seg) - 1):
            dt = ts[k + 1] - ts[k]
            if (seg[k][1]["posture"] != "low" and base_h - hs[k] >= STAGE_DROP_M and dt > 1e-3 and
                    abs(hs[k + 1] - hs[k]) / dt < PAUSE_SPEED):
                stage += dt
        return {"descent": t_low - t0, "speed": speed, "drop": base_h - hs[-1], "from": base_h,
                "prep": stage >= STAGE_SEC_3D, "stage": stage}


class _Recorder:
    def __init__(self):
        self.buf = deque(maxlen=RECORD_PRE)
        self.folder = None
        self.count = 0
        self.until = 0.0

    def add(self, t, label, view, box, kp, conf, f, motion=""):
        if self.count >= RECORD_MAX:
            return
        rec = {"t": t, "label": label or "", "depth": view.d.astype(np.float16), "meta": json.dumps(view.meta),
               "box": np.asarray(box, np.float32), "kp": np.asarray(kp, np.float32),
               "conf": np.asarray(conf, np.float32), "feat": json.dumps(f), "motion": motion or ""}
        if label not in (None, "", "Stand"):
            self.until = t + RECORD_POST_SEC
        if t > self.until:
            self.buf.append(rec)
            return
        while self.buf:
            self._save(self.buf.popleft())
        self._save(rec)

    def _save(self, rec):
        try:
            if self.folder is None:
                self.folder = os.path.join(os.path.dirname(os.path.abspath(__file__)), "fall_logs",
                                           time.strftime("%Y%m%d_%H%M%S"))
                os.makedirs(self.folder, exist_ok=True)
                print("[fall] 낙상 장면 기록:", self.folder)
            np.savez_compressed(os.path.join(self.folder, "%05d.npz" % self.count), **rec)
            self.count += 1
        except OSError as e:
            print("[fall] 기록 실패:", e)
            self.count = RECORD_MAX


class FallDetector:
    """사진 + 따라가는 사람 네모 (+ 깊이) -> 포즈 -> FallRules3D (깊이 없으면 FallRules)"""

    def __init__(self):
        self.model = None
        self.status = "fall: loading"
        self.rules2d = FallRules()
        self.rules3d = FallRules3D()
        self.mode = "2d"
        self.last_box = None
        self.posture = "-"
        self.recorder = _Recorder() if RECORD else None
        self.last_note = ""
        threading.Thread(target=self._load, daemon=True).start()

    @property
    def rules(self):
        return self.rules3d if self.mode == "3d" else self.rules2d

    def reset(self):
        self.rules2d.reset()
        self.rules3d.reset()

    def _load(self):
        try:
            from ultralytics import YOLO
            self.model = YOLO(MODEL_NAME)
            self.status = "fall: ready"
            print("[fall] 낙상 감지 준비 완료 (" + MODEL_NAME + ")")
        except Exception as e:
            self.status = "fall: error"
            print("[fall] 포즈 모델을 불러오지 못했습니다:", e)

    def _pick(self, r, target_box):
        """포즈 결과 중 따라가는 어르신 한 명 고르기"""
        if r.keypoints is None or r.boxes is None or len(r.boxes) == 0 or r.keypoints.conf is None:
            return None
        boxes = r.boxes.xyxy.cpu().numpy()
        ref = target_box if target_box is not None else self.last_box
        if ref is not None:
            scores = [_iou(b, ref) for b in boxes]
            i = int(np.argmax(scores))
            if scores[i] < 0.15:
                # 쓰러지면 네모 모양이 확 바뀜 -> 가운데가 가까운 사람
                cx, cy = (ref[0] + ref[2]) / 2, (ref[1] + ref[3]) / 2
                d = [math.hypot((b[0] + b[2]) / 2 - cx, (b[1] + b[3]) / 2 - cy) for b in boxes]
                i = int(np.argmin(d))
                if d[i] > max(ref[3] - ref[1], ref[2] - ref[0]):
                    return None
        else:
            areas = (boxes[:, 2] - boxes[:, 0]) * (boxes[:, 3] - boxes[:, 1])
            i = int(areas.argmax())
        return boxes[i], r.keypoints.xy[i].cpu().numpy(), r.keypoints.conf[i].cpu().numpy()

    def update(self, frame, target_box, t=None, view=None, label="", motion=""):
        """view: depth3d.DepthView (없으면 2D). label: Unity 테스트 동작 (Stand/Falling/Lying/Down/GettingUp).
        motion: Unity 동작 이름 (FallSide, KneelCollapse, SitLie ... 기록용)
        반환: 낙상 사건 dict 또는 None"""
        ev = self._update(frame, target_box, time.time() if t is None else t, view, label, motion)
        note = self.rules.note
        if note and note != self.last_note:
            print("[fall]", note, "|", self.posture)
        self.last_note = note
        return ev

    def _update(self, frame, target_box, t, view, label, motion=""):
        if self.model is None:
            return None
        r = self.model(frame, verbose=False)[0]
        p = self._pick(r, target_box)
        if p is None:
            self.posture = "-"
            return self.rules.update(t, None)
        box, kp, conf = p
        self.last_box = [float(v) for v in box]
        f3 = features3d(self.last_box, kp, conf, view) if view is not None else None
        mode = "3d" if f3 is not None else "2d"
        if mode != self.mode:
            self.mode = mode
            self.rules.reset()           # 다른 방식으로 바뀌면 예전 기록과 이어 붙이지 않음
            print("[fall] 판단 방식:", "3D (깊이, 바닥 기준 m)" if mode == "3d" else "2D (사진 픽셀)")
        if f3 is not None and self.recorder is not None:
            self.recorder.add(t, label, view, self.last_box, kp, conf, f3, motion)
        if f3 is not None:
            self.posture = "%s %d° 엉덩이 %.2fm 몸 %.2fm" % (f3["posture"], f3["angle"], f3["hip_h"], f3["top_h"])
            return self.rules3d.update(t, f3)
        f = features(self.last_box, kp, conf)
        self.posture = "%s %d° (2D)" % (f["posture"], f["angle"])
        return self.rules2d.update(t, f)
