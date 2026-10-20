using UnityEngine;

// 걷기 동작 파일(Walk_N 등)에 들어 있는 발소리 이벤트를 받아 주는 빈 칸
// (받는 곳이 없으면 "has no receiver" 오류가 계속 뜸. 소리는 내지 않음)
public class CareAnimEvents : MonoBehaviour
{
    public void OnFootstep(AnimationEvent e) { }
    public void OnLand(AnimationEvent e) { }
}
