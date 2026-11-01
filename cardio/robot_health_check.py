"""어르신 건강 체크 로봇용 예측 스크립트.

심혈관질환 모델(cardio_rf)과 당뇨 모델(diabetes_rf)을 불러와서
측정값을 확인하고 로봇이 할 행동 문구를 돌려준다.

판단 순서 (혈압, 혈당 모두 같다)
  ① 측정 오류  : 말이 안 되는 값이면 다시 재 달라고 한다.
  ② 응급       : 매우 위험한 값이면 모델보다 먼저 보호자·119에 알린다.
  ③ 모델 예측  : 위험 확률에 따라 정상 / 주의 / 위험으로 나눈다.

실행:  python robot_health_check.py
"""

from pathlib import Path

import joblib
import pandas as pd

MODEL_DIR = Path(__file__).resolve().parent / "models"

CARDIO_THRESHOLD = 0.4        # 연습 노트북 문제 9에서 val로 정한 알림 기준
DANGER_THRESHOLD = 0.7        # 이 값 이상이면 위험
MIN_PULSE_PRESSURE = 20       # 수축기-이완기 차이(맥압)가 이보다 작으면 측정 오류로 본다

cardio_rf = joblib.load(MODEL_DIR / "cardio_rf.pkl")
cardio_scaler = joblib.load(MODEL_DIR / "cardio_scaler.pkl")
cardio_columns = joblib.load(MODEL_DIR / "cardio_columns.pkl")

diabetes_rf = joblib.load(MODEL_DIR / "diabetes_rf.pkl")
diabetes_columns = joblib.load(MODEL_DIR / "diabetes_columns.pkl")
DIABETES_THRESHOLD = joblib.load(MODEL_DIR / "diabetes_meta.pkl")["threshold"]


def risk_action(prob, threshold, name):
    if prob < threshold:
        return f"🟢 정상: 오늘 {name} 위험이 낮아요."
    if prob < DANGER_THRESHOLD:
        return "🟡 주의: 잠깐 쉬었다가 다시 재 볼까요?"
    return "🔴 위험: 보호자에게 알리고 병원 방문을 권합니다."


def check_blood_pressure(person):
    """심혈관질환 위험도. 반환값: (확률 또는 None, 로봇 행동 문구)"""
    ap_hi, ap_lo = person["ap_hi"], person["ap_lo"]

    # ① 측정 오류: 학습 때 지운 이상치와 같은 기준 + 맥압이 너무 작은 경우
    if not (80 <= ap_hi <= 250 and 40 <= ap_lo <= 160) or ap_lo > ap_hi:
        return None, "⚠️ 측정값이 이상해요. 앉아서 혈압을 다시 재 주세요."
    if ap_hi - ap_lo < MIN_PULSE_PRESSURE:
        return None, "⚠️ 두 혈압 값이 너무 가까워요. 팔에 커프를 다시 감고 재 주세요."

    # ② 응급: 오류가 아닌 값 중에서 매우 높은 혈압
    if ap_hi >= 180 or ap_lo >= 120:
        return None, "🚨 응급: 혈압이 매우 높아요. 보호자와 119에 바로 연락합니다."

    # ③ 학습 때와 같은 전처리 후 예측
    data = dict(person)
    data["BMI"] = round(data["weight"] / (data["height"] / 100) ** 2, 1)
    X_new = pd.DataFrame([data])[cardio_columns]
    prob = cardio_rf.predict_proba(cardio_scaler.transform(X_new))[0, 1]
    return prob, risk_action(prob, CARDIO_THRESHOLD, "혈압")


