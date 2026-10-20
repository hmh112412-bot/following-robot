using UnityEngine;

public class BreathingMotion : MonoBehaviour
{
    [Header("Assign bones in Inspector")]
    public Transform upperSpine;
    public Transform lowerSpine;
    public Transform leftShoulder;
    public Transform rightShoulder;

    [Header("Breathing settings")]
    public float breathingPeriod = 4.0f;
    public float chestAngle = 1.2f;
    public float waistAngle = 0.5f;
    public float shoulderAngle = 0.4f;

    private Quaternion upperBase;
    private Quaternion lowerBase;
    private Quaternion leftBase;
    private Quaternion rightBase;

    void Start()
    {
        if (upperSpine != null)
            upperBase = upperSpine.localRotation;

        if (lowerSpine != null)
            lowerBase = lowerSpine.localRotation;

        if (leftShoulder != null)
            leftBase = leftShoulder.localRotation;

        if (rightShoulder != null)
            rightBase = rightShoulder.localRotation;
    }

    void LateUpdate()
    {
        float period = Mathf.Max(0.1f, breathingPeriod);

        // Smooth repeating breathing cycle
        float breath = Mathf.Sin(
            Time.time * (2f * Mathf.PI / period)
        );

        if (upperSpine != null)
            upperSpine.localRotation =
                upperBase *
                Quaternion.Euler(breath * chestAngle, 0f, 0f);

        if (lowerSpine != null)
            lowerSpine.localRotation =
                lowerBase *
                Quaternion.Euler(breath * waistAngle, 0f, 0f);

        if (leftShoulder != null)
            leftShoulder.localRotation =
                leftBase *
                Quaternion.Euler(0f, 0f, breath * shoulderAngle);

        if (rightShoulder != null)
            rightShoulder.localRotation =
                rightBase *
                Quaternion.Euler(0f, 0f, -breath * shoulderAngle);
    }
}