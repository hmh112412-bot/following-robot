using System.Collections.Generic;
using UnityEngine;

// 로봇 집기 / 내려놓기 (여러 개를 들 수 있음: 약통 + 물컵)
// 가상 로봇이라 팔 대신, 집으면 로봇 위(holdPoint)에 차곡차곡 올려 둔다.
public class CarePicker : MonoBehaviour
{
    public Transform holdPoint;
    public float reach = 1.6f;          // 이 거리 안에 있어야 집을 수 있음
    public float stackGap = 0.14f;      // 들고 있는 물건끼리 높이 간격

    public readonly List<CareItem> held = new List<CareItem>();

    public string HeldNames
    {
        get
        {
            if (held.Count == 0) return "-";
            var names = new List<string>();
            foreach (CareItem h in held) names.Add(h.itemName);
            return string.Join(", ", names);
        }
    }

    public bool Pick(string name)
    {
        CareItem it = CareItem.FindNearest(name, transform.position);
        if (it == null)
        {
            Debug.Log("[집기] '" + name + "' 이(가) 집 안에 없어요");
            return false;
        }
        Vector3 d = it.transform.position - transform.position;
        d.y = 0f;
        if (d.magnitude > reach * CareScale.S)
        {
            Debug.Log("[집기] '" + name + "' 이(가) 손에 안 닿아요 (" + (d.magnitude / CareScale.S).ToString("0.0") + "m)");
            return false;
        }

        it.isHeld = true;
        foreach (Rigidbody rb in it.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true;
        foreach (Collider c in it.GetComponentsInChildren<Collider>()) c.enabled = false;

        Transform hp = holdPoint != null ? holdPoint : transform;
        it.transform.SetParent(hp, true);
        it.transform.localPosition = new Vector3(0f, stackGap * held.Count * CareScale.S, 0f);
        it.transform.localRotation = Quaternion.identity;
        held.Add(it);
        Debug.Log("[집기] " + name + " 집음");
        return true;
    }

    // 로봇 앞에 나란히 내려놓기
    public void DropAll()
    {
        int n = held.Count;
        for (int i = 0; i < n; i++)
        {
            CareItem it = held[i];
            float side = (i - (n - 1) / 2f) * 0.22f * CareScale.S;
            Vector3 pos = transform.position + transform.forward * 0.6f * CareScale.S + transform.right * side;
            Place(it, pos);
            Debug.Log("[내려놓기] " + it.itemName);
        }
        held.Clear();
    }

    // R: 모든 물건을 처음 자리로
    public void ReturnAll()
    {
        held.Clear();
        foreach (CareItem it in FindObjectsByType<CareItem>(FindObjectsSortMode.None))
        {
            if (it.itemName == "elder") continue;
            it.transform.SetParent(it.startParent, true);
            it.transform.SetPositionAndRotation(it.startPos, it.startRot);
            it.isHeld = false;
            foreach (Collider c in it.GetComponentsInChildren<Collider>()) c.enabled = true;
        }
    }

    void Place(CareItem it, Vector3 pos)
    {
        it.transform.SetParent(it.startParent, true);
        it.transform.rotation = Quaternion.identity;
        float y = SurfaceY(pos, it);
        it.transform.position = new Vector3(pos.x, y, pos.z);

        // 물건 바닥이 면에 딱 닿게
        Bounds b = it.GetBounds();
        it.transform.position += Vector3.up * (y - b.min.y);

        foreach (Collider c in it.GetComponentsInChildren<Collider>()) c.enabled = true;
        it.isHeld = false;
    }

    // 위에서 아래로 광선을 쏴서 내려놓을 면의 높이 (로봇, 어르신, 물건 자신은 무시)
    float SurfaceY(Vector3 pos, CareItem self)
    {
        RaycastHit[] hits = Physics.RaycastAll(pos + Vector3.up * 2f * CareScale.S, Vector3.down, 6f * CareScale.S);
        float best = transform.position.y;
        float bestDist = float.MaxValue;
        foreach (RaycastHit h in hits)
        {
            if (h.transform.IsChildOf(transform)) continue;
            if (h.transform.IsChildOf(self.transform)) continue;
            CareItem label = h.transform.GetComponentInParent<CareItem>();
            if (label != null && label.itemName == "elder") continue;
            if (h.distance < bestDist)
            {
                bestDist = h.distance;
                best = h.point.y;
            }
        }
        return best;
    }
}
