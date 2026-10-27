using UnityEngine;
using UnityEngine.InputSystem;

// 낙상 대응 화면 (Python fall_monitor.py 와 짝)
//
//   Python 이 로봇 카메라로 낙상을 찾으면 -> 10초 카운트 (화면 위쪽 + 1초마다 삑)
//   응급 요청이거나 10초 동안 괜찮다는 대답이 없으면 -> 응급 경보 (빨간 화면 + 사이렌)
//
// 테스트 키 (Game 화면 클릭 후)
//   F : 어르신 넘어지기 (휘청 -> 무릎 꺾임 -> 옆으로 쿵, 낙상)        다시 F : 일어나기
//   L : 어르신 일부러 눕기 (무릎 꿇기 -> 손 짚기 -> 천천히, 낙상 아님) 다시 L : 일어나기
//   7 "괜찮아"  8 "아이고..."  9 "살려줘" : 마이크 대신 말한 것처럼 보내기
//   B : 넘어지지 않고 카운트만 시작 (흐름 테스트)   X : 경보 해제
//
// 씬에 따로 붙일 필요 없음: ▶ 하면 CareBrain 이 있는 물체에 자동으로 붙음
public class CareFall : MonoBehaviour
{
    [Header("연결 (비워 두면 자동으로 찾음)")]
    public CareLink link;
    public CareElder elder;

    [Header("테스트 동작 (초)")]
    public float fallSeconds = 1.3f;     // 넘어지기 (휘청 -> 무릎 꺾임 -> 옆으로 쿵)
    public float lieSeconds = 5f;        // 일부러 눕기 (무릎 꿇기 -> 손 짚기 -> 천천히 눕기)
    public float getUpSeconds = 1.5f;

    [Header("소리")]
    [Range(0f, 1f)] public float volume = 0.6f;

    // 어르신 동작 (관절은 CareElderPose 가 움직임)
    enum Pose { Stand, Falling, Lying, Down, GettingUp }
    Pose pose = Pose.Stand;
    public string PoseName => pose.ToString();     // CareLink 가 Python 으로 보냄 (낙상 장면 기록의 정답)
    float poseTimer;
    float side = 1f;
    Vector3 standPos;
    Quaternion standRot;
    CareElderPose body;
    float[] now = new float[N];       // 지금 값
    float[] upFrom = new float[N];    // 일어나기 시작할 때 값

    // 값 순서: 등 더 숙임, 허벅지, 무릎, 팔 짚기, 팔 앞으로, 고개, 옆으로 기울기(몸 전체), 마지막 칸 1 = 점점 빨라짐(중력)
    const int N = 7;
    // 넘어지기: 휘청 -> 무릎이 꺾이며 엉덩이가 내려감 + 팔을 뻗음 -> 옆으로 쿵 -> 웅크린 채 바닥
    static readonly float[][] FallKeys =
    {
        new[] { 0.00f,  0f,  0f,  0f,   0f,  0f,  0f,  0f, 0f },
        new[] { 0.20f,  8f,  8f,  8f,  25f, 10f,  0f,  3f, 0f },
        new[] { 0.60f, 18f, 40f, 60f,  65f, 25f,  5f, 22f, 0f },
        new[] { 0.95f, 10f, 40f, 50f,  20f, 15f, 10f, 80f, 1f },
        new[] { 1.30f,  0f, 35f, 45f,   0f, 10f, 15f, 88f, 0f },
    };
    // 일부러 눕기: 무릎 꿇기 -> 손으로 바닥 짚기 (잠깐 멈춤) -> 천천히 옆으로 누움
    static readonly float[][] LieKeys =
    {
        new[] { 0.0f,  0f,  0f,  0f,  0f,  0f,  0f,  0f, 0f },
        new[] { 1.5f,  5f,  5f, 85f,  0f, 20f,  0f,  0f, 0f },
        new[] { 2.6f, 35f, 30f, 90f,  0f, 45f, 10f,  0f, 0f },
        new[] { 3.2f, 35f, 30f, 90f,  0f, 45f, 10f,  0f, 0f },
        new[] { 5.0f,  0f, 40f, 60f,  0f, 10f, 15f, 85f, 0f },
    };
    // 팔 짚기(armOut)는 바닥에 닿을 때 0 으로: 옆으로 누운 채 팔을 벌리면 팔이 아래로 뻗어
    // CareElderPose 가 손을 바닥에 맞추느라 몸 전체가 0.5m 넘게 떠 있었음 (깊이 기록에서 확인)

    // 소리
    AudioSource audioSrc;
    AudioClip tick, siren;
    int lastTickSecond = -1;
    string lastState = "watch";
    float noteUntil;
    string noteText = "";
    string lastNote = "";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoAdd()
    {
        if (FindAnyObjectByType<CareFall>() != null) return;
        CareBrain brain = FindAnyObjectByType<CareBrain>();
        if (brain != null) brain.gameObject.AddComponent<CareFall>();
    }

