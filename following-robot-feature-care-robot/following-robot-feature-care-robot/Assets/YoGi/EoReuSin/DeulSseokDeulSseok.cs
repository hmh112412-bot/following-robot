using UnityEngine;

public class UpperBodyBounce : MonoBehaviour
{
    [Header("Movement Reference")]
    public CharacterMove characterMove;

    [Header("Upper Body Bones")]
    public Transform spine01;
    public Transform spine02;

    [Header("Bounce Settings")]
    public float bounceAngle = 2f;
    public float bounceSpeed = 2f;
    public float blendSpeed = 3f;

    [Header("Rotation Axis")]
    public Vector3 bounceAxis = Vector3.forward;

    private Quaternion spine01Base;
    private Quaternion spine02Base;

    private float bounceBlend;
    private float bouncePhase;

    void Start()
    {
        if (spine01)
            spine01Base = spine01.localRotation;

        if (spine02)
            spine02Base = spine02.localRotation;
    }

    void LateUpdate()
    {
        if (characterMove == null)
            return;

        bool isMoving =
            Input.GetAxisRaw("Horizontal") != 0 ||
            Input.GetAxisRaw("Vertical") != 0;

        bounceBlend = Mathf.MoveTowards(
            bounceBlend,
            isMoving ? 1f : 0f,
            blendSpeed * Time.deltaTime
        );

        if (isMoving)
        {
            bouncePhase += bounceSpeed * 2f
                         * Mathf.PI * Time.deltaTime;
        }

        float bounce = Mathf.Sin(bouncePhase)
                     * bounceAngle
                     * bounceBlend;

        if (spine01)
        {
            spine01.localRotation =
                Quaternion.AngleAxis(
                    bounce,
                    bounceAxis.normalized
                ) * spine01Base;
        }

        if (spine02)
        {
            spine02.localRotation =
                Quaternion.AngleAxis(
                    bounce * 0.5f,
                    bounceAxis.normalized
                ) * spine02Base;
        }
    }
}