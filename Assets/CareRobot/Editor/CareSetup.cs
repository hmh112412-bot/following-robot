using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

// 메뉴: Tools > Care Robot > 팀 환경에 설치 (전부 자동)
//
// 민혁님 Scene(GetStarted_Scene: 방, 화장실, 문, 마네킹 어르신)에 한 번에 설치한다.
//   - 마네킹(EoReuSin) 자리에 얼굴 있고 옷 입은 어르신(Ch39)을 같은 키로 세움 (마네킹은 꺼 둠, 지우지 않음)
//   - 로봇: Timmy 로봇 모델 (걷기 동작 포함), 어르신 앞에서 어르신을 바라보게
//   - 약통, 물컵: 집 안 탁자 높이의 평평한 곳을 자동으로 찾아 올려놓음 (없으면 바닥)
//   - 방 모델에 충돌체(MeshCollider)를 붙여 물건을 올려놓을 수 있게 함
//   - 집 단위가 커서 어르신 키로 배율(worldScale)을 계산해 모든 크기/속도에 곱함
// 다시 누르면 전에 만든 것을 지우고 처음부터 다시 만든다.
public static class CareSetup
{
    const string ROOT = "Assets/CareRobot";
    const string MAT_DIR = ROOT + "/Materials";
    const string ELDER_FBX = ROOT + "/Elder/Ch39_nonPBR@Orc Idle.fbx";
    const string ELDER_TEX = ROOT + "/Elder/Ch39_1001_Diffuse.png";
    const string ROBOT_PREFAB = "Assets/Prefabs/PlayerRobot.prefab";
    const string ANIM_DIR = "Assets/SourceFiles/StarterAssets/ThirdPersonController/Character/Animations/";

    static readonly string[] OURS = { "CareRobot", "CareSystem", "Medicine", "WaterCup", "Elder", "MedicineTable", "CupTable" };
    static float houseTop = 100f;

