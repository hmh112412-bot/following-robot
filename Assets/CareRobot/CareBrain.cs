using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

// ============================================================
// 돌봄 로봇 머리 (민혁님 팀 환경용)
//
//   ▶ 하면 바로 어르신 자동 따라다니기 (G 로 켜기/끄기)
//   따라다니기          -> Python 딥러닝(얼굴 인식 + 사람 추적 + Re-ID)이 찾은 어르신을 따라감
//                          (Python 이 꺼져 있으면 위치 정보로 따라감)
//   약 시간(가상 시계)  -> 약통 + 물컵을 어르신께
//   음성 / 손짓 요청    -> Python 이 알아들은 요청 실행
//   화장실             -> 어르신이 화장실에 계시면 따라 들어가지 않고 문 앞에서 문을 등지고 대기
//                          (시간 재기와 안부 묻기는 Python bathroom_monitor.py + CareBathWatch)
//   길 찾기            -> NavMesh 로 벽과 가구를 피해 이동
//   크기               -> 집 단위가 커서 모든 거리/속도에 worldScale 을 곱함
//
// 키 (Game 화면 클릭 후)
//   1 약통  2 물컵  M 약 시간  G 따라가기  V 말하기  H 손짓 웹캠
//   E 얼굴 등록  K 학습 데이터  C 취소  R 처음 상태로
//   (어르신: W A S D 걷기, T 자동 산책)
// ============================================================
[SelectionBase]
[RequireComponent(typeof(NavMeshAgent))]
public class CareBrain : MonoBehaviour
{
    [Header("연결 (메뉴로 만들면 자동으로 채워짐)")]
    public CareLink link;
    public CarePicker picker;
    public Camera eye;
    public CareItem elder;
    public CareDataset dataset;

    [Header("크기 배율 (설치 메뉴가 자동 계산: 어르신 키 / 1.7)")]
    public float worldScale = 1f;
    public float floorY;

    [Header("시작할 때")]
    public bool followOnStart = true;      // ▶ 하면 바로 따라다니기
    public bool autoRegisterFace = true;   // Python 이 연결되면 어르신 얼굴 자동 등록

    [Header("이동 (사람 기준 m, 배율은 자동으로 곱함)")]
    public float speed = 1.4f;
    public float itemReach = 1.1f;
    public float elderStop = 1.1f;
    public float followDistance = 1.6f;
    public float backOffMargin = 0.5f;     // followDistance 보다 이만큼 더 가까우면 뒤로 물러남
    public float backOffSpeed = 0.6f;      // 물러나는 속도 (m/초)
    public float personHeight = 1.7f;

    [Header("고개 숙이기 (로봇 눈 카메라)")]
    public float maxTilt = 35f;            // 가장 많이 숙이는 각도 (도). 0 = 정면
    public float tiltSpeed = 60f;          // 숙이거나 드는 속도 (도/초)

    [Header("가상 시계 (실제 1초 = 가상 1분)")]
    public float startHour = 8.8f;
    public float simMinutesPerSecond = 1f;
    public float[] medicineHours = { 9f, 13f, 19f };

    [Header("확인용")]
    public string state = "IDLE";
    public string message = "";
    public bool followMode;
    public float simHour;

    NavMeshAgent agent;
    float S = 1f;
    float faceRegisterAt = -1f;
    bool navOk;
    Vector3 startPos;
    Quaternion startRot;

    readonly List<string> todo = new List<string>();
    string current = "";
    float stateTimer;
    int seenCount;
    bool deliverAfter;

    Vector3 lastTargetPoint;
    float lastSeenTime = -99f;
    Vector3 lastDest = new Vector3(9999, 0, 0);
    string followSource = "";
    int lastReplyCount = -1;
    int lastRequestId;
    string lastRequestText = "";

    float[] trackBox;                 // 따라가는 사람 네모 (마지막으로 받은 것)
    float trackBoxTime = -99f;
    float tiltBoxTime = -99f;
    float tilt, tiltTarget;
    Quaternion eyeBaseRot;
    bool eyeBaseSet;

    const int W = 640, H = 480;

    // ------------------------------------------------------------
    void Awake()
    {
        S = Mathf.Max(worldScale, 0.0001f);
        CareScale.S = S;
    }

