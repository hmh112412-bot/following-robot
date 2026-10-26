using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.AI;

// 딥러닝 학습 데이터 자동 만들기 (K 키)
//
// 약통, 물컵 주변 여기저기에 카메라를 옮겨 가며 사진을 찍고,
// 사진마다 "어디에 무엇이 있는지" 정답(라벨)을 YOLO 형식으로 같이 저장한다.
// 사람이 사진 수백 장에 네모를 그릴 필요가 없음 (합성 데이터)
//
// 저장 위치: Unity 프로젝트 폴더/Dataset  (Assets 옆)
//   images/train, images/val, labels/train, labels/val, data.yaml
public class CareDataset : MonoBehaviour
{
    [Header("로봇 눈 카메라 (화각을 똑같이 맞추려고)")]
    public Camera eye;

    [Header("몇 장 찍을지")]
    public int count = 600;
    [Range(0f, 0.5f)] public float valRatio = 0.2f;   // 이만큼은 검증용
    public float emptyRatio = 0.1f;                   // 물건 없는 사진 비율 (헷갈림 방지)

    [Header("카메라 위치 범위")]
    public float minDist = 0.6f, maxDist = 2.8f;
    public float minHeight = 0.5f, maxHeight = 1.3f;

    // 학습할 물건 (순서 = YOLO 클래스 번호)
    public static readonly string[] CLASSES = { "medicine", "cup" };

    public bool Collecting { get; private set; }
    public string Progress { get; private set; } = "";

    const int W = 640, H = 480;

    public void StartCollect()
    {
        if (Collecting) return;
        if (!CareNav.Baked)
        {
            Debug.LogError("[Dataset] 길 찾기 지도가 아직 없어요. ▶ 상태에서 눌러 주세요");
            return;
        }
        StartCoroutine(Collect());
    }

    IEnumerator Collect()
    {
        Collecting = true;

        // 찍을 물건들
        var items = new List<CareItem>();
        foreach (CareItem it in FindObjectsByType<CareItem>(FindObjectsSortMode.None))
            if (!it.isHeld && System.Array.IndexOf(CLASSES, it.itemName) >= 0) items.Add(it);
        if (items.Count == 0)
        {
            Debug.LogError("[Dataset] 약통이나 물컵이 없어요");
            Collecting = false;
            yield break;
        }

        // 폴더 준비 (예전 데이터는 지움)
        string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Dataset"));
        foreach (string sub in new[] { "images/train", "images/val", "labels/train", "labels/val" })
        {
            string p = Path.Combine(root, sub);
            if (Directory.Exists(p)) Directory.Delete(p, true);
            Directory.CreateDirectory(p);
        }

        // 사진 찍을 카메라 (로봇 눈과 같은 화각)
        var camGo = new GameObject("DatasetCamera");
        Camera cam = camGo.AddComponent<Camera>();
        if (eye != null)
        {
            cam.fieldOfView = eye.fieldOfView;
            cam.nearClipPlane = eye.nearClipPlane;
            cam.farClipPlane = eye.farClipPlane;
            cam.cullingMask = eye.cullingMask;
        }
        var rt = new RenderTexture(W, H, 24);
        cam.targetTexture = rt;
        cam.enabled = false;
        var tex = new Texture2D(W, H, TextureFormat.RGB24, false);

        // 물건 원래 회전 기억
        var rots = new Dictionary<CareItem, Quaternion>();
        foreach (CareItem it in items) rots[it] = it.transform.rotation;

        int saved = 0, tries = 0;
        int[] perClass = new int[CLASSES.Length];
        while (saved < count && tries < count * 20)
        {
            tries++;
            bool empty = Random.value < emptyRatio;
            CareItem focus = items[Random.Range(0, items.Count)];
            Vector3 center = focus.GetBounds().center;

            // 물건 주변 바닥 위 한 점
            float ang = Random.Range(0f, 360f) * Mathf.Deg2Rad;
            float dist = Random.Range(minDist, maxDist) * CareScale.S;
            Vector3 guess = center + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * dist;
            if (!NavMesh.SamplePosition(guess, out NavMeshHit hit, 0.6f * CareScale.S, NavMesh.AllAreas)) continue;

            Vector3 camPos = hit.position + Vector3.up * Random.Range(minHeight, maxHeight) * CareScale.S;
            cam.transform.position = camPos;
            if (empty)
            {
                cam.transform.rotation = Quaternion.Euler(Random.Range(-10f, 25f), Random.Range(0f, 360f), 0f);
            }
            else
            {
                Vector3 look = center + Random.insideUnitSphere * 0.25f * CareScale.S;
                cam.transform.rotation = Quaternion.LookRotation(look - camPos, Vector3.up);
                cam.transform.Rotate(0f, 0f, Random.Range(-5f, 5f));
            }

            // 물건을 조금씩 돌려서 여러 방향 모습 학습
            foreach (CareItem it in items)
                it.transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * rots[it];

            // 정답 라벨
            var lines = new List<string>();
            bool focusSeen = false;
            foreach (CareItem it in items)
            {
                if (!it.TryGetBox(cam, W, H, true, out Rect b)) continue;
                int cls = System.Array.IndexOf(CLASSES, it.itemName);
                float cx = b.center.x / W, cy = b.center.y / H, bw = b.width / W, bh = b.height / H;
                lines.Add(cls + " " + F(cx) + " " + F(cy) + " " + F(bw) + " " + F(bh));
                if (it == focus) focusSeen = true;
            }
            if (!empty && !focusSeen) continue;       // 찍으려던 물건이 가려졌으면 다시
            if (empty && lines.Count > 0) continue;   // 빈 사진인데 물건이 보이면 다시

            // 사진 찍기
            cam.Render();
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;

            string split = saved < count * (1f - valRatio) ? "train" : "val";
            string name = "img_" + saved.ToString("0000");
            File.WriteAllBytes(Path.Combine(root, "images", split, name + ".jpg"), tex.EncodeToJPG(90));
            File.WriteAllLines(Path.Combine(root, "labels", split, name + ".txt"), lines);
            foreach (string l in lines) perClass[int.Parse(l.Split(' ')[0])]++;
            saved++;

            Progress = saved + " / " + count;
            if (saved % 5 == 0) yield return null;    // 화면이 멈추지 않게 조금씩
        }

        // data.yaml (YOLO 학습 설정 파일). YAML 파일이 있는 Dataset 폴더를 기준으로 찾는다.
        var yaml = new List<string>
        {
            "train: images/train",
            "val: images/val",
            "names:"
        };
        for (int i = 0; i < CLASSES.Length; i++) yaml.Add("  " + i + ": " + CLASSES[i]);
        File.WriteAllLines(Path.Combine(root, "data.yaml"), yaml);

        // 정리
        foreach (CareItem it in items) it.transform.rotation = rots[it];
        cam.targetTexture = null;
        rt.Release();
        Destroy(camGo);

        Progress = "done";
        Collecting = false;
        Debug.Log("[Dataset] 완료: " + saved + "장 -> " + root +
                  "  (medicine " + perClass[0] + "개, cup " + perClass[1] + "개)");
    }

    static string F(float v) => v.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture);
}
