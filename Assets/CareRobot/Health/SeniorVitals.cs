using System.Collections.Generic;
using UnityEngine;

namespace SeniorHealth
{
    public enum VitalsPreset { Healthy, Hypertensive, Diabetic }

    // 노인 캐릭터의 혈압·혈당 시뮬레이션. 측정 잡음과 오측정은 없다.
    //   S(t) = S0 + 8 m(t) - 10 n(t) + 15 a(t) + 위기 효과 - 복약 효과
    //   D(t) = D0 + 0.5 (S(t) - S0)
    //   G(t) = G0 + Σ 식사 A·(τ/p)·e^(1-τ/p) - 운동 효과 - 저혈당 효과
    public class SeniorVitals : MonoBehaviour
    {
        [Header("프로필")]
        public VitalsPreset preset = VitalsPreset.Healthy;
        public SeniorProfileDto profile = new SeniorProfileDto();

        [Header("기준값 (Apply Preset으로 채워진다)")]
        public float baseSystolic = 118f;
        public float baseDiastolic = 76f;
        public float fastingGlucose = 92f;
        public float mealRise = 50f;          // 식사 후 상승폭 A
        public float mealPeakMinutes = 45f;   // 상승 정점 p

        [Header("시작 값 직접 지정 (켜면 ▶ 순간의 값이 아래 숫자가 된다)")]
        public bool useStartValues = false;
        public float startSystolic = 140f;    // mmHg
        public float startDiastolic = 90f;    // mmHg
        public float startGlucose = 110f;     // mg/dL
        [Tooltip("0 이면 시작 값과 기준값의 차이가 계속 유지된다. 예: 120 이면 120분에 걸쳐 기준값 쪽으로 돌아간다")]
        public float startRecoverMinutes = 0f;

        [Header("효과 크기")]
        public float morningSurge = 8f;
        public float nightDip = 10f;
        public float walkRise = 15f;
        public float medicationDrop = 12f;
        public float crisisRise = 70f;
        public float walkGlucoseDropPerMin = 0.4f;
        public float hypoDropPerMin = 2f;
        public float hypoFloor = 45f;

        // 현재 값 (로봇이 읽는다)
        public float Systolic { get; private set; }
        public float Diastolic { get; private set; }
        public float Glucose { get; private set; }
        // 아직 식사 이벤트가 없으면 시작 전 18:30 저녁을 마지막 식사로 본다.
        public float MinutesSinceMeal => hasMeal
            ? Clock.SimMinute - lastMealMinute
            : Mathf.Repeat(Clock.startMinuteOfDay - 1110f, 1440f) + Clock.SimMinute;
        public bool IsWalking => walking;

        struct Meal { public float minute; public float size; }

        readonly List<Meal> meals = new List<Meal>();
        float lastMealMinute;
        bool hasMeal;
        bool walking;
        float walkEndMinute = float.NegativeInfinity;
        float exerciseDrop;
        float exerciseDropAtEnd;
        float medicationMinute = float.NegativeInfinity;
        bool crisis;
        float crisisChangeMinute = float.NegativeInfinity;
        float crisisLevelAtChange;
        bool hypo;
        float hypoDrop;
        bool startPending = true;
        float sOffset, dOffset, gOffset;
        float offsetMinute;

        SimClock Clock => SimClock.Instance;

        void Reset()
        {
            ApplyPreset();
        }

        void Start()
        {
            Evaluate();
        }

        void Update()
        {
            float dt = Clock.DeltaMinutes;

            // 운동 효과: 걷는 동안 쌓이고, 멈춘 뒤 60분에 걸쳐 회복
            if (walking) exerciseDrop = Mathf.Min(40f, exerciseDrop + walkGlucoseDropPerMin * dt);
            else exerciseDrop = Mathf.Max(0f, exerciseDrop - exerciseDropAtEnd / 60f * dt);

            // 저혈당 효과: 이벤트 중에는 바닥까지 떨어지고, 해제되면 분당 1씩 회복
            if (hypo) hypoDrop += hypoDropPerMin * dt;
            else hypoDrop = Mathf.Max(0f, hypoDrop - 1f * dt);

            meals.RemoveAll(m => Clock.SimMinute - m.minute > mealPeakMinutes * 6f);
            Evaluate();

            // 다른 스크립트의 Start(지난 아침 식사 넣기 등)가 끝난 뒤 첫 프레임에 시작 값을 맞춘다.
            if (startPending)
            {
                startPending = false;
                if (useStartValues) ApplyStartValues();
            }
        }

        // 지금 계산된 값이 시작 값이 되도록 차이(오프셋)를 정한다. 플레이 중에도 컴포넌트 메뉴로 다시 적용할 수 있다.
        [ContextMenu("Apply Start Values Now")]
        public void ApplyStartValues()
        {
            sOffset = dOffset = gOffset = 0f;
            Evaluate();
            sOffset = startSystolic - Systolic;
            dOffset = startDiastolic - Diastolic;
            gOffset = startGlucose - Glucose;
            offsetMinute = Clock.SimMinute;
            Evaluate();
            Debug.Log($"[Health] 시작 값 적용: 혈압 {Systolic:0}/{Diastolic:0}, 혈당 {Glucose:0}");
        }

