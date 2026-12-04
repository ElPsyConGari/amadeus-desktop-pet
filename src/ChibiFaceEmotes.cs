using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// Authored features are rigidly weighted to the skin head. Work in the
// cheek-to-cheek frame so changing avatar scale, orientation or clothing is safe.
internal sealed class ChibiFaceEmotes
{
    sealed class Part {
        internal SkinnedMeshRenderer skin;
        internal Mesh original,instance;
        internal readonly int[] keys=Enumerable.Repeat(-1,Kinds.Length).ToArray();
    }
    static readonly ChibiReactionKind[] Kinds={
        ChibiReactionKind.Smile,ChibiReactionKind.Tsundere,ChibiReactionKind.Shy,
        ChibiReactionKind.Surprised,ChibiReactionKind.Puzzled,ChibiReactionKind.Cute,
        ChibiReactionKind.Huffy,ChibiReactionKind.Glower,ChibiReactionKind.SideEye,ChibiReactionKind.Unimpressed,
        ChibiReactionKind.Flustered
    };
    readonly List<Part> parts=new List<Part>();
    readonly Vector3 mid,right,up,front;
    readonly float unit;
    readonly Transform head;
    readonly List<int>[] rows=new List<int>[80];
    Vector3[] surface;
    int[] triangles;
    GameObject pursedCorners;
    Mesh cornerMesh;
    Vector3[] cornerRest,cornerFull,cornerPoints;
    const float PursedHalfWidth=.025f;
    float previous;
    int active=-1;

    Vector3 ToFrame(Vector3 p){
        var v=(p-mid)/unit;
        return new Vector3(Vector3.Dot(v,right),Vector3.Dot(v,up),Vector3.Dot(v,front));
    }
    Vector3 FromDelta(Vector3 d){return (d.x*right+d.y*up+d.z*front)*unit;}
    int Row(float y){return Mathf.Clamp(Mathf.FloorToInt((y+.24f)*105f),0,rows.Length-1);}

    // The brow and the tiny lip are drawn directly on a doubly curved face.
    // Preserve their original offset from the actual triangulated skin at the
    // new (x,y), including the lifted corner of the asymmetric smile.
    float Depth(Vector3 p){
        float frontmost=-1e20f;
        foreach(int i in rows[Row(p.y)]){
            var a=surface[triangles[i]];var b=surface[triangles[i+1]]-a;var c=surface[triangles[i+2]]-a;
            float det=b.x*c.y-c.x*b.y;
            if(Mathf.Abs(det)<1e-10f)continue;
            float x=p.x-a.x,y=p.y-a.y,v=(x*c.y-y*c.x)/det,w=(b.x*y-b.y*x)/det;
            if(v>=-.0001f && w>=-.0001f && v+w<=1.0001f)frontmost=Mathf.Max(frontmost,a.z+v*b.z+w*c.z);
        }
        return frontmost < -1e19f ? p.z : frontmost;
    }
    public ChibiFaceEmotes(Animator actor,Transform skinHead,Vector3 left,Vector3 other,Vector3 worldUp,Vector3 worldFront,ChibiCheekPinch pinch){
        head=skinHead;mid=(left+other)*.5f;unit=Vector3.Distance(left,other)/.448f;
        if(unit<.0001f)return;
        right=(left-other).normalized;
        var vert=head.InverseTransformDirection(worldUp);up=(vert-right*Vector3.Dot(vert,right)).normalized;
        front=Vector3.Cross(right,up).normalized;
        if(Vector3.Dot(front,head.InverseTransformDirection(worldFront))<0f)front=-front;
        var skins=actor.GetComponentsInChildren<SkinnedMeshRenderer>();
        var face=skins.FirstOrDefault(r=>r.name.StartsWith("Face ·",StringComparison.Ordinal));
        if(!face)return;
        var mesh=face.sharedMesh;int j=Array.IndexOf(face.bones,head);if(j<0)return;
        var bind=mesh.bindposes[j];
        surface=mesh.vertices.Select(v=>ToFrame(bind.MultiplyPoint3x4(v))).ToArray();
        triangles=mesh.GetTriangles(0);
        for(int i=0;i<rows.Length;i++)rows[i]=new List<int>();
        for(int i=0;i<triangles.Length;i+=3){
            var a=surface[triangles[i]];var b=surface[triangles[i+1]];var c=surface[triangles[i+2]];
            int lo=Row(Mathf.Min(a.y,Mathf.Min(b.y,c.y))),hi=Row(Mathf.Max(a.y,Mathf.Max(b.y,c.y)));
            for(int row=lo;row<=hi;row++)rows[row].Add(i);
        }
        foreach(var skin in skins){
            bool eye=skin.name.StartsWith("Gaze ",StringComparison.Ordinal);
            if(eye || skin==face || skin.name.StartsWith("Petite mouth",StringComparison.Ordinal))AddPart(skin,eye,skin==face,pinch);
        }
        // Face contact is sampled only when authoring the shapes.
        surface=null;triangles=null;Array.Clear(rows,0,rows.Length);
    }
    static float BrowLift(ChibiReactionKind kind,Vector3 point){
        float outward=Mathf.InverseLerp(.096f,.329f,Mathf.Abs(point.x));
        switch(kind){
            case ChibiReactionKind.Smile:return .003f*(1f-outward);
            case ChibiReactionKind.Tsundere:return Mathf.Lerp(-.062f,-.004f,outward);
            case ChibiReactionKind.Flustered:
                return point.x>0f ? Mathf.Lerp(-.034f,.007f,outward) : Mathf.Lerp(-.051f,-.005f,outward);
            case ChibiReactionKind.Shy:return Mathf.Lerp(.010f,-.003f,outward);
            case ChibiReactionKind.Surprised:return .020f+.010f*Mathf.Sin(outward*3.14159265f);
            case ChibiReactionKind.Puzzled:return point.x>0f ? Mathf.Lerp(-.025f,-.016f,outward) : Mathf.Lerp(.025f,-.001f,outward);
            case ChibiReactionKind.Huffy:return Mathf.Lerp(-.071f,-.010f,outward);
            case ChibiReactionKind.Glower:return Mathf.Lerp(-.084f,-.017f,outward);
            case ChibiReactionKind.SideEye:return Mathf.Lerp(-.056f,-.035f,outward);
            case ChibiReactionKind.Unimpressed:return point.x>0f ? Mathf.Lerp(.006f,-.022f,outward) : Mathf.Lerp(-.061f,-.005f,outward);
            default:return point.x>0f?.007f:.019f; // original wink
        }
    }

