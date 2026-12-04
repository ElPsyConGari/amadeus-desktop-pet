using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

// These small drawn accents sit in the same local frame as the cheeks. They
// follow the rendered head in rest poses, close-up, and the rotation menu.
internal sealed class ChibiExpressionMark
{
    readonly Transform head;
    readonly Vector3 origin, right, up, front;
    readonly float span;
    GameObject mark;
    Mesh quad;
    Material material;
    Texture2D atlas;
    int current = -1;

    internal ChibiExpressionMark(Transform head, Vector3 leftCheek, Vector3 rightCheek, Vector3 worldUp, Vector3 worldFront){
        this.head = head;
        origin = (leftCheek + rightCheek)*.5f;
        span = Vector3.Distance(leftCheek,rightCheek);
        right = (leftCheek-rightCheek).normalized;
        var vertical = head.InverseTransformDirection(worldUp);
        up = (vertical-right*Vector3.Dot(right,vertical)).normalized;
        front = Vector3.Cross(right,up).normalized;
        if(Vector3.Dot(front,head.InverseTransformDirection(worldFront))<0f)front=-front;
    }

    bool Create(){
        var shader=Shader.Find("Sprites/Default");
        if(!shader || !shader.isSupported)shader=Shader.Find("Unlit/Transparent");
        if(!shader || !shader.isSupported)return false;
        using(var stream=typeof(ChibiExpressionMark).Assembly.GetManifestResourceStream("Kurisu.ExpressionMarks.png"))
        using(var bytes=new BinaryReader(stream)){
            atlas=new Texture2D(2,2,TextureFormat.RGBA32,false);
            atlas.LoadImage(bytes.ReadBytes((int)stream.Length));
        }
        atlas.wrapMode=TextureWrapMode.Clamp;
        material=new Material(shader){name="Expression ink",mainTexture=atlas};
        quad=new Mesh{name="Expression accent"};
        quad.vertices=new[]{(-right-up)*.5f,(right-up)*.5f,(right+up)*.5f,(-right+up)*.5f};
        quad.triangles=new[]{0,2,1,0,3,2};
        // Sprites/Default multiplies the source texture by the vertex color.
        quad.colors32=new[]{new Color32(255,255,255,255),new Color32(255,255,255,255),
                            new Color32(255,255,255,255),new Color32(255,255,255,255)};
        quad.RecalculateBounds();
        mark=new GameObject("Kurisu expression mark");
        mark.layer=head.gameObject.layer;
        mark.transform.SetParent(head,false);
        mark.AddComponent<MeshFilter>().sharedMesh=quad;
        var renderer=mark.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;
        renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
        return true;
    }

    internal void Show(ChibiReactionKind expression,float strength,Camera view){
        int cell=-1;float x=0f,y=0f,size=0f;
        switch(expression){
            case ChibiReactionKind.Tsundere: cell=0;x=.60f;y=1.04f;size=.46f;break;
            case ChibiReactionKind.Surprised: cell=1;x=1.34f;y=1.34f;size=.51f;break;
            case ChibiReactionKind.Puzzled: cell=2;x=1.34f;y=1.44f;size=.46f;break;
            case ChibiReactionKind.Huffy: cell=3;x=.69f;y=1.02f;size=.52f;break;
        }
        if(cell<0 || strength<=.05f || !view || !head ||
           Vector3.Dot(head.TransformDirection(front),-view.transform.forward)<.22f){
            Hide();return;
        }
        if(!mark && !Create())return;
        if(current!=cell){
            float u0=cell/4f,u1=(cell+1)/4f;
            quad.uv=new[]{new Vector2(u0,0),new Vector2(u1,0),new Vector2(u1,1),new Vector2(u0,1)};
            mark.transform.localPosition=origin+span*(right*x+up*y+front*.44f);
            current=cell;
        }
        mark.transform.localScale=Vector3.one*(span*size*Mathf.SmoothStep(0f,1f,strength));
        if(!mark.activeSelf)mark.SetActive(true);
    }

    internal void Hide(){if(mark && mark.activeSelf)mark.SetActive(false);}
    internal void Dispose(){
        if(mark)Object.Destroy(mark);
        if(quad)Object.Destroy(quad);
        if(material)Object.Destroy(material);
        if(atlas)Object.Destroy(atlas);
    }
}
