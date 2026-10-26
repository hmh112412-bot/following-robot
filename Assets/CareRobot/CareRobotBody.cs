using UnityEngine;
using UnityEngine.AI;

// 로봇 몸(Timmy 로봇 모델) 움직임
//   로봇이 움직이는 속도에 맞춰 걷기/서 있기 동작을 바꾼다.
//   모델의 동작 파일이 부르는 OnFootstep / OnLand 도 여기서 받아 준다 (안 받으면 빨간 오류가 남)
public class CareRobotBody : MonoBehaviour
{
    public NavMeshAgent agent;
    Animator anim;

    void Start()
    {
        anim = GetComponent<Animator>();
        if (anim != null) anim.applyRootMotion = false;
        if (agent == null) agent = GetComponentInParent<NavMeshAgent>();
    }

    void Update()
    {
        if (anim == null || anim.runtimeAnimatorController == null) return;
        float v = (agent != null && agent.enabled) ? agent.velocity.magnitude / CareScale.S : 0f;
        SetFloat("Speed", v < 0.05f ? 0f : Mathf.Max(v * 1.4f, 1.2f));
        SetFloat("MotionSpeed", 1f);
        SetBool("Grounded", true);
        SetBool("FreeFall", false);
        SetBool("Jump", false);
    }

    void SetFloat(string n, float v) { if (Has(n, AnimatorControllerParameterType.Float)) anim.SetFloat(n, v); }
    void SetBool(string n, bool v) { if (Has(n, AnimatorControllerParameterType.Bool)) anim.SetBool(n, v); }

    bool Has(string n, AnimatorControllerParameterType t)
    {
        foreach (AnimatorControllerParameter p in anim.parameters)
            if (p.name == n && p.type == t) return true;
        return false;
    }

    // 동작 파일 이벤트 받기 (소리는 안 냄)
    public void OnFootstep(AnimationEvent e) { }
    public void OnLand(AnimationEvent e) { }
}
