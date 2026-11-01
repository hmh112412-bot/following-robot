using System;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

// 로봇 눈(카메라) 사진을 Python 딥러닝 쪽으로 보내고, 인식 결과를 받아 온다.
//
// 보내기: [정보 크기 4바이트] + [정보(JSON)] + [사진 크기 4바이트] + [사진(JPG)]
//         + 깊이를 켰으면 [깊이 크기 4바이트] + [깊이(float16, CareDepth)]  (정보에 "depth" 가 있을 때만)
// 받기  : [답 크기 4바이트] + [답(JSON)]
//
// Python 이 없어도 Unity 는 그대로 돌아감 (그때는 Unity 가 아는 위치 정보로 움직임)
public class CareLink : MonoBehaviour
{
    [Header("로봇 눈 카메라")]
    public Camera eye;

    [Header("Python 연결")]
    public string host = "127.0.0.1";
    public int port = 5005;

    [Header("사진")]
    public int width = 640;
    public int height = 480;
    public float sendInterval = 0.1f;
    public int jpgQuality = 75;

    // ---------------- Python 답의 모양 ----------------
    [Serializable] public class PyItem { public string name; public float[] box; public float conf; }
    [Serializable] public class PyPerson { public int id; public float[] box; public bool elder; public float sim; }
    [Serializable] public class PyTarget { public bool found; public float[] box; public int id; public string by; }
    [Serializable] public class PyStatus { public string items; public string face; public string person; public string voice; public string gesture; public string fall; public string bath; }
    [Serializable] public class PyRequest { public int id; public string type; public string item; public string source; }
    [Serializable]
    public class PyFall         // 낙상 대응 (Python fall_monitor.py)
    {
        public string state;    // watch / countdown / alert
        public float remain;    // 카운트 남은 초
        public int eventId;
        public string reason;
        public string heard;    // 들은 대답
        public string heardClass;
        public string heardBy;
        public string posture;  // 지금 자세 (upright / mid / low + 몸통 기울기)
        public string note;
    }
    [Serializable]
    public class PyBath         // 화장실 안전 대기 (Python bathroom_monitor.py)
    {
        public string state;    // follow / door_wait / check / alert
        public float remain;    // 묻기까지 또는 대답 기다림 남은 초
        public int askId;       // 물을 때마다 1 증가
        public string ask;      // 묻는 말
        public string reason;
        public string heard;    // 들은 대답
        public string heardClass;
        public string heardBy;
    }
    [Serializable]
    public class PyReply
    {
        public PyItem[] items;
        public PyPerson[] persons;
        public PyTarget target;
        public PyStatus status;
        public PyRequest request;   // 음성, 손짓 요청 (없으면 비어 있음)
        public string cam;          // 손짓 웹캠 작은 사진 (JPG 를 글자로 바꾼 것)
        public PyFall fall;         // 낙상 대응 상태
        public PyBath bath;         // 화장실 안전 대기 상태
    }

    // ---------------- 다른 스크립트가 읽는 값 ----------------
    public Texture EyeTexture => rt;
    public Texture2D CamTexture { get; private set; }
    public bool CamVisible { get; private set; }
    public PyReply Reply { get; private set; }
    public int ReplyCount { get; private set; }
    public bool Connected => Time.time - lastReplyTime < 1.0f;

    // Unity 키로 Python 조종
    public void RequestRegisterFace() { registerCount++; }   // E
    public void RequestListen() { listenCount++; }           // V
    public bool GestureOn { get; set; }                       // H
    public void SimulateReply(string text) { sayText = text ?? ""; sayCount++; }   // 7 8 9 (말한 것처럼)
    public void RequestFallTest() { fallTestCount++; }        // B
    public void RequestFallReset() { fallResetCount++; }      // X (화장실 경보도 함께 해제)
    public bool InBath { get; set; }                          // 어르신이 화장실 영역 안 (CareBathWatch 가 채움)
    public bool BathTest { get; set; }                        // J (위치와 상관없이 화장실에 들어간 것처럼)

    RenderTexture rt;
    Texture2D tex;
    float timer;
    float lastReplyTime = -99f;
    int registerCount, listenCount;
    int sayCount, fallTestCount, fallResetCount;
    string sayText = "";
    int seenNetCount;

    Thread netThread;
    volatile bool running;
    volatile int netReplyCount;
    string netReply = "";
    TcpClient client;
    NetworkStream stream;
    bool warned;
    byte[] pendingJpg, pendingInfo, pendingDepth;
    CareDepth depth;
    CareFall fallTest;

    // CareDepth 가 LateUpdate 에서 물음: 다음 Update 에 사진을 보낼 차례인가 (그때 깊이를 미리 재 둠)
    public bool DepthDue
    {
        get
        {
            lock (lockObj) { if (pendingJpg != null) return false; }
            return eye != null && timer + Time.deltaTime >= sendInterval;
        }
    }
    readonly object lockObj = new object();

    void Start()
    {
        rt = new RenderTexture(width, height, 24);
        if (eye != null)
        {
            eye.rect = new Rect(0, 0, 1, 1);
            eye.targetTexture = rt;
        }
        tex = new Texture2D(width, height, TextureFormat.RGB24, false);
        GestureOn = false;

        running = true;
        netThread = new Thread(NetLoop) { IsBackground = true };
        netThread.Start();
    }