    void Start()
    {
        agent = GetComponent<NavMeshAgent>();
        agent.enabled = false;

        if (elder == null)
            foreach (CareItem it in FindObjectsByType<CareItem>(FindObjectsSortMode.None))
                if (it.itemName == "elder") elder = it;

        float fy = floorY != 0f ? floorY : transform.position.y;
        navOk = CareNav.Bake(fy, transform.position, transform, elder != null ? elder.transform : null);
        if (navOk && NavMesh.SamplePosition(transform.position, out NavMeshHit hit, 3f * S, NavMesh.AllAreas))
        {
            transform.position = hit.position;
            agent.enabled = true;
            agent.speed = speed * S;
            agent.radius = CareNav.AgentRadius;
            agent.height = CareNav.AgentHeight;
            agent.baseOffset = 0f;
            agent.angularSpeed = 300f;
            agent.acceleration = 8f * S;
            agent.stoppingDistance = 0.15f * S;
            agent.autoBraking = true;
        }
        else
        {
            navOk = false;
            message = "길 찾기 지도를 만들 수 없어요. 로봇을 바닥 위로 옮겨 주세요";
            Debug.LogError("[CareBrain] " + message);
        }

        startPos = transform.position;
        startRot = transform.rotation;
        simHour = startHour;
        if (followOnStart) SetFollow(true);
    }

    // ------------------------------------------------------------
    void Update()
    {
        ReadKeys();
        ReadPythonRequest();
        UpdateClock();
        AutoFace();
        UpdateHeadTilt();

        if (dataset != null && dataset.Collecting)
        {
            Stop();
            state = "DATASET";
            return;
        }
        if (!navOk) return;

        stateTimer += Time.deltaTime;

        switch (state)
        {
            case "GO_ITEM": GoItem(); break;
            case "VERIFY": Verify(); break;
            case "GO_ELDER": GoElder(); break;
            default:
                state = "IDLE";
                if (followMode && BathHold) DoorWait();
                else if (followMode) Follow(); else Stop();
                break;
        }
    }

