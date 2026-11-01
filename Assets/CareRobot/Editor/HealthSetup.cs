using SeniorHealth;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 메뉴: Tools > Care Robot > 건강 체크 설치 (혈압·혈당)
//
// "팀 환경에 설치" 로 로봇과 어르신을 만든 Scene 에 건강 체크를 붙인다.
//   - HealthSystem 오브젝트: SimClock, HealthApiClient, HealthServerLauncher, HealthDebugHud
//   - 어르신(CareItem "elder"): SeniorVitals, HealthScenarioDriver
//   - 로봇(CareBrain): RobotHealthMonitor
//   - Player Settings 의 "Allow downloads over HTTP" 를 허용 (127.0.0.1 판단 서버를 http 로 부르기 때문)
// "팀 환경에 설치" 를 다시 누르면 로봇과 어르신이 새로 만들어지므로 이 메뉴도 다시 눌러야 한다.
public static class HealthSetup
{
    [MenuItem("Tools/Care Robot/건강 체크 설치 (혈압·혈당)")]
    static void Install()
    {
        var brain = Object.FindFirstObjectByType<CareBrain>();
        if (brain == null)
        {
            EditorUtility.DisplayDialog("건강 체크", "로봇(CareBrain)을 못 찾았어요.\n먼저 Tools > Care Robot > 팀 환경에 설치 를 눌러 주세요.", "확인");
            return;
        }
        CareItem elder = brain.elder;
        if (elder == null)
            foreach (var it in Object.FindObjectsByType<CareItem>(FindObjectsSortMode.None))
                if (it.itemName == "elder") elder = it;
        if (elder == null)
        {
            EditorUtility.DisplayDialog("건강 체크", "어르신(CareItem elder)을 못 찾았어요.", "확인");
            return;
        }

        var sys = GameObject.Find("HealthSystem");
        if (sys == null)
        {
            sys = new GameObject("HealthSystem");
            Undo.RegisterCreatedObjectUndo(sys, "Create Health System");
        }
        GetOrAdd<SimClock>(sys);
        var api = GetOrAdd<HealthApiClient>(sys);
        GetOrAdd<HealthServerLauncher>(sys);
        var hud = GetOrAdd<HealthDebugHud>(sys);

        var vitals = GetOrAdd<SeniorVitals>(elder.gameObject);
        var driver = GetOrAdd<HealthScenarioDriver>(elder.gameObject);
        var monitor = GetOrAdd<RobotHealthMonitor>(brain.gameObject);

        Undo.RecordObjects(new Object[] { driver, monitor, hud }, "Wire Health System");
        driver.senior = vitals;
        monitor.senior = vitals;
        monitor.api = api;
        monitor.brain = brain;
        hud.senior = vitals;
        hud.monitor = monitor;

        PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;

        EditorSceneManager.MarkSceneDirty(brain.gameObject.scene);
        Selection.activeGameObject = elder.gameObject;
        EditorUtility.DisplayDialog("건강 체크",
            "설치했어요. Scene 을 저장(Ctrl+S)한 뒤 ▶ 하세요.\n\n" +
            "어르신의 SeniorVitals 에서 프리셋(Healthy / Hypertensive / Diabetic)을 고르고\n" +
            "컴포넌트 메뉴(⋮)의 Apply Preset 을 누르면 기준값이 바뀌어요.", "확인");
    }

    static T GetOrAdd<T>(GameObject go) where T : Component
    {
        var c = go.GetComponent<T>();
        return c != null ? c : Undo.AddComponent<T>(go);
    }
}
