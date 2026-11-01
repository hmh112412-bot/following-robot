"""실시간 규칙 층: 측정 1건마다 로봇 행동 단계를 정하고, 최근 24시간을 평가한다.

시뮬레이터 전제: 측정 잡음과 오측정은 없다. 그래서 측정 오류 검사는 하지 않는다.
"""

from dataclasses import dataclass, field

NORMAL, CAUTION, DANGER, EMERGENCY = "NORMAL", "CAUTION", "DANGER", "EMERGENCY"
LEVEL_ORDER = [NORMAL, CAUTION, DANGER, EMERGENCY]

DAY_MIN = 24 * 60
MIN_BP_READINGS = 6          # 24시간 혈압 분류에 필요한 최소 측정 수
FASTING_MIN = 480            # 마지막 식사 후 이 시간(분)이 지나면 공복
POSTMEAL_2H = (100, 140)     # 식후 2시간으로 보는 구간(분)


@dataclass
class Reading:
    sim_minute: float
    ap_hi: int
    ap_lo: int
    glucose: float
    minutes_since_meal: float | None = None


@dataclass
class Judgement:
    level: str
    code: str
    message: str
    recheck_in_min: float | None = None   # None = 평소 측정 주기


@dataclass
class Assessment:
    bp_category: str
    bp_mean: list[float] | None
    bp_count: int
    glucose_category: str
    glucose_mean: float | None
    notes: list[str] = field(default_factory=list)


def worst(*levels):
    return max(levels, key=LEVEL_ORDER.index)


def judge_bp(reading, previous):
    """previous: 직전 측정(없으면 None)"""
    s, d = reading.ap_hi, reading.ap_lo
    if s >= 180 or d >= 120:
        return Judgement(EMERGENCY, "BP_CRISIS", "혈압이 매우 높아요. 보호자와 119에 바로 연락합니다.", 1)
    if s >= 160 or d >= 100:
        if previous is not None and (previous.ap_hi >= 160 or previous.ap_lo >= 100):
            return Judgement(DANGER, "BP_HIGH_REPEAT", "혈압이 계속 높아요. 보호자에게 알리고 편히 앉아 쉬도록 도와드릴게요.", 5)
        return Judgement(CAUTION, "BP_HIGH", "혈압이 높아요. 잠깐 앉아서 쉬어 볼까요? 10분 뒤 다시 확인할게요.", 10)
    if s < 90:
        return Judgement(CAUTION, "BP_LOW", "혈압이 낮아요. 어지러울 수 있으니 천천히 움직여 주세요.", 10)
    return Judgement(NORMAL, "BP_OK", "혈압이 안정적이에요.")


def judge_glucose(reading, previous):
    g = reading.glucose
    if g < 54:
        return Judgement(EMERGENCY, "GLU_SEVERE_LOW", "혈당이 매우 낮아요. 사탕이나 주스를 드시고, 보호자와 119에 연락합니다.", 1)
    if g >= 300:
        return Judgement(DANGER, "GLU_VERY_HIGH", "혈당이 매우 높아요. 보호자에게 알리고 병원 방문을 권합니다.", 5)
    if g < 70:
        return Judgement(CAUTION, "GLU_LOW", "혈당이 낮아요. 사탕이나 주스를 드시고 15분 뒤 다시 재 볼게요.", 15)
    if previous is not None and g < 100:
        minutes = reading.sim_minute - previous.sim_minute
        if minutes > 0 and (previous.glucose - g) / minutes >= 1.5:
            return Judgement(CAUTION, "GLU_FALLING", "혈당이 빠르게 내려가고 있어요. 간식을 조금 드셔 볼까요?", 10)
    return Judgement(NORMAL, "GLU_OK", "혈당이 안정적이에요.")


def classify_bp(mean_s, mean_d):
    """대한고혈압학회 기준 분류"""
    if mean_s >= 160 or mean_d >= 100:
        return "고혈압 2기"
    if mean_s >= 140 or mean_d >= 90:
        return "고혈압 1기"
    if mean_s >= 130 or mean_d >= 80:
        return "고혈압 전단계"
    if mean_s >= 120:
        return "주의혈압"
    return "정상"


GLU_CATEGORIES = ["자료 부족", "정상", "당뇨 전단계 의심", "당뇨 의심"]


def classify_glucose_reading(r):
    """공복 또는 식후 2시간 측정만 분류하고, 나머지는 None"""
    if r.minutes_since_meal is None:
        return None
    if r.minutes_since_meal >= FASTING_MIN:
        if r.glucose >= 126:
            return "당뇨 의심"
        return "당뇨 전단계 의심" if r.glucose >= 100 else "정상"
    if POSTMEAL_2H[0] <= r.minutes_since_meal <= POSTMEAL_2H[1]:
        if r.glucose >= 200:
            return "당뇨 의심"
        return "당뇨 전단계 의심" if r.glucose >= 140 else "정상"
    return None


def window(readings, now_minute):
    return [r for r in readings if now_minute - DAY_MIN < r.sim_minute <= now_minute]


def assess(readings, now_minute):
    recent = window(readings, now_minute)
    notes = []

    bp_mean = None
    if len(recent) >= MIN_BP_READINGS:
        bp_mean = [sum(r.ap_hi for r in recent) / len(recent), sum(r.ap_lo for r in recent) / len(recent)]
        bp_category = classify_bp(*bp_mean)
    else:
        bp_category = "자료 부족"
        notes.append(f"혈압 분류에는 최근 24시간 측정이 {MIN_BP_READINGS}회 이상 필요합니다.")

    glucose_mean = sum(r.glucose for r in recent) / len(recent) if recent else None
    classes = [c for c in (classify_glucose_reading(r) for r in recent) if c]
    glucose_category = max(classes, key=GLU_CATEGORIES.index) if classes else "자료 부족"
    if not classes:
        notes.append("혈당 분류에는 공복(식후 8시간 이상) 또는 식후 2시간 측정이 필요합니다.")

    return Assessment(bp_category, bp_mean, len(recent), glucose_category, glucose_mean, notes)
