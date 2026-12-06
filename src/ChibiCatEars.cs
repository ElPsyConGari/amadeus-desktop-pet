using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// The headpiece is rigidly weighted to the rendered head. Pick its visible
// triangles in bind space so both the ear and its hit area rotate with the pet.
internal sealed class ChibiCatEars
{
    readonly AmadeusCompanion owner;
    readonly SkinnedMeshRenderer cap;
    readonly Transform bone;
    readonly Matrix4x4 bind;
    readonly Vector3[] vertices;
    readonly int[] indices, sides;
    readonly int left=-1,right=-1;
    readonly Bounds bounds;
    readonly Vector3[] sample=new Vector3[2];
    int selected;
    float tapped=-10f;
    internal float Attention {get;private set;}
    internal int Selected {get{return selected;}}
    internal float Weight(int side){return cap && left>=0 && right>=0 ? cap.GetBlendShapeWeight(side>0?left:right) : 0f;}

    internal ChibiCatEars(AmadeusCompanion c){
        owner=c;
        cap=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r=>r.name.StartsWith("Maid headpiece"));
        if(!cap || !cap.sharedMesh)return;
        var m=cap.sharedMesh;
        left=AmadeusCompanion.ShapeIndex(m,"EarFlickL");right=AmadeusCompanion.ShapeIndex(m,"EarFlickR");
        if(left<0 || right<0)return;
        vertices=m.vertices;bounds=m.bounds;indices=m.triangles;
        int joint=m.boneWeights[0].boneIndex0;bone=cap.bones[joint];bind=m.bindposes[joint];
        var sidePerVertex=new int[vertices.Length];
        foreach(int side in new[]{1,-1}){
            var delta=new Vector3[vertices.Length];
            m.GetBlendShapeFrameVertices(side>0?left:right,0,delta,null,null);
            int count=0;Vector3 center=Vector3.zero;
            for(int i=0;i<delta.Length;i++){
                if(delta[i].sqrMagnitude<.0000005f)continue;
                sidePerVertex[i]=side;
                if(delta[i].sqrMagnitude>.00063f){center+=vertices[i];count++;}
            }
            if(count>0)sample[side>0?0:1]=center/count;
        }
        sides=new int[indices.Length/3];
        for(int i=0;i<indices.Length;i+=3){
            int a=sidePerVertex[indices[i]],b=sidePerVertex[indices[i+1]],d=sidePerVertex[indices[i+2]];
            if(a!=0 && a==b && b==d)sides[i/3]=a;
        }
    }
    Matrix4x4 World {get{return bone.localToWorldMatrix*bind;}}
    internal Vector2 SamplePoint(int side){
        if(!bone)return Vector2.zero;
        return owner.View.WorldToScreenPoint(owner.SkinPoint(World.MultiplyPoint3x4(sample[side>0?0:1])));
    }
    internal int Hit(Vector2 screen){
        if(!bone || !owner.Wardrobe || !owner.Wardrobe.WearsMaid || (!cap.enabled || !cap.gameObject.activeInHierarchy))return 0;
        var wr=owner.View.ScreenPointToRay(screen);var inv=World.inverse;
        var p=inv.MultiplyPoint3x4(owner.FromSkinPoint(wr.origin));
        var q=inv.MultiplyPoint3x4(owner.FromSkinPoint(wr.origin+wr.direction));
        var ray=new Ray(p,(q-p).normalized);
        if(!bounds.IntersectRay(ray))return 0;
        float nearest=1e30f;int chosen=0;
        for(int i=0;i<indices.Length;i+=3){
            var a=vertices[indices[i]];var e=vertices[indices[i+1]]-a;var f=vertices[indices[i+2]]-a;
            var h=Vector3.Cross(ray.direction,f);float det=Vector3.Dot(e,h);
            if(Mathf.Abs(det)<1e-10f)continue;
            var s=ray.origin-a;float u=Vector3.Dot(s,h)/det;
            if(u<0 || u>1)continue;
            var k=Vector3.Cross(s,e);float v=Vector3.Dot(ray.direction,k)/det;
            if(v<0 || u+v>1)continue;
            float t=Vector3.Dot(f,k)/det;
            if(t>0 && t<nearest){nearest=t;chosen=sides[i/3];}
        }
        return chosen;
    }
    internal void Tap(int side,float now){
        selected=side;tapped=now;
        owner.Reactions.FadeIdle(now);
    }
    static float Pulse(float t,float start,float length){
        float a=(t-start)/length;if(a<=0 || a>=1)return 0;
        float s=Mathf.Sin(3.14159265f*a);return s*s;
    }
    internal void Step(float now){
        if(selected==0)return;
        float age=now-tapped;
        if(!owner.Wardrobe.WearsMaid || age>=1.85f){Reset();return;}
        float flick=Pulse(age,0,.22f)+.70f*Pulse(age,.265f,.285f);
        cap.SetBlendShapeWeight(left,selected>0?100f*flick:0f);
        cap.SetBlendShapeWeight(right,selected<0?100f*flick:0f);
        Attention=Mathf.SmoothStep(0,1,Mathf.Clamp01(age/.21f))*
            (1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(1.18f,1.85f,age)));
    }
    internal void Reset(){
        if(selected!=0 && cap){cap.SetBlendShapeWeight(left,0);cap.SetBlendShapeWeight(right,0);}
        selected=0;Attention=0;
    }
}