    [MenuItem("Tools/Care Robot/팀 환경에 설치 (전부 자동)")]
    static void Install()
    {
        // 0. 어르신 키와 자리 알아내기 (마네킹 또는 전에 만든 어르신)
        Transform oldElder = FindByName("Elder", true);
        Transform mannequin = FindMannequin();
        Transform refBody = (oldElder != null && oldElder.gameObject.activeInHierarchy) ? oldElder : mannequin;
        if (refBody == null)
        {
            EditorUtility.DisplayDialog("Care Robot",
                "어르신(마네킹 EoReuSin)을 못 찾았어요.\nGetStarted_Scene 을 열고 다시 눌러 주세요.", "확인");
            return;
        }
        // 마네킹이 꺼져 있으면 (전에 설치했던 경우) 잠깐 켜서 키를 잰다
        bool wasActive = refBody.gameObject.activeSelf;
        if (!wasActive) refBody.gameObject.SetActive(true);
        Bounds rb = BoundsOf(refBody.gameObject);
        if (!wasActive) refBody.gameObject.SetActive(false);
        float H = rb.size.y;
        if (H < 0.01f) H = 1.7f;
        float S = H / 1.7f;
        Vector3 elderXZ = new Vector3(rb.center.x, 0f, rb.center.z);
        Quaternion elderYaw = Quaternion.Euler(0f, refBody.eulerAngles.y, 0f);

        // 1. 전에 만든 것 지우기
        foreach (string n in OURS)
        {
            Transform t = FindByName(n, true);
            while (t != null)
            {
                Undo.DestroyObjectImmediate(t.gameObject);
                t = FindByName(n, true);
            }
        }

        // 2. 방 모델에 충돌체 (물건 올려놓기, 바닥 찾기용)
        int added = AddHouseColliders();
        houseTop = HouseBounds().max.y + 1f;

        // 3. 바닥 높이
        float floorY = rb.min.y;
        float bestGap = float.MaxValue;
        foreach (RaycastHit h in Physics.RaycastAll(new Vector3(elderXZ.x, rb.max.y + 0.5f * S, elderXZ.z), Vector3.down, H * 3f))
        {
            float gap = Mathf.Abs(h.point.y - rb.min.y);
            if (gap < bestGap) { bestGap = gap; floorY = h.point.y; }
        }

        // 4. 어르신 (얼굴 있는 모델)
        if (mannequin != null)
        {
            Undo.RecordObject(mannequin.gameObject, "Hide mannequin");
            mannequin.gameObject.SetActive(false);
        }
        GameObject elderGo = MakeElder(new Vector3(elderXZ.x, floorY, elderXZ.z), elderYaw, H);
        if (elderGo == null) return;

        // 5. 로봇 자리: 어르신 앞 2.5m 쯤, 비어 있는 바닥
        Vector3 robotPos = FindFreeFloor(elderGo.transform.position, elderGo.transform.forward, 2.5f * S, floorY, S);
        Vector3 toElder = elderGo.transform.position - robotPos; toElder.y = 0f;
        Quaternion robotRot = toElder.sqrMagnitude > 0.001f ? Quaternion.LookRotation(toElder) : Quaternion.identity;
        // 어르신도 로봇을 바라보게 (처음 얼굴 등록용)
        Vector3 toRobot = -toElder;
        if (toRobot.sqrMagnitude > 0.001f) elderGo.transform.rotation = Quaternion.LookRotation(toRobot);

        GameObject robot = MakeRobot(robotPos, robotRot, S, out Camera eye, out CarePicker picker, out CareBrain brain);
        brain.worldScale = S;
        brain.floorY = floorY;
        CareItem elderItem = elderGo.GetComponent<CareItem>();
        brain.elder = elderItem;

        // 6. 약통, 물컵
        GameObject med = MakeMedicine(S);
        GameObject cup = MakeCup(S);
        // 어르신과 같은 방 안, 로봇 왼쪽/오른쪽에 작은 탁자를 놓고 그 위에 올림 (잘 보이게)
        Vector3 ePos = elderGo.transform.position;
        Vector3 fwd = (robotPos - ePos); fwd.y = 0f; fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        Vector3 medTable = FindFreeFloor(ePos, (fwd - right * 1.5f), 3.5f * S, floorY, S, robotPos);
        Vector3 cupTable = FindFreeFloor(ePos, (fwd + right * 1.5f), 3.5f * S, floorY, S, robotPos, medTable);
        string medWhere = PutOnNewTable(med, "MedicineTable", medTable, floorY, S, ePos);
        string cupWhere = PutOnNewTable(cup, "CupTable", cupTable, floorY, S, ePos);

        // 7. 통신, 학습 데이터, Python 자동 실행
        var sys = new GameObject("CareSystem");
        Undo.RegisterCreatedObjectUndo(sys, "Create Care System");
        CareLink link = sys.AddComponent<CareLink>();
        link.eye = eye;
        CareDataset ds = sys.AddComponent<CareDataset>();
        ds.eye = eye;
        sys.AddComponent<CarePythonLauncher>();
        CareViewCam view = sys.AddComponent<CareViewCam>();
        view.robot = robot.transform;
        view.elder = elderGo.transform;
        brain.link = link;
        brain.dataset = ds;

        Selection.activeGameObject = robot;
        if (SceneView.lastActiveSceneView != null)
            SceneView.lastActiveSceneView.Frame(new Bounds(robotPos, Vector3.one * 6f * S), false);
        EditorSceneManager.MarkSceneDirty(robot.scene);

        Debug.Log("[CareSetup] 설치 완료. 배율 " + S.ToString("0.00") + ", 어르신 키 " + H.ToString("0.0") +
                  ", 바닥 y " + floorY.ToString("0.00") + ", 충돌체 " + added + "개 추가");
        EditorUtility.DisplayDialog("Care Robot",
            "설치 완료!\n\n" +
            "어르신: 얼굴 있는 모델로 교체 (마네킹은 꺼 둠)\n" +
            "로봇: 어르신 앞\n" +
            "약통: " + medWhere + "\n" +
            "물컵: " + cupWhere + "\n" +
            "크기 배율: " + S.ToString("0.0") + " (집 단위에 맞춤)\n\n" +
            "Ctrl+S 로 저장하고 ▶\n▶ 하면 로봇이 바로 어르신을 따라다녀요.", "확인");
    }

