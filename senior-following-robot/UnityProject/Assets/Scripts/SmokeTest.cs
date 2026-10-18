using System;
using System.IO;
using System.Collections;
using System.Text;
using UnityEngine;

// Only runs when explicitly launched with --smoke-test. Actor ground truth is
// logged locally for verification, never sent to the vision server.
public class SmokeTest : MonoBehaviour
{
    Simulation sim; string output; StreamWriter trace; float started,lastLog; bool finished; bool navigation; string prefix;
    void Start() {navigation=Array.IndexOf(Environment.GetCommandLineArgs(),"--navigation-test")>=0;prefix=navigation?"navigation":"smoke";sim=GetComponent<Simulation>();sim.elder.scripted=true;output=Path.GetFullPath(Path.Combine(Application.dataPath,"../../artifacts"));Directory.CreateDirectory(output);trace=new StreamWriter(Path.Combine(output,prefix+"-trace.csv"));trace.WriteLine("time,elder_x,elder_z,robot_x,robot_z,connected,detected,vision_x,vision_z,waiting,alarm");started=Time.realtimeSinceStartup;StartCoroutine(Run());}
    void Update() {
        if(finished)return;
        if(Time.realtimeSinceStartup-lastLog>.2f){lastLog=Time.realtimeSinceStartup;var e=sim.elder.transform.position;var r=sim.robot.transform.position;
            trace.WriteLine(FormattableString.Invariant($"{Time.realtimeSinceStartup-started:F2},{e.x:F3},{e.z:F3},{r.x:F3},{r.z:F3},{sim.robot.connected},{sim.robot.hasTarget},{sim.robot.target.x:F3},{sim.robot.target.z:F3},{sim.robot.waiting},{sim.robot.alarm}"));trace.Flush();}
        if(!sim.robot.IsAllowed(sim.robot.transform.position))Fail("Robot crossed privacy boundary");
        if(Time.realtimeSinceStartup-started>110)Fail("Scenario timed out");
    }
    IEnumerator Run() {
        yield return WaitFor(()=>sim.robot.connected,25,"Vision server did not connect");
        yield return new WaitForSecondsRealtime(2);
        if(navigation){yield return NavigateRoom();yield break;}
        yield return Walk(new Vector3(2.8f,0,.85f));
        yield return new WaitForSecondsRealtime(1.5f);
        yield return Walk(new Vector3(2.8f,0,2.18f),.55f);
        yield return WaitFor(()=>sim.robot.waiting,4,"First entry not recognized");
        yield return Shot("entry");sim.CycleView();yield return new WaitForSecondsRealtime(.2f);yield return Shot("robot-display");sim.CycleView();yield return new WaitForSecondsRealtime(.2f);yield return Shot("elder-closeup");sim.CycleView();yield return new WaitForSecondsRealtime(.6f);
        yield return Walk(new Vector3(2.8f,0,.85f),.7f);
        yield return WaitFor(()=>!sim.robot.waiting,3,"Early exit not recognized");
        if(sim.robot.alarm)Fail("Alarm fired before early exit");
        yield return Shot("early-exit");
        yield return new WaitForSecondsRealtime(1);
        yield return Walk(new Vector3(2.8f,0,2.18f),.55f);
        yield return WaitFor(()=>sim.robot.waiting,4,"Second entry not recognized");
        float entry=Time.realtimeSinceStartup;
        yield return Walk(new Vector3(3.55f,0,3.05f),.7f);
        yield return WaitFor(()=>sim.robot.alarm,12,"No alarm after 10 seconds");
        float delay=Time.realtimeSinceStartup-entry;
        if(delay<8.5f || delay>11.5f)Fail("Unexpected alarm timing: "+delay);
        yield return Shot("alarm"); yield return new WaitForSecondsRealtime(1);
        yield return Walk(new Vector3(2.8f,0,2.1f),.7f);
        yield return Walk(new Vector3(2.8f,0,.85f),.7f);
        yield return WaitFor(()=>!sim.robot.waiting&&!sim.robot.alarm,4,"Exit after alarm did not clear");
        yield return Shot("complete");
        File.WriteAllText(Path.Combine(output,prefix+"-result.json"),"{\"passed\":true,\"scenarios\":[\"image tracking\",\"entry\",\"early exit\",\"reentry\",\"10 second alarm\",\"exit after alarm\",\"privacy boundary\"]}");
        Debug.Log("COMPANION_SMOKE_PASS"); finished=true;trace.Dispose();Application.Quit(0);
    }
    IEnumerator NavigateRoom() {
        foreach(var destination in new[]{new Vector3(.3f,0,.5f),new Vector3(-1.3f,0,.5f),new Vector3(-2.3f,0,.3f),new Vector3(-2.3f,0,-1.8f),new Vector3(-2.3f,0,-3.05f),new Vector3(.2f,0,-3.05f),new Vector3(1.4f,0,-1.3f)}) {
            yield return Walk(destination,.7f);
            yield return new WaitForSecondsRealtime(2);
            if(sim.robot.waiting||sim.robot.alarm)Fail("False bathroom entry during room navigation");
        }
        yield return WaitFor(()=>sim.robot.hasTarget && Vector3.Distance(sim.elder.transform.position,sim.robot.transform.position)<2.5f,20,"Robot failed to reacquire after room circuit");
        yield return Shot("room-circuit");
        File.WriteAllText(Path.Combine(output,prefix+"-result.json"),"{\"passed\":true,\"scenarios\":[\"room circuit\",\"occlusion reacquisition\",\"no false entry\"]}");
        finished=true;trace.Dispose();Application.Quit(0);
    }
    IEnumerator Walk(Vector3 destination,float speed=1) {
        float deadline=Time.realtimeSinceStartup+15;
        while(Vector3.Distance(new Vector3(sim.elder.transform.position.x,0,sim.elder.transform.position.z),destination)>.08f){
            if(Time.realtimeSinceStartup>deadline){Fail("Actor path blocked toward "+destination);yield break;}
            Vector3 d=destination-sim.elder.transform.position;d.y=0;sim.elder.Move(d.normalized*speed);yield return null;
        }
        sim.elder.Pose(0,0);
    }
    IEnumerator WaitFor(Func<bool> predicate,float timeout,string reason){float end=Time.realtimeSinceStartup+timeout;while(!predicate()){if(Time.realtimeSinceStartup>end){Fail(reason);yield break;}yield return null;}}
    IEnumerator Shot(string name){Capture(name);yield return new WaitForEndOfFrame();yield return null;}
    void Capture(string name){
        var camera=sim.robot.rgbCamera;var rt=camera.targetTexture;var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);camera.Render();var old=RenderTexture.active;RenderTexture.active=rt;tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply();RenderTexture.active=old;File.WriteAllBytes(Path.Combine(output,prefix+"-"+name+"-camera.png"),tex.EncodeToPNG());Destroy(tex);
        ScreenCapture.CaptureScreenshot(Path.Combine(output,prefix+"-"+name+".png"));
    }
    void Fail(string reason){if(finished)return;finished=true;Debug.LogError("COMPANION_SMOKE_FAIL "+reason);File.WriteAllText(Path.Combine(output,prefix+"-result.json"),"{\"passed\":false,\"reason\":\""+reason+"\"}");Capture("failure");trace.Dispose();Application.Quit(1);}
}
