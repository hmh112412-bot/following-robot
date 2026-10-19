using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;

// 어르신 (얼굴 있는 사람 모델) 걷기
//
//   자동 산책 : ▶ 하고 몇 초 뒤부터 집 안을 천천히 돌아다님 (T 로 켜기/끄기)
//   W A S D   : 직접 걷게 하기 (누르는 동안은 자동 산책보다 우선)
//   직접 걷기(WASD)는 NavMesh 경계 밖으로도 이동 가능하며, 실제 콜라이더와 부딪히면 멈춤
public class CareElder : MonoBehaviour
{
    [Header("속도 (사람 기준 m/초, 배율은 자동)")]
    public float walkSpeed = 0.7f;
    public float turnSpeed = 200f;

    [Header("자동 산책 (T)")]
    public bool autoWalk = true;
    public float startDelay = 8f;        // ▶ 후 이 시간 동안은 제자리 (얼굴 등록 시간)
    public float wanderRadius = 7f;      // 이 거리(m) 안에서 갈 곳을 고름
    public float restMin = 2f, restMax = 5f;

    [Header("동작 (설치 메뉴가 채움)")]
    public AnimationClip idleClip;
    public AnimationClip walkClip;
    public float walkClipSpeed = 0.8f;

    [Header("확인용")]
    public bool isWalking;
    public string status = "";

    Animator animator;
    PlayableGraph graph;
    AnimationClipPlayable playable;
    AnimationClip playing;

    readonly List<Vector3> corners = new List<Vector3>();
    float restLeft;
    float manualHold;

    void Start()
    {
        animator = GetComponentInChildren<Animator>();
        if (animator != null)
        {
            animator.applyRootMotion = false;
            if (animator.GetComponent<CareAnimEvents>() == null)
                animator.gameObject.AddComponent<CareAnimEvents>();   // 발소리 이벤트 받기
        }
        PlayClip(idleClip);
        restLeft = startDelay;
    }

    void Update()
    {
        if (!CareNav.Baked) return;     // 로봇이 지도를 만들 때까지 대기
        float s = CareScale.S;

        Vector3 dir = Vector3.zero;
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.tKey.wasPressedThisFrame)
            {
                autoWalk = !autoWalk;
                corners.Clear();
                restLeft = 0f;
                Debug.Log(autoWalk ? "[어르신] 자동 산책 켜기" : "[어르신] 자동 산책 끄기");
            }
            if (kb.wKey.isPressed) dir += Vector3.forward;
            if (kb.sKey.isPressed) dir += Vector3.back;
            if (kb.aKey.isPressed) dir += Vector3.left;
            if (kb.dKey.isPressed) dir += Vector3.right;
        }

        bool manualInput = dir != Vector3.zero;

        if (manualInput)
        {
            manualHold = 3f;            // 손으로 움직이면 3초 동안 자동 산책 쉬기
            corners.Clear();
            status = "직접 걷기 (WASD)";
        }
        else
        {
            manualHold -= Time.deltaTime;
            if (autoWalk && manualHold <= 0f) dir = AutoDir();
            else if (!autoWalk) status = "서 있음 (T: 자동 산책)";
        }

        isWalking = dir != Vector3.zero;
        if (isWalking)
        {
            dir.y = 0f;
            dir.Normalize();
            Quaternion look = Quaternion.LookRotation(dir, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * Time.deltaTime);

            float distance = walkSpeed * s * Time.deltaTime;
            if (manualInput)
            {
                // 직접 조작은 NavMesh 경계에 묶지 않고, 물리 콜라이더 충돌만 검사합니다.
                MoveManually(dir, distance, s);
            }
            else
            {
                // 자동 산책은 기존처럼 NavMesh 안에서만 이동합니다.
                Vector3 next = transform.position + dir * distance;
                if (!NavMesh.Raycast(transform.position, next, out NavMeshHit block, NavMesh.AllAreas) &&
                    NavMesh.SamplePosition(next, out NavMeshHit on, 0.3f * s, NavMesh.AllAreas))
                    transform.position = on.position;
                else
                    corners.Clear();
            }
        }
        PlayClip(isWalking && walkClip != null ? walkClip : idleClip);
    }

    void MoveManually(Vector3 direction, float distance, float scale)
    {
        Collider body = GetComponent<Collider>();
        if (body == null)
        {
            // Collider가 없다면 NavMesh 외부 이동은 가능하지만 장애물 충돌은 막을 수 없습니다.
            transform.position += direction * distance;
            return;
        }

        Bounds bounds = body.bounds;
        float radius = Mathf.Max(bounds.extents.x, bounds.extents.z);
        float halfSegment = Mathf.Max(0f, bounds.extents.y - radius);
        Vector3 top = bounds.center + Vector3.up * halfSegment;
        Vector3 bottom = bounds.center - Vector3.up * halfSegment;
        float allowedDistance = distance;

        RaycastHit[] hits = Physics.CapsuleCastAll(
            top, bottom, radius, direction, distance, Physics.AllLayers,
            QueryTriggerInteraction.Ignore);

        foreach (RaycastHit hit in hits)
        {
            Transform hitTransform = hit.collider.transform;
            if (hitTransform == transform || hitTransform.IsChildOf(transform)) continue;

            // 충돌 직전에 멈춰 겹침과 떨림을 줄입니다.
            allowedDistance = Mathf.Min(allowedDistance, Mathf.Max(0f, hit.distance - 0.02f * scale));
        }

        transform.position += direction * allowedDistance;
    }
    Vector3 AutoDir()
    {
        if (restLeft > 0f)
        {
            restLeft -= Time.deltaTime;
            status = "자동 산책: 쉬는 중";
            return Vector3.zero;
        }
        if (corners.Count == 0)
        {
            if (CareNav.RandomPoint(transform.position, wanderRadius, out Vector3 goal))
            {
                var path = new NavMeshPath();
                if (NavMesh.CalculatePath(transform.position, goal, NavMesh.AllAreas, path) &&
                    path.status == NavMeshPathStatus.PathComplete)
                {
                    corners.AddRange(path.corners);
                    if (corners.Count > 0) corners.RemoveAt(0);   // 첫 점 = 지금 위치
                }
            }
            if (corners.Count == 0) { restLeft = 1f; return Vector3.zero; }
        }

        Vector3 to = corners[0] - transform.position;
        to.y = 0f;
        if (to.magnitude < 0.2f * CareScale.S)
        {
            corners.RemoveAt(0);
            if (corners.Count == 0) restLeft = Random.Range(restMin, restMax);
            return Vector3.zero;
        }
        status = "자동 산책 중 (T: 끄기)";
        return to;
    }

    void PlayClip(AnimationClip clip)
    {
        if (animator == null || clip == null || clip == playing) return;
        if (graph.IsValid()) graph.Destroy();
        playable = AnimationPlayableUtilities.PlayClip(animator, clip, out graph);
        playable.SetSpeed(clip == walkClip ? walkClipSpeed : 1f);
        playing = clip;
    }

    void OnDestroy()
    {
        if (graph.IsValid()) graph.Destroy();
    }
}