    void Update()
    {
        // 새 답 읽기 (JSON 해석은 메인 스레드에서)
        if (netReplyCount != seenNetCount)
        {
            seenNetCount = netReplyCount;
            string json;
            lock (lockObj) json = netReply;
            try
            {
                PyReply r = JsonUtility.FromJson<PyReply>(json);
                if (r != null)
                {
                    Reply = r;
                    ReplyCount++;
                    lastReplyTime = Time.time;
                    ReadCam(r.cam);
                }
            }
            catch (Exception) { }
        }
        if (!Connected) CamVisible = false;

        timer += Time.deltaTime;
        if (timer < sendInterval || eye == null) return;
        timer = 0f;

        lock (lockObj)
        {
            if (pendingJpg != null) return;
        }

        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        byte[] jpg = tex.EncodeToJPG(jpgQuality);
        if (jpg == null || jpg.Length == 0) return;   // 빈 사진은 보내지 않음

        // 깊이 영상 (낙상 감지가 바닥에서 몇 m 인지 볼 때 씀)
        if (depth == null) depth = GetComponent<CareDepth>();
        if (fallTest == null) fallTest = FindAnyObjectByType<CareFall>();
        string depthInfo = null;
        byte[] depthBytes = depth != null && depth.isActiveAndEnabled ? depth.Capture(eye, out depthInfo) : null;

        string info = "{\"width\":" + width + ",\"height\":" + height +
                      ",\"vfov\":" + eye.fieldOfView.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                      ",\"register\":" + registerCount +
                      ",\"listen\":" + listenCount +
                      ",\"sayId\":" + sayCount +
                      ",\"say\":\"" + sayText.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"" +
                      ",\"fallTest\":" + fallTestCount +
                      ",\"fallReset\":" + fallResetCount +
                      ",\"inBath\":" + (InBath ? "true" : "false") +
                      ",\"bathTest\":" + (BathTest ? "true" : "false") +
                      ",\"gesture\":" + (GestureOn ? "true" : "false") +
                      ",\"elderPose\":\"" + (fallTest != null ? fallTest.PoseName : "") + "\"" +
                      ",\"elderMotion\":\"" + (fallTest != null ? fallTest.MotionName : "") + "\"" +
                      (depthBytes != null ? ",\"depth\":" + depthInfo : "") + "}";

        lock (lockObj)
        {
            pendingJpg = jpg;
            pendingInfo = Encoding.UTF8.GetBytes(info);
            pendingDepth = depthBytes;
        }
    }

    void ReadCam(string b64)
    {
        CamVisible = false;
        if (string.IsNullOrEmpty(b64)) return;
        try
        {
            byte[] bytes = Convert.FromBase64String(b64);
            if (CamTexture == null) CamTexture = new Texture2D(2, 2);
            CamTexture.LoadImage(bytes);
            CamVisible = true;
        }
        catch (Exception) { }
    }

    // ---------------- 통신 담당 일꾼 ----------------
    void NetLoop()
    {
        while (running)
        {
            try
            {
                if (client == null)
                {
                    client = new TcpClient(host, port);
                    stream = client.GetStream();
                    warned = false;
                    Debug.Log("[CareLink] Python 연결 성공");
                }

                byte[] jpg, info, dep;
                lock (lockObj) { jpg = pendingJpg; info = pendingInfo; dep = pendingDepth; }
                if (jpg == null) { Thread.Sleep(5); continue; }

                WriteBlock(info);
                WriteBlock(jpg);
                if (dep != null) WriteBlock(dep);
                string reply = Encoding.UTF8.GetString(ReadBlock());

                lock (lockObj)
                {
                    netReply = reply;
                    pendingJpg = null;
                    pendingInfo = null;
                    pendingDepth = null;
                }
                netReplyCount++;
            }
            catch (Exception)
            {
                if (!warned)
                {
                    Debug.Log("[CareLink] Python 이 아직 없어요. Unity 혼자 동작합니다 (Python 이 켜지면 자동 연결)");
                    warned = true;
                }
                CloseConnection();
                lock (lockObj) { pendingJpg = null; pendingInfo = null; pendingDepth = null; }
                Thread.Sleep(1000);
            }
        }
    }

    void WriteBlock(byte[] data)
    {
        byte[] len = BitConverter.GetBytes(data.Length);
        if (BitConverter.IsLittleEndian) Array.Reverse(len);
        stream.Write(len, 0, 4);
        stream.Write(data, 0, data.Length);
    }

    byte[] ReadBlock()
    {
        byte[] lenBuf = ReadExact(4);
        if (BitConverter.IsLittleEndian) Array.Reverse(lenBuf);
        return ReadExact(BitConverter.ToInt32(lenBuf, 0));
    }

    byte[] ReadExact(int n)
    {
        byte[] buf = new byte[n];
        int got = 0;
        while (got < n)
        {
            int r = stream.Read(buf, got, n - got);
            if (r <= 0) throw new Exception("연결 끊김");
            got += r;
        }
        return buf;
    }

    void CloseConnection()
    {
        try { stream?.Close(); } catch { }
        try { client?.Close(); } catch { }
        stream = null;
        client = null;
    }

    void OnDestroy()
    {
        running = false;
        CloseConnection();
        if (eye != null) eye.targetTexture = null;
        if (rt != null) rt.Release();
    }
}
