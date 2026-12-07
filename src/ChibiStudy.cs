using System.Collections.Generic;
using UnityEngine;

// The wrist target and the visible end of the stroke share one writing plane.
internal sealed class ChibiStudy {
    static readonly Vector2[][] Formula={
        Path(22,76,8,76,8,29,22,29),Path(8,54,19,54),Path(32,59,46,59),Path(32,44,46,44),
        Path(57,28,57,79),Path(57,49,62,58,68,58,71,52,71,28),Path(76,58,80,28,84,33,89,50,91,58)};
    static readonly Vector2[][] Graph={Path(13,81,13,25,89,25),Path(18,46,26,56,35,64,43,60,52,47,60,38,67,37,75,45,84,57),
        Path(28,15,37,15),Path(45,15,61,15)};
    static Vector2[] Path(params int[] xy){
        var points=new Vector2[xy.Length/2];
        for(int i=0;i<points.Length;i++)points[i]=new Vector2(xy[2*i]*.01f,xy[2*i+1]*.01f);
        return points;
    }
    static float Length(Vector2[][] paths){
        float total=0;var prev=paths[0][0];
        foreach(var path in paths)foreach(var p in path){total+=Vector2.Distance(prev,p);prev=p;}
        return total;
    }
    static readonly float FormulaLength=Length(Formula),GraphLength=Length(Graph);
    static readonly Color32 Wood=new Color32(147,98,73,255),Slate=new Color32(41,77,68,255),
        Chalk=new Color32(255,241,201,255),Cover=new Color32(116,57,63,255),Paper=new Color32(255,238,210,255),
        Ink=new Color32(67,72,89,255),Pencil=new Color32(207,139,73,255);
    readonly List<Vector3> vertices=new List<Vector3>(250);
    readonly List<Color32> colors=new List<Color32>(250);
    readonly List<int> indices=new List<int>(440);
    GameObject prop;
    Mesh mesh;
    Material material;
    Vector3 center,xAxis,yAxis,zAxis;
    float span,width,height,tilt;
    Vector3 Point(Vector3 p){return center+span*(xAxis*p.x+yAxis*p.y+zAxis*p.z);}
    Vector3 Page(float x,float y,float z){return new Vector3(x,y*Mathf.Cos(tilt)-z*Mathf.Sin(tilt),y*Mathf.Sin(tilt)+z*Mathf.Cos(tilt));}
    Vector3 Mark(Vector2 uv,float z){return Page((uv.x-.5f)*width,(uv.y-.5f)*height,z);}
    void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color32 color){
        int n=vertices.Count;
        vertices.Add(a);vertices.Add(b);vertices.Add(c);vertices.Add(d);
        for(int i=0;i<4;i++)colors.Add(color);
        indices.Add(n);indices.Add(n+1);indices.Add(n+2);indices.Add(n);indices.Add(n+2);indices.Add(n+3);
    }
    void Panel(float w,float h,float z,Color32 color){
        Quad(Page(-w/2,-h/2,z),Page(w/2,-h/2,z),Page(w/2,h/2,z),Page(-w/2,h/2,z),color);
    }
    void Stroke(Vector3 a,Vector3 b,float halfWidth,Color32 color){
        var along=b-a;if(along.sqrMagnitude<.0000001f)return;
        var side=Vector3.Cross(along,Vector3.forward).normalized*halfWidth;
        if(side.sqrMagnitude<1e-8f)side=Vector3.right*halfWidth;
        Quad(a-side,a+side,b+side,b-side,color);
        var other=Vector3.Cross(along,side).normalized*halfWidth;
        Quad(a-other,a+other,b+other,b-other,color);
    }
    internal void Hide(){if(prop && prop.activeSelf)prop.SetActive(false);}
    internal void Dispose(){if(prop)Object.Destroy(prop);if(mesh)Object.Destroy(mesh);if(material)Object.Destroy(material);}
    internal void Draw(AmadeusCompanion owner,bool board,float age,float strength,ChibiReactions.Arm left,ChibiReactions.Arm right,
        Vector3 across,Vector3 up,Vector3 forward,Vector3 rightGuide,Vector3 leftGuide,out float pause,out float eyeX){
        if(!prop){
            var shader=Shader.Find("Sprites/Default");
            prop=new GameObject("Kurisu study props",typeof(MeshFilter),typeof(MeshRenderer));
            mesh=new Mesh{name="Study surface and handwriting"};mesh.MarkDynamic();
            prop.GetComponent<MeshFilter>().sharedMesh=mesh;
            material=new Material(shader);prop.GetComponent<MeshRenderer>().sharedMaterial=material;
        }
        prop.SetActive(true);
        xAxis=across;yAxis=up;zAxis=forward;span=Vector3.Distance(right.shoulder.position,left.shoulder.position);
        center=(left.shoulder.position+right.shoulder.position)*.5f+span*(across*(board?-.53f:.03f)-up*(board?.42f:.58f)+forward*(board?.55f:.65f));
        width=board?.95f:.70f;height=board?.55f:.42f;tilt=board?-.08f:-.72f;
        vertices.Clear();indices.Clear();colors.Clear();
        Panel(width+.055f,height+.065f,0,board?Wood:Cover);Panel(width,height,.014f,board?Slate:Paper);
        if(board){
            float floor=-Mathf.Max(.65f,Vector3.Dot(center-owner.Actor.GetBoneTransform(HumanBodyBones.RightFoot).position,up)/span);
            foreach(float sx in LegOffsets)Stroke(new Vector3(sx,floor,-.04f),Page(sx,-height*.5f,-.01f),.022f,Wood);
            Stroke(Page(-.51f,-.31f,.02f),Page(.51f,-.31f,.02f),.023f,Wood);
        }else Stroke(Page(-.23f,-.21f,.019f),Page(-.23f,.21f,.019f),.005f,Wood);
        var paths=board?Formula:Graph;
        pause=Mathf.Clamp01((age-2.8f)/.38f)*Mathf.Clamp01((4.4f-age)/.38f);
        float distance=Mathf.Clamp01((age-.85f-Mathf.Clamp(age-2.8f,0,1.6f))/4.2f)*(board?FormulaLength:GraphLength);
        var cursor=paths[0][0];var prev=cursor;float travel=0,penLift=0;
        foreach(var path in paths){
            for(int i=0;i<path.Length;i++){
                var end=path[i];float length=Vector2.Distance(end,prev);
                if(length>0 && travel<=distance){
                    float t=Mathf.Clamp01((distance-travel)/length);cursor=Vector2.Lerp(prev,end,t);
                    if(i>0)Stroke(Mark(prev,.021f),Mark(cursor,.021f),board?.012f:.008f,board?Chalk:Ink);
                    penLift=i==0 ? Mathf.Sin(t*3.141593f)*.018f : 0f;
                }
                travel+=length;prev=end;
            }
        }
        eyeX=cursor.x;
        var tip=Mark(cursor,.025f+pause*.066f+penLift);
        right.Reach(Point(tip+new Vector3(-.08f,.02f,.17f)),rightGuide,strength);
        if(!board)left.Reach(Point(Mark(new Vector2(.98f,.20f),.07f)),leftGuide,strength);
        var hand=(right.hand.position-center)/span;
        Stroke(tip,new Vector3(Vector3.Dot(hand,across),Vector3.Dot(hand,up),Vector3.Dot(hand,forward)),board?.018f:.013f,board?Chalk:Pencil);
        mesh.Clear();mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetTriangles(indices,0);
        var viewUp=owner.AnimatorVector(up);var viewFront=owner.AnimatorVector(forward);
        var rotation=Quaternion.LookRotation(viewFront,viewUp);
        prop.transform.SetPositionAndRotation(owner.AnimatorPoint(center),rotation);
        float handed=Mathf.Sign(Vector3.Dot(rotation*Vector3.right,owner.AnimatorVector(across)));
        prop.transform.localScale=new Vector3(handed,1,1)*(owner.AnimatorVector(across*span).magnitude*strength);
    }
    static readonly float[] LegOffsets={-.39f,.39f};
}
