
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

public class RandomFallController : MonoBehaviour
{
    [Header("캐릭터 연결")]
    public Transform visualModel;
    public Transform skeletonRoot;
    public MonoBehaviour movementScript;
    public UpperBodyBounce upperBodyBounce;

    [Header("침대 눕기 상태")]
    public BedLieController bedLieController;

    [Header("낙상용 상체 관절")]
    public Transform spine01;
    public Transform spine02;
    public Transform spine03;

    [Header("낙상 설정")]
    public float detectionTime = 5f;
    public float fallAngle = 90f;
    public float fallDuration = 1.5f;

    [Header("상체 숙이기")]
    public float spineBendAngle = 10f;

    [Header("바닥 위치 보정")]
    public float fallDownDistance = 0f;

    [Header("바닥 자동 감지")]
    public LayerMask groundLayer = ~0;
    public float groundCheckDistance = 5f;

    [Header("일어나기 설정")]
    public float getUpDuration = 1.5f;

    private bool hasFallen = false;
    public bool IsFallen => hasFallen || isGettingUp;

    private bool alertTriggered = false;
    private bool fallAnimationFinished = false;
    private bool isGettingUp = false;
    private float fallTimer = 0f;

    private Quaternion originalRotation;
    private Quaternion spine01Original;
    private Quaternion spine02Original;
    private Quaternion spine03Original;

    private Vector3 standingRootPosition;

    void Start()
    {
        if (skeletonRoot != null)
        {
            originalRotation = skeletonRoot.localRotation;
            standingRootPosition = skeletonRoot.localPosition;
        }

        if (spine01 != null)
            spine01Original = spine01.localRotation;

        if (spine02 != null)
            spine02Original = spine02.localRotation;

        if (spine03 != null)
            spine03Original = spine03.localRotation;
    }

    void Update()
    {
        // F키로 낙상 시작
        if (Keyboard.current != null &&
         Keyboard.current.fKey.wasPressedThisFrame &&
        !hasFallen &&
        !isGettingUp &&
         (bedLieController == null ||
        !bedLieController.IsRestingInBed))
        {
            StartFall();
        }

        // 낙상 완료 후 5초 동안 일어나지 않으면 감지
        if (hasFallen &&
            fallAnimationFinished &&
            !alertTriggered &&
            !isGettingUp)
        {
            fallTimer += Time.deltaTime;

            if (fallTimer >= detectionTime)
            {
                alertTriggered = true;

                Debug.Log(
                    "낙상 감지! 5초 동안 일어나지 않았습니다."
                );
            }
        }
    }

    void StartFall()
    {
        if (skeletonRoot == null)
        {
            Debug.LogWarning("Skeleton Root를 연결해주세요.");
            return;
        }

        if (visualModel == null ||
            visualModel.GetComponent<SkinnedMeshRenderer>() == null)
        {
            Debug.LogWarning(
                "Visual Model에 SkinnedMeshRenderer가 필요합니다."
            );
            return;
        }

        hasFallen = true;
        alertTriggered = false;
        fallAnimationFinished = false;
        isGettingUp = false;
        fallTimer = 0f;

        // 낙상 직전 위치 저장
        standingRootPosition = skeletonRoot.localPosition;

        // 기존 걷기 기능 정지
        if (movementScript != null)
            movementScript.enabled = false;

        if (upperBodyBounce != null)
            upperBodyBounce.enabled = false;

        // 랜덤 방향 선택
        int direction = Random.Range(0, 4);

        string[] names = { "앞", "뒤", "왼쪽", "오른쪽" };

        Debug.Log("선택된 낙상 방향: " + names[direction]);

        StartCoroutine(FallAnimation(direction));
    }

