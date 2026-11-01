using System;

// 판단 서버와 주고받는 JSON 형식.
// JsonUtility는 필드 이름을 그대로 쓰므로 서버와 같은 snake_case로 둔다.
namespace SeniorHealth
{
    public enum HealthLevel { NORMAL, CAUTION, DANGER, EMERGENCY }

    [Serializable]
    public class SeniorProfileDto
    {
        public string senior_id = "grandma";
        public int age = 72;
        public int gender = 1;            // 1 여자, 2 남자
        public float height = 155f;       // cm
        public float weight = 60f;        // kg
        public int cholesterol = 1;       // 1~3
        public int gluc = 1;              // 1~3
        public int smoke = 0;
        public int alco = 0;
        public int active = 1;
        public float hba1c = 5.4f;        // 최근 병원 검사 값(%)
        public int heart_disease = 0;
    }

    [Serializable]
    public class ReadingDto
    {
        public float sim_minute;
        public int ap_hi;
        public int ap_lo;
        public float glucose;
        public float minutes_since_meal;
    }

    [Serializable]
    public class JudgementDto
    {
        public string level;
        public string code;
        public string message;
        public float recheck_in_min;      // null이면 0으로 들어온다
    }

    [Serializable]
    public class AssessmentDto
    {
        public string bp_category;
        public float[] bp_mean;
        public int bp_count;
        public string glucose_category;
        public float glucose_mean;
        public string[] notes;
    }

    [Serializable]
    public class ReadingResultDto
    {
        public string level;
        public string message;
        public float recheck_in_min;      // 0 이하 = 평소 측정 주기
        public JudgementDto bp;
        public JudgementDto glucose;
        public AssessmentDto assessment;

        public HealthLevel Level => Enum.TryParse(level, out HealthLevel l) ? l : HealthLevel.NORMAL;
    }

    [Serializable]
    public class DailyRiskRequestDto
    {
        public float sim_minute;
    }

    [Serializable]
    public class ModelRiskDto
    {
        public float prob;
        public string level;              // 낮음 / 주의 / 높음
    }

    [Serializable]
    public class DailyRiskDto
    {
        public float sim_minute;
        public AssessmentDto assessment;
        public ModelRiskDto cardio;
        public ModelRiskDto diabetes;
        public string note;
    }
}
