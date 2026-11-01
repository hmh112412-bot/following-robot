using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SeniorHealth;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Networking;

// 응급 상황이면 보호자 휴대폰으로 알림 보내기
//
//   보내는 때
//     - 혈압/혈당 판단이 DANGER (보호자 알림) 또는 EMERGENCY (119 단계)
//     - 낙상 경보 (넘어진 뒤 대답이 없거나 "살려줘")
//     - 화장실 경보
//   보내는 곳 (프로젝트 폴더의 GuardianAlert.txt 에 적힌 것만)
//     - 카카오톡 "나에게 보내기"  : guardian_setup.py 를 한 번 실행하면 자동으로 적힘
//     - ntfy 앱 푸시 (선택)       : ntfy_topic=주제이름
//   메시지: 무슨 일인지 + 지금 혈압/혈당 + 시각
//
//   F9 : 알림 테스트 (지금 혈압으로 테스트 메시지 보내기)
//
// GuardianAlert.txt 에는 카카오 열쇠(토큰)가 들어 있어서 GitHub 에 올리지 않는다 (.gitignore).
// Scene 에 따로 붙일 필요 없음. ▶ 하면 자동으로 생긴다.
public class GuardianNotifier : MonoBehaviour
{
    [Tooltip("같은 종류 알림을 다시 보내기까지 기다리는 시간 (현실 초)")]
    public float cooldownSeconds = 60f;

    RobotHealthMonitor monitor;
    SeniorVitals senior;
    CareLink link;

    readonly Dictionary<string, string> cfg = new Dictionary<string, string>();
    readonly Dictionary<string, float> lastSent = new Dictionary<string, float>();
    readonly List<string> history = new List<string>();
    string cfgPath;
    string lastFallState = "watch";
    string lastBathState = "";
    string status = "";

    bool KakaoOn => Has("kakao_rest_key") && Has("kakao_refresh_token");
    bool NtfyOn => Has("ntfy_topic");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoCreate()
    {
        if (FindFirstObjectByType<GuardianNotifier>() != null) return;
        new GameObject("GuardianNotifier").AddComponent<GuardianNotifier>();
    }

