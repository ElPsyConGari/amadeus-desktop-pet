using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// A compact patch of skin follows the pointer. The eye meshes share that skin's
// painted cheek specks, so only the speck submesh receives the same deformation.
internal sealed class ChibiCheekPinch
{
    const float MaxX=.091f,MaxY=.052f;
    sealed class Patch {
        public SkinnedMeshRenderer renderer;
        public Mesh source,copy;
        public int[] channels;
    }
    readonly List<Patch> patches=new List<Patch>();
    readonly Transform head;
    readonly Vector3 right,up,front,leftDot,rightDot;
    readonly float unit;
    readonly Vector2[] wanted=new Vector2[2],position=new Vector2[2],velocity=new Vector2[2],releaseAxis=new Vector2[2];
    readonly bool[] rebounded=new bool[2],justReleased=new bool[2];
    public int CapturedSide {get;private set;}
    public Vector2 Displacement {get {return position[0]+position[1];}}
    public Vector2 LocalDisplacement(int side) {return side==0?Vector2.zero:position[side>0?0:1];}
    public float StrengthFor(int side) {
        var p=LocalDisplacement(side);
        return Mathf.Clamp01(new Vector2(p.x/MaxX,p.y/MaxY).magnitude);
    }
    public int ReactionSide {
        get {
            if(CapturedSide!=0)return CapturedSide;
            float left=StrengthFor(1),rightStrength=StrengthFor(-1);
            if(Mathf.Max(left,rightStrength)<.002f)return 0;
            return left>=rightStrength ? 1 : -1;
        }
    }
    public float Strength {get {return StrengthFor(ReactionSide);}}

