using UnityEngine;
using System.Collections;

public class DoorController : MonoBehaviour
{
    public Transform doorPivot;
    public float openAngle = 90f;
    public float speed = 3f;

    private Quaternion closedRotation;
    private Quaternion openRotation;
    private Coroutine currentMotion;

    void Start()
    {
        closedRotation = doorPivot.localRotation;
        openRotation = closedRotation *
            Quaternion.Euler(0f, 0f, openAngle);
    }

    public void OpenDoor()
    {
        MoveDoor(openRotation);
    }

    public void CloseDoor()
    {
        MoveDoor(closedRotation);
    }

    void MoveDoor(Quaternion target)
    {
        if (currentMotion != null)
            StopCoroutine(currentMotion);

        currentMotion = StartCoroutine(RotateDoor(target));
    }

    IEnumerator RotateDoor(Quaternion target)
    {
        while (Quaternion.Angle(
            doorPivot.localRotation, target) > 0.5f)
        {
            doorPivot.localRotation = Quaternion.Slerp(
                doorPivot.localRotation,
                target,
                Time.deltaTime * speed);

            yield return null;
        }

        doorPivot.localRotation = target;
        currentMotion = null;
    }
}