        float OffsetFactor(float now)
        {
            if (startRecoverMinutes <= 0f) return 1f;
            return Mathf.Clamp01(1f - (now - offsetMinute) / startRecoverMinutes);
        }

        void Evaluate()
        {
            float now = Clock.SimMinute;
            float h = Clock.MinuteOfDay / 60f;

            float s = baseSystolic
                      + morningSurge * MorningFactor(h)
                      - nightDip * ((h >= 23f || h < 5f) ? 1f : 0f)
                      + walkRise * WalkFactor(now)
                      + CrisisEffect(now)
                      - MedicationEffect(now);
            float f = OffsetFactor(now);
            Systolic = s + sOffset * f;
            Diastolic = baseDiastolic + 0.5f * (s - baseSystolic) + dOffset * f;

            float g = fastingGlucose + gOffset * f;
            foreach (var m in meals)
            {
                float tau = now - m.minute;
                if (tau > 0f) g += mealRise * m.size * (tau / mealPeakMinutes) * Mathf.Exp(1f - tau / mealPeakMinutes);
            }
            g -= exerciseDrop;
            if (hypoDrop > 0f) g = Mathf.Max(Mathf.Min(g, hypoFloor), g - hypoDrop);
            Glucose = Mathf.Max(20f, g);
        }

        // 06:00~09:00에 1, 앞뒤 30분은 선형 전환
        static float MorningFactor(float h)
        {
            if (h < 5.5f || h >= 9.5f) return 0f;
            if (h < 6f) return (h - 5.5f) / 0.5f;
            if (h < 9f) return 1f;
            return 1f - (h - 9f) / 0.5f;
        }

        float WalkFactor(float now)
        {
            if (walking) return 1f;
            return Mathf.Clamp01(1f - (now - walkEndMinute) / 20f);
        }

        // 2시간에 걸쳐 최대, 12시간 유지, 2시간에 걸쳐 사라짐
        float MedicationEffect(float now)
        {
            float tau = now - medicationMinute;
            if (tau < 0f || float.IsInfinity(tau)) return 0f;
            if (tau < 120f) return medicationDrop * tau / 120f;
            if (tau < 840f) return medicationDrop;
            return medicationDrop * Mathf.Clamp01(1f - (tau - 840f) / 120f);
        }

        // 시작하면 20분에 걸쳐 최대, 해제하면 30분에 걸쳐 사라짐
        float CrisisEffect(float now)
        {
            float tau = now - crisisChangeMinute;
            if (float.IsInfinity(tau)) return 0f;
            if (crisis) return Mathf.Lerp(crisisLevelAtChange, crisisRise, Mathf.Clamp01(tau / 20f));
            return Mathf.Lerp(crisisLevelAtChange, 0f, Mathf.Clamp01(tau / 30f));
        }

        // ---- 이벤트 (HealthScenarioDriver나 다른 스크립트가 호출) ----

        // minutesAgo: 이미 지난 식사를 넣을 때 (시뮬레이션 시작 전 아침 등)
        public void Eat(float size = 1f, float minutesAgo = 0f)
        {
            float minute = Clock.SimMinute - minutesAgo;
            meals.Add(new Meal { minute = minute, size = size });
            if (!hasMeal || minute > lastMealMinute) lastMealMinute = minute;
            hasMeal = true;
        }

        public void StartWalk() { walking = true; }

        public void EndWalk()
        {
            if (!walking) return;
            walking = false;
            walkEndMinute = Clock.SimMinute;
            exerciseDropAtEnd = exerciseDrop;
        }

        public void TakeMedication() { medicationMinute = Clock.SimMinute; }

        public void StartCrisis() { SetCrisis(true); }
        public void StopCrisis() { SetCrisis(false); }

        void SetCrisis(bool on)
        {
            if (crisis == on) return;
            crisisLevelAtChange = CrisisEffect(Clock.SimMinute);
            crisisChangeMinute = Clock.SimMinute;
            crisis = on;
        }

        public void StartHypoglycemia() { hypo = true; hypoDrop = 0f; }

        // 간식: 저혈당 해제 + 작은 식사
        public void Snack()
        {
            hypo = false;
            Eat(0.5f);
        }

        [ContextMenu("Apply Preset")]
        public void ApplyPreset()
        {
            switch (preset)
            {
                case VitalsPreset.Healthy:
                    baseSystolic = 118; baseDiastolic = 76; fastingGlucose = 92; mealRise = 50; mealPeakMinutes = 45; profile.hba1c = 5.4f;
                    break;
                case VitalsPreset.Hypertensive:
                    baseSystolic = 148; baseDiastolic = 94; fastingGlucose = 98; mealRise = 60; mealPeakMinutes = 45; profile.hba1c = 5.8f;
                    break;
                case VitalsPreset.Diabetic:
                    baseSystolic = 132; baseDiastolic = 84; fastingGlucose = 145; mealRise = 120; mealPeakMinutes = 60; profile.hba1c = 7.5f;
                    break;
            }
        }

        public ReadingDto ReadNow()
        {
            return new ReadingDto
            {
                sim_minute = Clock.SimMinute,
                ap_hi = Mathf.RoundToInt(Systolic),
                ap_lo = Mathf.RoundToInt(Diastolic),
                glucose = Glucose,
                minutes_since_meal = MinutesSinceMeal,
            };
        }
    }
}
