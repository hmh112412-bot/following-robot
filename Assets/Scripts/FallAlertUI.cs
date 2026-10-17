
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

public class FallAlertUI : MonoBehaviour
{
    [Header("기존 낙상 감지")]
    public RandomFallController fallController;

    [Header("경고 UI")]
    public GameObject fallWarningPanel;
    public Button imOKButton;
    public TMP_Text warningText;

    [Header("응답 대기 시간")]
    public float responseTime = 10f;

    [Header("정상 응답 표시 시간")]
    public float okMessageTime = 2f;

    private FieldInfo alertField;

    private bool warningStarted = false;
    private bool emergencyTriggered = false;
    private bool waitingForReset = false;

    private Coroutine responseCoroutine;
    private Coroutine okCoroutine;

    void Start()
    {
        // 게임 시작 시 경고창 숨기기
        if (fallWarningPanel != null)
            fallWarningPanel.SetActive(false);

        // 기존 I'm OK 버튼 숨기기
        if (imOKButton != null)
            imOKButton.gameObject.SetActive(false);

        // Inspector 연결 확인
        if (fallController == null ||
            fallWarningPanel == null ||
            warningText == null)
        {
            Debug.LogError(
                "FallAlertUI의 Inspector 연결을 확인해주세요."
            );

            enabled = false;
            return;
        }

        // 기존 낙상 감지 변수 연결
        alertField = typeof(RandomFallController).GetField(
            "alertTriggered",
            BindingFlags.NonPublic | BindingFlags.Instance
        );

        if (alertField == null)
        {
            Debug.LogError(
                "RandomFallController의 alertTriggered를 찾지 못했습니다."
            );

            enabled = false;
        }
    }

    void Update()
    {
        if (fallController == null || alertField == null)
            return;

        bool detected =
            (bool)alertField.GetValue(fallController);

        // 일어난 뒤 낙상 상태 초기화 확인
        if (waitingForReset)
        {
            if (!detected)
            {
                waitingForReset = false;
                emergencyTriggered = false;
            }

            return;
        }

        // 낙상 감지 시 경고창 표시
        if (detected &&
            !warningStarted &&
            !emergencyTriggered)
        {
            warningStarted = true;
            ShowWarning();
        }

        // 경고창 표시 중 E키로 정상 응답
        if (warningStarted &&
            !emergencyTriggered &&
            Keyboard.current != null &&
            Keyboard.current.eKey.wasPressedThisFrame)
        {
            OnImOK();
        }
    }

    void ShowWarning()
    {
        fallWarningPanel.SetActive(true);

        // 빨간색 경고 + 흰색 확인 문구
        warningText.text =
            "<color=#FF0000><b>FALL DETECTED!</b></color>\n" +
            "<color=#FFFFFF>Are you okay?</color>";

        // 기존 버튼은 숨긴 상태 유지
        if (imOKButton != null)
            imOKButton.gameObject.SetActive(false);

        Debug.Log("낙상 감지! E키 응답 대기 시작");

        responseCoroutine =
            StartCoroutine(WaitForResponse());
    }

    IEnumerator WaitForResponse()
    {
        yield return new WaitForSeconds(responseTime);

        responseCoroutine = null;

        if (warningStarted && !emergencyTriggered)
        {
            emergencyTriggered = true;

            // 10초 동안 응답이 없으면 응급 경고
            warningText.text =
                "<color=#FF0000><b>EMERGENCY ALERT!</b></color>\n" +
                "<color=#FFFFFF>No response detected.</color>";

            Debug.LogWarning(
                "응급상황! 10초 동안 응답이 없습니다."
            );
        }
    }

    // E키를 누르면 정상 응답 처리
    public void OnImOK()
    {
        if (!warningStarted || emergencyTriggered)
            return;

        // 응급 알림 타이머 중지
        if (responseCoroutine != null)
        {
            StopCoroutine(responseCoroutine);
            responseCoroutine = null;
        }

        warningStarted = false;
        waitingForReset = true;

        // 초록색 I'm OK + 흰색 Response confirmed
        warningText.text =
            "<color=#00FF00><b>I'm OK</b></color>\n" +
            "<color=#FFFFFF>Response confirmed</color>";

        Debug.Log(
            "정상 응답 확인! 할머니가 일어납니다."
        );

        // 기존 일어나기 기능 실행
        fallController.GetUp();

        // 2초 후 정상 응답 메시지 숨기기
        if (okCoroutine != null)
            StopCoroutine(okCoroutine);

        okCoroutine =
            StartCoroutine(HideOKMessage());
    }

    IEnumerator HideOKMessage()
    {
        yield return new WaitForSeconds(okMessageTime);

        if (fallWarningPanel != null)
            fallWarningPanel.SetActive(false);

        okCoroutine = null;
    }
}
