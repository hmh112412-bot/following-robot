using UnityEngine;
using System.Collections.Generic;

public class RobotController : MonoBehaviour
{
    public Camera rgbCamera;
    public TextMesh display,rearDisplay;
    public bool connected,hasTarget,waiting,alarm;
    public Vector3 target;
    public float lastObservation=-100;
    List<Vector3> path=new List<Vector3>();
    float planAt,searchSign=1;
    const int Mask=1<<ApartmentBuilder.ArchitectureLayer;
    public bool IsAllowed(Vector3 p) => p.x>-4.65f && p.x<4.65f && p.z>-4.15f && p.z<4.15f && !(p.x>1.14f && p.z>1.03f);
    bool Free(Vector3 p) => IsAllowed(p) && !Physics.CheckCapsule(p+Vector3.up*.4f,p+Vector3.up*.95f,.32f,Mask);
    void Update()
    {
        if(!connected) return;
        if(waiting) {
            Turn(new Vector3(2.8f,0,1.8f)-transform.position);
            return;
        }
        if(!hasTarget || Time.realtimeSinceStartup-lastObservation>1.1f) {
            if(Time.realtimeSinceStartup-lastObservation>2) transform.Rotate(0,searchSign*24*Time.deltaTime,0);
            return;
        }
        var delta=target-transform.position; delta.y=0;
        Turn(delta);
        if(delta.magnitude<1.65f) return;
        if(Time.time>=planAt) {path=FindPath(transform.position,target); planAt=Time.time+.6f;}
        while(path.Count>0 && Vector3.Distance(transform.position,path[0])<.24f) path.RemoveAt(0);
        if(path.Count==0) return;
        var direction=(path[0]-transform.position); direction.y=0; direction.Normalize();
        var next=transform.position+direction*1.15f*Time.deltaTime;
        if(IsAllowed(next)) GetComponent<CharacterController>().Move((direction*1.15f+Vector3.down*2)*Time.deltaTime);
    }
    void Turn(Vector3 delta) {delta.y=0; if(delta.sqrMagnitude>.03f) transform.rotation=Quaternion.RotateTowards(transform.rotation,Quaternion.LookRotation(delta),100*Time.deltaTime);}
    public void Teleport(Vector3 p) {var c=GetComponent<CharacterController>(); c.enabled=false; transform.position=p; c.enabled=true; path.Clear(); hasTarget=false; lastObservation=-100;}
    // Small A* grid uses static geometry only. The destination comes exclusively from Python vision.
    List<Vector3> FindPath(Vector3 start,Vector3 goal)
    {
        const float cell=.4f;
        Vector2Int Cell(Vector3 p)=>new Vector2Int(Mathf.RoundToInt(p.x/cell),Mathf.RoundToInt(p.z/cell));
        Vector3 World(Vector2Int p)=>new Vector3(p.x*cell,0,p.y*cell);
        var s=Cell(start); var open=new List<Vector2Int>{s}; var came=new Dictionary<Vector2Int,Vector2Int>();
        var cost=new Dictionary<Vector2Int,float>{{s,0}}; var closed=new HashSet<Vector2Int>(); var best=s; float bestH=999;
        int loops=0;
        while(open.Count>0 && loops++<700) {
            open.Sort((a,b)=>(cost[a]+Vector3.Distance(World(a),goal)).CompareTo(cost[b]+Vector3.Distance(World(b),goal)));
            var n=open[0]; open.RemoveAt(0); if(!closed.Add(n)) continue;
            float h=Vector3.Distance(World(n),goal); if(h<bestH){bestH=h;best=n;} if(h<1.45f){best=n;break;}
            foreach(var d in new[]{Vector2Int.up,Vector2Int.down,Vector2Int.left,Vector2Int.right}) {
                var q=n+d; if(closed.Contains(q)||!Free(World(q)))continue;
                float c=cost[n]+cell; if(cost.ContainsKey(q)&&cost[q]<=c)continue;
                cost[q]=c; came[q]=n; open.Add(q);
            }
        }
        var result=new List<Vector3>(); while(best!=s && came.ContainsKey(best)){result.Add(World(best));best=came[best];} result.Reverse(); return result;
    }
}