    // ---------------- 어르신 ----------------
    static GameObject MakeElder(Vector3 feet, Quaternion rot, float height)
    {
        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ELDER_FBX);
        if (model == null)
        {
            EditorUtility.DisplayDialog("Care Robot", "어르신 모델이 없어요:\n" + ELDER_FBX + "\nCareRobot/Elder 폴더를 확인하세요.", "확인");
            return null;
        }
        var root = new GameObject("Elder");
        Undo.RegisterCreatedObjectUndo(root, "Create Elder");
        root.transform.SetPositionAndRotation(feet, rot);

        var body = (GameObject)PrefabUtility.InstantiatePrefab(model);
        body.name = "Body";
        body.transform.SetParent(root.transform, false);
        body.transform.localPosition = Vector3.zero;
        body.transform.localRotation = Quaternion.identity;

        // 키 맞추기
        Bounds b = BoundsOf(body);
        if (b.size.y > 0.0001f) body.transform.localScale *= height / b.size.y;
        b = BoundsOf(body);
        body.transform.position += Vector3.up * (feet.y - b.min.y);

        // URP 에서 분홍색으로 안 보이게 재질 정리
        Material skin = ElderMaterial();
        foreach (Renderer r in body.GetComponentsInChildren<Renderer>(true))
        {
            Material[] mats = r.sharedMaterials;
            bool bad = false;
            foreach (Material m in mats) if (m == null || m.shader == null || !m.shader.name.Contains("Universal")) bad = true;
            if (!bad || skin == null) continue;
            for (int i = 0; i < mats.Length; i++) mats[i] = skin;
            r.sharedMaterials = mats;
        }

        Animator anim = body.GetComponentInChildren<Animator>();
        if (anim != null) anim.applyRootMotion = false;

        CareItem item = root.AddComponent<CareItem>();
        item.itemName = "elder";

        CapsuleCollider cap = root.AddComponent<CapsuleCollider>();
        cap.center = new Vector3(0f, height * 0.5f, 0f);
        cap.height = height;
        cap.radius = height * 0.15f;

