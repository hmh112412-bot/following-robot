"""Unity 시뮬레이터용 건강 판단 서버.

실행:  uvicorn app:app --port 8000      (cardio/server 폴더에서)
문서:  http://127.0.0.1:8000/docs
"""

from fastapi import FastAPI, HTTPException
from pydantic import BaseModel, Field

import risk
import rules

app = FastAPI(title="Senior Health Judge")


class SeniorProfile(BaseModel):
    senior_id: str
    age: int = Field(ge=18, le=110)                 # 년
    gender: int = Field(ge=1, le=2)                 # 1 여자, 2 남자 (심혈관 데이터 기준)
    height: float = Field(gt=0)                     # cm
    weight: float = Field(gt=0)                     # kg
    cholesterol: int = Field(1, ge=1, le=3)
    gluc: int = Field(1, ge=1, le=3)
    smoke: int = Field(0, ge=0, le=1)
    alco: int = Field(0, ge=0, le=1)
    active: int = Field(1, ge=0, le=1)
    hba1c: float = Field(5.5, gt=0)                 # 최근 병원 검사 값(%)
    heart_disease: int = Field(0, ge=0, le=1)
    smoking_history: str | None = None              # never / past / current / no_info


class ReadingIn(BaseModel):
    sim_minute: float                               # 시뮬레이션 시작부터 지난 분
    ap_hi: int = Field(ge=30, le=300)
    ap_lo: int = Field(ge=20, le=200)
    glucose: float = Field(ge=10, le=700)
    minutes_since_meal: float | None = None


class JudgementOut(BaseModel):
    level: str
    code: str
    message: str
    recheck_in_min: float | None


class AssessmentOut(BaseModel):
    bp_category: str
    bp_mean: list[float] | None
    bp_count: int
    glucose_category: str
    glucose_mean: float | None
    notes: list[str]


class ReadingResult(BaseModel):
    level: str                                      # 혈압·혈당 중 높은 단계
    message: str                                    # 로봇이 말할 문구
    recheck_in_min: float | None                    # None = 평소 측정 주기
    bp: JudgementOut
    glucose: JudgementOut
    assessment: AssessmentOut


class DailyRiskIn(BaseModel):
    sim_minute: float


seniors: dict[str, SeniorProfile] = {}
readings: dict[str, list[rules.Reading]] = {}


def get_senior(senior_id):
    if senior_id not in seniors:
        raise HTTPException(404, f"등록되지 않은 노인입니다: {senior_id}")
    return seniors[senior_id]


@app.post("/seniors")
def register(profile: SeniorProfile):
    seniors[profile.senior_id] = profile
    readings[profile.senior_id] = []
    return {"ok": True, "senior_id": profile.senior_id}


@app.post("/seniors/{senior_id}/readings", response_model=ReadingResult)
def add_reading(senior_id: str, body: ReadingIn):
    get_senior(senior_id)
    history = readings[senior_id]
    previous = history[-1] if history else None
    reading = rules.Reading(**body.model_dump())
    history.append(reading)

    bp = rules.judge_bp(reading, previous)
    glu = rules.judge_glucose(reading, previous)
    level = rules.worst(bp.level, glu.level)
    # 더 높은 단계의 문구를 앞에 두고, 둘 다 이상이면 이어서 말한다.
    ordered = sorted([bp, glu], key=lambda j: rules.LEVEL_ORDER.index(j.level), reverse=True)
    message = " ".join(j.message for j in ordered if j.level != rules.NORMAL) or "혈압과 혈당이 안정적이에요."
    rechecks = [j.recheck_in_min for j in (bp, glu) if j.recheck_in_min is not None]

    return ReadingResult(
        level=level, message=message, recheck_in_min=min(rechecks) if rechecks else None,
        bp=JudgementOut(**bp.__dict__), glucose=JudgementOut(**glu.__dict__),
        assessment=AssessmentOut(**rules.assess(history, reading.sim_minute).__dict__),
    )


@app.post("/seniors/{senior_id}/daily-risk")
def daily_risk(senior_id: str, body: DailyRiskIn):
    profile = get_senior(senior_id)
    a = rules.assess(readings[senior_id], body.sim_minute)
    if a.bp_mean is None or a.glucose_mean is None:
        raise HTTPException(409, "최근 24시간 측정이 부족해서 위험도를 계산할 수 없습니다.")
    hypertension = a.bp_category in ("고혈압 1기", "고혈압 2기")
    return {
        "sim_minute": body.sim_minute,
        "assessment": a.__dict__,
        "cardio": risk.cardio_risk(profile, *a.bp_mean),
        "diabetes": risk.diabetes_risk(profile, a.glucose_mean, hypertension),
        "note": "모델 위험도는 장기 위험 참고값이며 응급 판단에는 쓰지 않습니다.",
    }


@app.get("/seniors/{senior_id}/readings")
def list_readings(senior_id: str, limit: int = 100):
    get_senior(senior_id)
    return [r.__dict__ for r in readings[senior_id][-limit:]]


@app.post("/reset")
def reset():
    seniors.clear()
    readings.clear()
    return {"ok": True}