    void ReadKeys()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) StartFetch(new[] { "medicine" });
        if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) StartFetch(new[] { "cup" });
        if (kb.mKey.wasPressedThisFrame) StartFetch(new[] { "medicine", "cup" }, "약 드실 시간이에요");
        if (kb.gKey.wasPressedThisFrame) SetFollow(!followMode);
        if (kb.cKey.wasPressedThisFrame) Cancel("취소됨");
        if (kb.rKey.wasPressedThisFrame) ResetAll();
        if (kb.kKey.wasPressedThisFrame && dataset != null) dataset.StartCollect();
        if (link != null)
        {
            if (kb.eKey.wasPressedThisFrame)
            {
                link.RequestRegisterFace();
                message = "얼굴 등록 요청 (어르신이 로봇을 보고 있어야 해요)";
            }
            if (kb.vKey.wasPressedThisFrame)
            {
                link.RequestListen();
                message = "말하세요 (3초)";
            }
            if (kb.hKey.wasPressedThisFrame)
            {
                link.GestureOn = !link.GestureOn;
                message = link.GestureOn ? "손짓 웹캠 켜기 (한 손 = 따라와, 두 손 = 멈춤)" : "손짓 웹캠 끄기";
            }
        }
    }

    // Python(음성, 손짓)이 보낸 요청은 id 로 한 번만 실행
    void ReadPythonRequest()
    {
        if (link == null || !link.Connected || link.Reply == null) return;
        CareLink.PyRequest q = link.Reply.request;
        if (q == null || q.id == 0 || q.id == lastRequestId) return;
        lastRequestId = q.id;
        string who = string.IsNullOrEmpty(q.source) ? "python" : q.source;

        switch (q.type)
        {
            case "fetch":
                if (q.item == "medtime") StartFetch(new[] { "medicine", "cup" }, "(" + who + ") 약 드실 시간이에요");
                else if (q.item == "medicine" || q.item == "cup") StartFetch(new[] { q.item }, "(" + who + ") " + Kor(q.item) + " 가져올게요");
                break;
            case "follow": SetFollow(true); break;
            case "stop": Cancel("(" + who + ") 멈춤"); SetFollow(false); break;
            case "cancel": Cancel("(" + who + ") 취소"); break;
        }
        lastRequestText = who + ": " + q.type + (string.IsNullOrEmpty(q.item) ? "" : " " + q.item);
    }

    public void SetFollow(bool on)     // G 키, CareFall 자동 만들기(N 키)
    {
        followMode = on;
        message = on ? "어르신 따라다니기 시작" : "따라다니기 멈춤";
    }

    // ---------------- 가상 시계 ----------------
    void UpdateClock()
    {
        float prev = simHour;
        simHour += Time.deltaTime * simMinutesPerSecond / 60f;
        if (simHour >= 24f) simHour -= 24f;
        foreach (float h in medicineHours)
        {
            bool crossed = prev <= simHour ? (prev < h && h <= simHour) : (prev < h || h <= simHour);
            if (crossed)
                StartFetch(new[] { "medicine", "cup" }, ClockText(h) + " 약 드실 시간이에요");
        }
    }

    static string ClockText(float hour)
    {
        int hh = Mathf.FloorToInt(hour);
        int mm = Mathf.FloorToInt((hour - hh) * 60f);
        return hh.ToString("00") + ":" + mm.ToString("00");
    }

    string NextMedicine()
    {
        float best = 99f, bestH = -1f;
        foreach (float h in medicineHours)
        {
            float d = h - simHour;
            if (d <= 0f) d += 24f;
            if (d < best) { best = d; bestH = h; }
        }
        return bestH < 0f ? "-" : ClockText(bestH);
    }

    // Python 이 처음 연결되면 2초 뒤 어르신 얼굴 등록 (로봇이 어르신을 보고 시작함)
    void AutoFace()
    {
        if (!autoRegisterFace || link == null) return;
        if (faceRegisterAt < 0f && link.Connected) faceRegisterAt = Time.time + 2f;
        if (faceRegisterAt > 0f && Time.time >= faceRegisterAt)
        {
            link.RequestRegisterFace();
            message = "어르신 얼굴 자동 등록 요청 (E: 다시 등록)";
            autoRegisterFace = false;
        }
    }

    // ---------------- 심부름 ----------------
    public void StartFetch(string[] items, string why = "")
    {
        if (picker == null) return;
        todo.Clear();
        foreach (string s in items)
        {
            bool holding = false;
            foreach (CareItem h in picker.held) if (h.itemName == s) holding = true;
            if (!holding) todo.Add(s);
        }
        deliverAfter = true;
        message = why != "" ? why : "가져올 것: " + string.Join(", ", items);
        NextItem();
    }

    void NextItem()
    {
        if (todo.Count > 0)
        {
            current = todo[0];
            todo.RemoveAt(0);
            Go("GO_ITEM");
        }
        else if (deliverAfter && picker.held.Count > 0) Go("GO_ELDER");
        else Go("IDLE");
    }

    void Go(string s)
    {
        state = s;
        stateTimer = 0f;
        seenCount = 0;
        lastDest = new Vector3(9999, 0, 0);
        if (agent != null && agent.enabled) agent.isStopped = false;
    }

    void GoItem()
    {
        CareItem it = CareItem.FindNearest(current, transform.position);
        if (it == null) { message = Kor(current) + "이(가) 집에 없어요"; NextItem(); return; }
        float d = Flat(it.transform.position - transform.position).magnitude;
        if (d <= itemReach * S) { Go("VERIFY"); return; }
        MoveTo(CareNav.Nearest(it.transform.position));
        message = Kor(current) + " 가지러 가는 중 (" + (d / S).ToString("0.0") + "m)";
        if (Arrived() && stateTimer > 1f)
        {
            if (d <= (itemReach + 0.6f) * S) Go("VERIFY");
            else { message = Kor(current) + "에 손이 안 닿아요"; NextItem(); }
        }
        if (stateTimer > 60f) { message = Kor(current) + " 찾기 실패"; NextItem(); }
    }

    // 딥러닝으로 물건 확인 후 집기
    void Verify()
    {
        Stop();
        CareItem it = CareItem.FindNearest(current, transform.position);
        if (it == null) { NextItem(); return; }

        bool modelReady = link != null && link.Connected && link.Reply != null &&
                          link.Reply.status != null && link.Reply.status.items == "trained";
        if (modelReady)
        {
            CareLink.PyItem det = FindDetection(current);
            if (det != null)
            {
                float a = BoxAngle(det.box);
                Turn(a);
                if (Mathf.Abs(a) < 8f && NewReply()) seenCount++;
                message = "딥러닝으로 " + Kor(current) + " 확인 중 " + seenCount + "/3 (" + (det.conf * 100f).ToString("0") + "%)";
                if (seenCount >= 3) DoPick("(딥러닝 확인)");
            }
            else
            {
                TurnTowards(it.GetBounds().center);
                message = "딥러닝으로 " + Kor(current) + " 찾는 중...";
                if (stateTimer > 5f) DoPick("(딥러닝이 못 찾아 위치 정보로)");
            }
        }
        else
        {
            float a = TurnTowards(it.GetBounds().center);
            message = Kor(current) + " 앞 도착 (학습 모델 없음: 위치 정보 사용)";
            if (Mathf.Abs(a) < 10f || stateTimer > 3f) DoPick("");
        }
    }

    void DoPick(string note)
    {
        bool ok = picker.Pick(current);
        message = ok ? Kor(current) + " 집음 " + note : Kor(current) + " 집기 실패";
        NextItem();
    }

    void GoElder()
    {
        if (elder == null) { message = "어르신이 지정되지 않았어요"; Go("IDLE"); return; }
        if (BathHold)
        {
            DoorWait();
            message = "어르신이 화장실에 계세요. 나오시면 전해 드릴게요 (" + picker.HeldNames + ")";
            stateTimer = 0f;
            return;
        }
        Vector3 c = elder.GetBounds().center;
        float d = Flat(c - transform.position).magnitude;
        if (d <= elderStop * S || (Arrived() && stateTimer > 1f && d <= (elderStop + 1.0f) * S))
        {
            Stop();
            TurnTowards(c);
            picker.DropAll();
            message = "전달 완료! 약 드세요";
            deliverAfter = false;
            Go("IDLE");
            return;
        }
        MoveTo(CareNav.Nearest(c));
        message = "어르신께 가는 중 (" + (d / S).ToString("0.0") + "m) 들고 있는 것: " + picker.HeldNames;
        if (stateTimer > 60f) { message = "어르신께 갈 수 없어요"; Go("IDLE"); }
    }

    // ---------------- 따라가기 ----------------
    void Follow()
    {
        bool pythonOn = link != null && link.Connected && link.Reply != null;
        if (pythonOn)
        {
            CareLink.PyTarget t = link.Reply.target;
            if (t != null && t.found && t.box != null && t.box.Length == 4 && NewReply())
            {
                trackBox = t.box;
                trackBoxTime = Time.time;
                Vector3 p = GroundPointFromBox(t.box);
                // 사진 한 장으로 잰 거리는 흔들리기 쉬워서 부드럽게 + 터무니없는 값은 버림
                Vector3 truth = elder != null ? elder.GetBounds().center : p;
                if (elder != null && Flat(p - truth).magnitude > 2.0f * S)
                {
                    lastTargetPoint = truth;          // 딥러닝이 어르신을 봤지만 거리 계산이 틀림 -> 실제 위치로
                    followSource = "딥러닝 " + t.by + " 확인 + 위치 보정";
                }
                else
                {
                    lastTargetPoint = Time.time - lastSeenTime < 1f ? Vector3.Lerp(lastTargetPoint, p, 0.5f) : p;
                    followSource = "딥러닝 " + t.by;
                }
                lastSeenTime = Time.time;
            }
            // 딥러닝이 잠깐 놓치면 어르신이 마지막으로 간 쪽으로 몸을 돌려 다시 찾게 함
            if (Time.time - lastSeenTime > 2f && elder != null)
            {
                TurnTowards(elder.GetBounds().center);
                if (Time.time - lastSeenTime > 4f)
                {
                    // 오래 못 찾으면(벽 뒤 등) 위치 정보로 가까이 간 뒤 다시 눈으로 찾기
                    lastTargetPoint = elder.GetBounds().center;
                    lastSeenTime = Time.time - 1f;
                    followSource = "위치 정보 (눈으로 못 찾음)";
                }
            }
        }
        else if (elder != null)
        {
            lastTargetPoint = elder.GetBounds().center;
            lastSeenTime = Time.time;
            followSource = "위치 정보";
        }

        if (Time.time - lastSeenTime > 6f)
        {
            Stop();
            transform.Rotate(0f, 40f * Time.deltaTime, 0f);
            message = "어르신을 찾는 중... [" + followSource + "]";
            return;
        }

        Vector3 to = Flat(lastTargetPoint - transform.position);
        float dist = to.magnitude;
        if (dist > (followDistance + 0.3f) * S)
        {
            MoveTo(CareNav.Nearest(lastTargetPoint - to.normalized * followDistance * S));
            message = "따라가는 중 " + (dist / S).ToString("0.0") + "m [" + followSource + "]";
        }
        else
        {
            Stop();
            Vector3 face = elder != null ? elder.GetBounds().center : lastTargetPoint;
            TurnTowards(face);
            // 너무 가까우면 어르신을 본 채로 뒤로 물러남 (넘어지면 화면 아래로 벗어나 낙상을 못 봄)
            // 가까우면 사람 네모가 화면 위아래로 잘려 사진으로 잰 거리가 틀리므로 실제 위치로 잼
            Vector3 away = Flat(transform.position - face);
            if (away.magnitude < (followDistance - backOffMargin) * S && agent != null && agent.enabled)
            {
                agent.Move(away.normalized * backOffSpeed * S * Time.deltaTime);
                message = "뒤로 물러나는 중 " + (away.magnitude / S).ToString("0.0") + "m [" + followSource + "]";
            }
            else
                message = "곁에서 대기 " + (dist / S).ToString("0.0") + "m [" + followSource + "]";
        }
    }

    // ---------------- 고개 숙이기 ----------------
    // 카메라가 정면(바닥에서 약 1m 높이, 세로 화각 60도)만 보면 바닥은 1.8m 보다 먼 곳만 보임
    // -> 어르신이 로봇 앞 1~1.5m 에 쓰러지면 몸이 화면 아래로 잘려 낙상을 못 봄 (fall_logs 기록에서 확인)
    // 따라가는 사람이 화면 아래쪽으로 내려가면 고개를 숙이고, 다시 일어서서 머리가 잘리면 고개를 듦
    // 서 있을 때는 정면 그대로 (얼굴 인식용). 따라가기가 아니면 정면으로 돌아옴
    void UpdateHeadTilt()
    {
        if (eye == null) return;
        if (!eyeBaseSet)
        {
            eyeBaseRot = eye.transform.localRotation;
            eyeBaseSet = true;
        }
        bool tracking = followMode && state == "IDLE" && !(dataset != null && dataset.Collecting) &&
                        trackBox != null && Time.time - trackBoxTime < 2f;
        if (!tracking)
            tiltTarget = 0f;
        else if (trackBoxTime != tiltBoxTime)       // 새 사진의 네모가 왔을 때만 (같은 네모로 여러 번 움직이지 않게)
        {
            tiltBoxTime = trackBoxTime;
            float y1 = trackBox[1], y2 = trackBox[3];
            bool topCut = y1 <= 4f, bottomCut = y2 >= H - 4f;
            float err;                               // 화면 세로 길이 기준, + 면 숙여야 함
            if (topCut && bottomCut) err = 0f;       // 너무 가까움 (위아래 다 잘림): 그대로
            else if (bottomCut) err = y1 > H * 0.25f ? 0.25f : 0f;   // 몸이 낮은데 아래가 잘림 -> 숙임. 서 있으면 발만 잘린 것
            else if (topCut) err = -0.25f;           // 머리가 잘림 -> 듦
            else err = ((y1 + y2) * 0.5f - H * 0.5f) / H;            // 사람 가운데를 화면 가운데로
            if (Mathf.Abs(err) > 0.08f)
                tiltTarget = Mathf.Clamp(tiltTarget + 0.4f * err * eye.fieldOfView, 0f, maxTilt);
        }
        tilt = Mathf.MoveTowards(tilt, tiltTarget, tiltSpeed * Time.deltaTime);
        eye.transform.localRotation = eyeBaseRot * Quaternion.Euler(tilt, 0f, 0f);
    }

    // ---------------- 화장실 문 앞 대기 ----------------
    // 어르신이 화장실 영역 안이거나 Python 이 화장실 대기 중이면 따라 들어가지 않음
    bool BathHold
    {
        get
        {
            CareBathroom zone = CareBathroom.Instance;
            if (zone != null && elder != null && zone.Contains(elder.GetBounds().center)) return true;
            CareLink.PyBath b = link != null && link.Connected && link.Reply != null ? link.Reply.bath : null;
            return b != null && (b.state == "door_wait" || b.state == "check" || b.state == "alert");
        }
    }

    void DoorWait()
    {
        CareBathroom zone = CareBathroom.Instance;
        if (zone == null)
        {
            Stop();
            message = "화장실 대기 (영역이 없어 제자리에서)";
            return;
        }
        Vector3 p = CareNav.Nearest(zone.DoorPoint);
        float d = Flat(p - transform.position).magnitude;
        if (d > 0.35f * S && !(Arrived() && d < 1.0f * S && (lastDest - p).sqrMagnitude < 0.09f * S * S))
        {
            MoveTo(p);
            message = "화장실 문 앞으로 가는 중 " + (d / S).ToString("0.0") + "m";
        }
        else
        {
            Stop();
            TurnTowards(zone.LookAwayPoint);       // 화장실 안을 보지 않게 문을 등짐
            message = "화장실 문 앞에서 대기 (문을 등지고 소리만 들어요)";
        }
    }

    // 사람 네모 -> 바닥 위 실제 위치
    Vector3 GroundPointFromBox(float[] box)
    {
        float cx = (box[0] + box[2]) / 2f;
        float y2 = box[3];
        float focal = (H / 2f) / Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad);
        if (y2 < H - 4f)
        {
            Ray ray = eye.ViewportPointToRay(new Vector3(cx / W, 1f - y2 / H, 0f));
            if (ray.direction.y < -0.01f)
            {
                float t = (transform.position.y - ray.origin.y) / ray.direction.y;
                if (t > 0f && t < 15f * S) return ray.origin + ray.direction * t;
            }
        }
        float boxH = Mathf.Max(box[3] - box[1], 1f);
        float dist = Mathf.Clamp(personHeight * S * focal / boxH, 0.5f * S, 10f * S);
        float angle = Mathf.Atan((cx - W / 2f) / focal) * Mathf.Rad2Deg;
        Vector3 fwd = Flat(eye.transform.forward).normalized;
        return eye.transform.position + Quaternion.Euler(0f, angle, 0f) * fwd * dist;
    }

    // ---------------- 작은 도구들 ----------------
    CareLink.PyItem FindDetection(string name)
    {
        if (link.Reply.items == null) return null;
        CareLink.PyItem best = null;
        foreach (CareLink.PyItem d in link.Reply.items)
            if (d.name == name && d.box != null && d.box.Length == 4 && (best == null || d.conf > best.conf)) best = d;
        return best;
    }

    float BoxAngle(float[] box)
    {
        float focal = (H / 2f) / Mathf.Tan(eye.fieldOfView * 0.5f * Mathf.Deg2Rad);
        return Mathf.Atan(((box[0] + box[2]) / 2f - W / 2f) / focal) * Mathf.Rad2Deg;
    }

    bool NewReply()
    {
        if (link == null || link.ReplyCount == lastReplyCount) return false;
        lastReplyCount = link.ReplyCount;
        return true;
    }

    void MoveTo(Vector3 dest)
    {
        agent.isStopped = false;
        if ((dest - lastDest).sqrMagnitude > 0.09f * S * S)
        {
            agent.SetDestination(dest);
            lastDest = dest;
        }
    }

    bool Arrived() => !agent.pathPending && agent.remainingDistance <= agent.stoppingDistance + 0.1f * S;

    void Stop()
    {
        if (agent != null && agent.enabled) agent.isStopped = true;
    }

    float TurnTowards(Vector3 p)
    {
        Vector3 to = Flat(p - transform.position);
        if (to.sqrMagnitude < 0.0001f) return 0f;
        float a = Vector3.SignedAngle(transform.forward, to, Vector3.up);
        Turn(a);
        return a;
    }

    void Turn(float angle)
    {
        transform.Rotate(0f, Mathf.Clamp(angle, -180f * Time.deltaTime, 180f * Time.deltaTime), 0f);
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    static string Kor(string name)
    {
        switch (name)
        {
            case "medicine": return "약통";
            case "cup": return "물컵";
            default: return name;
        }
    }

    void Cancel(string why)
    {
        todo.Clear();
        current = "";
        deliverAfter = false;
        if (agent != null && agent.enabled) agent.ResetPath();
        Go("IDLE");
        message = why;
    }

    void ResetAll()
    {
        Cancel("처음 상태로");
        if (picker != null) picker.ReturnAll();
        if (agent != null && agent.enabled) agent.Warp(startPos);
        transform.rotation = startRot;
        simHour = startHour;
    }

    // ---------------- 화면 표시 ----------------
    void OnGUI()
    {
        var style = new GUIStyle(GUI.skin.box) { fontSize = 15, alignment = TextAnchor.UpperLeft };
        bool py = link != null && link.Connected && link.Reply != null && link.Reply.status != null;
        string pyText = py
            ? "Python ON | items: " + link.Reply.status.items + " | face: " + link.Reply.status.face +
              " | " + link.Reply.status.voice + " | " + link.Reply.status.gesture
            : "Python OFF (Unity only)";
        string req = lastRequestText == "" ? "" : "   (" + lastRequestText + ")";

        string text =
            "[CARE ROBOT] " + state + "   time " + ClockText(simHour) + "   next medicine " + NextMedicine() + "\n" +
            message + req + "\n" +
            "holding: " + (picker != null ? picker.HeldNames : "-") + "   follow: " + (followMode ? "ON" : "OFF") + "\n" +
            pyText + "\n" +
            "1 medicine  2 cup  M med time  G follow  V speak  H hand  E face  K dataset  C cancel  R reset  O view\n" +
            "elder: WASD walk  T auto-walk on/off";
        if (dataset != null && dataset.Collecting) text += "\nDATASET " + dataset.Progress;
        GUI.Box(new Rect(10, 10, 760, dataset != null && dataset.Collecting ? 136 : 118), text, style);

        DrawEye();
        if (link != null && link.CamVisible && link.CamTexture != null)
            GUI.DrawTexture(new Rect(Screen.width - 250, 10, 240, 180), link.CamTexture);
    }

    // 오른쪽 아래: 로봇 눈 + 딥러닝이 찾은 네모
    void DrawEye()
    {
        if (link == null || link.EyeTexture == null) return;
        float w = 400f, h = 300f;
        Rect r = new Rect(Screen.width - w - 10f, Screen.height - h - 10f, w, h);
        GUI.DrawTexture(r, link.EyeTexture);
        if (link.Reply == null || !link.Connected) return;
        float sx = w / W, sy = h / H;

        if (link.Reply.items != null)
            foreach (CareLink.PyItem d in link.Reply.items)
                DrawBox(r, d.box, sx, sy, Color.green, d.name + " " + (d.conf * 100f).ToString("0") + "%");
        if (link.Reply.persons != null)
            foreach (CareLink.PyPerson p in link.Reply.persons)
                DrawBox(r, p.box, sx, sy, p.elder ? Color.red : Color.yellow,
                        "id " + p.id + (p.elder ? " ELDER " + p.sim.ToString("0.00") : ""));
        CareLink.PyTarget t = link.Reply.target;
        if (t != null && t.found) DrawBox(r, t.box, sx, sy, Color.cyan, "TARGET (" + t.by + ")");
    }

    static void DrawBox(Rect area, float[] b, float sx, float sy, Color c, string label)
    {
        if (b == null || b.Length != 4) return;
        Rect box = new Rect(area.x + b[0] * sx, area.y + b[1] * sy, (b[2] - b[0]) * sx, (b[3] - b[1]) * sy);
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(new Rect(box.x, box.y, box.width, 2), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(box.x, box.yMax - 2, box.width, 2), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(box.x, box.y, 2, box.height), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(box.xMax - 2, box.y, 2, box.height), Texture2D.whiteTexture);
        GUI.Label(new Rect(box.x, box.y - 18, 220, 18), label);
        GUI.color = old;
    }
}
