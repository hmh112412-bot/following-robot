using UnityEngine;
public class ElderController : MonoBehaviour
{
    public Transform leftLeg,rightLeg,freeArm;
    public float speed=1.05f;
    [HideInInspector] public bool scripted;
    float phase;
    void Update()
    {
        if(scripted) return;
        var input=new Vector3(Input.GetAxisRaw("Horizontal"),0,Input.GetAxisRaw("Vertical"));
        Move(input.normalized);
    }
    public void Move(Vector3 direction)
    {
        if(direction.sqrMagnitude>.01f) transform.rotation=Quaternion.RotateTowards(transform.rotation,Quaternion.LookRotation(direction),230*Time.deltaTime);
        GetComponent<CharacterController>().Move((direction*speed + Vector3.down*2)*Time.deltaTime);
        Pose(direction.magnitude,Time.deltaTime);
    }
    public void Pose(float moving,float dt) {
        phase+=dt*5.5f*moving;
        leftLeg.localRotation=Quaternion.Euler(Mathf.Sin(phase)*17*moving,0,0);
        rightLeg.localRotation=Quaternion.Euler(-Mathf.Sin(phase)*17*moving,0,0);
        freeArm.localRotation=Quaternion.Euler(-Mathf.Sin(phase)*12*moving,0,0);
    }
    public void Teleport(Vector3 p) {var c=GetComponent<CharacterController>(); c.enabled=false; transform.position=p; c.enabled=true;}
}
