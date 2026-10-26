using UnityEngine;
using UnityEngine.InputSystem;

// Game 화면 카메라
//   O 키로 바꾸기:  로봇 뒤에서 보기(기본) -> 위에서 보기 -> 원래 카메라
public class CareViewCam : MonoBehaviour
{
    public Transform robot;
    public Transform elder;
    public int mode = 0;          // 0 로봇 뒤, 1 위에서, 2 원래 카메라

    Camera cam;
    Vector3 origPos;
    Quaternion origRot;

    void Start()
    {
        // 로봇 눈 카메라(로봇 안에 있는 카메라)는 절대 움직이면 안 됨 -> 1인칭 화면 유지
        cam = Camera.main;
        if (cam != null && robot != null && cam.transform.IsChildOf(robot)) cam = null;
        if (cam == null)
            foreach (Camera c in FindObjectsByType<Camera>(FindObjectsSortMode.None))
                if (robot == null || !c.transform.IsChildOf(robot)) { cam = c; break; }
        if (cam != null) { origPos = cam.transform.position; origRot = cam.transform.rotation; }
    }

    void LateUpdate()
    {
        if (cam == null || robot == null) return;
        var kb = Keyboard.current;
        if (kb != null && kb.oKey.wasPressedThisFrame)
        {
            mode = (mode + 1) % 3;
            if (mode == 2) cam.transform.SetPositionAndRotation(origPos, origRot);
        }
        if (mode == 2) return;

        float s = CareScale.S;
        Vector3 look = elder != null ? (robot.position + elder.position) * 0.5f : robot.position;
        look.y = robot.position.y + 0.8f * s;
        Vector3 want;
        if (mode == 0)
            want = robot.position - robot.forward * 2.8f * s + Vector3.up * 2.2f * s;
        else
            want = look + new Vector3(0f, 9f * s, -3f * s);

        float k = 1f - Mathf.Exp(-4f * Time.deltaTime);
        cam.transform.position = Vector3.Lerp(cam.transform.position, want, k);
        Quaternion rot = Quaternion.LookRotation(look - cam.transform.position, Vector3.up);
        cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, rot, k);
        cam.nearClipPlane = 0.05f * s;
    }
}