    void Start()
    {
        cfgPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "GuardianAlert.txt"));
        LoadConfig();

        monitor = FindFirstObjectByType<RobotHealthMonitor>();
        senior = FindFirstObjectByType<SeniorVitals>();
        link = FindFirstObjectByType<CareLink>();
        if (monitor != null)
        {
            monitor.onNotifyGuardian.AddListener(OnGuardian);
            monitor.onCallEmergency.AddListener(OnEmergency);
        }

        if (!KakaoOn && !NtfyOn)
        {
            status = "보호자 알림 꺼짐 (GuardianAlert.txt 없음: guardian_setup.py 실행)";
            Debug.LogWarning("[보호자 알림] " + status + "\n위치: " + cfgPath);
        }
        else
        {
            status = "보호자 알림 켜짐: " + (KakaoOn ? "카카오톡 " : "") + (NtfyOn ? "ntfy" : "");
            Debug.Log("[보호자 알림] " + status);
            if (KakaoOn) StartCoroutine(RefreshKakao(null));   // 첫 알림이 늦지 않게 미리 열쇠 갱신
        }
    }

    void OnDestroy()
    {
        if (monitor != null)
        {
            monitor.onNotifyGuardian.RemoveListener(OnGuardian);
            monitor.onCallEmergency.RemoveListener(OnEmergency);
        }
    }

    // ---------------- 언제 보내나 ----------------
    void OnGuardian(string text)
    {
        // EMERGENCY 이면 OnEmergency 가 한 번에 보낸다 (같은 내용 두 번 안 보내게)
        if (monitor != null && monitor.LastResult != null && monitor.LastResult.Level == HealthLevel.EMERGENCY) return;
        string msg = monitor != null && monitor.LastResult != null ? monitor.LastResult.message : text;
        Send("health", "⚠️ [주의] 어르신 건강 상태가 좋지 않아요", msg);
    }

    void OnEmergency(string text)
    {
        string msg = monitor != null && monitor.LastResult != null ? monitor.LastResult.message : text;
        Send("health", "🚨 [응급] 어르신 상태가 위험해요", msg + "\n(119 연락 단계)");
    }

    void Update()
    {
        WatchFall();
        WatchBath();

        var kb = Keyboard.current;
        if (kb != null && kb.f9Key.wasPressedThisFrame)
            Send("test", "🔔 [테스트] 돌봄 로봇 알림 테스트", "알림이 잘 오는지 확인하는 메시지예요.", true);
    }

    void WatchFall()
    {
        CareLink.PyFall f = link != null && link.Connected && link.Reply != null ? link.Reply.fall : null;
        string state = f != null && !string.IsNullOrEmpty(f.state) ? f.state : "watch";
        if (state == "alert" && lastFallState != "alert")
        {
            string detail = "어르신이 넘어진 뒤 괜찮다는 대답이 없어요.";
            if (!string.IsNullOrEmpty(f.reason)) detail += "\n이유: " + f.reason;
            if (!string.IsNullOrEmpty(f.heard)) detail += "\n들은 말: \"" + f.heard + "\"";
            Send("fall", "🚨 [응급] 어르신 낙상 감지", detail);
        }
        lastFallState = state;
    }

    void WatchBath()
    {
        CareLink.PyBath b = link != null && link.Connected && link.Reply != null ? link.Reply.bath : null;
        string state = b != null && !string.IsNullOrEmpty(b.state) ? b.state : "";
        if (state == "alert" && lastBathState != "alert")
        {
            string detail = "화장실에서 대답이 없거나 도움을 요청했어요.";
            if (!string.IsNullOrEmpty(b.reason)) detail += "\n이유: " + b.reason;
            Send("bath", "🚨 [응급] 화장실 안전 경보", detail);
        }
        lastBathState = state;
    }

    // ---------------- 메시지 만들기 ----------------
    public void Send(string kind, string title, string detail, bool ignoreCooldown = false)
    {
        if (!ignoreCooldown && lastSent.TryGetValue(kind, out float t) && Time.time - t < cooldownSeconds) return;
        lastSent[kind] = Time.time;

        string text = BuildText(title, detail);
        Debug.Log("[보호자 알림] 보냄\n" + text);
        AddHistory(title);

        if (!KakaoOn && !NtfyOn)
        {
            Debug.LogWarning("[보호자 알림] 보낼 곳이 없어요. 프로젝트 폴더에서 guardian_setup.py 를 실행하세요");
            return;
        }
        if (KakaoOn) StartCoroutine(SendKakao(text, false));
        if (NtfyOn) StartCoroutine(SendNtfy(text));
    }

    string BuildText(string title, string detail)
    {
        var sb = new StringBuilder();
        sb.AppendLine(title);
        sb.AppendLine();
        sb.AppendLine(detail);
        sb.AppendLine();
        if (senior != null)
        {
            int s = Mathf.RoundToInt(senior.Systolic), d = Mathf.RoundToInt(senior.Diastolic);
            sb.AppendLine($"혈압: {s}/{d} mmHg ({BpText(s, d)})");
            sb.AppendLine($"혈당: {Mathf.RoundToInt(senior.Glucose)} mg/dL");
        }
        if (monitor != null && monitor.LastResult != null && monitor.LastResult.assessment != null &&
            !string.IsNullOrEmpty(monitor.LastResult.assessment.bp_category))
            sb.AppendLine("최근 24시간 혈압 분류: " + monitor.LastResult.assessment.bp_category);
        if (SimClock.Instance != null) sb.AppendLine("시뮬레이션 시각: " + SimClock.Instance.TimeText);
        sb.Append("보낸 시각: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        return sb.ToString();
    }

    static string BpText(int s, int d)
    {
        if (s >= 180 || d >= 120) return "고혈압 위기";
        if (s >= 160 || d >= 100) return "고혈압 2기";
        if (s >= 140 || d >= 90) return "고혈압 1기";
        if (s < 90) return "저혈압";
        return "정상 범위";
    }

    // ---------------- 카카오톡 나에게 보내기 ----------------
    IEnumerator SendKakao(string text, bool retried)
    {
        string tpl = "{\"object_type\":\"text\",\"text\":" + Json(text) +
                     ",\"link\":{\"web_url\":\"https://www.kakao.com\",\"mobile_web_url\":\"https://www.kakao.com\"}," +
                     "\"button_title\":\"확인\"}";
        var form = new WWWForm();
        form.AddField("template_object", tpl);
        using (var req = UnityWebRequest.Post("https://kapi.kakao.com/v2/api/talk/memo/default/send", form))
        {
            req.SetRequestHeader("Authorization", "Bearer " + Get("kakao_access_token"));
            yield return req.SendWebRequest();

            if (req.responseCode == 200)
            {
                Debug.Log("[보호자 알림] 카카오톡 보냄");
                yield break;
            }
            if (req.responseCode == 401 && !retried)
            {
                bool ok = false;
                yield return RefreshKakao(r => ok = r);
                if (ok) yield return SendKakao(text, true);
                yield break;
            }
            Debug.LogError("[보호자 알림] 카카오톡 실패 (" + req.responseCode + "): " + req.downloadHandler.text);
        }
    }

    [Serializable] class TokenResponse { public string access_token; public string refresh_token; }

    // 열쇠(access token)는 몇 시간이면 끝나서 refresh token 으로 새로 받는다
    IEnumerator RefreshKakao(Action<bool> done)
    {
        var form = new WWWForm();
        form.AddField("grant_type", "refresh_token");
        form.AddField("client_id", Get("kakao_rest_key"));
        form.AddField("refresh_token", Get("kakao_refresh_token"));
        if (Has("kakao_client_secret")) form.AddField("client_secret", Get("kakao_client_secret"));
        using (var req = UnityWebRequest.Post("https://kauth.kakao.com/oauth/token", form))
        {
            yield return req.SendWebRequest();
            if (req.responseCode != 200)
            {
                Debug.LogError("[보호자 알림] 카카오 열쇠 갱신 실패 (" + req.responseCode + "): " + req.downloadHandler.text +
                               "\n guardian_setup.py 를 다시 실행하세요");
                done?.Invoke(false);
                yield break;
            }
            var tok = JsonUtility.FromJson<TokenResponse>(req.downloadHandler.text);
            if (!string.IsNullOrEmpty(tok.access_token)) cfg["kakao_access_token"] = tok.access_token;
            if (!string.IsNullOrEmpty(tok.refresh_token)) cfg["kakao_refresh_token"] = tok.refresh_token;
            SaveConfig();
            done?.Invoke(true);
        }
    }

    // ---------------- ntfy 앱 푸시 (선택) ----------------
    IEnumerator SendNtfy(string text)
    {
        string server = Has("ntfy_server") ? Get("ntfy_server").TrimEnd('/') : "https://ntfy.sh";
        using (var req = new UnityWebRequest(server + "/" + Get("ntfy_topic"), "POST"))
        {
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(text));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "text/plain; charset=utf-8");
            req.SetRequestHeader("Priority", "urgent");
            req.SetRequestHeader("Tags", "rotating_light");
            yield return req.SendWebRequest();
            if (req.result == UnityWebRequest.Result.Success) Debug.Log("[보호자 알림] ntfy 보냄");
            else Debug.LogError("[보호자 알림] ntfy 실패: " + req.error);
        }
    }

    // ---------------- 설정 파일 ----------------
    void LoadConfig()
    {
        cfg.Clear();
        if (!File.Exists(cfgPath)) return;
        foreach (string raw in File.ReadAllLines(cfgPath, Encoding.UTF8))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;
            int i = line.IndexOf('=');
            if (i <= 0) continue;
            cfg[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
        }
    }

    void SaveConfig()
    {
        try
        {
            var sb = new StringBuilder("# 돌봄 로봇 보호자 알림 설정 (GitHub 에 올리지 마세요)\n");
            foreach (var kv in cfg) sb.Append(kv.Key).Append('=').Append(kv.Value).Append('\n');
            File.WriteAllText(cfgPath, sb.ToString(), new UTF8Encoding(false));
        }
        catch (Exception e)
        {
            Debug.LogWarning("[보호자 알림] 설정 저장 실패: " + e.Message);
        }
    }

    bool Has(string key) => cfg.TryGetValue(key, out string v) && !string.IsNullOrEmpty(v);
    string Get(string key) => cfg.TryGetValue(key, out string v) ? v : "";

    static string Json(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': break;
                case '\t': sb.Append("\\t"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.Append('"').ToString();
    }

    // ---------------- 화면 표시 (왼쪽 아래) ----------------
    void AddHistory(string title)
    {
        history.Insert(0, DateTime.Now.ToString("HH:mm:ss") + "  " + title);
        if (history.Count > 3) history.RemoveAt(history.Count - 1);
    }

    void OnGUI()
    {
        var style = new GUIStyle(GUI.skin.box) { fontSize = 13, alignment = TextAnchor.UpperLeft, wordWrap = true };
        string text = status + "   (F9: 알림 테스트)";
        foreach (string h in history) text += "\n" + h;
        float h2 = 24 + 18 * history.Count;
        GUI.Box(new Rect(10, Screen.height - h2 - 10, 460, h2), text, style);
    }
}