    public ChibiCheekPinch(Animator actor,Transform skinHead,Vector3 left,Vector3 other,Vector3 worldUp,Vector3 worldFront) {
        head=skinHead;leftDot=left;rightDot=other;
        right=(left-other).normalized;
        var vertical=head.InverseTransformDirection(worldUp);
        up=(vertical-right*Vector3.Dot(vertical,right)).normalized;
        front=Vector3.Cross(right,up).normalized;
        if(Vector3.Dot(front,head.InverseTransformDirection(worldFront))<0f)front=-front;
        unit=Vector3.Distance(left,other)/.448f;
        foreach(var renderer in actor.GetComponentsInChildren<SkinnedMeshRenderer>(true)) {
            var materials=renderer.sharedMaterials;
            bool skin=Array.Exists(materials,m=>m && m.name.StartsWith("Complexion",StringComparison.OrdinalIgnoreCase));
            int dot=Array.FindIndex(materials,m=>m && m.name.StartsWith("Cheek speck",StringComparison.OrdinalIgnoreCase));
            if(skin || dot>=0)Prepare(renderer,skin,dot);
        }
    }
    float Influence(Vector3 point,int side) {
        Vector3 center=side==1?leftDot:rightDot;
        Vector3 delta=(point-center)/unit;
        float x=Vector3.Dot(delta,right)*side,y=Vector3.Dot(delta,up),z=Vector3.Dot(delta,front);
        float nx=(x-.063f)/.315f,ny=(y+.040f)/.206f,nz=(z+.050f)/.370f;
        float envelope=Mathf.Clamp01(1f-nx*nx-ny*ny-nz*nz);
        // Leave room for the lower iris throughout the wink and downwards
        // gaze. A broad falloff keeps the diagonally pulled cheek smooth.
        float underEye=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(-.087f,.023f,y));
        float nearMouth=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(-.159f,-.107f,x));
        return envelope*envelope*underEye*nearMouth;
    }
    void Prepare(SkinnedMeshRenderer renderer,bool skin,int dotSubmesh) {
        var source=renderer.sharedMesh;
        if(!source)return;
        int joint=Array.IndexOf(renderer.bones,head);
        var bindposes=source.bindposes;
        if(joint<0 || joint>=bindposes.Length)return;
        var binding=bindposes[joint];var inverse=binding.inverse;
        var points=source.vertices;
        var normals=source.normals;
        int[] indices=skin ? Enumerable.Range(0,points.Length).ToArray() : source.GetTriangles(dotSubmesh).Distinct().ToArray();
        var copy=UnityEngine.Object.Instantiate(source);copy.name=source.name;
        var patch=new Patch{renderer=renderer,source=source,copy=copy,channels=Enumerable.Repeat(-1,6).ToArray()};
        for(int h=0;h<2;h++) {
            int side=h==0?1:-1;
            var weight=new float[points.Length];
            var gradient=new Vector3[points.Length];
            bool any=false;
            // Approximate the spatial derivative once. The resulting normals keep
            // the toon highlight attached to the stretched cheek under side light.
            float eps=Mathf.Max(.0001f,inverse.MultiplyVector(right*unit*.0015f).magnitude);
            var dx=binding.MultiplyVector(Vector3.right*eps);
            var dy=binding.MultiplyVector(Vector3.up*eps);
            var dz=binding.MultiplyVector(Vector3.forward*eps);
            foreach(int i in indices) {
                var p=binding.MultiplyPoint3x4(points[i]);
                float w=Influence(p,side);
                if(w<=.0001f)continue;
                weight[i]=w;any=true;
                if(skin)gradient[i]=new Vector3(Influence(p+dx,side)-Influence(p-dx,side),
                    Influence(p+dy,side)-Influence(p-dy,side),Influence(p+dz,side)-Influence(p-dz,side))/(2f*eps);
            }
            if(!any)continue;
            // A little forward volume rounds the grabbed cheek in three-quarter view.
            var axes=new[]{(side*right+.17f*front)*MaxX,up*MaxY,-up*MaxY};
            var names=new[]{"outward","up","down"};
            for(int axis=0;axis<axes.Length;axis++) {
                var move=inverse.MultiplyVector(axes[axis]*unit);
                var deltas=new Vector3[points.Length];
                var normalDeltas=new Vector3[points.Length];
                foreach(int i in indices) {
                    if(weight[i]<=0f)continue;
                    deltas[i]=move*weight[i];
                    if(skin && normals.Length==points.Length) {
                        var n=normals[i];var grad=gradient[i];
                        var pulled=n-grad*(Vector3.Dot(move,n)/Mathf.Max(.32f,1f+Vector3.Dot(move,grad)));
                        normalDeltas[i]=pulled.normalized-n;
                    }
                }
                patch.channels[h*3+axis]=copy.blendShapeCount;
                copy.AddBlendShapeFrame("Cheek pinch "+(side==1?"L ":"R ")+names[axis],100,deltas,normalDeltas,null);
            }
        }
        if(!patch.channels.Any(i=>i>=0)){UnityEngine.Object.Destroy(copy);return;}
        var active=new float[source.blendShapeCount];
        for(int i=0;i<active.Length;i++)active[i]=renderer.GetBlendShapeWeight(i);
        renderer.sharedMesh=copy;
        for(int i=0;i<active.Length;i++)renderer.SetBlendShapeWeight(i,active[i]);
        patches.Add(patch);
    }
    public void Drag(int side,Vector3 worldDelta) {
        if(CapturedSide!=0 && CapturedSide!=side)Release();
        var local=head.worldToLocalMatrix.MultiplyVector(worldDelta)/unit;
        float lateral=Mathf.Max(0f,side*Vector3.Dot(local,right));
        float verticalLimit=lateral*(MaxY/MaxX);
        float vertical=Mathf.Clamp(Vector3.Dot(local,up),-verticalLimit,verticalLimit);
        var normalized=new Vector2(side*lateral/MaxX,vertical/MaxY);
        if(normalized.sqrMagnitude>1f)normalized=normalized.normalized;
        wanted[side==1?0:1]=new Vector2(normalized.x*MaxX,normalized.y*MaxY);
        CapturedSide=side;
    }
    public void Release() {
        if(CapturedSide==0)return;
        int i=CapturedSide>0?0:1;
        releaseAxis[i]=position[i].normalized;
        rebounded[i]=false;
        justReleased[i]=true;
        // Return along the held stretch, even after a diagonal mouse flick.
        float maxSpeed=position[i].magnitude*2.4f;
        velocity[i]=releaseAxis[i]*Mathf.Clamp(Vector2.Dot(velocity[i],releaseAxis[i]),-maxSpeed,maxSpeed);
        wanted[i]=Vector2.zero;CapturedSide=0;
    }
    static void Spring(ref Vector2 p,ref Vector2 v,Vector2 target,float dt,float rate,float damping) {
        float k=damping*rate,osc=rate*Mathf.Sqrt(1f-damping*damping);
        float decay=Mathf.Exp(-k*dt),wave=Mathf.Sin(osc*dt)/osc,cosine=Mathf.Cos(osc*dt);
        var error=p-target;
        var next=target+decay*(error*cosine+(v+k*error)*wave);
        v=decay*(v*cosine-(rate*rate*error+k*v)*wave);
        p=next;
    }
    public void Advance(float dt) {
        for(int h=0;h<2;h++) {
            var p=position[h];var v=velocity[h];
            // Mouse-up was just delivered. A long preceding frame was still spent holding.
            float remaining=Mathf.Min(dt,justReleased[h] ? 1f/30f : .20f);
            justReleased[h]=false;
            if((p-wanted[h]).sqrMagnitude<1e-14f && v.sqrMagnitude<1e-12f)continue;
            int side=h==0?1:-1;
            bool dragging=CapturedSide==side;
            while(remaining>.000001f) {
                float step=Mathf.Min(remaining,1f/120f);remaining-=step;
                if(dragging) {
                    Spring(ref p,ref v,wanted[h],step,45f,.80f);
                    if(side*p.x<=0f){p=Vector2.zero;v=Vector2.zero;}
                    float verticalLimit=Mathf.Abs(p.x)*(MaxY/MaxX);
                    p.y=Mathf.Clamp(p.y,-verticalLimit,verticalLimit);
                } else {
                    Spring(ref p,ref v,Vector2.zero,step,rebounded[h]?39f:31f,rebounded[h]?.96f:.49f);
                    if(Vector2.Dot(p,releaseAxis[h])<0f) {
                        // A small outward bounce at the relaxed surface keeps the
                        // skin elastic without pushing it into the face.
                        if(rebounded[h]){p=Vector2.zero;v=Vector2.zero;}
                        else {p*=-.32f;v*=-.32f;rebounded[h]=true;}
                    }
                }
            }
            if((p-wanted[h]).sqrMagnitude<1e-8f && v.sqrMagnitude<1e-5f) {p=wanted[h];v=Vector2.zero;}
            position[h]=p;
            velocity[h]=v;
            foreach(var patch in patches) {
                if(!patch.renderer)continue;
                int i=h*3;
                for(int axis=0;axis<3;axis++) {
                    int index=patch.channels[i+axis];if(index<0)continue;
                    float factor=axis==0 ? side*p.x/MaxX : axis==1 ? p.y/MaxY : -p.y/MaxY;
                    patch.renderer.SetBlendShapeWeight(index,Mathf.Max(0,factor)*100f);
                }
            }
        }
    }
    internal bool OwnsMesh(SkinnedMeshRenderer skin,Mesh mesh) {return patches.Any(p=>p.renderer==skin && p.copy==mesh);}
    public void Dispose() {
        foreach(var patch in patches) {
            if(patch.renderer && patch.renderer.sharedMesh==patch.copy)patch.renderer.sharedMesh=patch.source;
            if(patch.copy)UnityEngine.Object.Destroy(patch.copy);
        }
        patches.Clear();
    }
}
