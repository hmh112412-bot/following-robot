using UnityEngine;

namespace SeniorHealth
{
    // 화면 왼쪽 위에 시각, 현재 생체값, 로봇 상태, 마지막 판단을 보여 주는 디버그 표시.
    public class HealthDebugHud : MonoBehaviour
    {
        public SeniorVitals senior;
        public RobotHealthMonitor monitor;

        void OnGUI()
        {
            var clock = SimClock.Instance;
            var r = monitor.LastResult;
            var risk = monitor.LastDailyRisk;

            GUILayout.BeginArea(new Rect(10, 10, 460, 320), GUI.skin.box);
            GUILayout.Label($"시각 {clock.TimeText}   (x{clock.minutesPerSecond} 분/초)");
            GUILayout.Label($"혈압 {senior.Systolic:0}/{senior.Diastolic:0} mmHg   혈당 {senior.Glucose:0} mg/dL   식후 {senior.MinutesSinceMeal:0}분");
            GUILayout.Label($"로봇 상태: {monitor.State}");
            if (r != null)
            {
                GUILayout.Label($"판단: {r.level}  ({r.bp.code}, {r.glucose.code})");
                GUILayout.Label(r.message);
                if (r.assessment != null)
                    GUILayout.Label($"24시간: 혈압 {r.assessment.bp_category}, 혈당 {r.assessment.glucose_category}");
            }
            if (risk != null)
                GUILayout.Label($"하루 위험도: 심혈관 {risk.cardio.prob:0.00} ({risk.cardio.level}), 당뇨 {risk.diabetes.prob:0.00} ({risk.diabetes.level})");
            GUILayout.Label("키: M 식사  W 산책  P 복약  C 혈압위기  R 위기해제  H 저혈당  S 간식");
            GUILayout.EndArea();
        }
    }
}
