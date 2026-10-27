using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

// 로봇 눈의 깊이 영상 (RGB-D 카메라 흉내, Python 낙상 감지가 씀)
//
//   로봇 카메라 화면을 작은 격자(기본 80 x 60)로 나눠 칸마다 광선을 쏴서
//   "카메라 앞쪽으로 몇 m 떨어져 있나" 를 잰다. 아무것도 안 맞으면 0 (깊이 없음, Kinect 구멍과 같음)
//   Python 은 이 값과 카메라 위치로 관절을 3D 로 바꾸고 "바닥에서 몇 m" 로 낙상을 판단 (depth3d.py)
//
//   어르신은 콜라이더가 하나(서 있는 모양)뿐이라 넘어져도 모양이 안 바뀜
//   -> 잴 때만 뼈마다 캡슐 콜라이더를 잠깐 켜서 실제 자세가 보이게 함
//      (재고 나면 바로 끔 -> 걷기, 화장실 감지 같은 다른 물리에는 영향 없음)
//
// 재는 때: 사진은 "지난 프레임 화면" 이라, 깊이도 지난 프레임의 마지막 자세(CareElderPose 가 바닥에 맞춘 뒤)로
//          LateUpdate 에서 미리 재 둠 -> 사진과 깊이가 같은 순간
//
// 씬에 붙일 필요 없음: ▶ 하면 CareLink 가 있는 물체에 자동으로 붙음 (끄려면 sendDepth 체크 해제)
[DefaultExecutionOrder(200)]     // CareElderPose(100) 다음
public class CareDepth : MonoBehaviour
{
    [Header("깊이 영상")]
    public bool sendDepth = true;
    public int width = 80;          // 사진(640 x 480)과 같은 4:3
    public int height = 60;
    public float maxMeter = 8f;     // 이보다 멀면 0 (깊이 카메라가 재는 거리 한계)

    class Seg { public Transform a, b; public float ext, r; public CapsuleCollider col; }

    CareLink link;
    CareBrain brain;
    readonly List<Seg> segs = new List<Seg>();
    readonly HashSet<Collider> skip = new HashSet<Collider>();   // 로봇 자기 몸, 어르신의 원래 콜라이더
    readonly RaycastHit[] hits = new RaycastHit[16];
    byte[] ready;
    string readyMeta;
    int readyFrame = -100;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoAdd()
    {
        CareLink l = FindAnyObjectByType<CareLink>();
        if (l != null && l.GetComponent<CareDepth>() == null) l.gameObject.AddComponent<CareDepth>();
    }

