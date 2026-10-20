using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// 길 찾기 지도(NavMesh)를 ▶ 할 때 자동으로 만든다.
// 집 안의 바닥, 벽, 가구 모양을 읽어서 "로봇이 다닐 수 있는 곳" 지도를 만들고,
// 로봇(NavMeshAgent)이 벽과 가구를 피해 다니게 한다. (Bake 버튼 필요 없음)
// 크기는 CareScale.S 배로 맞춘다 (민혁님 집은 단위가 큼).
public static class CareNav
{
    public static bool Baked { get; private set; }
    public static Bounds WorldBounds { get; private set; }
    public static float FloorY { get; private set; }

    // 로봇 크기 (사람 기준 m * 배율)
    public static float AgentRadius => 0.22f * CareScale.S;
    public static float AgentHeight => 1.0f * CareScale.S;

    static NavMeshDataInstance instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatic()
    {
        Baked = false;
    }

    // ignore: 지도에서 뺄 것 (로봇 자신, 어르신 등 움직이는 것)
    // floorY: 바닥 높이. 바닥보다 많이 높은 면(탁자 위 등)은 "다닐 수 없는 곳"으로 표시
    public static bool Bake(float floorY, Vector3 mustReach, params Transform[] ignore)
    {
        if (Baked) return true;
        FloorY = floorY;

        Renderer[] rends = Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
        if (rends.Length == 0) return false;
        Bounds world = rends[0].bounds;
        foreach (Renderer r in rends) world.Encapsulate(r.bounds);
        world.Expand(2f * CareScale.S);
        WorldBounds = world;

        var sources = new List<NavMeshBuildSource>();
        NavMeshBuilder.CollectSources(world, ~0, NavMeshCollectGeometry.RenderMeshes, 0,
                                      new List<NavMeshBuildMarkup>(), sources);
        sources.RemoveAll(s => s.component != null && IsIgnored(s.component.transform, ignore));

        // 1차: 가구 윗면은 걸을 수 없는 곳으로 (로봇이 탁자 위로 길을 찾지 않게)
        var marked = new List<NavMeshBuildSource>(sources);
        for (int i = 0; i < marked.Count; i++)
        {
            NavMeshBuildSource src = marked[i];
            if (src.component == null) continue;
            Renderer r = src.component.GetComponent<Renderer>();
            if (r != null && r.bounds.max.y > floorY + 0.25f * CareScale.S)
            {
                src.area = 1;   // 1 = Not Walkable (장애물로는 그대로 남음)
                marked[i] = src;
            }
        }

        if (Build(marked, world) && Near(mustReach))
        {
            Debug.Log("[CareNav] 길 찾기 지도 완성 (재료 " + sources.Count + "개, 배율 " + CareScale.S.ToString("0.0") + ")");
            Baked = true;
            return true;
        }

        // 2차: 바닥과 벽이 한 덩어리 모델이면 1차가 실패함 -> 표시 없이 다시
        if (instance.valid) NavMesh.RemoveNavMeshData(instance);
        if (Build(sources, world) && Near(mustReach))
        {
            Debug.Log("[CareNav] 길 찾기 지도 완성 (단순 방식, 재료 " + sources.Count + "개)");
            Baked = true;
            return true;
        }
        Debug.LogError("[CareNav] 로봇 근처에 다닐 수 있는 바닥이 없어요");
        return false;
    }

    static bool Build(List<NavMeshBuildSource> sources, Bounds world)
    {
        float s = CareScale.S;
        NavMeshBuildSettings settings = NavMesh.GetSettingsByID(0);
        settings.agentRadius = AgentRadius;
        settings.agentHeight = AgentHeight;
        settings.agentClimb = 0.2f * s;
        settings.agentSlope = 35f;
        settings.minRegionArea = 0.3f * s * s;
        settings.overrideVoxelSize = true;
        settings.voxelSize = AgentRadius / 3f;
        settings.overrideTileSize = true;
        settings.tileSize = 128;

        NavMeshData data = NavMeshBuilder.BuildNavMeshData(settings, sources, world, Vector3.zero, Quaternion.identity);
        if (data == null) return false;
        instance = NavMesh.AddNavMeshData(data);
        return instance.valid;
    }

    static bool Near(Vector3 p)
    {
        return NavMesh.SamplePosition(p, out NavMeshHit hit, 3f * CareScale.S, NavMesh.AllAreas) &&
               Mathf.Abs(hit.position.y - FloorY) < 0.3f * CareScale.S;
    }

    static bool IsIgnored(Transform t, Transform[] ignore)
    {
        if (ignore != null)
            foreach (Transform i in ignore)
                if (i != null && t.IsChildOf(i)) return true;
        if (t.GetComponentInParent<CareItem>() != null) return true;     // 약통, 컵, 어르신
        foreach (MonoBehaviour mb in t.GetComponentsInParent<MonoBehaviour>())
            if (mb != null && mb.GetType().Name.Contains("Door")) return true;   // 문은 열리니까 빼기
        return false;
    }

    // 원하는 위치에서 가장 가까운 "바닥 높이의 다닐 수 있는 곳"
    public static Vector3 Nearest(Vector3 pos, float maxDistMeter = 2.5f)
    {
        float s = CareScale.S;
        Vector3 flat = new Vector3(pos.x, FloorY, pos.z);
        if (NavMesh.SamplePosition(flat, out NavMeshHit hit, maxDistMeter * s, NavMesh.AllAreas) &&
            Mathf.Abs(hit.position.y - FloorY) < 0.3f * s)
            return hit.position;

        // 주변을 빙 둘러 찾기
        for (float r = 0.5f; r <= maxDistMeter + 0.01f; r += 0.5f)
            for (int k = 0; k < 12; k++)
            {
                float a = k * 30f * Mathf.Deg2Rad;
                Vector3 p = flat + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r * s;
                if (NavMesh.SamplePosition(p, out hit, 0.4f * s, NavMesh.AllAreas) &&
                    Mathf.Abs(hit.position.y - FloorY) < 0.3f * s)
                    return hit.position;
            }
        return pos;
    }

    // 어르신 산책용: 주변의 아무 바닥 점
    public static bool RandomPoint(Vector3 around, float radiusMeter, out Vector3 point)
    {
        float s = CareScale.S;
        for (int i = 0; i < 20; i++)
        {
            Vector2 c = Random.insideUnitCircle * radiusMeter * s;
            Vector3 p = new Vector3(around.x + c.x, FloorY, around.z + c.y);
            if (NavMesh.SamplePosition(p, out NavMeshHit hit, 0.6f * s, NavMesh.AllAreas) &&
                Mathf.Abs(hit.position.y - FloorY) < 0.3f * s &&
                (hit.position - around).magnitude > 1.5f * s)
            {
                point = hit.position;
                return true;
            }
        }
        point = around;
        return false;
    }
}