    IEnumerator FallAnimation(int direction)
    {
        SkinnedMeshRenderer mesh =
            visualModel.GetComponent<SkinnedMeshRenderer>();

        Quaternion startRotation = skeletonRoot.localRotation;

        Vector3 axis = Vector3.right;
        float sign = 1f;

        switch (direction)
        {
            case 0:
                axis = Vector3.right;
                sign = 1f;
                break;

            case 1:
                axis = Vector3.right;
                sign = -1f;
                break;

            case 2:
                axis = Vector3.forward;
                sign = 1f;
                break;

            case 3:
                axis = Vector3.forward;
                sign = -1f;
                break;
        }

        Quaternion targetRotation =
            startRotation *
            Quaternion.AngleAxis(fallAngle * sign, axis);

        Quaternion bodyBend =
            Quaternion.AngleAxis(spineBendAngle * sign, axis);

        // 바닥 높이 측정
        float groundY = mesh.bounds.min.y;

        Vector3 rayStart =
            transform.position + Vector3.up * 2f;

        if (Physics.Raycast(
            rayStart,
            Vector3.down,
            out RaycastHit hit,
            groundCheckDistance,
            groundLayer,
            QueryTriggerInteraction.Ignore))
        {
            groundY = hit.point.y;
        }
        else
        {
            Debug.LogWarning(
                "바닥 감지 실패! 현재 메시 높이를 기준으로 진행합니다."
            );
        }

        float duration = Mathf.Max(0.01f, fallDuration);
        float elapsed = 0f;

        // 쓰러지는 애니메이션
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;

            float t = Mathf.Clamp01(elapsed / duration);
            float smoothT = t * t * (3f - 2f * t);

            skeletonRoot.localRotation =
                Quaternion.Slerp(
                    startRotation,
                    targetRotation,
                    smoothT
                );

            if (spine01 != null)
            {
                spine01.localRotation =
                    Quaternion.Slerp(
                        spine01Original,
                        spine01Original * bodyBend,
                        smoothT
                    );
            }

            if (spine02 != null)
            {
                spine02.localRotation =
                    Quaternion.Slerp(
                        spine02Original,
                        spine02Original * bodyBend,
                        smoothT
                    );
            }

            if (spine03 != null)
            {
                spine03.localRotation =
                    Quaternion.Slerp(
                        spine03Original,
                        spine03Original * bodyBend,
                        smoothT
                    );
            }

            Physics.SyncTransforms();

            float bottomY = mesh.bounds.min.y;
            float correction = groundY + 0.03f - bottomY;

            Vector3 position = skeletonRoot.position;
            position.y += correction;
            skeletonRoot.position = position;

            yield return null;
        }

        skeletonRoot.localRotation = targetRotation;

        if (spine01 != null)
            spine01.localRotation = spine01Original * bodyBend;

        if (spine02 != null)
            spine02.localRotation = spine02Original * bodyBend;

        if (spine03 != null)
            spine03.localRotation = spine03Original * bodyBend;

        yield return null;

        float finalCorrection =
            groundY + 0.03f - mesh.bounds.min.y;

        skeletonRoot.position +=
            Vector3.up * finalCorrection;

        fallAnimationFinished = true;
        fallTimer = 0f;

        Debug.Log("낙상 완료! 5초 감지 시작");
    }

    // I'm OK 버튼에서 호출할 함수
    public void GetUp()
    {
        if (!hasFallen ||
            !fallAnimationFinished ||
            isGettingUp)
        {
            return;
        }

        StartCoroutine(GetUpAnimation());
    }

    IEnumerator GetUpAnimation()
    {
        isGettingUp = true;
        fallAnimationFinished = false;

        Quaternion startRotation =
            skeletonRoot.localRotation;

        Vector3 startPosition =
            skeletonRoot.localPosition;

        Quaternion spine01Start = spine01 != null
            ? spine01.localRotation
            : Quaternion.identity;

        Quaternion spine02Start = spine02 != null
            ? spine02.localRotation
            : Quaternion.identity;

        Quaternion spine03Start = spine03 != null
            ? spine03.localRotation
            : Quaternion.identity;

        float duration = Mathf.Max(0.01f, getUpDuration);
        float elapsed = 0f;

        // 1.5초 동안 서서히 일어나기
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;

            float t = Mathf.Clamp01(elapsed / duration);
            float smoothT = t * t * (3f - 2f * t);

            skeletonRoot.localRotation =
                Quaternion.Slerp(
                    startRotation,
                    originalRotation,
                    smoothT
                );

            skeletonRoot.localPosition =
                Vector3.Lerp(
                    startPosition,
                    standingRootPosition,
                    smoothT
                );

            if (spine01 != null)
            {
                spine01.localRotation =
                    Quaternion.Slerp(
                        spine01Start,
                        spine01Original,
                        smoothT
                    );
            }

            if (spine02 != null)
            {
                spine02.localRotation =
                    Quaternion.Slerp(
                        spine02Start,
                        spine02Original,
                        smoothT
                    );
            }

            if (spine03 != null)
            {
                spine03.localRotation =
                    Quaternion.Slerp(
                        spine03Start,
                        spine03Original,
                        smoothT
                    );
            }

            yield return null;
        }

        // 원래 서 있던 자세와 위치 복구
        skeletonRoot.localRotation = originalRotation;
        skeletonRoot.localPosition = standingRootPosition;

        if (spine01 != null)
            spine01.localRotation = spine01Original;

        if (spine02 != null)
            spine02.localRotation = spine02Original;

        if (spine03 != null)
            spine03.localRotation = spine03Original;

        // 낙상 상태 초기화
        hasFallen = false;
        alertTriggered = false;
        fallAnimationFinished = false;
        fallTimer = 0f;
        isGettingUp = false;

        // 기존 걷기 기능 복구
        if (movementScript != null)
            movementScript.enabled = true;

        if (upperBodyBounce != null)
            upperBodyBounce.enabled = true;

        Debug.Log("할머니가 다시 일어났습니다.");
    }
}