    void Start()
    {
        link = GetComponent<CareLink>();
        brain = FindAnyObjectByType<CareBrain>();
        if (brain != null)
            foreach (Collider c in brain.GetComponentsInChildren<Collider>(true)) skip.Add(c);

        CareElder elder = FindAnyObjectByType<CareElder>();
        if (elder == null) return;
        foreach (Collider c in elder.GetComponentsInChildren<Collider>(true)) skip.Add(c);
        Animator anim = elder.GetComponentInChildren<Animator>();
        if (anim == null || !anim.isHuman)
        {
            Debug.LogWarning("[CareDepth] 어르신이 사람형(Humanoid) 모델이 아니라 원래 콜라이더 모양으로 깊이를 잼");
            skip.Clear();
            if (brain != null)
                foreach (Collider c in brain.GetComponentsInChildren<Collider>(true)) skip.Add(c);
            return;
        }

        // 뼈 캡슐: 어르신 아래가 아니라 따로 둠 (어르신 Rigidbody 의 일부가 되지 않게)
        var root = new GameObject("ElderDepthBody").transform;
        Transform B(HumanBodyBones b) => anim.GetBoneTransform(b);
        Transform chest = B(HumanBodyBones.Chest) != null ? B(HumanBodyBones.Chest) : B(HumanBodyBones.Spine);
        // (시작 뼈, 끝 뼈, 끝을 더 늘릴 길이 m, 두께 반지름 m)
        Add(root, B(HumanBodyBones.Hips), chest, 0f, 0.14f);
        Add(root, chest, B(HumanBodyBones.Neck), 0f, 0.15f);
        Add(root, B(HumanBodyBones.Neck), B(HumanBodyBones.Head), 0.12f, 0.10f);
        Add(root, B(HumanBodyBones.LeftUpperArm), B(HumanBodyBones.LeftLowerArm), 0f, 0.05f);
        Add(root, B(HumanBodyBones.RightUpperArm), B(HumanBodyBones.RightLowerArm), 0f, 0.05f);
        Add(root, B(HumanBodyBones.LeftLowerArm), B(HumanBodyBones.LeftHand), 0f, 0.045f);
        Add(root, B(HumanBodyBones.RightLowerArm), B(HumanBodyBones.RightHand), 0f, 0.045f);
        Add(root, B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.LeftLowerLeg), 0f, 0.08f);
        Add(root, B(HumanBodyBones.RightUpperLeg), B(HumanBodyBones.RightLowerLeg), 0f, 0.08f);
        Add(root, B(HumanBodyBones.LeftLowerLeg), B(HumanBodyBones.LeftFoot), 0f, 0.06f);
        Add(root, B(HumanBodyBones.RightLowerLeg), B(HumanBodyBones.RightFoot), 0f, 0.06f);
        Add(root, B(HumanBodyBones.LeftFoot), B(HumanBodyBones.LeftToes), 0.05f, 0.045f);
        Add(root, B(HumanBodyBones.RightFoot), B(HumanBodyBones.RightToes), 0.05f, 0.045f);
    }

    void Add(Transform root, Transform a, Transform b, float ext, float r)
    {
        if (a == null || b == null) return;
        var go = new GameObject("depth_" + a.name);
        go.transform.SetParent(root, false);
        var col = go.AddComponent<CapsuleCollider>();
        col.direction = 1;
        col.enabled = false;
        segs.Add(new Seg { a = a, b = b, ext = ext, r = r, col = col });
    }

    void Body(bool on)
    {
        float S = CareScale.S;
        foreach (Seg s in segs)
        {
            if (on)
            {
                Vector3 a = s.a.position, b = s.b.position;
                Vector3 d = b - a;
                float len = d.magnitude;
                if (len < 1e-4f) continue;
                d /= len;
                b += d * s.ext * S;
                len += s.ext * S;
                s.col.transform.SetPositionAndRotation((a + b) * 0.5f, Quaternion.FromToRotation(Vector3.up, d));
                s.col.radius = s.r * S;
                s.col.height = len + 2f * s.r * S;
            }
            s.col.enabled = on;
        }
    }

    // 가장 가까운 것 (로봇 자기 몸, 어르신 원래 콜라이더, 트리거는 건너뜀). 없으면 false
    bool Nearest(Ray ray, float dist, out Vector3 point)
    {
        int n = Physics.RaycastNonAlloc(ray, hits, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        point = Vector3.zero;
        for (int k = 0; k < n; k++)
        {
            if (skip.Contains(hits[k].collider) || hits[k].distance >= best) continue;
            best = hits[k].distance;
            point = hits[k].point;
        }
        return best < float.MaxValue;
    }

    void LateUpdate()
    {
        if (sendDepth && link != null && link.DepthDue) Measure(link.eye);
    }

    // 깊이 영상 (float16, 왼쪽 위부터 한 줄씩) + 정보(JSON). 끄면 null
    public byte[] Capture(Camera eye, out string meta)
    {
        meta = null;
        if (!sendDepth || eye == null || width <= 0 || height <= 0) return null;
        if (ready == null || Time.frameCount - readyFrame > 2) Measure(eye);     // 미리 못 쟀으면 지금
        meta = readyMeta;
        return ready;
    }

    void Measure(Camera eye)
    {
        if (eye == null || width <= 0 || height <= 0) return;
        float S = Mathf.Max(CareScale.S, 0.0001f);
        byte[] data = new byte[width * height * 2];     // 보내는 중인 것과 겹치지 않게 매번 새로

        Body(true);
        Physics.SyncTransforms();
        Transform cam = eye.transform;
        Vector3 pos = cam.position, fwd = cam.forward;
        float rayLen = maxMeter * 1.5f * S;     // 화면 가장자리는 비스듬하니 조금 더 길게
        int idx = 0;
        for (int j = 0; j < height; j++)
        {
            for (int i = 0; i < width; i++, idx += 2)
            {
                Ray ray = eye.ViewportPointToRay(new Vector3((i + 0.5f) / width, 1f - (j + 0.5f) / height, 0f));
                float z = 0f;
                if (Nearest(ray, rayLen, out Vector3 p))
                {
                    z = Vector3.Dot(p - pos, fwd) / S;
                    if (z > maxMeter) z = 0f;
                }
                ushort h = Mathf.FloatToHalf(z);
                data[idx] = (byte)(h & 0xff);
                data[idx + 1] = (byte)(h >> 8);
            }
        }

        Body(false);
        // 바닥 높이: 카메라 바로 아래로 광선 (로봇 몸은 건너뜀). 못 찾으면 로봇 발 높이
        // 뼈 캡슐을 끈 다음에 쏨 (어르신이 로봇 바로 앞에 있으면 어르신 몸을 바닥으로 잡았음)
        float footY = brain != null ? brain.transform.position.y : 0f;
        float floorY = footY;
        if (Nearest(new Ray(pos, Vector3.down), 10f * S, out Vector3 fp) && Mathf.Abs(fp.y - footY) < 0.2f * S)
            floorY = fp.y;     // 탁자 같은 것에 맞으면 로봇 발 높이

        Matrix4x4 R = Matrix4x4.Rotate(cam.rotation);
        var sb = new StringBuilder();
        sb.Append("{\"w\":").Append(width).Append(",\"h\":").Append(height);
        sb.Append(",\"floor\":").Append(F(floorY / S));
        sb.Append(",\"pos\":[").Append(F(pos.x / S)).Append(',').Append(F(pos.y / S)).Append(',').Append(F(pos.z / S)).Append(']');
        sb.Append(",\"rot\":[");
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                sb.Append(r + c == 0 ? "" : ",").Append(F(R[r, c]));
        sb.Append("]}");
        ready = data;
        readyMeta = sb.ToString();
        readyFrame = Time.frameCount;
    }

    static string F(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
}
