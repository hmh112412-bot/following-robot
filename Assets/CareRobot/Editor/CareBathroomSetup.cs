using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 메뉴: Tools > Care Robot > 화장실 영역 만들기
//
// Scene 화면 가운데에 화장실 영역(초록 상자)과 문 앞 대기 지점(주황 공)을 만든다.
// 만든 뒤 상자를 화장실에 맞게 옮기고 늘리고, 주황 공을 문 바로 바깥에 두면 됨.
// 이미 있으면 새로 만들지 않고 선택만 한다.
public static class CareBathroomSetup
{
    [MenuItem("Tools/Care Robot/화장실 영역 만들기")]
    static void Create()
    {
        CareBathroom old = Object.FindAnyObjectByType<CareBathroom>();
        if (old != null)
        {
            Selection.activeGameObject = old.gameObject;
            EditorGUIUtility.PingObject(old.gameObject);
            return;
        }

        CareBrain brain = Object.FindAnyObjectByType<CareBrain>();
        float S = brain != null ? Mathf.Max(brain.worldScale, 0.0001f) : 1f;
        Vector3 at = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
        if (brain != null) at.y = brain.floorY != 0f ? brain.floorY : brain.transform.position.y;

        var zone = new GameObject("Bathroom");
        Undo.RegisterCreatedObjectUndo(zone, "화장실 영역 만들기");
        zone.transform.position = at;
        zone.transform.localScale = new Vector3(2.5f, 2.5f, 2.5f) * S;
        CareBathroom bath = zone.AddComponent<CareBathroom>();

        var door = new GameObject("DoorWaitPoint");
        door.transform.SetParent(zone.transform, false);
        door.transform.localPosition = new Vector3(0f, 0f, -0.8f);   // 상자 앞면(-0.5) 바깥
        bath.doorPoint = door.transform;

        Selection.activeGameObject = zone;
        EditorSceneManager.MarkSceneDirty(zone.scene);
        Debug.Log("[CareBathroom] 화장실 영역을 만들었어요. 초록 상자를 화장실에 맞추고, 주황 공(DoorWaitPoint)을 문 바로 바깥에 두세요");
    }
}
