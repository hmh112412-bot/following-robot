using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public static class ApartmentBuilder
{
    public const int ArchitectureLayer = 8, AvatarLayer = 9, RobotLayer = 10, PrivacyLayer = 11;
    static Transform root;
    static Material Mat(string name, string hex)
    {
        ColorUtility.TryParseHtmlString(hex, out Color c);
#if UNITY_EDITOR
        string path = "Assets/Materials/" + name + ".mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing) return existing;
#endif
        var m = new Material(Shader.Find("Standard")); m.name = name; m.color = c;
        m.SetFloat("_Glossiness", .18f);
#if UNITY_EDITOR
        if (!Application.isPlaying) { System.IO.Directory.CreateDirectory("Assets/Materials"); AssetDatabase.CreateAsset(m,path); }
#endif
        return m;
    }
    public static GameObject Part(string name, PrimitiveType type, Transform parent, Vector3 pos, Vector3 size, Material material, bool solid=false, int layer=8)
    {
        var g = GameObject.CreatePrimitive(type); g.name=name; g.transform.SetParent(parent,false);
        g.transform.localPosition=pos; g.transform.localScale=size; g.GetComponent<Renderer>().sharedMaterial=material; g.layer=layer;
        if (!solid) { var c=g.GetComponent<Collider>(); if(Application.isPlaying) Object.Destroy(c); else Object.DestroyImmediate(c); }
        return g;
    }
    static GameObject Box(string name, Vector3 pos, Vector3 size, Material m, bool solid=true) => Part(name,PrimitiveType.Cube,root,pos,size,m,solid);
    static void Label(string text, Vector3 pos, float size, Material unused=null)
    {
        var g=new GameObject(text); g.transform.SetParent(root); g.transform.position=pos; g.transform.rotation=Quaternion.Euler(90,0,0);
        var t=g.AddComponent<TextMesh>(); t.text=text; t.fontSize=60; t.characterSize=size; t.anchor=TextAnchor.MiddleCenter; t.color=new Color(.21f,.29f,.3f); g.AddComponent<WorldText>();
    }
    public static Simulation Build()
    {
        root = new GameObject("Apartment • built at real-world scale").transform;
        var ivory=Mat("Warm plaster","#EAE6D9"); var wood=Mat("Oak","#C2A078"); var dark=Mat("Charcoal","#26323B");
        var white=Mat("Porcelain","#F7F4E9"); var green=Mat("Sage","#829C89"); var tile=Mat("Bathroom tile","#B4CBCD");
        var linen=Mat("Linen","#E1C5A2"); var blue=Mat("Slate blue","#556C83"); var gold=Mat("Brass","#C89C53");
        Box("Apartment foundation",new Vector3(0,-.16f,0),new Vector3(10.4f,.3f,9.4f),ivory);
        Box("Oak floor",new Vector3(0,-.025f,0),new Vector3(10,.05f,9),wood);
        for(int i=0;i<24;i++) Box("Floorboard seam",new Vector3(-4.8f+i*.42f,.003f,0),new Vector3(.012f,.003f,9),linen,false);
        Box("Back wall",new Vector3(0,1.4f,4.5f),new Vector3(10.2f,2.8f,.16f),ivory);
        Box("Left wall",new Vector3(-5,1.4f,0),new Vector3(.16f,2.8f,9),ivory);
        Box("Right low wall",new Vector3(5,.35f,0),new Vector3(.16f,.7f,9),ivory);
        Box("Front low wall",new Vector3(0,.18f,-4.5f),new Vector3(10,.36f,.16f),ivory);
        // Bathroom opening x=2..3.6, threshold z=1.6.
        Box("Bathroom floor",new Vector3(3.25f,.006f,3.05f),new Vector3(3.5f,.015f,2.9f),tile,false);
        Box("Bathroom side wall",new Vector3(1.5f,1.4f,3.05f),new Vector3(.14f,2.8f,2.9f),ivory);
        Box("Door left wall",new Vector3(1.75f,1.4f,1.6f),new Vector3(.5f,2.8f,.14f),ivory);
        Box("Door right wall",new Vector3(4.3f,1.4f,1.6f),new Vector3(1.4f,2.8f,.14f),ivory);
        Box("Door lintel",new Vector3(2.8f,2.57f,1.6f),new Vector3(1.6f,.46f,.18f),wood);
        Box("Door jamb L",new Vector3(2,1.12f,1.6f),new Vector3(.08f,2.24f,.22f),wood,false);
        Box("Door jamb R",new Vector3(3.6f,1.12f,1.6f),new Vector3(.08f,2.24f,.22f),wood,false);
        Box("Entry threshold",new Vector3(2.8f,.018f,1.6f),new Vector3(1.6f,.025f,.16f),gold,false);
        Box("Robot stop line",new Vector3(2.8f,.02f,.97f),new Vector3(1.6f,.012f,.055f),green,false);
        // An opaque camera-only curtain occludes private interior in every robot frame.
        var curtain=Box("Privacy screen • robot camera only",new Vector3(3.25f,1.5f,2.5f),new Vector3(3.5f,3,.035f),tile,false);
        curtain.layer=PrivacyLayer;
        Box("Toilet tank",new Vector3(4.4f,.65f,4.04f),new Vector3(.63f,.68f,.26f),white);
        Part("Toilet bowl",PrimitiveType.Sphere,root,new Vector3(4.4f,.35f,3.65f),new Vector3(.65f,.5f,.85f),white,true);
        Part("Toilet seat",PrimitiveType.Cylinder,root,new Vector3(4.4f,.56f,3.6f),new Vector3(.64f,.035f,.76f),ivory);
        Box("Sink cabinet",new Vector3(2.05f,.42f,3.8f),new Vector3(.75f,.84f,.65f),wood);
        Box("Washbasin",new Vector3(2.05f,.89f,3.8f),new Vector3(.8f,.14f,.7f),white);
        Box("Mirror",new Vector3(2.05f,1.55f,4.4f),new Vector3(.75f,.85f,.04f),blue,false);
        // Bedroom.
        Box("Bed frame",new Vector3(-3.55f,.22f,2.5f),new Vector3(2.05f,.44f,3.1f),wood);
        Box("Mattress",new Vector3(-3.55f,.53f,2.5f),new Vector3(1.94f,.22f,2.96f),white);
        Box("Duvet",new Vector3(-3.55f,.67f,2.03f),new Vector3(1.98f,.12f,2.02f),blue,false);
        Box("Headboard",new Vector3(-3.55f,.6f,4.02f),new Vector3(2.1f,1.2f,.13f),wood);
        Part("Pillow",PrimitiveType.Cube,root,new Vector3(-3.55f,.73f,3.55f),new Vector3(1.2f,.19f,.54f),linen);
        Box("Bedside cabinet",new Vector3(-1.93f,.31f,3.53f),new Vector3(.62f,.62f,.65f),wood);
        Part("Lamp stem",PrimitiveType.Cylinder,root,new Vector3(-1.93f,.83f,3.53f),new Vector3(.06f,.23f,.06f),gold);
        Part("Lamp shade",PrimitiveType.Cylinder,root,new Vector3(-1.93f,1.07f,3.53f),new Vector3(.34f,.17f,.34f),linen);
        // Living space.
        Box("Rug",new Vector3(-2.7f,.012f,-1.15f),new Vector3(3.4f,.02f,2.6f),linen,false);
        Box("Sofa seat",new Vector3(-4,.4f,-1.2f),new Vector3(1.25f,.45f,2.5f),green);
        Box("Sofa back",new Vector3(-4.52f,.82f,-1.2f),new Vector3(.25f,.8f,2.5f),green);
        Box("Sofa arm A",new Vector3(-4,.65f,-2.4f),new Vector3(1.25f,.55f,.18f),green);
        Box("Sofa arm B",new Vector3(-4,.65f,0),new Vector3(1.25f,.55f,.18f),green);
        Box("Media console",new Vector3(-.65f,.3f,-1.65f),new Vector3(.65f,.6f,1.95f),wood);
        Box("TV housing",new Vector3(-.65f,1.12f,-1.65f),new Vector3(.09f,1.03f,1.7f),dark);
        Box("TV display",new Vector3(-.707f,1.12f,-1.65f),new Vector3(.015f,.9f,1.55f),blue,false);
        // Kitchen along front-right wall.
        for(int i=0;i<3;i++) {
            Box("Kitchen cabinet",new Vector3(1.4f+i*1.06f,.43f,-3.85f),new Vector3(1.02f,.86f,.9f),green);
            Box("Worktop",new Vector3(1.4f+i*1.06f,.9f,-3.85f),new Vector3(1.07f,.09f,.98f),white);
            Box("Cabinet handle",new Vector3(1.4f+i*1.06f,.72f,-3.38f),new Vector3(.32f,.035f,.035f),gold,false);
        }
        Box("Hob",new Vector3(1.4f,.955f,-3.85f),new Vector3(.74f,.025f,.7f),dark,false);
        for(int i=0;i<2;i++) Part("Burner",PrimitiveType.Cylinder,root,new Vector3(1.21f+i*.38f,.98f,-3.85f),new Vector3(.24f,.01f,.24f),blue);
        Box("Sink inset",new Vector3(3.5f,.955f,-3.85f),new Vector3(.64f,.025f,.53f),blue,false);
        Box("Fridge",new Vector3(4.48f,1,-3.8f),new Vector3(.82f,2,1),white);
        Box("Fridge handle",new Vector3(4.21f,1.16f,-3.27f),new Vector3(.04f,.5f,.045f),dark,false);
        Label("LIVING",new Vector3(-2.5f,.025f,-2.95f),.08f);
        Label("REST",new Vector3(-3.45f,.025f,.48f),.08f);
        Label("KITCHEN",new Vector3(2.35f,.025f,-2.8f),.07f);
        Label("BATHROOM",new Vector3(3.25f,.03f,3.0f),.065f);
        Label("PRIVACY BOUNDARY",new Vector3(2.8f,.025f,.65f),.045f);
        // Soft daylight.
        var sun=new GameObject("Afternoon light").AddComponent<Light>(); sun.transform.SetParent(root); sun.type=LightType.Directional;
        sun.transform.rotation=Quaternion.Euler(48,-32,0); sun.intensity=.72f; sun.shadows=LightShadows.Soft;
        RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat; RenderSettings.ambientLight=new Color(.37f,.40f,.44f);
        RenderSettings.skybox=null; QualitySettings.shadowDistance=30; QualitySettings.shadows=ShadowQuality.All;
        var elder=BuildElder(root); elder.transform.position=new Vector3(1.4f,0,-.8f);
        var robot=BuildRobot(root); robot.transform.position=new Vector3(1.5f,0,-2.4f);
        var cam=new GameObject("Apartment overview").AddComponent<Camera>(); cam.transform.SetParent(root);
        cam.transform.position=new Vector3(10.8f,13.9f,-13.3f); cam.transform.LookAt(new Vector3(0,.3f,.4f));
        cam.orthographic=true; cam.orthographicSize=7.7f; cam.backgroundColor=new Color(.09f,.13f,.16f); cam.clearFlags=CameraClearFlags.SolidColor;
        cam.cullingMask=~(1<<PrivacyLayer); cam.gameObject.tag="MainCamera"; cam.gameObject.AddComponent<AudioListener>();
        var sim=root.gameObject.AddComponent<Simulation>(); sim.elder=elder; sim.robot=robot; sim.overview=cam;
        return sim;
    }
    static ElderController BuildElder(Transform parent)
    {
        var skin=Mat("Elder skin","#C99877"); var shirt=Mat("Elder cardigan","#A66643"); var pants=Mat("Elder trousers","#334855");
        var hair=Mat("Silver hair","#E5E3DC"); var black=Mat("Spectacles","#2B3036"); var shoe=Mat("House shoes","#594F49");
        var g=new GameObject("Elder • bent posture, hand at lower back"); g.transform.SetParent(parent); g.layer=AvatarLayer;
        var c=g.AddComponent<CharacterController>(); c.height=1.65f; c.center=new Vector3(0,.825f,0); c.radius=.23f; c.stepOffset=.12f; c.skinWidth=.025f;
        var pelvis=Part("Pelvis",PrimitiveType.Sphere,g.transform,new Vector3(0,.82f,0),new Vector3(.39f,.3f,.29f),pants,false,AvatarLayer);
        var torso=new GameObject("Stooped spine").transform; torso.SetParent(g.transform,false); torso.localPosition=new Vector3(0,.88f,0); torso.localRotation=Quaternion.Euler(23,0,0);
        Part("Cardigan",PrimitiveType.Capsule,torso,new Vector3(0,.27f,0),new Vector3(.45f,.32f,.30f),shirt,false,AvatarLayer);
        Part("Hunched shoulders",PrimitiveType.Sphere,torso,new Vector3(0,.47f,-.045f),new Vector3(.48f,.28f,.32f),shirt,false,AvatarLayer);
        Part("Neck",PrimitiveType.Capsule,torso,new Vector3(0,.53f,.03f),new Vector3(.14f,.12f,.14f),skin,false,AvatarLayer);
        Part("Head",PrimitiveType.Sphere,torso,new Vector3(0,.72f,.08f),new Vector3(.30f,.36f,.30f),skin,false,AvatarLayer);
        Part("Silver crown",PrimitiveType.Sphere,torso,new Vector3(0,.82f,.045f),new Vector3(.31f,.20f,.29f),hair,false,AvatarLayer);
        Part("Bald forehead",PrimitiveType.Sphere,torso,new Vector3(0,.79f,.15f),new Vector3(.23f,.21f,.20f),skin,false,AvatarLayer);
        Part("Nose",PrimitiveType.Sphere,torso,new Vector3(0,.71f,.24f),new Vector3(.075f,.095f,.085f),skin,false,AvatarLayer);
        for(int side=-1;side<=1;side+=2) {
            Part("Ear",PrimitiveType.Sphere,torso,new Vector3(side*.153f,.72f,.08f),new Vector3(.065f,.105f,.06f),skin,false,AvatarLayer);
            Part("Glasses",PrimitiveType.Cube,torso,new Vector3(side*.073f,.755f,.222f),new Vector3(.115f,.062f,.018f),black,false,AvatarLayer);
            Part("Lens",PrimitiveType.Cube,torso,new Vector3(side*.073f,.755f,.234f),new Vector3(.087f,.038f,.006f),hair,false,AvatarLayer);
            Part("Grey eyebrow",PrimitiveType.Cube,torso,new Vector3(side*.073f,.8f,.226f),new Vector3(.10f,.018f,.017f),hair,false,AvatarLayer);
        }
        Part("Moustache",PrimitiveType.Cube,torso,new Vector3(0,.666f,.216f),new Vector3(.13f,.025f,.03f),hair,false,AvatarLayer);
        var left=new GameObject("Left leg swing").transform; left.SetParent(g.transform,false); left.localPosition=new Vector3(-.115f,.82f,0);
        var right=new GameObject("Right leg swing").transform; right.SetParent(g.transform,false); right.localPosition=new Vector3(.115f,.82f,0);
        foreach(var leg in new[]{left,right}) {
            Part("Trouser leg",PrimitiveType.Capsule,leg,new Vector3(0,-.34f,.015f),new Vector3(.18f,.36f,.19f),pants,false,AvatarLayer);
            Part("Slipper",PrimitiveType.Cube,leg,new Vector3(0,-.755f,.075f),new Vector3(.20f,.13f,.34f),shoe,false,AvatarLayer);
        }
        var arm=new GameObject("Free arm swing").transform; arm.SetParent(torso,false); arm.localPosition=new Vector3(-.25f,.43f,0);
        Limb("Left sleeve",arm,Vector3.zero,new Vector3(-.02f,-.32f,.04f),.13f,shirt);
        Limb("Left forearm",arm,new Vector3(-.02f,-.32f,.04f),new Vector3(-.01f,-.55f,.15f),.10f,skin);
        Part("Left hand",PrimitiveType.Sphere,arm,new Vector3(-.01f,-.57f,.15f),new Vector3(.11f,.15f,.10f),skin,false,AvatarLayer);
        Limb("Right sleeve • elbow back",torso,new Vector3(.24f,.43f,0),new Vector3(.36f,.16f,-.20f),.14f,shirt);
        Limb("Right forearm • supports back",torso,new Vector3(.36f,.16f,-.20f),new Vector3(.12f,.05f,-.20f),.105f,skin);
        Part("Hand on lower back",PrimitiveType.Sphere,torso,new Vector3(.10f,.05f,-.20f),new Vector3(.15f,.12f,.09f),skin,false,AvatarLayer);
        var ec=g.AddComponent<ElderController>(); ec.leftLeg=left; ec.rightLeg=right; ec.freeArm=arm; return ec;
    }
    static void Limb(string n,Transform p,Vector3 a,Vector3 b,float width,Material m) {
        var g=Part(n,PrimitiveType.Capsule,p,(a+b)/2,new Vector3(width,(b-a).magnitude/2,width),m,false,AvatarLayer);
        g.transform.localRotation=Quaternion.FromToRotation(Vector3.up,b-a);
    }
    static RobotController BuildRobot(Transform parent)
    {
        var cream=Mat("Robot shell","#F5EFD9"); var teal=Mat("Robot teal","#287E82"); var dark=Mat("Robot rubber","#202F37");
        var g=new GameObject("Companion robot"); g.transform.SetParent(parent); g.layer=RobotLayer;
        var cc=g.AddComponent<CharacterController>(); cc.height=1.2f; cc.center=new Vector3(0,.6f,0); cc.radius=.3f; cc.stepOffset=.1f; cc.skinWidth=.025f;
        Part("Body",PrimitiveType.Capsule,g.transform,new Vector3(0,.56f,0),new Vector3(.65f,.48f,.58f),cream,false,RobotLayer);
        Part("Base",PrimitiveType.Cylinder,g.transform,new Vector3(0,.18f,0),new Vector3(.66f,.12f,.64f),teal,false,RobotLayer);
        for(int i=-1;i<=1;i+=2) {var w=Part("Wheel",PrimitiveType.Cylinder,g.transform,new Vector3(i*.33f,.16f,0),new Vector3(.27f,.07f,.27f),dark,false,RobotLayer); w.transform.localRotation=Quaternion.Euler(0,0,90);}
        Part("Camera head",PrimitiveType.Sphere,g.transform,new Vector3(0,1.04f,0),new Vector3(.45f,.30f,.36f),teal,false,RobotLayer);
        Part("Camera lens",PrimitiveType.Sphere,g.transform,new Vector3(0,1.06f,.17f),new Vector3(.14f,.14f,.06f),dark,false,RobotLayer);
        Part("Chest display",PrimitiveType.Cube,g.transform,new Vector3(0,.64f,.294f),new Vector3(.49f,.32f,.035f),dark,false,RobotLayer);
        var text=new GameObject("Robot display text"); text.transform.SetParent(g.transform,false); text.transform.localPosition=new Vector3(0,.66f,.318f);
        text.transform.localRotation=Quaternion.Euler(0,180,0); var tm=text.AddComponent<TextMesh>(); tm.text="READY"; tm.fontSize=64; tm.characterSize=.022f; tm.anchor=TextAnchor.MiddleCenter; tm.alignment=TextAlignment.Center; tm.color=Color.cyan;
        var camera=new GameObject("Robot RGB camera • no avatar telemetry").AddComponent<Camera>(); camera.transform.SetParent(g.transform,false);
        camera.transform.localPosition=new Vector3(0,1.12f,.20f); camera.transform.localRotation=Quaternion.Euler(12,0,0);
        camera.fieldOfView=72; camera.nearClipPlane=.06f; camera.farClipPlane=20; camera.cullingMask=~(1<<RobotLayer);
        camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=new Color(.63f,.68f,.71f); camera.enabled=false;
        Part("Rear chest display",PrimitiveType.Cube,g.transform,new Vector3(0,.64f,-.294f),new Vector3(.52f,.35f,.035f),dark,false,RobotLayer);
        var rear=Object.Instantiate(text,g.transform);rear.name="Rear display text";rear.transform.localPosition=new Vector3(0,.66f,-.318f);rear.transform.localRotation=Quaternion.identity;
        text.AddComponent<WorldText>();rear.AddComponent<WorldText>();
        var r=g.AddComponent<RobotController>(); r.rgbCamera=camera; r.display=tm; r.rearDisplay=rear.GetComponent<TextMesh>(); return r;
    }
}
