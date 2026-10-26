using UnityEngine;

// 어르신 몸 자세 덧입히기 (걷기/서기 애니메이션 위에 관절을 조금씩 더 돌림)
//
//   평소     : 허리가 굽은 자세 (등 앞으로 숙임 + 고개는 들어 앞을 봄 + 무릎 살짝 굽힘)
//   낙상 등  : CareFall 이 아래 값들을 매 프레임 바꿔서 넘어지기/눕기 동작을 만듦
//
// 사람형(Humanoid) 모델만 됨. ▶ 하면 어르신(CareElder)에 자동으로 붙음
[DefaultExecutionOrder(100)]
public class CareElderPose : MonoBehaviour
{
    [Header("평소 허리 굽음 (도)")]
    [Range(0f, 45f)] public float stoop = 22f;      // 등 숙임 (허리 + 가슴에 나눠서)
    [Range(0f, 40f)] public float lookUp = 18f;     // 고개 들기 (얼굴이 앞을 보도록)
    [Range(0f, 25f)] public float kneeBend = 10f;
    [Range(0f, 25f)] public float armForward = 8f;

    // CareFall 이 바꾸는 값 (0 이면 평소 자세)
    [HideInInspector] public float extraSpine;      // 등 더 숙이기
    [HideInInspector] public float hipFlex;         // 허벅지 앞으로
    [HideInInspector] public float knee;            // 무릎 굽히기 (평소 값에 더함)
    [HideInInspector] public float armOut;          // 넘어지는 쪽 팔 벌려 짚기
    [HideInInspector] public float armReach;        // 두 팔 앞으로 뻗기
    [HideInInspector] public float head;            // 고개 (+ 숙임, - 듦)
    [HideInInspector] public float side = 1f;       // +1 왼쪽으로, -1 오른쪽으로 넘어짐
    [HideInInspector] public bool keepOnFloor;      // 몸에서 가장 낮은 곳을 바닥에 맞춤
    [HideInInspector] public float floorY;

    Animator anim;
    Transform hips, spine, chest, upperChest, neck, headBone;
    Transform lThigh, rThigh, lShin, rShin, lArm, rArm, lFore, rFore;
    Transform[] lowPoints;

    public bool Ok => anim != null && hips != null && spine != null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoAdd()
    {
        foreach (CareElder e in FindObjectsByType<CareElder>(FindObjectsSortMode.None))
            if (e.GetComponent<CareElderPose>() == null) e.gameObject.AddComponent<CareElderPose>();
    }

    void Start()
    {
        anim = GetComponentInChildren<Animator>();
        if (anim == null || !anim.isHuman)
        {
            Debug.LogWarning("[CareElderPose] 사람형(Humanoid) 모델이 아니라서 허리 굽음/넘어지기 동작을 못 씀");
            anim = null;
            return;
        }
        hips = B(HumanBodyBones.Hips);
        spine = B(HumanBodyBones.Spine);
        chest = B(HumanBodyBones.Chest);
        upperChest = B(HumanBodyBones.UpperChest);
        neck = B(HumanBodyBones.Neck);
        headBone = B(HumanBodyBones.Head);
        lThigh = B(HumanBodyBones.LeftUpperLeg); rThigh = B(HumanBodyBones.RightUpperLeg);
        lShin = B(HumanBodyBones.LeftLowerLeg); rShin = B(HumanBodyBones.RightLowerLeg);
        lArm = B(HumanBodyBones.LeftUpperArm); rArm = B(HumanBodyBones.RightUpperArm);
        lFore = B(HumanBodyBones.LeftLowerArm); rFore = B(HumanBodyBones.RightLowerArm);
        lowPoints = new[]
        {
            B(HumanBodyBones.LeftFoot), B(HumanBodyBones.RightFoot), B(HumanBodyBones.LeftToes), B(HumanBodyBones.RightToes),
            lShin, rShin, hips, spine, chest, headBone, B(HumanBodyBones.LeftHand), B(HumanBodyBones.RightHand), lFore, rFore,
        };
    }

    Transform B(HumanBodyBones b) => anim.GetBoneTransform(b);

    static void Turn(Transform t, Vector3 axis, float deg)
    {
        if (t != null && Mathf.Abs(deg) > 0.01f) t.rotation = Quaternion.AngleAxis(deg, axis) * t.rotation;
    }

    // 애니메이션이 관절을 정한 다음에 덧입힘
    void LateUpdate()
    {
        if (!Ok) return;
        Vector3 R = transform.right, F = transform.forward;

        // 등 숙이기: 허리, 가슴, 윗가슴에 나눠서 (둥글게 굽은 등)
        float back = stoop + extraSpine;
        Turn(spine, R, back * 0.4f);
        Turn(chest, R, back * 0.35f);
        Turn(upperChest != null ? upperChest : chest, R, back * 0.25f);
        // 고개는 들어서 앞을 봄 (얼굴 인식이 되도록)
        Turn(neck, R, -lookUp * 0.5f + head * 0.5f);
        Turn(headBone, R, -lookUp * 0.5f + head * 0.5f);

        // 다리: 허벅지 앞으로, 무릎 굽히기
        float k = kneeBend + knee;
        Turn(lThigh, R, -(hipFlex + k * 0.4f));
        Turn(rThigh, R, -(hipFlex + k * 0.4f));
        Turn(lShin, R, k);
        Turn(rShin, R, k);

        // 팔: 평소 살짝 앞으로, 넘어질 때는 넘어지는 쪽 팔로 바닥 짚기
        float fwd = armForward + armReach;
        Turn(lArm, R, -fwd);
        Turn(rArm, R, -fwd);
        Transform outArm = side > 0f ? lArm : rArm;
        Turn(outArm, F, -armOut * side);
        Turn(side > 0f ? lFore : rFore, R, -armOut * 0.2f);

        if (keepOnFloor) PutOnFloor();
    }

    // 몸에서 가장 낮은 곳이 바닥 바로 위에 오도록 몸 전체를 올리거나 내림
    void PutOnFloor()
    {
        float h = CareScale.S * 1.7f;
        float min = float.MaxValue;
        foreach (Transform t in lowPoints)
            if (t != null) min = Mathf.Min(min, t.position.y);
        if (min == float.MaxValue) return;
        float margin = 0.05f * h;     // 뼈는 살 속에 있으니 살 두께만큼 띄움
        transform.position += Vector3.up * (floorY + margin - min);
    }
}
