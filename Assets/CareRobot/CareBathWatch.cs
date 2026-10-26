using UnityEngine;
using UnityEngine.InputSystem;

// 화장실 안전 대기 화면 (Python bathroom_monitor.py 와 짝)
//
//   어르신이 화장실 영역(CareBathroom)에 들어가면 -> Python 에 알림
//   문 앞 대기 (10초)  -> 화면 위쪽 안내
//   안부 확인 (5초)    -> "어르신, 괜찮으세요?" 말풍선 + 띵동
//   경보               -> 빨간 화면 + 사이렌 (보호자 알림은 나중에 낙상 경보와 함께 추가)
//
// 테스트 키 (Game 화면 클릭 후)
//   J : 위치와 상관없이 화장실에 들어간 것처럼 / 다시 J : 나온 것처럼
//   7 "괜찮아"  8 "아이고..."  9 "살려줘" : CareFall 과 같은 키로 대답   X : 경보 해제
//
// 씬에 따로 붙일 필요 없음: ▶ 하면 CareBrain 이 있는 물체에 자동으로 붙음
public class CareBathWatch : MonoBehaviour
{
    [Header("연결 (비워 두면 자동으로 찾음)")]
    public CareLink link;
    public CareBrain brain;

    [Header("소리")]
    [Range(0f, 1f)] public float volume = 0.6f;

    AudioSource audioSrc;
    AudioClip chime, siren;
    int lastAskId = -1;
    float bubbleUntil;
    string lastState = "follow";
    float noteUntil;
    string noteText = "";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoAdd()
    {
        if (FindAnyObjectByType<CareBathWatch>() != null) return;
        CareBrain b = FindAnyObjectByType<CareBrain>();
        if (b != null) b.gameObject.AddComponent<CareBathWatch>();
    }

    void Start()
    {
        if (brain == null) brain = FindAnyObjectByType<CareBrain>();
        if (link == null) link = brain != null && brain.link != null ? brain.link : FindAnyObjectByType<CareLink>();

        audioSrc = gameObject.AddComponent<AudioSource>();
        audioSrc.playOnAwake = false;
        audioSrc.spatialBlend = 0f;
        chime = CareFall.MakeTone("chime", 0.8f, t => Mathf.Sin(2f * Mathf.PI * (t < 0.4f ? 660f : 520f) * t));
        siren = CareFall.MakeTone("bath-siren", 1.0f, t => Mathf.Sin(2f * Mathf.PI * (t < 0.5f ? 700f : 1000f) * t));
        if (CareBathroom.Instance == null)
            Debug.Log("[CareBathWatch] 화장실 영역이 없어요. Tools > Care Robot > 화장실 영역 만들기 (J 키 테스트는 됨)");
    }

    public CareLink.PyBath Bath =>
        link != null && link.Connected && link.Reply != null && link.Reply.bath != null &&
        !string.IsNullOrEmpty(link.Reply.bath.state) ? link.Reply.bath : null;

    // 어르신이 화장실 영역 안에 계신가 (Unity 위치 정보)
    public bool ElderInZone
    {
        get
        {
            CareBathroom zone = CareBathroom.Instance;
            if (zone == null || brain == null || brain.elder == null) return false;
            return zone.Contains(brain.elder.GetBounds().center);
        }
    }

    void Update()
    {
        if (link == null) return;
        link.InBath = ElderInZone;
        var kb = Keyboard.current;
        if (kb != null && kb.jKey.wasPressedThisFrame)
        {
            link.BathTest = !link.BathTest;
            ShowNote(link.BathTest ? "테스트: 어르신이 화장실에 들어감 (J)" : "테스트: 어르신이 화장실에서 나옴 (J)");
        }
        UpdateSound();
    }

