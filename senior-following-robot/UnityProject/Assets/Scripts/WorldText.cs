using UnityEngine;
[RequireComponent(typeof(TextMesh))]
public class WorldText : MonoBehaviour
{
    TextMesh text;Material material;
    void OnEnable(){text=GetComponent<TextMesh>();text.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");material=new Material(Resources.Load<Shader>("WorldText"));GetComponent<MeshRenderer>().sharedMaterial=material;Font.textureRebuilt+=Rebuilt;Refresh();}
    void Refresh(){text.font.RequestCharactersInTexture(text.text,text.fontSize,FontStyle.Normal);material.mainTexture=text.font.material.mainTexture;}
    void Rebuilt(Font font){if(font==text.font && material)material.mainTexture=font.material.mainTexture;}
    void LateUpdate(){Refresh();}
    void OnDisable(){Font.textureRebuilt-=Rebuilt;if(material)Destroy(material);}
}
