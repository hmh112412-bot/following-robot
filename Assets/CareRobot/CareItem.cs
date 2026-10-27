using UnityEngine;

// 로봇이 알아야 하는 물체에 붙이는 이름표
//   medicine : 약통
//   cup      : 물컵
//   elder    : 어르신
//
// 로봇 눈 화면에서 이 물체가 어디에 보이는지(네모)를 계산하는 기능도 여기 있다.
// (딥러닝 학습용 정답 라벨 만들기 + 모델이 없을 때 대신 쓰기)
[SelectionBase]   // 뚜껑을 클릭해도 약통 전체가 선택되게
public class CareItem : MonoBehaviour
{
    public string itemName = "medicine";

    [HideInInspector] public bool isHeld;

    // R(리셋) 때 돌아갈 처음 자리
    [HideInInspector] public Vector3 startPos;
    [HideInInspector] public Quaternion startRot;
    [HideInInspector] public Transform startParent;

    void Awake()
    {
        startPos = transform.position;
        startRot = transform.rotation;
        startParent = transform.parent;
    }

    // 물체 전체를 감싸는 상자
    public Bounds GetBounds()
    {
        Renderer[] rs = GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(transform.position, Vector3.one * 0.1f);
        Bounds b = rs[0].bounds;
        for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
        return b;
    }

    // 카메라 화면(w x h, 위쪽이 0)에서 이 물체의 네모. 안 보이면 false
    public bool TryGetBox(Camera cam, int w, int h, bool checkHidden, out Rect box)
    {
        box = new Rect();
        Bounds b = GetBounds();

        if (cam.WorldToViewportPoint(b.center).z <= 0f) return false;   // 카메라 뒤

        // 다른 물체에 가려졌는지: 카메라에서 물체 가운데로 광선
        if (checkHidden)
        {
            Vector3 from = cam.transform.position;
            Vector3 dir = b.center - from;
            if (Physics.Raycast(from, dir.normalized, out RaycastHit hit, dir.magnitude * 0.95f))
            {
                if (!hit.transform.IsChildOf(transform)) return false;
            }
        }

        // 3D 상자 꼭짓점 8개 -> 화면 네모
        float minX = float.MaxValue, minY = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue;
        Vector3 c = b.center, e = b.extents;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = c + new Vector3(
                (i & 1) == 0 ? -e.x : e.x,
                (i & 2) == 0 ? -e.y : e.y,
                (i & 4) == 0 ? -e.z : e.z);
            Vector3 vp = cam.WorldToViewportPoint(corner);
            if (vp.z <= 0f) continue;
            minX = Mathf.Min(minX, vp.x); maxX = Mathf.Max(maxX, vp.x);
            minY = Mathf.Min(minY, vp.y); maxY = Mathf.Max(maxY, vp.y);
        }
        if (minX > maxX) return false;

        minX = Mathf.Clamp01(minX); maxX = Mathf.Clamp01(maxX);
        minY = Mathf.Clamp01(minY); maxY = Mathf.Clamp01(maxY);

        // 화면(0~1, 아래가 0) -> 사진 좌표(위가 0)
        float x1 = minX * w, x2 = maxX * w;
        float y1 = (1f - maxY) * h, y2 = (1f - minY) * h;
        if (x2 - x1 < 4f || y2 - y1 < 4f) return false;
        box = Rect.MinMaxRect(x1, y1, x2, y2);
        return true;
    }

    // 이름으로 찾기 (들고 있지 않은 것 중 가장 가까운 것)
    public static CareItem FindNearest(string name, Vector3 from)
    {
        CareItem best = null;
        float bestD = float.MaxValue;
        foreach (CareItem it in FindObjectsByType<CareItem>(FindObjectsSortMode.None))
        {
            if (!it.isActiveAndEnabled || it.isHeld || it.itemName != name) continue;
            float d = (it.transform.position - from).sqrMagnitude;
            if (d < bestD) { bestD = d; best = it; }
        }
        return best;
    }
}