    // ---------------- 소리 ----------------
    void UpdateSound()
    {
        CareLink.PyBath b = Bath;
        string state = b != null ? b.state : "follow";

        if (b != null && b.askId != lastAskId)
        {
            if (lastAskId >= 0 && state == "check")
            {
                audioSrc.PlayOneShot(chime, volume);
                bubbleUntil = Time.time + 3f;
            }
            lastAskId = b.askId;
        }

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
            if (state == "follow" && b != null) ShowNote("화장실: " + b.reason);
            lastState = state;
        }
    }

    void ShowNote(string text)
    {
        noteText = text;
        noteUntil = Time.time + 4f;
    }

    // ---------------- 화면 ----------------
    void OnGUI()
    {
        CareLink.PyBath b = Bath;
        float w = 640f;
        float x = (Screen.width - w) / 2f;
        // 낙상 화면이 떠 있으면 그 아래에
        bool fallShown = link != null && link.Reply != null && link.Reply.fall != null &&
                         !string.IsNullOrEmpty(link.Reply.fall.state) && link.Reply.fall.state != "watch";
        float y = fallShown ? 300f : 140f;

        if (b != null && b.state == "door_wait")
        {
            Banner(new Rect(x, y, w, 90f), new Color(0.6f, 0.9f, 0.8f, 1f), Color.black, 20,
                "어르신이 화장실에 계세요. 문 앞에서 기다리는 중\n" +
                "<size=15>안부 묻기까지 " + Mathf.CeilToInt(b.remain) + "초 · 안은 보지 않고 소리만 들어요</size>");
        }
        else if (b != null && b.state == "check")
        {
            string heard = string.IsNullOrEmpty(b.heard) ? "대답을 듣는 중..." :
                "들은 말: \"" + b.heard + "\" -> " + b.heardClass + " (" + b.heardBy + ")";
            Banner(new Rect(x, y, w, 110f), new Color(1f, 0.8f, 0.1f, 1f), Color.black, 22,
                "\"" + b.ask + "\"   " + Mathf.CeilToInt(b.remain) + "초\n<size=15>" + heard + "</size>");
        }
        else if (b != null && b.state == "alert")
        {
            bool blink = Mathf.Repeat(Time.time, 0.8f) < 0.4f;
            Color old = GUI.color;
            GUI.color = new Color(1f, 0f, 0f, blink ? 0.35f : 0.15f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = old;
            Banner(new Rect(x, y, w, 150f), new Color(0.8f, 0f, 0f, 1f), Color.white, 30,
                "화장실 경보\n<size=17>" + b.reason + "\nX: 경보 해제</size>");
        }

        // 로봇 말풍선
        if (b != null && Time.time < bubbleUntil)
        {
            var s = new GUIStyle(GUI.skin.box) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
            GUI.Box(new Rect(x + w / 2f - 160f, y - 40f, 320f, 34f), "로봇: \"" + b.ask + "\"", s);
        }

        if (Time.time < noteUntil && noteText != "")
        {
            var s = new GUIStyle(GUI.skin.box) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
            GUI.Box(new Rect(x, Screen.height - 130f, w, 30f), noteText, s);
        }

        // 왼쪽 아래 도움말 (CareFall 도움말 바로 위)
        string zone = CareBathroom.Instance != null ? (ElderInZone ? "영역 안" : "영역 밖") : "영역 없음";
        string st = b != null ? b.state : "Python 연결 필요";
        var help = new GUIStyle(GUI.skin.box) { fontSize = 13, alignment = TextAnchor.UpperLeft };
        GUI.Box(new Rect(10, Screen.height - 86f, 560f, 26f),
            "화장실: " + st + " | " + zone + (link != null && link.BathTest ? " | 테스트 중" : "") + "   J 들어가기/나오기 테스트", help);
    }

    static void Banner(Rect r, Color bg, Color fg, int size, string text)
    {
        var style = new GUIStyle(GUI.skin.box) { fontSize = size, alignment = TextAnchor.MiddleCenter, wordWrap = true, richText = true };
        style.normal.textColor = fg;
        Color old = GUI.backgroundColor;
        GUI.backgroundColor = bg;
        GUI.Box(r, text, style);
        GUI.backgroundColor = old;
    }
}
