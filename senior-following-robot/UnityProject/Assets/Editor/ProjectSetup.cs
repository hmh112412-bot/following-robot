using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using System.IO;
using System.Linq;
using System.Collections.Generic;

public static class ProjectSetup
{
    [MenuItem("Companion/1. Create apartment scene")]
    public static void Create()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        ApartmentBuilder.Build();
        Directory.CreateDirectory("Assets/Scenes");
        EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene(),"Assets/Scenes/Apartment.unity");
        EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene("Assets/Scenes/Apartment.unity",true)};
        PlayerSettings.companyName="Companion Lab";PlayerSettings.productName="Senior Following Robot";
        PlayerSettings.defaultScreenWidth=1440;PlayerSettings.defaultScreenHeight=900;PlayerSettings.fullScreenMode=FullScreenMode.Windowed;
        PlayerSettings.runInBackground=true;PlayerSettings.insecureHttpOption=InsecureHttpOption.DevelopmentOnly;
        var settings=new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
        var input=settings.FindProperty("activeInputHandler");if(input!=null){input.intValue=0;settings.ApplyModifiedProperties();}
        AssetDatabase.SaveAssets();
        Debug.Log("COMPANION_SCENE_READY");
    }
    [MenuItem("Companion/2. Export synthetic training images")]
    public static void ExportDataset()
    {
        if(!File.Exists("Assets/Scenes/Apartment.unity"))Create();
        EditorSceneManager.OpenScene("Assets/Scenes/Apartment.unity");
        var sim=Object.FindFirstObjectByType<Simulation>();
        string output=Path.GetFullPath("../data/synthetic");
        var camera=sim.robot.rgbCamera; camera.targetTexture=new RenderTexture(320,240,24); camera.aspect=4f/3;
        var texture=new Texture2D(320,240,TextureFormat.RGB24,false);
        var all=Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
        var originals=all.Select(r=>r.sharedMaterials).ToArray();
        var white=new Material(Shader.Find("Unlit/Color")){color=Color.white};var black=new Material(Shader.Find("Unlit/Color")){color=Color.black};
        var random=new System.Random(7219);
        float R(float a,float b)=>(float)(a+random.NextDouble()*(b-a));
        int made=0,attempt=0;
        while(made<360 && attempt++<3000) {
            bool nearDoor=made%3==0,negative=made%12==0;
            Vector3 person=nearDoor?new Vector3(R(2.3f,3.3f),0,R(.65f,2.32f)):new Vector3(R(-2.5f,3.8f),0,R(-2.7f,1.05f));
            if(Physics.CheckCapsule(person+Vector3.up*.3f,person+Vector3.up*1.4f,.24f,1<<8))continue;
            float angle=nearDoor?R(-28,28):R(-180,180),dist=R(1.55f,4.8f);
            var robotPos=person-Quaternion.Euler(0,angle,0)*Vector3.forward*dist;
            if(!sim.robot.IsAllowed(robotPos)||Physics.CheckCapsule(robotPos+Vector3.up*.4f,robotPos+Vector3.up, .32f,1<<8))continue;
            sim.elder.Teleport(person);sim.elder.transform.rotation=Quaternion.Euler(0,R(0,360),0);sim.elder.Pose(1,R(0,6));
            sim.robot.Teleport(robotPos);sim.robot.transform.rotation=Quaternion.Euler(0,angle+R(-22,22),0);
            sim.elder.gameObject.SetActive(!negative);
            Physics.SyncTransforms();
            camera.backgroundColor=new Color(.63f,.68f,.71f);
            Capture(camera,texture);byte[] rgb=texture.EncodeToJPG(92);
            for(int i=0;i<all.Length;i++) if(all[i]) all[i].sharedMaterials=Enumerable.Repeat(all[i].gameObject.layer==9?white:black,originals[i].Length).ToArray();
            camera.backgroundColor=Color.black;Capture(camera,texture);
            var pixels=texture.GetPixels32();int minX=320,minY=240,maxX=-1,maxY=-1,count=0;
            for(int y=0;y<240;y++)for(int x=0;x<320;x++) if(pixels[y*320+x].r>200){minX=Mathf.Min(minX,x);maxX=Mathf.Max(maxX,x);minY=Mathf.Min(minY,y);maxY=Mathf.Max(maxY,y);count++;}
            for(int i=0;i<all.Length;i++)if(all[i])all[i].sharedMaterials=originals[i];
            if(!negative && (count<110 || minY<2 || maxY>237 || minX<2 || maxX>317))continue;
            string split=made%6==0 || made%6==1?"val":"train";
            // Negative examples distributed across both splits.
            if(negative)split=made%24==0?"train":"val";
            Directory.CreateDirectory(output+"/images/"+split);Directory.CreateDirectory(output+"/labels/"+split);
            string name=made.ToString("D4");File.WriteAllBytes(output+"/images/"+split+"/"+name+".jpg",rgb);
            string label=negative?"":System.FormattableString.Invariant($"0 {(minX+maxX+1)/640f} {1-(minY+maxY+1)/480f} {(maxX-minX+1)/320f} {(maxY-minY+1)/240f}\n");
            File.WriteAllText(output+"/labels/"+split+"/"+name+".txt",label);
            made++;
        }
        sim.elder.gameObject.SetActive(true);
        File.WriteAllText(output+"/dataset.yaml","path: "+output.Replace('\\','/')+"\ntrain: images/train\nval: images/val\nnames:\n  0: elder\n");
        camera.targetTexture.Release();camera.targetTexture=null;
        Object.DestroyImmediate(texture);Object.DestroyImmediate(white);Object.DestroyImmediate(black);
        EditorSceneManager.OpenScene("Assets/Scenes/Apartment.unity");
        Debug.Log("COMPANION_DATASET_READY images="+made);
    }
    static void Capture(Camera camera,Texture2D texture) {
        camera.Render();var old=RenderTexture.active;RenderTexture.active=camera.targetTexture;texture.ReadPixels(new Rect(0,0,320,240),0,0);texture.Apply();RenderTexture.active=old;
    }
    [MenuItem("Companion/3. Save overview preview")]
    public static void Preview()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Apartment.unity");
        var sim=Object.FindFirstObjectByType<Simulation>();var cam=sim.overview;
        cam.targetTexture=new RenderTexture(1440,1000,24);var tex=new Texture2D(1440,1000,TextureFormat.RGB24,false);
        cam.Render();RenderTexture.active=cam.targetTexture;tex.ReadPixels(new Rect(0,0,1440,1000),0,0);tex.Apply();RenderTexture.active=null;
        Directory.CreateDirectory("../artifacts");File.WriteAllBytes("../artifacts/apartment.png",tex.EncodeToPNG());
        cam.targetTexture.Release();cam.targetTexture=null;Object.DestroyImmediate(tex);
        Debug.Log("COMPANION_PREVIEW_READY");
    }
    public static void PrepareAll(){Create();ExportDataset();Preview();}
    public static void FinalBuild(){Create();Preview();BuildWindows();}
    [MenuItem("Companion/4. Build Windows demo")]
    public static void BuildWindows()
    {
        var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions{scenes=new[]{"Assets/Scenes/Apartment.unity"},locationPathName="../Build/SeniorFollowingRobot.exe",target=BuildTarget.StandaloneWindows64,options=BuildOptions.Development});
        if(report.summary.result!=UnityEditor.Build.Reporting.BuildResult.Succeeded)throw new System.Exception("Build failed: "+report.summary.result);
        Debug.Log("COMPANION_BUILD_READY");
    }
}
