
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

public class RandomFallController_Backup : MonoBehaviour
{
    [Header("캐릭터 연결")]
    public Transform visualModel;
    public Transform skeletonRoot;
    public MonoBehaviour movementScript;
    public UpperBodyBounce upperBodyBounce;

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

    private bool hasFallen = false;
    private bool alertTriggered = false;
    private bool fallAnimationFinished = false;

    private float fallTimer = 0f;

    private Quaternion originalRotation;

    private Quaternion spine01Original;
    private Quaternion spine02Original;
    private Quaternion spine03Original;

    void Start()
    {
        // 몸 전체의 원래 회전값 저장
        if (skeletonRoot != null)
        {
            originalRotation = skeletonRoot.localRotation;
        }

        // 척추 관절의 원래 회전값 저장
        if (spine01 != null)
            spine01Original = spine01.localRotation;

        if (spine02 != null)
            spine02Original = spine02.localRotation;

        if (spine03 != null)
            spine03Original = spine03.localRotation;
    }

    void Update()
    {
        // F키를 누르면 낙상 시작
        if (Keyboard.current != null &&
            Keyboard.current.fKey.wasPressedThisFrame &&
            !hasFallen)
        {
            StartFall();
        }

        // 낙상이 끝난 후 5초 동안 일어나지 않으면 감지
        if (hasFallen &&
            fallAnimationFinished &&
            !alertTriggered)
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
            Debug.LogWarning(
                "Skeleton Root를 연결해주세요."
            );
            return;
        }

        // 바닥 감지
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
            Debug.Log(
                "바닥 감지 성공: " + hit.collider.name
            );
        }
        else
        {
            Debug.LogWarning("바닥 감지 실패!");
        }

        // 낙상 상태 초기화
        hasFallen = true;
        fallTimer = 0f;
        fallAnimationFinished = false;
        alertTriggered = false;

        // 걷기 중지
        if (movementScript != null)
            movementScript.enabled = false;

        // 상체 움직임 중지
        if (upperBodyBounce != null)
            upperBodyBounce.enabled = false;

        // 앞, 뒤, 왼쪽, 오른쪽 중 랜덤 선택
        int fallDirection = Random.Range(0, 4);

        string directionName = "";

        switch (fallDirection)
        {
            case 0:
                directionName = "앞";
                break;

            case 1:
                directionName = "뒤";
                break;

            case 2:
                directionName = "왼쪽";
                break;

            case 3:
                directionName = "오른쪽";
                break;
        }

        Debug.Log(
            "선택된 낙상 방향: " + directionName
        );

        StartCoroutine(
            FallAnimation(fallDirection)
        );
    }

    IEnumerator FallAnimation(int fallDirection)
    {
        float elapsed = 0f;

        Quaternion startRotation =
            skeletonRoot.localRotation;

        Vector3 startPosition =
            skeletonRoot.localPosition;

        // 낙상 방향별 회전축 설정
        Vector3 fallAxis = Vector3.right;
        float directionSign = 1f;

        switch (fallDirection)
        {
            case 0: // 앞
                fallAxis = Vector3.right;
                directionSign = 1f;
                break;

            case 1: // 뒤
                fallAxis = Vector3.right;
                directionSign = -1f;
                break;

            case 2: // 왼쪽
                fallAxis = Vector3.forward;
                directionSign = 1f;
                break;

            case 3: // 오른쪽
                fallAxis = Vector3.forward;
                directionSign = -1f;
                break;
        }

        // 몸 전체의 목표 회전
        Quaternion targetRotation =
            originalRotation *
            Quaternion.AngleAxis(
                fallAngle * directionSign,
                fallAxis
            );

        Vector3 targetPosition =
            startPosition + Vector3.down * fallDownDistance;

        // 척추 관절의 목표 회전
        Quaternion bodyBend =
            Quaternion.AngleAxis(
                spineBendAngle * directionSign,
                fallAxis
            );

        float duration =
            Mathf.Max(0.01f, fallDuration);

        // 1단계: 몸과 척추를 함께 기울이기
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;

            float t =
                Mathf.Clamp01(elapsed / duration);

            float smoothT =
                t * t * (3f - 2f * t);

            // 몸 전체 회전
            skeletonRoot.localRotation =
                Quaternion.Slerp(
                    startRotation,
                    targetRotation,
                    smoothT
                );

            // 첫 번째 척추 회전
            if (spine01 != null)
            {
                spine01.localRotation =
                    Quaternion.Slerp(
                        spine01Original,
                        spine01Original * bodyBend,
                        smoothT
                    );
            }

            // 두 번째 척추 회전
            if (spine02 != null)
            {
                spine02.localRotation =
                    Quaternion.Slerp(
                        spine02Original,
                        spine02Original * bodyBend,
                        smoothT
                    );
            }

            // 세 번째 척추 회전
            if (spine03 != null)
            {
                spine03.localRotation =
                    Quaternion.Slerp(
                        spine03Original,
                        spine03Original * bodyBend,
                        smoothT
                    );
            }

            skeletonRoot.localPosition =
                Vector3.Lerp(
                    startPosition,
                    targetPosition,
                    smoothT
                );

            yield return null;
        }

        // 최종 회전값 적용
        skeletonRoot.localRotation = targetRotation;
        skeletonRoot.localPosition = targetPosition;

        if (spine01 != null)
            spine01.localRotation =
                spine01Original * bodyBend;

        if (spine02 != null)
            spine02.localRotation =
                spine02Original * bodyBend;

        if (spine03 != null)
            spine03.localRotation =
                spine03Original * bodyBend;

        // 2단계: 바닥 높이 확인
        if (visualModel != null)
        {
            SkinnedMeshRenderer mesh =
                visualModel.GetComponent<SkinnedMeshRenderer>();

            if (mesh != null)
            {
                // 변경된 뼈대 자세를 메시에도 반영
                yield return null;

                float bodyBottom = mesh.bounds.min.y;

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
                    float correction =
                        hit.point.y - bodyBottom + 0.03f;

                    Vector3 startPos =
                        skeletonRoot.position;

                    Vector3 endPos =
                        startPos + Vector3.up * correction;

                    // 3단계: 바닥 높이에 맞게 이동
                    float moveTime = 0f;
                    float moveDuration = 0.5f;

                    while (moveTime < moveDuration)
                    {
                        moveTime += Time.deltaTime;

                        float t = Mathf.Clamp01(
                            moveTime / moveDuration
                        );

                        float smoothT =
                            t * t * (3f - 2f * t);

                        skeletonRoot.position =
                            Vector3.Lerp(
                                startPos,
                                endPos,
                                smoothT
                            );

                        yield return null;
                    }

                    skeletonRoot.position = endPos;

                    Debug.Log(
                        "낙상 완료: " + correction
                    );
                }
            }
        }

        // 낙상 완료 후 5초 타이머 시작
        fallAnimationFinished = true;
        fallTimer = 0f;

        Debug.Log(
            "낙상 완료! 5초 감지 시작"
        );
    }
}
