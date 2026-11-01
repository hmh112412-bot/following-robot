using System.Collections.Generic;
using UnityEngine;

namespace SeniorHealth
{
    // 건강 체크 화면 표시 (U 키로 숨기기/보이기)
    //   왼쪽 아래(기존 도움말 위): 시각, 현재 혈압·혈당, 로봇 상태, 마지막 판단, 하루 위험도, 로봇이 하는 말, 키 안내
    //   EMERGENCY : 화면 빨간 깜빡임
    //   오른쪽(카메라 화면 아래): 보호자 알림 / 119 연락 기록 (최근 4개)
    public class HealthDebugHud : MonoBehaviour
    {
        public SeniorVitals senior;
        public RobotHealthMonitor monitor;
        public float speechSeconds = 8f;
        [Tooltip("화면 아래에서 기존 CareRobot 도움말이 쓰는 높이 (px)")]
        public float bottomReserved = 92f;
        public bool visible = true;

        string speech = "";
        float speechUntil;
        readonly List<string> alerts = new List<string>();

        void Start()
        {
            if (senior == null) senior = FindFirstObjectByType<SeniorVitals>();
            if (monitor == null) monitor = FindFirstObjectByType<RobotHealthMonitor>();
            monitor.onSpeak.AddListener(text => { speech = text; speechUntil = Time.time + speechSeconds; });
            monitor.onNotifyGuardian.AddListener(text => AddAlert("보호자 알림 " + text));
            monitor.onCallEmergency.AddListener(text => AddAlert("119 연락 " + text));
        }

        void AddAlert(string text)
        {
            alerts.Add(text);
            if (alerts.Count > 4) alerts.RemoveAt(0);
        }

        void Update()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && kb.uKey.wasPressedThisFrame) visible = !visible;
        }

        void OnGUI()
        {
            if (!visible) return;
            var clock = SimClock.Instance;
            if (clock == null || senior == null || monitor == null) return;
            var r = monitor.LastResult;
            var risk = monitor.LastDailyRisk;

            if (monitor.State == RobotHealthState.Emergency)
            {
                bool blink = Mathf.FloorToInt(Time.time * 2f) % 2 == 0;
                Color old = GUI.color;
                GUI.color = new Color(1f, 0f, 0f, blink ? 0.3f : 0.12f);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = old;
            }

            string text =
                $"[HEALTH] {clock.TimeText}   서버 {(monitor.Connected ? "연결됨" : "연결 중...")}   로봇: {monitor.State}\n" +
                $"혈압 {senior.Systolic:0}/{senior.Diastolic:0} mmHg   혈당 {senior.Glucose:0} mg/dL   식후 {senior.MinutesSinceMeal:0}분" +
                (senior.IsWalking ? "   (산책 중)" : "");
            if (r != null)
            {
                text += $"\n판단 {r.level} ({r.bp.code}, {r.glucose.code})";
                if (r.assessment != null)
                    text += $"   24시간: 혈압 {r.assessment.bp_category}, 혈당 {r.assessment.glucose_category}";
            }
            if (risk != null)
                text += $"\n하루 위험도: 심혈관 {risk.cardio.prob:0.00} ({risk.cardio.level}), 당뇨 {risk.diabetes.prob:0.00} ({risk.diabetes.level})";
            if (Time.time < speechUntil && speech != "")
                text += "\n<b>로봇: \"" + speech + "\"</b>";
            text += "\n3 식사  4 산책  5 혈압약  6 혈압위기  0 저혈당  P 간식  U 숨기기";

            // 기존 CareRobot 표시를 피한다: 왼쪽 위 CareBrain 상자, 왼쪽 아래 CareFall·CareBathWatch 도움말(아래 86px).
            // 그래서 왼쪽 아래 도움말 바로 위에 쌓고, 글 길이에 맞춰 높이를 정한다.
            var box = new GUIStyle(GUI.skin.box) { fontSize = 13, alignment = TextAnchor.UpperLeft, wordWrap = true, richText = true };
            float w = Mathf.Min(640f, Screen.width - 20f);
            float h = box.CalcHeight(new GUIContent(text), w) + 4f;
            float y = Mathf.Max(136f, Screen.height - bottomReserved - h);
            GUI.Box(new Rect(10, y, w, h), text, box);

            if (alerts.Count > 0)
            {
                var a = new GUIStyle(GUI.skin.box) { fontSize = 13, alignment = TextAnchor.UpperLeft, wordWrap = true };
                GUI.Box(new Rect(Screen.width - 430, 200, 420, 22 + 36 * alerts.Count), string.Join("\n", alerts), a);
            }
        }
    }
}
