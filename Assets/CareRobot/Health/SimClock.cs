using System;
using UnityEngine;

namespace SeniorHealth
{
    // 건강 시뮬레이션 시계. 모든 생체 계산과 측정 주기는 이 시계를 기준으로 한다.
    // syncWithCareBrain 이 켜져 있으면 CareBrain 의 가상 시계(시작 시각, 배속)를 그대로 따른다.
    public class SimClock : MonoBehaviour
    {
        public static SimClock Instance { get; private set; }

        [Tooltip("CareBrain 의 가상 시계와 시작 시각·배속을 맞춘다")]
        public bool syncWithCareBrain = true;

        [Tooltip("현실 1초에 흐르는 시뮬레이션 분 (1이면 하루 = 현실 24분)")]
        public float minutesPerSecond = 1f;

        [Tooltip("시작 시각 (하루 중 분). 360 = 06:00")]
        public float startMinuteOfDay = 360f;

        public bool paused;

        // 시뮬레이션 시작부터 지난 분. 서버의 sim_minute 와 같다.
        public float SimMinute { get; private set; }
        public float DeltaMinutes { get; private set; }

        public float MinuteOfDay => Mathf.Repeat(startMinuteOfDay + SimMinute, 1440f);
        public int Day => Mathf.FloorToInt((startMinuteOfDay + SimMinute) / 1440f);
        public string TimeText => $"{Day}일 {Mathf.FloorToInt(MinuteOfDay / 60):00}:{Mathf.FloorToInt(MinuteOfDay % 60):00}";

        public event Action<int> OnNewDay;

        void Awake()
        {
            Instance = this;
            if (syncWithCareBrain)
            {
                var brain = FindFirstObjectByType<CareBrain>();
                if (brain != null)
                {
                    startMinuteOfDay = brain.startHour * 60f;
                    minutesPerSecond = brain.simMinutesPerSecond;
                }
            }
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
