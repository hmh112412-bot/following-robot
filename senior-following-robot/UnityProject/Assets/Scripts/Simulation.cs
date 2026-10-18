using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

public class Simulation : MonoBehaviour
{
    public ElderController elder;
    public RobotController robot;
    public Camera overview;
    public string serverUrl="http://127.0.0.1:8765";
    public float alarmSeconds=10;
    RenderTexture rt; Texture2D frame; string session="",notice="영상 AI 서버 연결 중…";
    bool resetRequested,resetBusy,wasAlarm; float countdownStart=-1,receivedAt=-100,inferenceMs,confidence;
    int sequence,cycle,viewMode; Vector3 overviewPosition; Quaternion overviewRotation; float[] bbox=new float[0]; AudioSource sound; GUIStyle title,body,small,number;
    [Serializable] class Calibration {public float[] position,forward,right,up;public float fov;}
    [Serializable] class Reply {public string state,session;public int sequence,cycle,viewMode; Vector3 overviewPosition; Quaternion overviewRotation;public bool detected;public float x,z,elapsed,inference_ms,confidence;public float[] bbox;}
    void Start()
    {
        Application.runInBackground=true; Application.targetFrameRate=60;
        rt=new RenderTexture(320,240,24); rt.Create(); robot.rgbCamera.targetTexture=rt; robot.rgbCamera.aspect=4f/3;
        frame=new Texture2D(320,240,TextureFormat.RGB24,false);
        sound=gameObject.AddComponent<AudioSource>(); sound.loop=true; sound.volume=.28f;
        int rate=22050; var samples=new float[rate]; for(int i=0;i<rate;i++) samples[i]=(i%11025<6600)?Mathf.Sin(2*Mathf.PI*(i<11025?740:940)*i/rate)*.25f:0;
        var clip=AudioClip.Create("Emergency chime",rate,1,rate,false); clip.SetData(samples,0); sound.clip=clip;
        StartCoroutine(VisionLoop());
        overview.rect=new Rect(0,0,.77f,1); overview.orthographicSize=6.8f; overviewPosition=overview.transform.position;overviewRotation=overview.transform.rotation;
        if(Array.IndexOf(Environment.GetCommandLineArgs(), "--smoke-test")>=0 || Array.IndexOf(Environment.GetCommandLineArgs(), "--navigation-test")>=0)gameObject.AddComponent<SmokeTest>();
    }
    static float[] V(Vector3 v)=>new[]{v.x,v.y,v.z};
    IEnumerator VisionLoop()
    {
        while(true) {
            if(resetRequested || string.IsNullOrEmpty(session)) {
                resetBusy=true;
                using(var req=new UnityWebRequest(serverUrl+"/reset","POST")) {
                    req.downloadHandler=new DownloadHandlerBuffer(); req.timeout=3;
                    yield return req.SendWebRequest();
                    if(req.result==UnityWebRequest.Result.Success) {
                        session=JsonUtility.FromJson<Reply>(req.downloadHandler.text).session; sequence=0; resetRequested=false; resetBusy=false;
                        countdownStart=-1; cycle=0; robot.waiting=false; robot.alarm=false; sound.Stop();
                        notice="연결 완료 · WASD로 이동하세요";
                    } else {robot.connected=false; notice="Python 서버 연결을 기다립니다"; resetBusy=false; yield return new WaitForSecondsRealtime(1); continue;}
                }
            }
            robot.rgbCamera.Render(); var previous=RenderTexture.active; RenderTexture.active=rt;
            frame.ReadPixels(new Rect(0,0,320,240),0,0); frame.Apply(); RenderTexture.active=previous;
            var cam=robot.rgbCamera.transform;
            var calibration=new Calibration{position=V(cam.position),forward=V(cam.forward),right=V(cam.right),up=V(cam.up),fov=robot.rgbCamera.fieldOfView};
            var form=new WWWForm(); form.AddBinaryData("image",frame.EncodeToJPG(88),"frame.jpg","image/jpeg");
            form.AddField("camera",JsonUtility.ToJson(calibration)); form.AddField("session",session); form.AddField("sequence",++sequence);
            using(var req=UnityWebRequest.Post(serverUrl+"/frame",form)) {
                req.timeout=3; float sent=Time.realtimeSinceStartup;
                yield return req.SendWebRequest();
                if(req.result==UnityWebRequest.Result.Success && !resetRequested) {
                    var result=JsonUtility.FromJson<Reply>(req.downloadHandler.text);
                    if(result.session==session && result.sequence==sequence) {
                        receivedAt=Time.realtimeSinceStartup; robot.connected=true; inferenceMs=result.inference_ms; confidence=result.confidence;
                        bbox=result.bbox??new float[0];
                        robot.hasTarget=result.detected;
                        if(result.detected) {robot.target=new Vector3(result.x,0,result.z);robot.lastObservation=receivedAt;}
                        if(result.state=="waiting" || result.state=="alarm") {
                            if(countdownStart<0 || cycle!=result.cycle) countdownStart=receivedAt-result.elapsed;
                            cycle=result.cycle; robot.waiting=true;
                        } else {countdownStart=-1;robot.waiting=false;}
                        notice=robot.waiting?"입실 확인 · 로봇은 밖에서 대기합니다":result.detected?"카메라 영상으로 노인을 추종합니다":"노인을 찾는 중 · 주위를 살핍니다";
                    }
                } else {
                    robot.connected=false; robot.hasTarget=false;
                    notice="영상 연결 끊김 · 로봇 정지";
                    // A server restart must not silently clear an existing safety countdown.
                    if(req.responseCode==409 && countdownStart<0) session="";
                }
            }
            yield return new WaitForSecondsRealtime(.08f);
        }
    }
    void Update()
    {
        if(Input.GetKeyDown(KeyCode.R)) ResetDemo();
        if(Input.GetKeyDown(KeyCode.C))CycleView();
        if(Time.realtimeSinceStartup-receivedAt>1.5f) robot.connected=false;
        robot.alarm=countdownStart>=0 && Time.realtimeSinceStartup-countdownStart>=alarmSeconds;
        if(robot.alarm && !wasAlarm) sound.Play(); if(!robot.alarm && wasAlarm) sound.Stop(); wasAlarm=robot.alarm;
        float remaining=countdownStart<0?alarmSeconds:Mathf.Max(0,alarmSeconds-(Time.realtimeSinceStartup-countdownStart));
        robot.display.text=robot.alarm?"HELP!\nALARM":countdownStart>=0?$"WAIT\n{remaining:0.0}s":robot.connected?"FOLLOW":"OFFLINE";
        if(robot.rearDisplay)robot.rearDisplay.text=robot.display.text;
        robot.display.color=robot.alarm?new Color(1,.24f,.16f):countdownStart>=0?new Color(1,.75f,.3f):Color.cyan;
        if(robot.rearDisplay)robot.rearDisplay.color=robot.display.color;
    }
    public void CycleView(){viewMode=(viewMode+1)%3;}
    void LateUpdate()
    {
        if(viewMode==0){overview.transform.SetPositionAndRotation(overviewPosition,overviewRotation);overview.orthographicSize=6.8f;}
        else {
            var subject=viewMode==1?robot.transform:elder.transform;
            var focus=subject.position+Vector3.up*.8f;
            overview.transform.position=subject.position-subject.forward*3+subject.right*1.8f+Vector3.up*2.2f;
            overview.transform.LookAt(focus);overview.orthographicSize=1.65f;
        }
    }
    public void ResetDemo()
    {
        if(resetBusy)return;
        resetRequested=true; robot.connected=false; robot.hasTarget=false; bbox=new float[0];
        elder.Teleport(new Vector3(1.4f,0,-.8f)); elder.transform.rotation=Quaternion.identity;
        robot.Teleport(new Vector3(1.5f,0,-2.4f)); robot.transform.rotation=Quaternion.identity;
        notice="시연 초기화 중…";
    }
    void Styles()
    {
        if(title!=null)return;
        var korean=Font.CreateDynamicFontFromOSFont(new[]{"Malgun Gothic","Arial"},18);
        title=new GUIStyle(GUI.skin.label){font=korean,fontSize=25,fontStyle=FontStyle.Bold}; title.normal.textColor=new Color(.94f,.95f,.9f);
        body=new GUIStyle(GUI.skin.label){font=korean,fontSize=16,wordWrap=true};body.normal.textColor=new Color(.84f,.88f,.88f);
        small=new GUIStyle(body){fontSize=12};small.normal.textColor=new Color(.58f,.72f,.73f);
        number=new GUIStyle(title){fontSize=48};
    }
    static void Panel(Rect r,Color c){var old=GUI.color;GUI.color=c;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=old;}
    void OnGUI()
    {
        Styles(); float scale=Mathf.Min(Screen.width/1440f,Screen.height/900f); GUI.matrix=Matrix4x4.TRS(Vector3.zero,Quaternion.identity,Vector3.one*scale);
        float w=Screen.width/scale,h=Screen.height/scale;
        Panel(new Rect(20,20,425,98),new Color(.045f,.09f,.115f,.94f));
        GUI.Label(new Rect(40,31,380,24),"COMPANION / SENIOR CARE",small);
        GUI.Label(new Rect(40,55,390,38),"곁에서 지키는 동행 로봇",title);
        GUI.Label(new Rect(40,92,385,22),"UNITY + PYTHON VISION  /  10 SECOND DEMO",small);
        float x=w-344;
        Panel(new Rect(x,20,324,520),new Color(.045f,.09f,.115f,.96f));
        GUI.Label(new Rect(x+20,36,280,25),"로봇 카메라 · 실제 AI 입력",body);
        if(frame) GUI.DrawTexture(new Rect(x+12,72,300,225),frame,ScaleMode.StretchToFill);
        if(bbox.Length==4) {
            float bx=x+12+bbox[0]*300/320,by=72+bbox[1]*225/240,bw=(bbox[2]-bbox[0])*300/320,bh=(bbox[3]-bbox[1])*225/240;
            var color=new Color(.3f,1,.73f); Panel(new Rect(bx,by,bw,2),color);Panel(new Rect(bx,by+bh,bw,2),color);Panel(new Rect(bx,by,2,bh),color);Panel(new Rect(bx+bw,by,2,bh),color);
        }
        GUI.Label(new Rect(x+20,306,290,22),$"VISION  {inferenceMs:0} ms     CONF  {confidence:P0}",small);
        string status=robot.alarm?"확인 필요 · 경보 발생":countdownStart>=0?"화장실 입실 · 대기 중":robot.connected?"노인 추종 중":"영상 서버 연결 대기";
        var accent=robot.alarm?new Color(1,.32f,.24f):countdownStart>=0?new Color(1,.73f,.35f):new Color(.37f,.86f,.74f);
        Panel(new Rect(x+20,346,4,32),accent); GUI.Label(new Rect(x+34,348,280,30),status,body);
        float remaining=countdownStart<0?alarmSeconds:Mathf.Max(0,alarmSeconds-(Time.realtimeSinceStartup-countdownStart));
        GUI.Label(new Rect(x+20,382,280,65),$"{remaining:0.0} s",number);
        Panel(new Rect(x+20,453,280,5),new Color(.17f,.25f,.27f));Panel(new Rect(x+20,453,280*remaining/alarmSeconds,5),accent);
        GUI.Label(new Rect(x+20,473,284,52),notice,body);
        Panel(new Rect(20,h-108,590,88),new Color(.045f,.09f,.115f,.94f));
        GUI.Label(new Rect(40,h-94,550,26),"WASD / 방향키  이동    R  초기화    C  확대 보기",body);
        GUI.Label(new Rect(40,h-62,550,38),"황동색 문턱을 통과해 입실하세요. 10초 전에 나오면 취소됩니다.\n로봇은 화장실 밖에서 기다리며, 내부 사생활 영역은 가려집니다.",small);
        if(robot.alarm) {
            Panel(new Rect(w/2-230,135,460,84),new Color(.65f,.12f,.10f,.95f));
            GUI.Label(new Rect(w/2-208,146,420,35),"경보 · 어르신의 상태를 확인하세요",body);
            GUI.Label(new Rect(w/2-208,181,420,28),"시연용 경보 · 실제 119 신고는 하지 않습니다",small);
        }
    }
    void OnDestroy(){if(rt){rt.Release();Destroy(rt);}if(frame)Destroy(frame);}
}
