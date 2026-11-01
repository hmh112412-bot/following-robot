using System;
using UnityEngine;
using UnityEngine.Events;

namespace SeniorHealth
{
    public enum RobotHealthState { Following, Approaching, Caring, AlertingGuardian, Emergency }

    [Serializable] public class StringEvent : UnityEvent<string> { }
    [Serializable] public class TransformEvent : UnityEvent<Transform> { }
    [Serializable] public class DailyRiskEvent : UnityEvent<DailyRiskDto> { }

    // 로봇의 건강 체크 두뇌. CareBrain 과 같은 로봇 오브젝트에 붙인다.
    // 측정 주기마다 SeniorVitals 값을 서버에 보내고, 돌아온 단계에 따라 상태를 바꾼다.
    // 다가가기는 CareBrain 의 따라가기를 켜는 것으로 하고, 말·알림은 이벤트로 내보낸다 (HealthDebugHud 가 화면에 표시).
    public class RobotHealthMonitor : MonoBehaviour
    {
        [Header("연결 (비워 두면 자동으로 찾음)")]
        public SeniorVitals senior;
        public HealthApiClient api;
        public CareBrain brain;

        [Header("측정")]
        [Tooltip("평소 측정 주기 (시뮬레이션 분)")]
        public float measureIntervalMin = 10f;
        [Tooltip("이 거리(사람 기준 m) 안이면 노인 곁에 도착한 것으로 본다. 따라가기 거리 1.6m 보다 커야 한다")]
        public float arriveDistance = 2.5f;
        [Tooltip("서버 연결을 다시 시도하는 간격 (현실 초)")]
        public float registerRetrySeconds = 2f;

        [Header("출력 이벤트")]
        public TransformEvent onApproachSenior = new TransformEvent();
        public UnityEvent onResumeFollow = new UnityEvent();
        public StringEvent onSpeak = new StringEvent();
        public StringEvent onNotifyGuardian = new StringEvent();
        public StringEvent onCallEmergency = new StringEvent();
        public DailyRiskEvent onDailyRisk = new DailyRiskEvent();

        public RobotHealthState State { get; private set; } = RobotHealthState.Following;
        public ReadingResultDto LastResult { get; private set; }
        public DailyRiskDto LastDailyRisk { get; private set; }
        public bool Connected => registered;

        RobotHealthState pendingState;
        float nextMeasureMinute;
        float nextRegisterTime;
        bool requestInFlight;
        bool registering;
        bool registered;
        bool guardianNotified;
        bool emergencyCalled;

        SimClock Clock => SimClock.Instance;
        string SeniorId => senior.profile.senior_id;

        void Start()
        {
            if (senior == null) senior = FindFirstObjectByType<SeniorVitals>();
            if (api == null) api = FindFirstObjectByType<HealthApiClient>();
            if (brain == null) brain = GetComponent<CareBrain>();
            Clock.OnNewDay += HandleNewDay;
        }

        void OnDestroy()
        {
            if (Clock != null) Clock.OnNewDay -= HandleNewDay;
        }

        void Update()
        {
            if (!registered)
            {
                TryRegister();
                return;
            }
            if (!requestInFlight && Clock.SimMinute >= nextMeasureMinute) Measure();
            if (State == RobotHealthState.Approaching && IsNearSenior()) Arrive();
        }

        // 서버는 모델을 불러오느라 몇 초 늦게 켜지므로 될 때까지 다시 시도한다.
        void TryRegister()
        {
            if (registering || Time.time < nextRegisterTime) return;
            registering = true;
            StartCoroutine(api.RegisterSenior(senior.profile, ok =>
            {
                registering = false;
                registered = ok;
                if (ok) Debug.Log("[RobotHealth] 판단 서버 연결됨");
                else nextRegisterTime = Time.time + registerRetrySeconds;
            }, quiet: true));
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
                if (State != RobotHealthState.Following) onResumeFollow.Invoke();
                State = RobotHealthState.Following;
                return;
            }

            Debug.Log($"[Health {Clock.TimeText}] {result.level}: {result.message}");

            // 이미 곁에 있으면 바로, 아니면 다가간 뒤 행동한다.
            if (State == RobotHealthState.Following || State == RobotHealthState.Approaching)
            {
                pendingState = target;
                if (State == RobotHealthState.Following) Approach();
                State = RobotHealthState.Approaching;
                if (IsNearSenior()) Arrive();
            }
            else
            {
                Act(target, result);
            }
        }

        void Approach()
        {
            // CareBrain 따라가기가 꺼져 있으면 켠다. 켜져 있으면 이미 곁으로 오고 있다.
            if (brain != null && !brain.followMode) brain.SetFollow(true);
            onApproachSenior.Invoke(senior.transform);
        }

        void Arrive()
        {
            if (LastResult == null) return;
            Act(pendingState, LastResult);
        }

        void Act(RobotHealthState target, ReadingResultDto result)
        {
            State = target;
            onSpeak.Invoke(result.message);

            if (target >= RobotHealthState.AlertingGuardian && !guardianNotified)
            {
                guardianNotified = true;
                onNotifyGuardian.Invoke($"[{Clock.TimeText}] {result.message} (혈압 {result.bp.code}, 혈당 {result.glucose.code})");
            }
            if (target == RobotHealthState.Emergency && !emergencyCalled)
            {
                emergencyCalled = true;
                onCallEmergency.Invoke($"[{Clock.TimeText}] {result.message}");
            }
        }

        bool IsNearSenior()
        {
            return Vector3.Distance(transform.position, senior.transform.position) <= arriveDistance * CareScale.S;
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
                if (risk == null) return;   // 측정이 부족하면 서버가 409 를 돌려준다
                LastDailyRisk = risk;
                Debug.Log($"[Health {Clock.TimeText}] 하루 위험도  심혈관 {risk.cardio.prob:0.00}({risk.cardio.level})  당뇨 {risk.diabetes.prob:0.00}({risk.diabetes.level})");
                onDailyRisk.Invoke(risk);
            }));
        }
    }
}
