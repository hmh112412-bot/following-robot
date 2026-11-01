using System;
using System.Collections.Generic;
using UnityEngine;

namespace SeniorHealth
{
    public enum VitalsEvent { Meal, WalkStart, WalkEnd, Medication, CrisisStart, CrisisStop, Hypoglycemia, Snack }

    // 하루 일정과 키보드로 SeniorVitals에 이벤트를 넣는다.
    // 키 입력은 기존 Input Manager 기준이다. (New Input System만 쓰는 프로젝트면 HandleKeys를 바꿔야 한다.)
    public class HealthScenarioDriver : MonoBehaviour
    {
        [Serializable]
        public class ScheduledEvent
        {
            public string time = "07:30";     // HH:mm
            public VitalsEvent type = VitalsEvent.Meal;
            public float mealSize = 1f;
            [NonSerialized] public int lastFiredDay = -1;

            public float MinuteOfDay
            {
                get
                {
                    var parts = time.Split(':');
                    return int.Parse(parts[0]) * 60 + int.Parse(parts[1]);
                }
            }
        }

        public SeniorVitals senior;
        public bool useSchedule = true;
        public bool medicationInSchedule = false;   // Hypertensive 프리셋이면 켠다

        public List<ScheduledEvent> schedule = new List<ScheduledEvent>
        {
            new ScheduledEvent { time = "07:30", type = VitalsEvent.Meal },
            new ScheduledEvent { time = "10:00", type = VitalsEvent.WalkStart },
            new ScheduledEvent { time = "10:40", type = VitalsEvent.WalkEnd },
            new ScheduledEvent { time = "12:30", type = VitalsEvent.Meal },
            new ScheduledEvent { time = "16:00", type = VitalsEvent.WalkStart },
            new ScheduledEvent { time = "16:30", type = VitalsEvent.WalkEnd },
            new ScheduledEvent { time = "18:30", type = VitalsEvent.Meal },
        };

        public string medicationTime = "08:00";
        int medicationLastDay = -1;

        SimClock Clock => SimClock.Instance;

        void Start()
        {
            // 시작 시각보다 이른 일정은 첫날 건너뛴다.
            foreach (var e in schedule)
                if (e.MinuteOfDay < Clock.MinuteOfDay) e.lastFiredDay = Clock.Day;
            if (ToMinute(medicationTime) < Clock.MinuteOfDay) medicationLastDay = Clock.Day;
        }

        void Update()
        {
            if (useSchedule) RunSchedule();
            HandleKeys();
        }

        void RunSchedule()
        {
            float now = Clock.MinuteOfDay;
            int day = Clock.Day;
            foreach (var e in schedule)
            {
                if (e.lastFiredDay == day || now < e.MinuteOfDay) continue;
                e.lastFiredDay = day;
                Fire(e.type, e.mealSize);
            }
            if (medicationInSchedule && medicationLastDay != day && now >= ToMinute(medicationTime))
            {
                medicationLastDay = day;
                Fire(VitalsEvent.Medication);
            }
        }

        void HandleKeys()
        {
            if (Input.GetKeyDown(KeyCode.M)) Fire(VitalsEvent.Meal);
            if (Input.GetKeyDown(KeyCode.W)) Fire(senior.IsWalking ? VitalsEvent.WalkEnd : VitalsEvent.WalkStart);
            if (Input.GetKeyDown(KeyCode.P)) Fire(VitalsEvent.Medication);
            if (Input.GetKeyDown(KeyCode.C)) Fire(VitalsEvent.CrisisStart);
            if (Input.GetKeyDown(KeyCode.R)) Fire(VitalsEvent.CrisisStop);
            if (Input.GetKeyDown(KeyCode.H)) Fire(VitalsEvent.Hypoglycemia);
            if (Input.GetKeyDown(KeyCode.S)) Fire(VitalsEvent.Snack);
        }

        public void Fire(VitalsEvent type, float mealSize = 1f)
        {
            Debug.Log($"[{Clock.TimeText}] 이벤트: {type}");
            switch (type)
            {
                case VitalsEvent.Meal: senior.Eat(mealSize); break;
                case VitalsEvent.WalkStart: senior.StartWalk(); break;
                case VitalsEvent.WalkEnd: senior.EndWalk(); break;
                case VitalsEvent.Medication: senior.TakeMedication(); break;
                case VitalsEvent.CrisisStart: senior.StartCrisis(); break;
                case VitalsEvent.CrisisStop: senior.StopCrisis(); break;
                case VitalsEvent.Hypoglycemia: senior.StartHypoglycemia(); break;
                case VitalsEvent.Snack: senior.Snack(); break;
            }
        }

        static float ToMinute(string hhmm)
        {
            var parts = hhmm.Split(':');
            return int.Parse(parts[0]) * 60 + int.Parse(parts[1]);
        }
    }
}
