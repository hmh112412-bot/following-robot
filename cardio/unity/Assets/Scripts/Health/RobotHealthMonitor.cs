using System;
using UnityEngine;
using UnityEngine.Events;

namespace SeniorHealth
{
    public enum RobotHealthState { Following, Approaching, Caring, AlertingGuardian, Emergency }

    [Serializable] public class StringEvent : UnityEvent<string> { }
    [Serializable] public class TransformEvent : UnityEvent<Transform> { }
    [Serializable] public class DailyRiskEvent : UnityEvent<DailyRiskDto> { }

    // 로봇의 건강 체크 두뇌.
    // 측정 주기마다 SeniorVitals 값을 서버에 보내고, 돌아온 단계에 따라 상태를 바꾼다.
    // 실제 이동·음성·알림은 UnityEvent로 내보내므로 기존 following-robot 코드에 연결하면 된다.
    public class RobotHealthMonitor : MonoBehaviour
    {
        [Header("연결")]
        public SeniorVitals senior;
        public HealthApiClient api;

        [Header("측정")]
        [Tooltip("평소 측정 주기 (시뮬레이션 분)")]
        public float measureIntervalMin = 10f;
        [Tooltip("이 거리 안에 들어오면 노인 곁에 도착한 것으로 본다 (m)")]
        public float arriveDistance = 1.2f;

        [Header("출력 이벤트 (기존 로봇 코드에 연결)")]
        public TransformEvent onApproachSenior;   // 노인에게 다가가기 시작
        public UnityEvent onResumeFollow;         // 평소 따라가기로 복귀
        public StringEvent onSpeak;               // 로봇이 노인에게 말하기
        public StringEvent onNotifyGuardian;      // 보호자 알림
        public StringEvent onCallEmergency;       // 119 연락
        public DailyRiskEvent onDailyRisk;        // 하루 위험도 리포트

        public RobotHealthState State { get; private set; } = RobotHealthState.Following;
        public ReadingResultDto LastResult { get; private set; }
        public DailyRiskDto LastDailyRisk { get; private set; }

        RobotHealthState pendingState;            // 도착하면 들어갈 상태
        float nextMeasureMinute;
        bool requestInFlight;
        bool registered;
        bool guardianNotified;
        bool emergencyCalled;

        SimClock Clock => SimClock.Instance;
        string SeniorId => senior.profile.senior_id;

        void Start()
        {
            Clock.OnNewDay += HandleNewDay;
            StartCoroutine(api.RegisterSenior(senior.profile, ok =>
            {
                registered = ok;
                if (!ok) Debug.LogError("[RobotHealth] 서버 등록 실패. 판단 서버가 켜져 있는지 확인하세요.");
            }));
        }

        void OnDestroy()
        {
            if (Clock != null) Clock.OnNewDay -= HandleNewDay;
        }

        void Update()
        {
            if (registered && !requestInFlight && Clock.SimMinute >= nextMeasureMinute) Measure();
            if (State == RobotHealthState.Approaching && IsNearSenior()) Arrive();
        }

        void Measure()
        {
            requestInFlight = true;
            var reading = senior.ReadNow();
            StartCoroutine(api.SendReading(SeniorId, reading, result =>
            {
                requestInFlight = false;
                if (result == null)
                {
                    nextMeasureMinute = Clock.SimMinute + 1f;   // 서버 오류면 1분 뒤 다시 시도
                    return;
                }
                LastResult = result;
                nextMeasureMinute = reading.sim_minute + (result.recheck_in_min > 0 ? result.recheck_in_min : measureIntervalMin);
                Handle(result);
            }));
        }

        void Handle(ReadingResultDto result)
        {
            var target = ToState(result.Level);

            if (target == RobotHealthState.Following)
            {
                guardianNotified = false;
                emergencyCalled = false;
                if (State != RobotHealthState.Following) onResumeFollow?.Invoke();
                State = RobotHealthState.Following;
                return;
            }

            Debug.Log($"[{Clock.TimeText}] {result.level}: {result.message}");

            // 이미 곁에 있으면 바로, 아니면 다가간 뒤 행동한다.
            if (State == RobotHealthState.Following || State == RobotHealthState.Approaching)
            {
                pendingState = target;
                if (State == RobotHealthState.Following) onApproachSenior?.Invoke(senior.transform);
                State = RobotHealthState.Approaching;
                if (IsNearSenior()) Arrive();
            }
            else
            {
                Act(target, result);
            }
        }

        void Arrive()
        {
            if (LastResult == null) return;
            Act(pendingState, LastResult);
        }

        void Act(RobotHealthState target, ReadingResultDto result)
        {
            State = target;
            onSpeak?.Invoke(result.message);

            if (target >= RobotHealthState.AlertingGuardian && !guardianNotified)
            {
                guardianNotified = true;
                onNotifyGuardian?.Invoke($"[{Clock.TimeText}] {result.message} (혈압 {result.bp.code}, 혈당 {result.glucose.code})");
            }
            if (target == RobotHealthState.Emergency && !emergencyCalled)
            {
                emergencyCalled = true;
                onCallEmergency?.Invoke($"[{Clock.TimeText}] {result.message}");
            }
        }

        bool IsNearSenior()
        {
            return Vector3.Distance(transform.position, senior.transform.position) <= arriveDistance;
        }

        static RobotHealthState ToState(HealthLevel level)
        {
            switch (level)
            {
                case HealthLevel.CAUTION: return RobotHealthState.Caring;
                case HealthLevel.DANGER: return RobotHealthState.AlertingGuardian;
                case HealthLevel.EMERGENCY: return RobotHealthState.Emergency;
                default: return RobotHealthState.Following;
            }
        }

        void HandleNewDay(int day)
        {
            if (!registered) return;
            StartCoroutine(api.RequestDailyRisk(SeniorId, Clock.SimMinute, risk =>
            {
                if (risk == null) return;   // 측정이 부족하면 서버가 409를 돌려준다
                LastDailyRisk = risk;
                Debug.Log($"[{Clock.TimeText}] 하루 위험도  심혈관 {risk.cardio.prob:0.00}({risk.cardio.level})  당뇨 {risk.diabetes.prob:0.00}({risk.diabetes.level})");
                onDailyRisk?.Invoke(risk);
            }));
        }
    }
}
