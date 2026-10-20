using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;

// 어르신 (얼굴 있는 사람 모델) 걷기
//
// 자동 산책: ▶ 후 잠시 기다렸다가 집 안을 돌아다님 (T로 켜기/끄기)
// W A S D: 직접 걷기 (누르는 동안은 자동 산책보다 우선)
// NavMesh로 길을 찾고, 끊긴 구간은 충돌을 확인하며 통과함
public class CareElder : MonoBehaviour
{
    [Header("속도 (사람 기준 m/초, 배율은 자동)")]
    public float walkSpeed = 0.7f;
    public float turnSpeed = 200f;

    [Header("자동 산책 (T)")]
    public bool autoWalk = true;
    public float startDelay = 8f;
    public float restMin = 2f;
    public float restMax = 5f;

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
    Vector3 autoGoal;
    bool hasAutoGoal;
    bool pathNeedsBridge;

    void Start()
    {
        animator = GetComponentInChildren<Animator>();

        if (animator != null)
        {
            animator.applyRootMotion = false;

            if (animator.GetComponent<CareAnimEvents>() == null)
                animator.gameObject.AddComponent<CareAnimEvents>();
        }

        PlayClip(idleClip);
        restLeft = startDelay;
    }

    void Update()
    {
        if (!CareNav.Baked)
            return;

        float scale = CareScale.S;
        Vector3 dir = Vector3.zero;
        Keyboard kb = Keyboard.current;

        if (kb != null)
        {
            if (kb.tKey.wasPressedThisFrame)
            {
                autoWalk = !autoWalk;
                ClearAutoPath();
                restLeft = 0f;

                Debug.Log(autoWalk
                    ? "[어르신] 자동 산책 켜기"
                    : "[어르신] 자동 산책 끄기");
            }

            if (kb.wKey.isPressed) dir += Vector3.forward;
            if (kb.sKey.isPressed) dir += Vector3.back;
            if (kb.aKey.isPressed) dir += Vector3.left;
            if (kb.dKey.isPressed) dir += Vector3.right;
        }

        if (dir != Vector3.zero)
        {
            manualHold = 3f;
            ClearAutoPath();
            status = "직접 걷기 (WASD)";
        }
        else
        {
            manualHold -= Time.deltaTime;

            if (autoWalk && manualHold <= 0f)
                dir = AutoDir();
            else if (!autoWalk)
                status = "서 있음 (T: 자동 산책)";
        }

        isWalking = dir != Vector3.zero;

        if (isWalking)
        {
            dir.y = 0f;
            dir.Normalize();

            Quaternion look = Quaternion.LookRotation(dir, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(
                transform.rotation,
                look,
                turnSpeed * Time.deltaTime
            );

            Vector3 next =
                transform.position + dir * walkSpeed * scale * Time.deltaTime;

            if (!MoveStep(next, scale))
            {
                ClearAutoPath();

                if (autoWalk && manualHold <= 0f)
                    restLeft = 1f;
            }
        }

        PlayClip(isWalking && walkClip != null ? walkClip : idleClip);
    }

    Vector3 AutoDir()
    {
        if (restLeft > 0f)
        {
            restLeft -= Time.deltaTime;
            status = "자동 산책: 쉬는 중";
            return Vector3.zero;
        }

        if (!hasAutoGoal)
        {
            if (TryFindPathAcrossWorld(out NavMeshPath path, out Vector3 goal))
            {
                autoGoal = goal;
                hasAutoGoal = true;
                pathNeedsBridge = path.status == NavMeshPathStatus.PathPartial;
                corners.AddRange(path.corners);

                if (corners.Count > 0)
                    corners.RemoveAt(0); // 첫 점은 현재 위치
            }

            if (!hasAutoGoal)
            {
                restLeft = 1f;
                return Vector3.zero;
            }
        }

        if (corners.Count > 0)
        {
            Vector3 toCorner = corners[0] - transform.position;
            toCorner.y = 0f;

            if (toCorner.magnitude < 0.2f * CareScale.S)
            {
                corners.RemoveAt(0);

                if (corners.Count == 0 && !pathNeedsBridge)
                    FinishAutoPath();

                return Vector3.zero;
            }

            status = "자동 산책 중 (T: 끄기)";
            return toCorner;
        }

        // 부분 경로의 끝에서는 NavMesh 밖의 구간을 직접 통과한다.
        // 반대편 NavMesh에서 목적지까지 경로가 이어지면 다시 경로를 따른다.
        if (pathNeedsBridge)
        {
            Vector3 toGoal = autoGoal - transform.position;
            toGoal.y = 0f;

            if (toGoal.magnitude < 0.2f * CareScale.S)
            {
                FinishAutoPath();
                return Vector3.zero;
            }

            if (TryRejoinPath(out NavMeshPath path))
            {
                pathNeedsBridge = false;
                corners.AddRange(path.corners);

                if (corners.Count > 0)
                    corners.RemoveAt(0);

                if (corners.Count == 0)
                    FinishAutoPath();

                return Vector3.zero;
            }

            status = "자동 산책 중 (T: 끄기)";
            return toGoal;
        }

        FinishAutoPath();
        return Vector3.zero;
    }

    bool TryFindPathAcrossWorld(out NavMeshPath foundPath, out Vector3 foundGoal)
    {
        foundPath = null;
        foundGoal = Vector3.zero;

        Bounds bounds = CareNav.WorldBounds;
        float scale = CareScale.S;

        if (bounds.size.x <= 0f || bounds.size.z <= 0f)
            return false;

        if (!NavMesh.SamplePosition(
                transform.position,
                out NavMeshHit from,
                0.4f * scale,
                NavMesh.AllAreas
            ))
            return false;

        const int attempts = 256;
        float minimumDistance = 1.5f * scale;
        float sampleDistance = 0.6f * scale;

        for (int i = 0; i < attempts; i++)
        {
            Vector3 candidate = new Vector3(
                Random.Range(bounds.min.x, bounds.max.x),
                CareNav.FloorY,
                Random.Range(bounds.min.z, bounds.max.z)
            );

            if (!NavMesh.SamplePosition(
                    candidate,
                    out NavMeshHit hit,
                    sampleDistance,
                    NavMesh.AllAreas
                ))
                continue;

            if (Mathf.Abs(hit.position.y - CareNav.FloorY) >= 0.3f * scale)
                continue;

            if ((hit.position - transform.position).sqrMagnitude
                <= minimumDistance * minimumDistance)
                continue;

            NavMeshPath candidatePath = new NavMeshPath();

            if (NavMesh.CalculatePath(
                    from.position,
                    hit.position,
                    NavMesh.AllAreas,
                    candidatePath
                )
                && (candidatePath.status == NavMeshPathStatus.PathComplete
                    || candidatePath.status == NavMeshPathStatus.PathPartial)
                && candidatePath.corners.Length > 0)
            {
                foundPath = candidatePath;
                foundGoal = hit.position;
                return true;
            }
        }

        return false;
    }

    bool TryRejoinPath(out NavMeshPath path)
    {
        path = null;
        float scale = CareScale.S;

        if (!NavMesh.SamplePosition(
                transform.position,
                out NavMeshHit from,
                0.12f * scale,
                NavMesh.AllAreas
            ))
            return false;

        Vector3 offset = from.position - transform.position;
        offset.y = 0f;

        if (offset.sqrMagnitude > 0.05f * 0.05f * scale * scale)
            return false;

        NavMeshPath candidatePath = new NavMeshPath();

        if (!NavMesh.CalculatePath(
                from.position,
                autoGoal,
                NavMesh.AllAreas,
                candidatePath
            )
            || candidatePath.status != NavMeshPathStatus.PathComplete)
            return false;

        path = candidatePath;
        return true;
    }

    bool MoveStep(Vector3 next, float scale)
    {
        Vector3 step = next - transform.position;
        step.y = 0f;
        float distance = step.magnitude;

        if (distance <= 0f)
            return false;

        Vector3 direction = step / distance;
        float radius = 0.16f * scale;
        float height = 1f * scale;
        float skin = 0.02f * scale;
        Vector3 bottom = transform.position + Vector3.up * (radius + 0.03f * scale);
        Vector3 top = transform.position + Vector3.up * (height - radius);

        // NavMesh 경계 밖에서는 물리 충돌로 벽, 가구, 닫힌 문을 막는다.
        RaycastHit[] hits = Physics.CapsuleCastAll(
            bottom,
            top,
            radius,
            direction,
            distance + skin,
            ~0,
            QueryTriggerInteraction.Ignore
        );

        float allowed = distance;

        foreach (RaycastHit hit in hits)
        {
            if (hit.collider == null || hit.collider.transform.IsChildOf(transform))
                continue;

            // 바닥을 스치며 나온 충돌 결과는 수평 이동을 막지 않는다.
            if (hit.normal.y > 0.7f &&
                hit.point.y < transform.position.y + 0.15f * scale)
                continue;

            allowed = Mathf.Min(allowed, Mathf.Max(0f, hit.distance - skin));
        }

        if (allowed <= 0.001f * scale)
            return false;

        Vector3 target = transform.position + direction * allowed;

        // 실제 위치와 거의 같은 NavMesh 지점만 사용해 문 앞에서
        // 기존 구역으로 되돌아가는 투영을 피한다.
        if (!(hasAutoGoal && pathNeedsBridge && corners.Count == 0)
            && !NavMesh.Raycast(
                transform.position,
                target,
                out NavMeshHit block,
                NavMesh.AllAreas
            )
            && NavMesh.SamplePosition(
                target,
                out NavMeshHit on,
                0.3f * scale,
                NavMesh.AllAreas
            ))
        {
            Vector3 offset = on.position - target;
            offset.y = 0f;

            Vector3 projectedStep = on.position - transform.position;
            projectedStep.y = 0f;

            if (offset.sqrMagnitude <= 0.03f * 0.03f * scale * scale
                && Vector3.Dot(projectedStep, direction) >= allowed * 0.5f)
            {
                transform.position = on.position;
                return true;
            }
        }

        // NavMesh가 끊긴 구간에서는 이전 구역으로 스냅하지 않는다.
        transform.position = target;
        return true;
    }

    void ClearAutoPath()
    {
        corners.Clear();
        hasAutoGoal = false;
        pathNeedsBridge = false;
    }

    void FinishAutoPath()
    {
        ClearAutoPath();
        restLeft = Random.Range(restMin, restMax);
    }

    void PlayClip(AnimationClip clip)
    {
        if (animator == null || clip == null || clip == playing)
            return;

        if (graph.IsValid())
            graph.Destroy();

        playable = AnimationPlayableUtilities.PlayClip(animator, clip, out graph);
        playable.SetSpeed(clip == walkClip ? walkClipSpeed : 1f);
        playing = clip;
    }

    void OnDestroy()
    {
        if (graph.IsValid())
            graph.Destroy();
    }
}