def check_blood_sugar(person):
    """당뇨 위험도. 반환값: (확률 또는 None, 로봇 행동 문구)

    person에 필요한 값: glucose(혈당 mg/dL), HbA1c(최근 병원 검사 %)
    hypertension이 없으면 오늘 혈압(140/90 이상)으로 정한다.
    smoking이 없으면 smoke(0/1)로 never/current를 정한다.
    """
    glucose = person["glucose"]

    # ① 측정 오류: 혈당계가 보통 재는 범위를 벗어난 값
    if not (20 <= glucose <= 600):
        return None, "⚠️ 혈당 측정값이 이상해요. 손을 씻고 다시 재 주세요."

    # ② 응급: 저혈당 / 매우 높은 혈당
    if glucose < 54:
        return None, "🚨 응급: 혈당이 매우 낮아요. 사탕이나 주스를 드시고 보호자와 119에 연락합니다."
    if glucose < 70:
        return None, "🟡 주의: 혈당이 낮아요. 사탕이나 주스를 드시고 15분 뒤 다시 재 볼까요?"
    if glucose >= 300:
        return None, "🚨 응급: 혈당이 매우 높아요. 보호자에게 바로 알리고 병원 방문을 권합니다."

    # ③ 학습 때와 같은 전처리 후 예측
    hypertension = person.get("hypertension")
    if hypertension is None:
        hypertension = int(person["ap_hi"] >= 140 or person["ap_lo"] >= 90)
    smoking = person.get("smoking") or ("current" if person.get("smoke") else "never")

    data = {
        "gender": int(person["gender"] == 2),          # 심혈관 데이터: 1 여자, 2 남자 → 당뇨 데이터: 남자 1
        "age": person["age"],
        "hypertension": hypertension,
        "heart_disease": person.get("heart_disease", 0),
        "bmi": round(person["weight"] / (person["height"] / 100) ** 2, 2),
        "HbA1c_level": person["HbA1c"],
        "blood_glucose_level": glucose,
    }
    for s in ["current", "never", "no_info", "past"]:
        data[f"smoking_{s}"] = int(smoking == s)

    X_new = pd.DataFrame([data])[diabetes_columns]
    prob = diabetes_rf.predict_proba(X_new)[0, 1]
    return prob, risk_action(prob, DIABETES_THRESHOLD, "혈당")


def check_person(person):
    """혈압과 혈당을 모두 확인한다. 혈당 값이 없으면 혈압만 본다."""
    results = {"혈압": check_blood_pressure(person)}
    if "glucose" in person:
        results["혈당"] = check_blood_sugar(person)
    return results


if __name__ == "__main__":
    people = {
        "건강한 분":     dict(age=58, gender=1, height=160, weight=55, ap_hi=118, ap_lo=76, cholesterol=1, gluc=1, smoke=0, alco=0, active=1, glucose=95, HbA1c=5.0),
        "조금 높은 분":  dict(age=60, gender=1, height=158, weight=68, ap_hi=130, ap_lo=85, cholesterol=1, gluc=1, smoke=0, alco=0, active=1, glucose=140, HbA1c=6.0),
        "혈압 높은 분":  dict(age=62, gender=2, height=170, weight=85, ap_hi=150, ap_lo=95, cholesterol=2, gluc=1, smoke=0, alco=0, active=0, glucose=240, HbA1c=7.0),
        "응급 상황":     dict(age=63, gender=1, height=158, weight=70, ap_hi=185, ap_lo=110, cholesterol=3, gluc=2, smoke=0, alco=0, active=0, glucose=50, HbA1c=6.2),
        "할머니(100/88)": dict(age=63, gender=1, height=155, weight=62, ap_hi=100, ap_lo=88, cholesterol=1, gluc=1, smoke=0, alco=0, active=1),
        "오측정(300/50)": dict(age=70, gender=2, height=168, weight=65, ap_hi=300, ap_lo=50, cholesterol=1, gluc=1, smoke=0, alco=0, active=1),
    }

    for name, person in people.items():
        print(f"[{name}]")
        for kind, (prob, action) in check_person(person).items():
            prob_text = "-" if prob is None else f"{prob:.2f}"
            print(f"  {kind} 위험도 {prob_text:>4s}  {action}")