    void Start()
    {
        if (link == null)
        {
            CareBrain brain = FindAnyObjectByType<CareBrain>();
            if (brain != null) link = brain.link;
            if (link == null) link = FindAnyObjectByType<CareLink>();
        }
        if (elder == null) elder = FindAnyObjectByType<CareElder>();

        audioSrc = gameObject.AddComponent<AudioSource>();
        audioSrc.playOnAwake = false;
        audioSrc.spatialBlend = 0f;
        tick = MakeTone("tick", 0.12f, t => Mathf.Sin(2f * Mathf.PI * 880f * t));
        siren = MakeTone("siren", 1.0f, t => Mathf.Sin(2f * Mathf.PI * (t < 0.5f ? 700f : 1000f) * t));
    }

    CareLink.PyFall Fall =>
        link != null && link.Connected && link.Reply != null && link.Reply.fall != null &&
        !string.IsNullOrEmpty(link.Reply.fall.state) ? link.Reply.fall : null;

    void Update()
    {
        ReadKeys();
        UpdatePose();
        UpdateSound();
    }

    // ---------------- 키 ----------------
    void ReadKeys()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.fKey.wasPressedThisFrame) TogglePose(Pose.Falling);
        if (kb.lKey.wasPressedThisFrame) TogglePose(Pose.Lying);
        if (link == null) return;
        if (kb.digit7Key.wasPressedThisFrame || kb.numpad7Key.wasPressedThisFrame) Say("괜찮아");
        if (kb.digit8Key.wasPressedThisFrame || kb.numpad8Key.wasPressedThisFrame) Say("아이고...");
        if (kb.digit9Key.wasPressedThisFrame || kb.numpad9Key.wasPressedThisFrame) Say("살려줘");
        if (kb.bKey.wasPressedThisFrame) link.RequestFallTest();
        if (kb.xKey.wasPressedThisFrame) link.RequestFallReset();
    }

    void Say(string text)
    {
        link.SimulateReply(text);
        ShowNote("어르신: \"" + text + "\"");
    }

    // ---------------- 테스트용 넘어지기 / 눕기 ----------------
    void TogglePose(Pose how)
    {
        if (elder == null) return;
        if (body == null) body = elder.GetComponent<CareElderPose>();
        if (pose == Pose.Stand)
        {
            standPos = elder.transform.position;
            standRot = elder.transform.rotation;
            side = Random.value < 0.5f ? 1f : -1f;    // 왼쪽 또는 오른쪽으로 (로봇이 뒤에서 따라오므로 옆으로 쓰러져야 잘 보임)
            elder.enabled = false;                    // 걷기 멈춤
            pose = how;
            poseTimer = 0f;
            ShowNote(how == Pose.Falling ? "테스트: 어르신이 넘어짐 (F)" : "테스트: 어르신이 무릎 꿇고 천천히 누움 (L)");
        }
        else if (pose == Pose.Down)
        {
            pose = Pose.GettingUp;
            poseTimer = 0f;
            System.Array.Copy(now, upFrom, N);
        }
    }

    void UpdatePose()
    {
        if (elder == null || pose == Pose.Stand) return;
        if (pose != Pose.Down)
        {
            poseTimer += Time.deltaTime;
            if (pose == Pose.GettingUp)
            {
                float x = Mathf.Clamp01(poseTimer / Mathf.Max(getUpSeconds, 0.05f));
                float p = x * x * (3f - 2f * x);
                for (int i = 0; i < N; i++) now[i] = Mathf.Lerp(upFrom[i], 0f, p);
                if (x >= 1f)
                {
                    Apply(false);
                    elder.transform.SetPositionAndRotation(standPos, standRot);
                    elder.enabled = true;
                    pose = Pose.Stand;
                    return;
                }
            }
            else
            {
                float[][] keys = pose == Pose.Falling ? FallKeys : LieKeys;
                float speed = pose == Pose.Falling ? 1.3f / Mathf.Max(fallSeconds, 0.05f) : 5f / Mathf.Max(lieSeconds, 0.05f);
                if (Sample(keys, poseTimer * speed)) pose = Pose.Down;
            }
        }
        Apply(true);
    }

    // 시간 t 의 값 구하기. 끝까지 갔으면 true
    bool Sample(float[][] keys, float t)
    {
        for (int k = 1; k < keys.Length; k++)
        {
            float[] a = keys[k - 1], b = keys[k];
            if (t > b[0] && k < keys.Length - 1) continue;
            float x = Mathf.Clamp01((t - a[0]) / (b[0] - a[0]));
            float p = b[N + 1] > 0.5f ? x * x : x * x * (3f - 2f * x);
            for (int i = 0; i < N; i++) now[i] = Mathf.Lerp(a[i + 1], b[i + 1], p);
            return t >= b[0] && k == keys.Length - 1;
        }
        return true;
    }

    void Apply(bool posing)
    {
        float roll = now[6];
        Vector3 pos = standPos;
        if (body == null || !body.Ok)
            pos += Vector3.up * (0.1f * 1.7f * CareScale.S * roll / 90f);   // 사람형 모델이 아니면 몸 두께만큼만 띄움
        elder.transform.SetPositionAndRotation(pos,
            Quaternion.AngleAxis(roll * side, standRot * Vector3.forward) * standRot);
        if (body == null) return;
        body.extraSpine = now[0];
        body.hipFlex = now[1];
        body.knee = now[2];
        body.armOut = now[3];
        body.armReach = now[4];
        body.head = now[5];
        body.side = side;
        body.floorY = standPos.y;
        body.keepOnFloor = posing;
    }

    // ---------------- 소리 ----------------
    void UpdateSound()
    {
        CareLink.PyFall f = Fall;
        string state = f != null ? f.state : "watch";
        if (state == "countdown")
        {
            int sec = Mathf.CeilToInt(f.remain);
            if (sec != lastTickSecond)
            {
                lastTickSecond = sec;
                audioSrc.PlayOneShot(tick, volume);
            }
        }
        else lastTickSecond = -1;

        if (state == "alert" && !(audioSrc.isPlaying && audioSrc.clip == siren))
        {
            audioSrc.clip = siren;
            audioSrc.loop = true;
            audioSrc.volume = volume;
            audioSrc.Play();
        }
        else if (state != "alert" && audioSrc.clip == siren && audioSrc.isPlaying)
        {
            audioSrc.Stop();
            audioSrc.clip = null;
        }

        if (state != lastState)
        {
            if (lastState != "watch" && state == "watch" && f != null) ShowNote("해제: " + f.reason);
            lastState = state;
        }
        if (f != null && !string.IsNullOrEmpty(f.note) && f.note != lastNote)
        {
            lastNote = f.note;
            if (state == "watch") ShowNote("자세: " + f.note);
        }
    }

    void ShowNote(string text)
    {
        noteText = text;
        noteUntil = Time.time + 4f;
    }

    public static AudioClip MakeTone(string name, float seconds, System.Func<float, float> wave)
    {
        const int rate = 44100;
        int n = Mathf.CeilToInt(seconds * rate);
        var data = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float fade = Mathf.Clamp01(Mathf.Min(t, seconds - t) * 50f);   // 딸깍 소리 방지
            data[i] = wave(t) * fade * 0.5f;
        }
        AudioClip clip = AudioClip.Create(name, n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // ---------------- 화면 ----------------
    void OnGUI()
    {
        CareLink.PyFall f = Fall;
        float w = 640f;
        float x = (Screen.width - w) / 2f;

        if (f != null && f.state == "countdown")
        {
            var style = new GUIStyle(GUI.skin.box) { fontSize = 22, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            style.normal.textColor = Color.black;
            Color old = GUI.backgroundColor;
            GUI.backgroundColor = new Color(1f, 0.8f, 0.1f, 1f);
            string heard = string.IsNullOrEmpty(f.heard) ? "대답을 듣는 중..." :
                "들은 말: \"" + f.heard + "\" -> " + f.heardClass + " (" + f.heardBy + ")";
            GUI.Box(new Rect(x, 140f, w, 130f),
                "낙상 감지!  괜찮으신가요?   " + Mathf.CeilToInt(f.remain) + "초\n" +
                "<size=15>" + f.reason + "\n" + heard + "</size>", RichText(style));
            GUI.backgroundColor = old;
        }
        else if (f != null && f.state == "alert")
        {
            bool blink = Mathf.Repeat(Time.time, 0.8f) < 0.4f;
            Color old = GUI.color;
            GUI.color = new Color(1f, 0f, 0f, blink ? 0.35f : 0.15f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;
            var style = new GUIStyle(GUI.skin.box) { fontSize = 30, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            style.normal.textColor = Color.white;
            Color oldBg = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.8f, 0f, 0f, 1f);
            GUI.Box(new Rect(x, 140f, w, 150f),
                "응급 경보\n<size=17>" + f.reason + "\n보호자에게 알림 (가상)   |   X: 경보 해제</size>", RichText(style));
            GUI.backgroundColor = oldBg;
        }

        if (Time.time < noteUntil && noteText != "")
        {
            var s = new GUIStyle(GUI.skin.box) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
            GUI.Box(new Rect(x, f != null && f.state != "watch" ? 300f : 140f, w, 30f), noteText, s);
        }

        // 왼쪽 아래 도움말
        string py = f != null ? "낙상: " + f.state + " | 자세 " + f.posture : "낙상: Python 연결 필요";
        var help = new GUIStyle(GUI.skin.box) { fontSize = 13, alignment = TextAnchor.UpperLeft };
        GUI.Box(new Rect(10, Screen.height - 58f, 560f, 48f),
            py + "\nF 넘어지기  L 천천히 눕기  7 괜찮아  8 아이고  9 살려줘  B 카운트 테스트  X 경보 해제", help);
    }

    static GUIStyle RichText(GUIStyle s)
    {
        s.richText = true;
        return s;
    }
}
