using UnityEngine;

public class CharacterMove : MonoBehaviour
{
    [Header("Movement")]
    public float speed = 0.5f;
    public float turnSpeed = 720f;

    [Header("Left Leg Bones")]
    public Transform thighL;
    public Transform legL;
    public Transform footL;
    public Transform toesL;

    [Header("Right Leg Bones")]
    public Transform thighR;
    public Transform legR;
    public Transform footR;
    public Transform toesR;

    [Header("Walking Settings")]
    public float cycleSpeed = 3f;
    public float thighAngle = 25f;
    public float kneeAngle = 40f;
    public float footAngle = 12f;
    public float toeAngle = 8f;
    public float blendSpeed = 5f;

    [Header("Joint Axis")]
    public Vector3 thighAxis = Vector3.forward;
    public Vector3 kneeAxis = Vector3.right;
    public Vector3 footAxis = Vector3.right;
    public Vector3 toeAxis = Vector3.right;

    [Header("Rotation Direction")]
    public float leftThighDirection = 1f;
    public float rightThighDirection = 1f;
    public float leftKneeDirection = -1f;
    public float rightKneeDirection = -1f;

    [Header("Right Arm")]
    public Transform rightShoulder;
    public float armSwingAngle = 25f;
    public Vector3 armAxis = Vector3.up;
    public float armDirection = -1f;

    private Quaternion rightShoulderBase;

    private Quaternion thighLBase, legLBase;
    private Quaternion footLBase, toesLBase;
    private Quaternion thighRBase, legRBase;
    private Quaternion footRBase, toesRBase;

    private float walkBlend;
    private float walkPhase;
    [Header("Body Bounce")]
    public float bounceHeight = 0.04f;
    public float bounceSpeed = 2f;

    private Vector3 startPosition;
    private CharacterController controller;
    private float verticalVelocity;

    public float gravity = -9.81f;

    void Start()
    {
        controller = GetComponent<CharacterController>();
        if (thighL) thighLBase = thighL.localRotation;
        if (legL) legLBase = legL.localRotation;
        if (footL) footLBase = footL.localRotation;
        if (toesL) toesLBase = toesL.localRotation;

        if (thighR) thighRBase = thighR.localRotation;
        if (legR) legRBase = legR.localRotation;
        if (footR) footRBase = footR.localRotation;
        if (toesR) toesRBase = toesR.localRotation;
        if (rightShoulder)
            rightShoulderBase = rightShoulder.localRotation;
        startPosition = transform.localPosition;
    }

    void Update()
    {
        float horizontal = Input.GetAxisRaw("Horizontal");
        float vertical = Input.GetAxisRaw("Vertical");

        Vector3 direction =
            new Vector3(horizontal, 0f, vertical).normalized;

        bool isMoving = direction.sqrMagnitude > 0.01f;

        // Preserve existing movement and turning
        if (isMoving)
        {
            Quaternion targetRotation =
                Quaternion.LookRotation(direction);

            transform.rotation = Quaternion.RotateTowards(
                transform.rotation,
                targetRotation,
                turnSpeed * Time.deltaTime
            );

            GetComponent<CharacterController>().Move(
    direction * speed * Time.deltaTime
);
        }

        // Smooth walking start and stop
        walkBlend = Mathf.MoveTowards(
            walkBlend,
            isMoving ? 1f : 0f,
            blendSpeed * Time.deltaTime
        );

        if (isMoving)
        {
            walkPhase += cycleSpeed * 2f * Mathf.PI
                         * Time.deltaTime;

            walkPhase %= 2f * Mathf.PI;
        }
    }

    void LateUpdate()
    {
        ApplyLeg(
            thighL, legL, footL, toesL,
            thighLBase, legLBase, footLBase, toesLBase,
            walkPhase,
            leftThighDirection,
            leftKneeDirection
        );

        ApplyLeg(
            thighR, legR, footR, toesR,
            thighRBase, legRBase, footRBase, toesRBase,
            walkPhase + Mathf.PI,
            rightThighDirection,
            rightKneeDirection
        );
        if (rightShoulder)
        {
            float armSwing =
                Mathf.Sin(walkPhase + Mathf.PI) *
                armSwingAngle *
                walkBlend *
                armDirection;

            rightShoulder.localRotation =
    rightShoulderBase *
    Quaternion.AngleAxis(
        armSwing,
        armAxis.normalized
    );
        }
    }



    void ApplyLeg(
     Transform thigh,
     Transform leg,
     Transform foot,
     Transform toes,
     Quaternion thighBase,
     Quaternion legBase,
     Quaternion footBase,
     Quaternion toesBase,
     float phase,
     float thighDirection,
     float kneeDirection)
    {
        float swing = Mathf.Sin(phase);

        float kneeBend = Mathf.Pow(
            Mathf.Clamp01(Mathf.Cos(phase)),
            1.5f
        );

        float thighRotation =
            swing * thighAngle * walkBlend * thighDirection;

        // Keep the thigh walking motion
        if (thigh)
        {
            thigh.localRotation =
                Quaternion.AngleAxis(
                    thighRotation,
                    thighAxis.normalized
                ) * thighBase;
        }

        // Disable knee movement and preserve the original pose
        if (leg)
        {
            leg.localRotation = legBase;
        }

        // Keep foot movement
        if (foot)
        {
            float footRotation =
                (kneeBend * footAngle
                - swing * footAngle * 0.45f) * walkBlend;

            foot.localRotation =
                footBase *
                Quaternion.AngleAxis(
                    footRotation,
                    footAxis.normalized
                );
        }

        // Keep toe movement
        if (toes)
        {
            float toeRotation =
                Mathf.Max(0f, -swing) * toeAngle * walkBlend;

            toes.localRotation =
                toesBase *
                Quaternion.AngleAxis(
                    toeRotation,
                    toeAxis.normalized
                );
        }
    }
}