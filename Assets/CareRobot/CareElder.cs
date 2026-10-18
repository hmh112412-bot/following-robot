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
//   벽과 가구는 로봇과 같은 길 찾기 지도(NavMesh)로 피함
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

        if (dir != Vector3.zero)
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

            Vector3 next = transform.position + dir * walkSpeed * s * Time.deltaTime;
            // 지도 밖(벽, 가구)으로는 못 감
            if (!NavMesh.Raycast(transform.position, next, out NavMeshHit block, NavMesh.AllAreas) &&
                NavMesh.SamplePosition(next, out NavMeshHit on, 0.3f * s, NavMesh.AllAreas))
                transform.position = on.position;
            else
                corners.Clear();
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
