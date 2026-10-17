
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

public class BedLieController : MonoBehaviour
{
    [Header("침대 위치")]
    public Transform bedLiePoint;

    [Header("낙상 감지 연결")]
    public RandomFallController fallController;

    [Header("캐릭터 연결")]
    public Transform skeletonRoot;
    public MonoBehaviour movementScript;
    public MonoBehaviour upperBodyBounce;

    [Header("캐릭터 외형")]
    public SkinnedMeshRenderer characterMesh;

    [Header("눕기 설정")]
    public float lieDuration = 1.5f;
    public float lieAngle = 90f;
    public float bedHeightOffset = 0.05f;

    [Header("머리 방향")]
    public float headDirectionOffset = 0f;

    private bool isLying = false;
    private bool isMoving = false;

    public bool IsRestingInBed => isLying || isMoving;

    private Vector3 standingPosition;
    private Quaternion standingRotation;
    private Vector3 standingRootPosition;
    private Quaternion standingRootRotation;

    void Start()
    {
        if (characterMesh == null)
            characterMesh = GetComponentInChildren<SkinnedMeshRenderer>();

        if (skeletonRoot != null)
        {
            standingRootPosition = skeletonRoot.localPosition;
            standingRootRotation = skeletonRoot.localRotation;
        }
    }

    void Update()
    {
        if (Keyboard.current == null)
            return;

        if (Keyboard.current.bKey.wasPressedThisFrame &&
            !isMoving &&
            (fallController == null || !fallController.IsFallen))
        {
            if (!isLying)
                StartCoroutine(LieDown());
            else
                StartCoroutine(GetUp());
        }
    }

    IEnumerator LieDown()
    {
        if (bedLiePoint == null || skeletonRoot == null)
        {
            Debug.LogWarning("BedLiePoint 또는 SkeletonRoot 연결 필요!");
            yield break;
        }

        isMoving = true;

        standingPosition = transform.position;
        standingRotation = transform.rotation;
        standingRootPosition = skeletonRoot.localPosition;
        standingRootRotation = skeletonRoot.localRotation;

        if (movementScript != null)
            movementScript.enabled = false;

        if (upperBodyBounce != null)
            upperBodyBounce.enabled = false;

        Vector3 startPosition = transform.position;
        Quaternion startRotation = transform.rotation;
        Quaternion startRootRotation = skeletonRoot.localRotation;

        Quaternion targetRotation =
            bedLiePoint.rotation *
            Quaternion.Euler(0f, headDirectionOffset, 0f);

        Quaternion targetRootRotation =
            standingRootRotation *
            Quaternion.Euler(-lieAngle, 0f, 0f);

        float duration = Mathf.Max(0.01f, lieDuration);
        float elapsed = 0f;

        // 시작 위치에서 목표 위치로 이동
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;

            float t = Mathf.Clamp01(elapsed / duration);
            float smoothT = t * t * (3f - 2f * t);

            transform.position = Vector3.Lerp(
                startPosition,
                bedLiePoint.position + Vector3.up * bedHeightOffset,
                smoothT
            );

            transform.rotation = Quaternion.Slerp(
                startRotation,
                targetRotation,
                smoothT
            );

            skeletonRoot.localRotation = Quaternion.Slerp(
                startRootRotation,
                targetRootRotation,
                smoothT
            );

            yield return null;
        }

        // 마지막 위치 보정은 사용하지 않음
        // 캐릭터가 멀리 이동하거나 사라지는 문제 방지

        isLying = true;
        isMoving = false;

        Debug.Log("침대 눕기 완료");
    }

    IEnumerator GetUp()
    {
        isMoving = true;

        Vector3 startPosition = transform.position;
        Quaternion startRotation = transform.rotation;
        Quaternion startRootRotation = skeletonRoot.localRotation;

        float duration = Mathf.Max(0.01f, lieDuration);
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;

            float t = Mathf.Clamp01(elapsed / duration);
            float smoothT = t * t * (3f - 2f * t);

            transform.position = Vector3.Lerp(
                startPosition,
                standingPosition,
                smoothT
            );

            transform.rotation = Quaternion.Slerp(
                startRotation,
                standingRotation,
                smoothT
            );

            skeletonRoot.localRotation = Quaternion.Slerp(
                startRootRotation,
                standingRootRotation,
                smoothT
            );

            yield return null;
        }

        transform.position = standingPosition;
        transform.rotation = standingRotation;

        skeletonRoot.localPosition = standingRootPosition;
        skeletonRoot.localRotation = standingRootRotation;

        isLying = false;
        isMoving = false;

        if (movementScript != null)
            movementScript.enabled = true;

        if (upperBodyBounce != null)
            upperBodyBounce.enabled = true;

        Debug.Log("침대에서 일어났습니다.");
    }
}
