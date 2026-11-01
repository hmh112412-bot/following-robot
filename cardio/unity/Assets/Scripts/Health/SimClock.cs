using System;
using UnityEngine;

namespace SeniorHealth
{
    // 시뮬레이션 시계. 모든 생체 계산과 측정 주기는 이 시계를 기준으로 한다.
    public class SimClock : MonoBehaviour
    {
        public static SimClock Instance { get; private set; }

        [Tooltip("현실 1초에 흐르는 시뮬레이션 분 (1이면 하루 = 현실 24분)")]
        public float minutesPerSecond = 1f;

        [Tooltip("시작 시각 (하루 중 분). 360 = 06:00")]
        public float startMinuteOfDay = 360f;

        public bool paused;

        // 시뮬레이션 시작부터 지난 분. 서버의 sim_minute와 같다.
        public float SimMinute { get; private set; }
        public float DeltaMinutes { get; private set; }

        public float MinuteOfDay => Mathf.Repeat(startMinuteOfDay + SimMinute, 1440f);
        public int Day => Mathf.FloorToInt((startMinuteOfDay + SimMinute) / 1440f);
        public string TimeText => $"{Day}일 {Mathf.FloorToInt(MinuteOfDay / 60):00}:{Mathf.FloorToInt(MinuteOfDay % 60):00}";

        public event Action<int> OnNewDay;

        void Awake()
        {
            Instance = this;
        }

        void Update()
        {
            int dayBefore = Day;
            DeltaMinutes = paused ? 0f : Time.deltaTime * minutesPerSecond;
            SimMinute += DeltaMinutes;
            if (Day != dayBefore) OnNewDay?.Invoke(Day);
        }
    }
}
