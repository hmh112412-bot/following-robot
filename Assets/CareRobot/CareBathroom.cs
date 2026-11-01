using UnityEngine;

// 화장실 영역 + 문 앞 대기 지점 (Python bathroom_monitor.py 와 짝)
//
//   이 물체의 위치/회전/크기 = 화장실 영역 (가로 x 세로 상자, 높이는 보지 않음)
//   doorPoint = 로봇이 서서 기다릴 문 앞 자리 (영역 바깥에 둠)
//   로봇은 영역 안으로 들어가지 않고, 문 앞에서 영역 반대쪽을 바라보며 기다림
//
// 만들기: Tools > Care Robot > 화장실 영역 만들기 -> Scene 에서 화장실에 맞게 옮기고 늘리기
public class CareBathroom : MonoBehaviour
{
    public Transform doorPoint;

    public static CareBathroom Instance { get; private set; }

    void OnEnable() { if (Instance == null) Instance = this; }
    void OnDisable() { if (Instance == this) Instance = null; }

    public bool Contains(Vector3 p)
    {
        Vector3 local = transform.InverseTransformPoint(p);
        return Mathf.Abs(local.x) <= 0.5f && Mathf.Abs(local.z) <= 0.5f;
    }

    public Vector3 DoorPoint => doorPoint != null ? doorPoint.position : transform.position;

    // 문 앞에서 이쪽을 보면 화장실을 등지게 됨
    public Vector3 LookAwayPoint
    {
        get
        {
            Vector3 away = DoorPoint - transform.position;
            away.y = 0f;
            if (away.sqrMagnitude < 0.0001f) away = -transform.forward;
            return DoorPoint + away.normalized * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z) * 0.4f;
        }
    }

    void OnDrawGizmos()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(0.1f, 0.6f, 0.5f, 0.15f);
        Gizmos.DrawCube(Vector3.zero, Vector3.one);
        Gizmos.color = new Color(0.1f, 0.6f, 0.5f, 1f);
        Gizmos.DrawWireCube(Vector3.zero, Vector3.one);
        Gizmos.matrix = Matrix4x4.identity;
        if (doorPoint != null)
        {
            Gizmos.color = new Color(0.9f, 0.6f, 0.1f, 1f);
            Gizmos.DrawSphere(doorPoint.position, 0.15f * transform.lossyScale.x / 2.5f);
            Gizmos.DrawLine(doorPoint.position, LookAwayPoint);
        }
    }
}
