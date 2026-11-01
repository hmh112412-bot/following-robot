"""판단 서버 테스트.  실행: pytest -q  (cardio/server 폴더에서)

Unity SeniorVitals와 같은 식을 간단히 옮긴 simulate_day()로 하루를 돌려 본다.
"""

import math

from fastapi.testclient import TestClient

from app import app

client = TestClient(app)

PRESETS = {
    "Healthy":      dict(s0=118, d0=76, g0=92,  amp=50,  peak=45, hba1c=5.4),
    "Hypertensive": dict(s0=148, d0=94, g0=98,  amp=60,  peak=45, hba1c=5.8),
    "Diabetic":     dict(s0=132, d0=84, g0=145, amp=120, peak=60, hba1c=7.5),
}
MEALS = [7 * 60 + 30, 12 * 60 + 30, 18 * 60 + 30]


def register(preset, senior_id="grandma"):
    client.post("/reset")
    p = PRESETS[preset]
    r = client.post("/seniors", json=dict(senior_id=senior_id, age=72, gender=1, height=155, weight=60,
                                          cholesterol=1, gluc=1, smoke=0, alco=0, active=1, hba1c=p["hba1c"]))
    assert r.status_code == 200


def vitals(preset, minute_of_day):
    """산책·복약·이벤트 없이 하루 리듬 + 식사만 반영"""
    p = PRESETS[preset]
    h = minute_of_day / 60
    morning = 1.0 if 6 <= h < 9 else 0.0
    night = 1.0 if h >= 23 or h < 5 else 0.0
    s = p["s0"] + 8 * morning - 10 * night
    d = p["d0"] + 0.5 * (s - p["s0"])
    g = p["g0"]
    for meal in MEALS + [m - 1440 for m in MEALS]:
        tau = minute_of_day - meal
        if tau > 0:
            g += p["amp"] * (tau / p["peak"]) * math.exp(1 - tau / p["peak"])
    last_meal = max([m for m in MEALS + [m - 1440 for m in MEALS] if m <= minute_of_day])
    return round(s), round(d), g, minute_of_day - last_meal


def simulate_day(preset, step=10):
    register(preset)
    results = []
    for minute in range(0, 1440, step):
        s, d, g, since = vitals(preset, minute)
        r = client.post("/seniors/grandma/readings", json=dict(sim_minute=minute, ap_hi=s, ap_lo=d,
                                                                glucose=g, minutes_since_meal=since))
        assert r.status_code == 200, r.text
        results.append(r.json())
    return results


def test_healthy_day_is_normal():
    results = simulate_day("Healthy")
    assert all(r["level"] == "NORMAL" for r in results)
    assert results[-1]["assessment"]["bp_category"] in ("정상", "주의혈압")
    assert results[-1]["assessment"]["glucose_category"] == "정상"


def test_hypertensive_day_is_classified():
    results = simulate_day("Hypertensive")
    assert results[-1]["assessment"]["bp_category"] == "고혈압 1기"


def test_diabetic_day_is_classified_and_daily_risk():
    results = simulate_day("Diabetic")
    assert results[-1]["assessment"]["glucose_category"] == "당뇨 의심"
    risk = client.post("/seniors/grandma/daily-risk", json={"sim_minute": 1430}).json()
    assert 0 <= risk["cardio"]["prob"] <= 1
    assert risk["diabetes"]["level"] in ("주의", "높음")


def test_crisis_is_emergency():
    register("Healthy")
    r = client.post("/seniors/grandma/readings", json=dict(sim_minute=0, ap_hi=188, ap_lo=111, glucose=95)).json()
    assert r["level"] == "EMERGENCY" and r["bp"]["code"] == "BP_CRISIS" and r["recheck_in_min"] == 1


def test_high_bp_twice_is_danger():
    register("Healthy")
    first = client.post("/seniors/grandma/readings", json=dict(sim_minute=0, ap_hi=165, ap_lo=95, glucose=95)).json()
    second = client.post("/seniors/grandma/readings", json=dict(sim_minute=10, ap_hi=166, ap_lo=96, glucose=95)).json()
    assert first["level"] == "CAUTION" and second["level"] == "DANGER"


def test_hypoglycemia_progression():
    register("Healthy")
    levels = []
    for i, g in enumerate([92, 80, 66, 52]):          # 분당 약 1.3~1.4씩 하강 (10분 간격)
        r = client.post("/seniors/grandma/readings", json=dict(sim_minute=i * 10, ap_hi=120, ap_lo=78, glucose=g)).json()
        levels.append((r["glucose"]["code"], r["level"]))
    assert levels[2] == ("GLU_LOW", "CAUTION")
    assert levels[3] == ("GLU_SEVERE_LOW", "EMERGENCY")


def test_fast_fall_warns_early():
    register("Healthy")
    client.post("/seniors/grandma/readings", json=dict(sim_minute=0, ap_hi=120, ap_lo=78, glucose=110))
    r = client.post("/seniors/grandma/readings", json=dict(sim_minute=10, ap_hi=120, ap_lo=78, glucose=90)).json()
    assert r["glucose"]["code"] == "GLU_FALLING"


def test_unknown_senior_404():
    client.post("/reset")
    assert client.post("/seniors/nobody/readings", json=dict(sim_minute=0, ap_hi=120, ap_lo=80, glucose=90)).status_code == 404