    Vector3 MouthPoint(ChibiReactionKind kind,Vector3 p,Vector3 open,float center,float radius,bool innerLip){
        float t=Mathf.Clamp((p.x-center)/radius,-1f,1f),bowl=1f-t*t;
        var next=p;
        switch(kind){
            case ChibiReactionKind.Smile:
                next.x+=.015f*t;next.y+=.005f*t*t-.019f*bowl;
                break;
            case ChibiReactionKind.Tsundere:
                // A small asymmetric chevron with one slightly dropped corner.
                float crease=t<.22f ? (t+1f)/1.22f : (1f-t)/.78f;
                next.x-=.002f*t;next.y+=.019f*crease-.009f*bowl-.003f*t;
                break;
            case ChibiReactionKind.Flustered:
                // Press both lips together into a small, asymmetric frown.
                next.x-=.0025f*t+.0015f*bowl;
                next.y+=.003f*bowl+.005f*t-.002f*t*t;
                break;
            case ChibiReactionKind.Shy:
                next.x-=.0105f*t;next.y-=.0058f*bowl;
                break;
            case ChibiReactionKind.Surprised:
                // Retain the rim and the pink inner surface from the authored
                // open mouth. Narrow the opening until it reads as a small O.
                // The source phoneme pinches both lip borders to the same
                // point at the corners. Inset the inside edge and its pink
                // fill together so the round mouth has a continuous rim.
                next.x=center+(open.x-center)*(innerLip?.72f:.80f);
                next.y=open.y+.004f*t*t;
                break;
            case ChibiReactionKind.Puzzled:
                next.x-=.007f*t+.002f;next.y+=.0028f*t-.0035f*bowl;
                break;
            case ChibiReactionKind.Cute:
                next.x+=.011f*t;next.y+=.008f*t*t-.012f*Mathf.Sin(Mathf.Abs(t)*3.14159265f);
                break;
            case ChibiReactionKind.Huffy:
                next.x=center+PursedHalfWidth*t;next.y-=.0065f*bowl+.0015f*t;
                break;
            case ChibiReactionKind.Glower:
                next.x-=.008f*t;next.y+=.0015f*bowl-.001f*t;
                break;
            case ChibiReactionKind.SideEye:
                next.x-=.009f*t;next.y-=.002f*bowl+.0015f*t;
                break;
            case ChibiReactionKind.Unimpressed:
                next.x-=.004f*t;next.y+=.002f*bowl-.0025f*t;
                break;
        }
        next.z+=Depth(next)-Depth(p)+.0018f*bowl;
        return next;
    }
    // Centre the small lift inside each cheek to keep the jaw outline soft.
    static float CheekVolume(Vector3 p){
        float x=(Mathf.Abs(p.x)-.288f)/.211f,y=(p.y+.060f)/.150f;
        float medial=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.105f,.23f,Mathf.Abs(p.x)));
        float frontSide=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(-.52f,-.21f,p.z));
        // The iris starts just above the painted cheek speck. Taper the
        // expanded surface below its lower edge even on a partly closed lid.
        float belowEye=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(-.040f,.027f,p.y));
        return Mathf.Exp(-x*x-y*y)*medial*frontSide*belowEye;
    }
    static Vector3 CheekExpansion(Vector3 p){return new Vector3(Mathf.Sign(p.x)*.0075f,.0006f,.009f);}

    void SwellCheeks(Vector3[] points,int[] indices,Matrix4x4 bind,Vector3[] delta,Vector3[] normals,Vector3[] normalDelta){
        var inv=bind.inverse;
        float step=Mathf.Max(.00001f,inv.MultiplyVector(right*unit*.0015f).magnitude);
        var dx=ToFrame(mid+bind.MultiplyVector(Vector3.right*step));
        var dy=ToFrame(mid+bind.MultiplyVector(Vector3.up*step));
        var dz=ToFrame(mid+bind.MultiplyVector(Vector3.forward*step));
        foreach(int i in indices){
            var p=points[i];float w=CheekVolume(p);
            if(w<.0001f)continue;
            var move=inv.MultiplyVector(FromDelta(CheekExpansion(p)));delta[i]=move*w;
            if(normalDelta==null || normals.Length!=points.Length)continue;
            var grad=new Vector3(CheekVolume(p+dx)-CheekVolume(p-dx),CheekVolume(p+dy)-CheekVolume(p-dy),
                                 CheekVolume(p+dz)-CheekVolume(p-dz))/(2f*step);
            var n=normals[i];
            normalDelta[i]=(n-grad*(Vector3.Dot(move,n)/Mathf.Max(.35f,1f+Vector3.Dot(move,grad)))).normalized-n;
        }
    }
    // Two short tapered strokes extend from the corners of the pressed lips,
    // drawn at the local skin depth so they also read in three-quarter view.
    void MakePursedCorners(Vector3 lip,float neutralHalfWidth,Material ink){
        if(!ink)return;
        const int steps=12;
        cornerFull=new Vector3[(steps+1)*4];cornerRest=new Vector3[cornerFull.Length];cornerPoints=new Vector3[cornerFull.Length];
        var faces=new List<int>(steps*24);
        for(int side=0;side<2;side++){
            int sign=side==0?-1:1;
            var start=lip+Vector3.right*(sign*neutralHalfWidth);start.z=Depth(start)+.0023f;
            for(int j=0;j<=steps;j++){
                float t=j/(float)steps,v=2f*t-1f;
                var p=lip+new Vector3(sign*(PursedHalfWidth+.007f*v*v),.015f*v,0f);
                float width=.00195f*(.18f+.82f*Mathf.Sin(3.14159265f*t));
                int i=(side*(steps+1)+j)*2;
                for(int e=0;e<2;e++){
                    var edge=p+Vector3.right*(e==0?-width:width);
                    edge.z=Depth(edge)+.0023f;
                    cornerFull[i+e]=FromDelta(edge-lip);
                    cornerRest[i+e]=FromDelta(start-lip);
                }
                if(j==steps)continue;
                faces.AddRange(new[]{i,i+2,i+1,i+1,i+2,i+3,i,i+1,i+2,i+1,i+3,i+2});
            }
        }
        cornerMesh=new Mesh{name="Pursed lip creases"};cornerMesh.vertices=cornerFull;cornerMesh.triangles=faces.ToArray();
        var normals=Enumerable.Repeat(front,cornerFull.Length).ToArray();cornerMesh.normals=normals;cornerMesh.RecalculateBounds();
        pursedCorners=new GameObject("Kurisu pursed lip corners");pursedCorners.layer=head.gameObject.layer;
        pursedCorners.transform.SetParent(head,false);pursedCorners.transform.localPosition=mid+FromDelta(lip);
        pursedCorners.AddComponent<MeshFilter>().sharedMesh=cornerMesh;
        var renderer=pursedCorners.AddComponent<MeshRenderer>();renderer.sharedMaterial=ink;
        renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
        pursedCorners.SetActive(false);
    }
    void AddPart(SkinnedMeshRenderer skin,bool eye,bool face,ChibiCheekPinch pinch){
        var mesh=skin.sharedMesh;int joint=Array.IndexOf(skin.bones,head);
        if(joint<0 || !mesh)return;
        var part=new Part{skin=skin,original=mesh};
        // The pinch owns private eye/face meshes already. Append after its
        // channels; its indices and UniVRM's imported indices remain stable.
        if(pinch==null || !pinch.OwnsMesh(skin,mesh)){
            part.instance=UnityEngine.Object.Instantiate(mesh);part.instance.name=mesh.name;mesh=part.instance;
        }
        var bind=mesh.bindposes[joint];var inv=bind.inverse;
        var vertices=mesh.vertices;
        var points=vertices.Select(v=>ToFrame(bind.MultiplyPoint3x4(v))).ToArray();
        var materials=skin.sharedMaterials;
        int brow=Array.FindIndex(materials,m=>m && m.name.StartsWith("Brows",StringComparison.Ordinal));
        int[] brows=brow<0?Array.Empty<int>():mesh.GetTriangles(brow).Distinct().ToArray();
        var eyeSurface=eye ? Enumerable.Range(0,materials.Length)
            .Where(i=>materials[i] && i!=brow && !materials[i].name.StartsWith("Cheek speck",StringComparison.Ordinal))
            .SelectMany(i=>mesh.GetTriangles(i)).Distinct().ToArray() : Array.Empty<int>();
        int specks=Array.FindIndex(materials,m=>m && m.name.StartsWith("Cheek speck",StringComparison.Ordinal));
        int pigment=Array.FindIndex(materials,m=>m && m.name.StartsWith("Violet irises",StringComparison.Ordinal));
        var irises=eye && pigment>=0 ? mesh.GetTriangles(pigment).Distinct().ToArray() : Array.Empty<int>();
        var cheeks=face ? Enumerable.Range(0,vertices.Length).ToArray() : eye && specks>=0 ? mesh.GetTriangles(specks).Distinct().ToArray() : Array.Empty<int>();
        var normals=face ? mesh.normals : null;
        bool mouth=!eye && !face;
        var open=new Vector3[mouth?vertices.Length:0];
        var innerLip=new HashSet<Vector3>();
        if(mouth){
            int fill=Array.FindIndex(materials,m=>m && m.name.StartsWith("Rose mouth",StringComparison.Ordinal));
            if(fill>=0)foreach(int i in mesh.GetTriangles(fill))innerLip.Add(vertices[i]);
            for(int i=0;i<mesh.blendShapeCount;i++){
                if(!mesh.GetBlendShapeName(i).EndsWith("Speak",StringComparison.OrdinalIgnoreCase))continue;
                mesh.GetBlendShapeFrameVertices(i,0,open,null,null);
                break;
            }
            for(int i=0;i<open.Length;i++)open[i]=ToFrame(bind.MultiplyPoint3x4(vertices[i]+open[i]));
        }
        float min=1e20f,max=-1e20f;
        foreach(var pt in points){min=Mathf.Min(min,pt.x);max=Mathf.Max(max,pt.x);}
        float center=(min+max)*.5f,radius=Mathf.Max(.00001f,(max-min)*.5f);
        if(mouth){
            var lip=points.OrderBy(pt=>pt.x).First();
            lip.x=center;lip.z=Depth(lip);
            MakePursedCorners(lip,radius,materials.FirstOrDefault(m=>m && m.name.StartsWith("Soft mouth rim",StringComparison.Ordinal)));
        }
        for(int k=0;k<Kinds.Length;k++){
            var kind=Kinds[k];
            if(face && kind!=ChibiReactionKind.Huffy)continue;
            var delta=new Vector3[points.Length];
            var normalDelta=face ? new Vector3[points.Length] : null;
            if(kind==ChibiReactionKind.Huffy && cheeks.Length>0)SwellCheeks(points,cheeks,bind,delta,normals,normalDelta);
            if(eye){
                foreach(int i in brows){
                    var p=points[i];
                    var next=p+Vector3.up*BrowLift(kind,p);next.z+=Depth(next)-Depth(p);
                    delta[i]=inv.MultiplyVector(FromDelta(next-p));
                }
                if(kind==ChibiReactionKind.Surprised){
                    // Lift the whole upper aperture together so the iris, lash
                    // and sclera still meet at the same edge.
                    foreach(int i in eyeSurface){
                        var p=points[i];
                        float dy=.012f*Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.025f,.195f,p.y));
                        if(dy<.00001f)continue;
                        var next=p+Vector3.up*dy;next.z+=Depth(next)-Depth(p);
                        delta[i]=inv.MultiplyVector(FromDelta(next-p));
                    }
                }
                if(kind==ChibiReactionKind.SideEye || kind==ChibiReactionKind.Unimpressed){
                    // The imported gaze stops at a 16 mm shift. Allow a
                    // stronger glance within the painted opening, narrowing
                    // the iris slightly in profile and retaining its glint.
                    bool cold=kind==ChibiReactionKind.SideEye;
                    foreach(int i in irises){
                        var p=points[i];var next=p;
                        float fromAxis=p.x-Mathf.Sign(p.x)*.199f;
                        next.x+=(cold?.020f:.009f)-fromAxis*(cold?.15f:.07f);
                        next.z+=Depth(next)-Depth(p);
                        delta[i]=inv.MultiplyVector(FromDelta(next-p));
                    }
                }
            }else if(mouth){
                for(int i=0;i<points.Length;i++){
                    var p=points[i];var next=MouthPoint(kind,p,open[i],center,radius,innerLip.Contains(vertices[i]));
                    delta[i]=inv.MultiplyVector(FromDelta(next-p));
                }
            }
            int idx=mesh.blendShapeCount;
            mesh.AddBlendShapeFrame("Expression "+kind,100f,delta,normalDelta,null);
            part.keys[k]=idx;
        }
        if(part.instance){
            var weights=new float[part.original.blendShapeCount];
            for(int i=0;i<weights.Length;i++)weights[i]=skin.GetBlendShapeWeight(i);
            skin.sharedMesh=mesh;
            for(int i=0;i<weights.Length;i++)skin.SetBlendShapeWeight(i,weights[i]);
        }
        parts.Add(part);
    }
    internal void Set(ChibiReactionKind kind,float amount){
        int key=Array.IndexOf(Kinds,kind);
        if(active==key && Mathf.Abs(previous-amount)<.00001f)return;
        if(pursedCorners){
            bool show=kind==ChibiReactionKind.Huffy && amount>.07f;
            if(show){
                // Each crease unfolds at its own lip corner throughout the
                // pull; scaling the pair around the mouth would cross the lip.
                for(int i=0;i<cornerPoints.Length;i++)cornerPoints[i]=Vector3.Lerp(cornerRest[i],cornerFull[i],amount);
                cornerMesh.vertices=cornerPoints;
            }
            if(pursedCorners.activeSelf!=show)pursedCorners.SetActive(show);
        }
        foreach(var part in parts){
            if(!part.skin)continue;
            if(active>=0 && key!=active && part.keys[active]>=0)part.skin.SetBlendShapeWeight(part.keys[active],0);
            if(key>=0 && part.keys[key]>=0)part.skin.SetBlendShapeWeight(part.keys[key],amount*100f);
        }
        active=key;previous=amount;
    }
    internal void Dispose(){
        Set(ChibiReactionKind.None,0);
        if(pursedCorners)UnityEngine.Object.Destroy(pursedCorners);
        if(cornerMesh)UnityEngine.Object.Destroy(cornerMesh);
        foreach(var p in parts)if(p.instance){
            if(p.skin && p.skin.sharedMesh==p.instance)p.skin.sharedMesh=p.original;
            UnityEngine.Object.Destroy(p.instance);
        }
        parts.Clear();
    }
}
