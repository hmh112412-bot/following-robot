using UnityEngine;

// 이 Scene 의 크기 배율
//   민혁님 집은 아주 큰 단위로 만들어져 있어서(사람 키가 1.7 이 아니라 수십),
//   로봇 속도, 거리, 크기를 전부 "사람 키 1.7m 기준" 으로 곱해서 맞춘다.
//   S = 어르신 키 / 1.7  (설치 메뉴가 자동으로 계산해서 CareBrain.worldScale 에 넣음)
public static class CareScale
{
    public static float S = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatic()
    {
        S = 1f;
    }

    // 화면에 보여 줄 때: 실제 거리(Unity 단위) -> 사람 기준 m
    public static float ToMeter(float unityDistance) => unityDistance / Mathf.Max(S, 0.0001f);
}