        CareElder walker = root.AddComponent<CareElder>();
        walker.idleClip = LoadClip(ANIM_DIR + "Stand--Idle.anim.fbx") ?? LoadClip(ELDER_FBX);
        walker.walkClip = LoadClip(ANIM_DIR + "Locomotion--Walk_N.anim.fbx");
        return root;
    }

    static Material ElderMaterial()
    {
        string path = MAT_DIR + "/ElderSkin.mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        m = NewLit(Color.white);
        Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(ELDER_TEX);
        if (tex != null)
        {
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        }
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.2f);
        EnsureDir();
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static AnimationClip LoadClip(string path)
    {
        foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(path))
            if (o is AnimationClip c && !c.name.StartsWith("__preview__")) return c;
        return null;
    }

    // ---------------- 로봇 ----------------
    static GameObject MakeRobot(Vector3 pos, Quaternion rot, float S, out Camera eye, out CarePicker picker, out CareBrain brain)
    {
        var robot = new GameObject("CareRobot");
        Undo.RegisterCreatedObjectUndo(robot, "Create Care Robot");
        robot.transform.SetPositionAndRotation(pos, rot);
        float robotH = 1.1f * S;

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ROBOT_PREFAB);
        if (prefab != null)
        {
            var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            model.name = "Model";
            model.transform.SetParent(robot.transform, false);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            StripScripts(model);
            // 프리팹 안의 몸(Armature)이 옆(90도)으로 돌아가 있어서 로봇 앞(+Z)을 보게 바로잡음
            foreach (Transform c in model.transform) c.localRotation = Quaternion.identity;
            Bounds b = BoundsOf(model);
            if (b.size.y > 0.0001f) model.transform.localScale *= robotH / b.size.y;
            b = BoundsOf(model);
            model.transform.position += Vector3.up * (pos.y - b.min.y);
            Animator anim = model.GetComponentInChildren<Animator>();
            if (anim != null)
            {
                anim.applyRootMotion = false;
                anim.gameObject.AddComponent<CareRobotBody>();
            }
        }
        else
        {
            // 모델이 없으면 간단한 모양
            Part(PrimitiveType.Capsule, "Body", robot.transform, new Vector3(0f, 0.55f, 0f) * S, new Vector3(0.45f, 0.55f, 0.45f) * S, NewSavedLit("RobotBody", new Color(0.92f, 0.92f, 0.95f)));
            Part(PrimitiveType.Cube, "Head", robot.transform, new Vector3(0f, 1.0f, 0f) * S, new Vector3(0.3f, 0.2f, 0.28f) * S, NewSavedLit("RobotHead", new Color(0.3f, 0.55f, 0.9f)));
        }

        var eyeGo = new GameObject("RobotEye");
        eyeGo.transform.SetParent(robot.transform, false);
        eyeGo.transform.localPosition = new Vector3(0f, robotH * 0.92f, 0.15f * S);
        eye = eyeGo.AddComponent<Camera>();
        eye.fieldOfView = 60f;
        eye.nearClipPlane = 0.05f * S;
        eye.farClipPlane = 40f * S;
        eye.depth = -2;

        var hold = new GameObject("HoldPoint");
        hold.transform.SetParent(robot.transform, false);
        hold.transform.localPosition = new Vector3(0f, robotH * 0.55f, 0.3f * S);

        NavMeshAgent agent = robot.AddComponent<NavMeshAgent>();
        agent.enabled = false;
        picker = robot.AddComponent<CarePicker>();
        picker.holdPoint = hold.transform;
        brain = robot.AddComponent<CareBrain>();
        brain.picker = picker;
        brain.eye = eye;
        return robot;
    }

    // Timmy 로봇 프리팹에서 플레이어 조종 스크립트 등을 빼고 모양 + 동작만 남김
    static void StripScripts(GameObject model)
    {
        for (int pass = 0; pass < 6; pass++)
        {
            var all = new List<Component>();
            foreach (Component c in model.GetComponentsInChildren<Component>(true))
            {
                if (c == null || c is Transform || c is Animator || c is Renderer || c is MeshFilter) continue;
                all.Add(c);
            }
            if (all.Count == 0) break;

            // 다른 컴포넌트가 꼭 필요로 하는 것(RequireComponent)은 나중에 지움
            var needed = new HashSet<Type>();
            foreach (Component c in all)
                foreach (object a in c.GetType().GetCustomAttributes(typeof(RequireComponent), true))
                {
                    var rc = (RequireComponent)a;
                    if (rc.m_Type0 != null) needed.Add(rc.m_Type0);
                    if (rc.m_Type1 != null) needed.Add(rc.m_Type1);
                    if (rc.m_Type2 != null) needed.Add(rc.m_Type2);
                }
            foreach (Component c in all)
            {
                bool isNeeded = false;
                foreach (Type t in needed) if (t.IsInstanceOfType(c) && c.GetType() != typeof(Transform)) isNeeded = true;
                if (!isNeeded) Object.DestroyImmediate(c);
            }
        }
    }

    // ---------------- 약통, 물컵 ----------------
    static GameObject MakeMedicine(float S)
    {
        GameObject med = Part(PrimitiveType.Cylinder, "Medicine", null, Vector3.zero,
                              new Vector3(0.1f, 0.08f, 0.1f) * S, NewSavedLit("MedicineBody", new Color(0.97f, 0.97f, 0.97f)), true);
        Part(PrimitiveType.Cylinder, "Cap", med.transform, new Vector3(0f, 1.15f, 0f), new Vector3(1.05f, 0.25f, 1.05f),
             NewSavedLit("MedicineCap", new Color(1f, 0.55f, 0.1f)), false, true);
        med.AddComponent<CareItem>().itemName = "medicine";
        Undo.RegisterCreatedObjectUndo(med, "Create Medicine");
        return med;
    }

    static GameObject MakeCup(float S)
    {
        GameObject cup = Part(PrimitiveType.Cylinder, "WaterCup", null, Vector3.zero,
                              new Vector3(0.12f, 0.08f, 0.12f) * S, NewSavedLit("Cup", new Color(0.35f, 0.75f, 1f)), true);
        cup.AddComponent<CareItem>().itemName = "cup";
        Undo.RegisterCreatedObjectUndo(cup, "Create Cup");
        return cup;
    }

    // 탁자 높이(사람 키의 30~60%)의 평평하고, 옆에 로봇이 설 바닥이 있는 곳 찾기
    static List<Vector3> FindTableSpots(float floorY, float H, float S, Vector3 elderPos)
    {
        var spots = new List<Vector3>();
        Bounds house = HouseBounds();
        float step = 0.3f * S;
        float top = house.max.y + 1f * S;
        float yMin = floorY + 0.3f * H, yMax = floorY + 0.6f * H;
        for (float x = house.min.x; x <= house.max.x; x += step)
            for (float z = house.min.z; z <= house.max.z; z += step)
            {
                foreach (RaycastHit h in Physics.RaycastAll(new Vector3(x, top, z), Vector3.down, top - floorY + 1f * S))
                {
                    if (h.point.y < yMin || h.point.y > yMax || h.normal.y < 0.95f) continue;
                    if (IsOurs(h.transform)) continue;
                    if (!Flat(h.point, 0.12f * S, H) || !HasFloorBeside(h.point, floorY, H, S)) continue;
                    bool near = false;
                    foreach (Vector3 s in spots) if ((s - h.point).sqrMagnitude < (0.8f * S) * (0.8f * S)) near = true;
                    if (!near) spots.Add(h.point);
                }
            }
        spots.Sort((a, b) => (a - elderPos).sqrMagnitude.CompareTo((b - elderPos).sqrMagnitude));
        return spots;
    }

    static bool Flat(Vector3 p, float r, float H)
    {
        Vector3[] d = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
        foreach (Vector3 v in d)
        {
            bool ok = false;
            foreach (RaycastHit h in Physics.RaycastAll(p + v * r + Vector3.up * 0.2f * H, Vector3.down, 0.3f * H))
                if (Mathf.Abs(h.point.y - p.y) < 0.02f * H) ok = true;
            if (!ok) return false;
        }
        return true;
    }

    static bool HasFloorBeside(Vector3 p, float floorY, float H, float S)
    {
        for (int k = 0; k < 8; k++)
        {
            float a = k * 45f * Mathf.Deg2Rad;
            Vector3 q = new Vector3(p.x + Mathf.Cos(a) * 0.8f * S, floorY + 1.2f * H, p.z + Mathf.Sin(a) * 0.8f * S);
            RaycastHit[] hits = Physics.RaycastAll(q, Vector3.down, 1.4f * H);
            bool floor = false, blocked = false;
            foreach (RaycastHit h in hits)
            {
                if (IsOurs(h.transform)) continue;
                if (Mathf.Abs(h.point.y - floorY) < 0.05f * H) floor = true;
                else if (h.point.y > floorY + 0.05f * H && h.point.y < floorY + 0.7f * H) blocked = true;
            }
            if (floor && !blocked) return true;
        }
        return false;
    }

    static string Place(GameObject obj, List<Vector3> spots, int which, Vector3 elderPos, Vector3 robotPos,
                        float floorY, float S, int side, Vector3? avoid = null)
    {
        Vector3 p;
        string where;
        Vector3? pick = null;
        foreach (Vector3 s in spots)
        {
            if ((s - elderPos).magnitude < 2f * S) continue;                                  // 어르신 바로 옆은 빼기
            if (avoid.HasValue && (s - avoid.Value).magnitude < 2.5f * S) continue;            // 약통과 다른 곳
            pick = s;
            break;
        }
        if (pick == null && spots.Count > which) pick = spots[which];
        if (pick != null)
        {
            p = pick.Value;
            where = "탁자 위 (거리 " + ((p - elderPos).magnitude / S).ToString("0.0") + "m)";
        }
        else
        {
            Vector3 side3 = Vector3.Cross(Vector3.up, (elderPos - robotPos).normalized) * side;
            p = FindFreeFloor(robotPos, side3, 3f * S, floorY, S);
            where = "바닥 (탁자를 못 찾음)";
        }
        obj.transform.position = p;
        Bounds b = BoundsOf(obj);
        obj.transform.position += Vector3.up * (p.y - b.min.y + 0.003f * S);
        return where;
    }

    // 작은 탁자(높이 0.5m)를 만들고 물건을 그 위 가운데에 올림
    static string PutOnNewTable(GameObject obj, string name, Vector3 floorPos, float floorY, float S, Vector3 elderPos)
    {
        var table = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(table, "Create " + name);
        table.transform.position = new Vector3(floorPos.x, floorY, floorPos.z);
        Material wood = NewSavedLit("SideTable", new Color(0.55f, 0.36f, 0.2f));
        float h = 0.5f * S, w = 0.5f * S, top = 0.04f * S, leg = 0.05f * S;
        GameObject topGo = Part(PrimitiveType.Cube, "Top", table.transform, new Vector3(0f, h - top / 2f, 0f), new Vector3(w, top, w), wood, true);
        for (int i = 0; i < 4; i++)
        {
            float x = (i % 2 == 0 ? -1 : 1) * (w / 2f - leg), z = (i < 2 ? -1 : 1) * (w / 2f - leg);
            Part(PrimitiveType.Cube, "Leg" + i, table.transform, new Vector3(x, (h - top) / 2f, z), new Vector3(leg, h - top, leg), wood);
        }
        Vector3 p = new Vector3(floorPos.x, floorY + h, floorPos.z);
        obj.transform.position = p;
        Bounds b = BoundsOf(obj);
        obj.transform.position += Vector3.up * (p.y - b.min.y + 0.003f * S);
        return "새 탁자 위 (어르신에게서 " + ((floorPos - elderPos).magnitude / S).ToString("0.0") + "m)";
    }

    // ---------------- 도구 ----------------
    static Vector3 FindFreeFloor(Vector3 from, Vector3 dir, float dist, float floorY, float S, params Vector3[] avoid)
    {
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.001f) dir = Vector3.forward;
        dir.Normalize();
        for (int k = 0; k < 16; k++)
        {
            float ang = (k % 2 == 0 ? 1 : -1) * (k / 2) * 25f;
            foreach (float d in new[] { dist, dist * 0.7f, dist * 1.3f })
            {
                Vector3 p = from + Quaternion.Euler(0f, ang, 0f) * dir * d;
                bool far = true;
                foreach (Vector3 a in avoid)
                {
                    Vector3 dd = a - p; dd.y = 0f;
                    if (dd.magnitude < 2f * S) far = false;
                }
                if (far && ClearArea(p, floorY, S) && LineClear(from, p, floorY, S)) return new Vector3(p.x, floorY, p.z);
            }
        }
        Vector3 q = from + dir * dist;
        return new Vector3(q.x, floorY, q.z);
    }

    // 가운데와 주변 4곳(0.6m)이 모두 비어 있는 바닥인지
    static bool ClearArea(Vector3 p, float floorY, float S)
    {
        float r = 0.6f * S;
        return ClearFloor(p, floorY, S) &&
               ClearFloor(p + Vector3.right * r, floorY, S) && ClearFloor(p + Vector3.left * r, floorY, S) &&
               ClearFloor(p + Vector3.forward * r, floorY, S) && ClearFloor(p + Vector3.back * r, floorY, S);
    }

    static bool ClearFloor(Vector3 p, float floorY, float S)
    {
        float top = Mathf.Max(houseTop, floorY + 3f * S);
        RaycastHit[] hits = Physics.RaycastAll(new Vector3(p.x, top, p.z), Vector3.down, top - floorY + 0.5f * S);
        bool floor = false;
        foreach (RaycastHit h in hits)
        {
            if (IsOurs(h.transform)) continue;
            if (Mathf.Abs(h.point.y - floorY) < 0.08f * S) floor = true;
            else if (h.point.y > floorY + 0.08f * S) return false;
        }
        return floor;
    }

    static bool LineClear(Vector3 a, Vector3 b, float floorY, float S)
    {
        Vector3 from = new Vector3(a.x, floorY + 0.5f * S, a.z);
        Vector3 to = new Vector3(b.x, floorY + 0.5f * S, b.z);
        foreach (RaycastHit h in Physics.RaycastAll(from, (to - from).normalized, (to - from).magnitude))
            if (!IsOurs(h.transform)) return false;
        return true;
    }

    static bool IsOurs(Transform t)
    {
        if (t.GetComponentInParent<CareItem>() != null) return true;
        if (t.GetComponentInParent<CareBrain>() != null) return true;
        return false;
    }

    // 집(방, 화장실 등) 모델에 MeshCollider 붙이기
    static int AddHouseColliders()
    {
        int n = 0;
        foreach (MeshRenderer r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (r.GetComponent<Collider>() != null) continue;
            if (IsOurs(r.transform)) continue;
            bool door = false;
            foreach (MonoBehaviour mb in r.GetComponentsInParent<MonoBehaviour>())
                if (mb != null && mb.GetType().Name.Contains("Door")) door = true;
            if (door) continue;
            MeshFilter mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            Undo.AddComponent<MeshCollider>(r.gameObject).sharedMesh = mf.sharedMesh;
            n++;
        }
        Physics.SyncTransforms();
        return n;
    }

    static Bounds HouseBounds()
    {
        bool has = false;
        Bounds b = new Bounds();
        foreach (MeshCollider c in Object.FindObjectsByType<MeshCollider>(FindObjectsSortMode.None))
        {
            if (IsOurs(c.transform)) continue;
            if (!has) { b = c.bounds; has = true; } else b.Encapsulate(c.bounds);
        }
        return b;
    }

    static Transform FindMannequin()
    {
        Transform t = FindByName("EoReuSin", false);
        if (t != null) return t;
        foreach (MonoBehaviour mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            if (mb != null && mb.GetType().Name == "CharacterMove") return mb.transform;
        return FindByName("EoReuSin", true);
    }

    static Transform FindByName(string name, bool includeInactive)
    {
        var scene = EditorSceneManager.GetActiveScene();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == name && (includeInactive || root.activeInHierarchy)) return root.transform;
        }
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Transform t in root.GetComponentsInChildren<Transform>(includeInactive))
                if (t.name == name && (includeInactive || t.gameObject.activeInHierarchy) && t.parent != null &&
                    Array.IndexOf(OURS, name) < 0)
                    return t;
        return null;
    }

    static Bounds BoundsOf(GameObject g)
    {
        Renderer[] rs = g.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(g.transform.position, Vector3.zero);
        Bounds b = rs[0].bounds;
        foreach (Renderer r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    static GameObject Part(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale,
                           Material mat, bool keepCollider = false, bool local = false)
    {
        GameObject g = GameObject.CreatePrimitive(type);
        g.name = name;
        if (parent != null)
        {
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
        }
        else g.transform.position = pos;
        g.transform.localScale = scale;
        if (!keepCollider) Object.DestroyImmediate(g.GetComponent<Collider>());
        g.GetComponent<Renderer>().sharedMaterial = mat;
        return g;
    }

    static void EnsureDir()
    {
        if (!Directory.Exists(MAT_DIR)) Directory.CreateDirectory(MAT_DIR);
    }

    static Material NewLit(Color c)
    {
        Shader sh = null;
        if (GraphicsSettings.currentRenderPipeline != null) sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        var m = new Material(sh);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        return m;
    }

    static Material NewSavedLit(string name, Color c)
    {
        EnsureDir();
        string path = MAT_DIR + "/" + name + ".mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        m = NewLit(c);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }
}
