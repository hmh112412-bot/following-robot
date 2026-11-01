using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SeniorHealth
{
    public enum VitalsEvent { Meal, WalkStart, WalkEnd, Medication, CrisisStart, CrisisStop, Hypoglycemia, Snack }

    // 하루 일정과 키보드로 SeniorVitals 에 이벤트를 넣는다.
    // 키 (기존 CareRobot 키와 겹치지 않게 고름, Game 화면 클릭 후)
    //   3 식사  4 산책 시작/끝  5 혈압약  6 혈압 위기 시작/해제  0 저혈당  P 간식(저혈당 회복)
    public class HealthScenarioDriver : MonoBehaviour
    {
        [Serializable]
        public class ScheduledEvent
        {
            public string time = "07:30";     // HH:mm
            public VitalsEvent type = VitalsEvent.Meal;
            public float mealSize = 1f;
            [NonSerialized] public int lastFiredDay = -1;

            public float MinuteOfDay => ToMinute(time);
        }

        public SeniorVitals senior;
        public bool useSchedule = true;
        public bool medicationInSchedule = false;   // Hypertensive 프리셋이면 켠다
        public string medicationTime = "09:00";     // CareBrain 약 시간과 같게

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

        int medicationLastDay = -1;
        bool crisisOn;

        SimClock Clock => SimClock.Instance;

        void Start()
        {
            if (senior == null) senior = GetComponent<SeniorVitals>();

            // 시작 시각보다 이른 일정은 첫날 건너뛴다. 단, 4시간 안에 먹은 식사는 지난 식사로 넣는다.
            float now = Clock.MinuteOfDay;
            foreach (var e in schedule)
            {
                if (e.MinuteOfDay >= now) continue;
                e.lastFiredDay = Clock.Day;
                if (useSchedule && e.type == VitalsEvent.Meal && now - e.MinuteOfDay < 240f)
                    senior.Eat(e.mealSize, now - e.MinuteOfDay);
            }
            if (ToMinute(medicationTime) < now) medicationLastDay = Clock.Day;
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
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) Fire(VitalsEvent.Meal);
            if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame)
                Fire(senior.IsWalking ? VitalsEvent.WalkEnd : VitalsEvent.WalkStart);
            if (kb.digit5Key.wasPressedThisFrame || kb.numpad5Key.wasPressedThisFrame) Fire(VitalsEvent.Medication);
            if (kb.digit6Key.wasPressedThisFrame || kb.numpad6Key.wasPressedThisFrame)
                Fire(crisisOn ? VitalsEvent.CrisisStop : VitalsEvent.CrisisStart);
            if (kb.digit0Key.wasPressedThisFrame || kb.numpad0Key.wasPressedThisFrame) Fire(VitalsEvent.Hypoglycemia);
            if (kb.pKey.wasPressedThisFrame) Fire(VitalsEvent.Snack);
        }

        public void Fire(VitalsEvent type, float mealSize = 1f)
        {
            Debug.Log($"[Health {Clock.TimeText}] 이벤트: {type}");
            switch (type)
            {
                case VitalsEvent.Meal: senior.Eat(mealSize); break;
                case VitalsEvent.WalkStart: senior.StartWalk(); break;
                case VitalsEvent.WalkEnd: senior.EndWalk(); break;
                case VitalsEvent.Medication: senior.TakeMedication(); break;
                case VitalsEvent.CrisisStart: senior.StartCrisis(); crisisOn = true; break;
                case VitalsEvent.CrisisStop: senior.StopCrisis(); crisisOn = false; break;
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
