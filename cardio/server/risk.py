"""모델 위험도 층: cardio 폴더에서 학습한 두 모델로 하루 한 번 장기 위험도를 계산한다."""

import os
from pathlib import Path

import joblib
import pandas as pd

# 기본 위치: cardio/server/ 옆의 cardio/models/
MODEL_DIR = Path(os.environ.get("HEALTH_MODEL_DIR", Path(__file__).resolve().parent.parent / "models"))

CARDIO_THRESHOLD = 0.4
DANGER_THRESHOLD = 0.7

cardio_rf = joblib.load(MODEL_DIR / "cardio_rf.pkl")
cardio_scaler = joblib.load(MODEL_DIR / "cardio_scaler.pkl")
cardio_columns = joblib.load(MODEL_DIR / "cardio_columns.pkl")

diabetes_rf = joblib.load(MODEL_DIR / "diabetes_rf.pkl")
diabetes_columns = joblib.load(MODEL_DIR / "diabetes_columns.pkl")
DIABETES_THRESHOLD = joblib.load(MODEL_DIR / "diabetes_meta.pkl")["threshold"]


def risk_level(prob, threshold):
    if prob < threshold:
        return "낮음"
    return "주의" if prob < DANGER_THRESHOLD else "높음"


def cardio_risk(profile, mean_s, mean_d):
    data = {
        "age": profile.age, "gender": profile.gender, "height": profile.height, "weight": profile.weight,
        "ap_hi": round(mean_s), "ap_lo": round(mean_d),
        "cholesterol": profile.cholesterol, "gluc": profile.gluc,
        "smoke": profile.smoke, "alco": profile.alco, "active": profile.active,
        "BMI": round(profile.weight / (profile.height / 100) ** 2, 1),
    }
    X = pd.DataFrame([data])[cardio_columns]
    prob = float(cardio_rf.predict_proba(cardio_scaler.transform(X))[0, 1])
    return {"prob": prob, "level": risk_level(prob, CARDIO_THRESHOLD), "inputs": data}


def diabetes_risk(profile, mean_glucose, hypertension):
    smoking = profile.smoking_history or ("current" if profile.smoke else "never")
    data = {
        "gender": int(profile.gender == 2),           # 심혈관 데이터: 1 여자, 2 남자 → 당뇨 데이터: 남자 1
        "age": profile.age,
        "hypertension": int(hypertension),
        "heart_disease": profile.heart_disease,
        "bmi": round(profile.weight / (profile.height / 100) ** 2, 2),
        "HbA1c_level": profile.hba1c,
        "blood_glucose_level": round(mean_glucose),
    }
    for s in ["current", "never", "no_info", "past"]:
        data[f"smoking_{s}"] = int(smoking == s)
    X = pd.DataFrame([data])[diabetes_columns]
    prob = float(diabetes_rf.predict_proba(X)[0, 1])
    return {"prob": prob, "level": risk_level(prob, DIABETES_THRESHOLD), "inputs": data}
