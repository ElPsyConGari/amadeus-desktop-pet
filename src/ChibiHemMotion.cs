using System;
using System.Collections.Generic;
using Kirurobo;
using UnityEngine;

// The sleeve pulls on its entire side panel. Inertia of the loose edges
// is superimposed on that held pose, across shell, lining and hem tape.
internal sealed class ChibiHemMotion
{
    const int looseEdges=5, leftPanel=5, rightPanel=6;
    static readonly string[] names={"HemSweepRight","HemSweepLeft","HemFrontLeft","HemFrontRight","HemBack",
                                     "JacketLiftLeft","JacketLiftRight","ArmholeEaseLeft","ArmholeEaseRight"};
    readonly AmadeusCompanion owner;
    readonly Transform neck,hips,leftArm,rightArm,leftElbow,rightElbow,leftHand,rightHand,leftThigh,rightThigh,leftKnee,rightKnee;
    readonly List<Binding> bindings=new List<Binding>();
    sealed class Binding {public SkinnedMeshRenderer skin;public int[] keys;public Mesh original,instance;}
    readonly float[] weight=new float[names.Length],speed=new float[looseEdges],target=new float[looseEdges];
    Vector2 lastCursor,lastHips;
    float lastLeft,lastRight;
    bool primed,wasCarried;

    internal ChibiHemMotion(AmadeusCompanion c,SkinnedMeshRenderer[] outfit){
        owner=c;
        foreach(var skin in outfit){
            var mesh=skin.sharedMesh;
            if(!mesh)continue;
            var keys=new int[names.Length];bool hasCloth=false;
            for(int i=0;i<keys.Length;i++){
                keys[i]=-1;
                for(int j=0;j<mesh.blendShapeCount;j++)
                    if(mesh.GetBlendShapeName(j).EndsWith(names[i],StringComparison.Ordinal)){keys[i]=j;break;}
                hasCloth |= keys[i]>=0;
            }
            if(hasCloth){
                var binding=new Binding{skin=skin,keys=keys,original=mesh};
                FitArmhole(binding,c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.LeftUpperArm));
                bindings.Add(binding);
            }
        }
        var a=c.Actor;
        hips=a.GetBoneTransform(HumanBodyBones.Hips);
        neck=a.GetBoneTransform(HumanBodyBones.Neck);
        leftArm=a.GetBoneTransform(HumanBodyBones.LeftUpperArm);rightArm=a.GetBoneTransform(HumanBodyBones.RightUpperArm);
        leftElbow=a.GetBoneTransform(HumanBodyBones.LeftLowerArm);rightElbow=a.GetBoneTransform(HumanBodyBones.RightLowerArm);
        leftHand=a.GetBoneTransform(HumanBodyBones.LeftHand);rightHand=a.GetBoneTransform(HumanBodyBones.RightHand);
        leftThigh=a.GetBoneTransform(HumanBodyBones.LeftUpperLeg);rightThigh=a.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        leftKnee=a.GetBoneTransform(HumanBodyBones.LeftLowerLeg);rightKnee=a.GetBoneTransform(HumanBodyBones.RightLowerLeg);
    }
    // Cross-section of the joined canvas, lining and turned seam. The high
    // saddle needs a little room; the chest-weighted row below it needs less.
    static float ArmholeOffset(float x,float y,float sign){
        float outward=x*sign;
        float span=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.145f,.285f,outward))*
                   (1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.382f,.458f,outward)));
        // A section drafted from the sewn side seam up into the sleeve cap.
        // Apply the same continuous profile to each ply at this height.
        float contour=RoundFold(y,.853f,.060f,-.045f)+RoundFold(y,.908f,.044f,-.015f)+RoundFold(y,.969f,.028f,.018f);
        float rolledEdge=RoundFold(y,.940f,.015f,.0115f)+RoundFold(y,.892f,.022f,.0055f)-
                         RoundFold(y,.825f,.027f,.0045f)+RoundFold(y,.778f,.018f,.0025f);
        return sign*span*(contour+rolledEdge);
    }
    static float RoundFold(float y,float center,float width,float amount){
        float t=(y-center)/width;return amount*Mathf.Exp(-t*t);
    }
    static void FitArmhole(Binding b,Transform rawArm){
        var mesh=b.original;var renderer=b.skin;
        int joint=Array.IndexOf(renderer.bones,rawArm);
        if(joint<0 || b.keys[leftPanel]<0 || b.keys[rightPanel]<0)return;
        float leftSign=Mathf.Sign(mesh.bindposes[joint].inverse.MultiplyPoint3x4(Vector3.zero).x);
        var cloth=new HashSet<int>();var materials=renderer.sharedMaterials;
        for(int sub=0;sub<materials.Length;sub++){
            if(!materials[sub])continue;
            string m=materials[sub].name;
            if(m.StartsWith("Khaki canvas") || m.StartsWith("Khaki inside") || m.StartsWith("Khaki turned seam"))
                cloth.UnionWith(mesh.GetTriangles(sub));
        }
        if(cloth.Count==0)return;
        var pts=mesh.vertices;var normals=mesh.normals;
        b.instance=UnityEngine.Object.Instantiate(mesh);b.instance.name=mesh.name;
        for(int side=0;side<2;side++){
            float sign=side==0?leftSign:-leftSign;
            var delta=new Vector3[pts.Length];var dn=new Vector3[pts.Length];
            foreach(int i in cloth){
                var p=pts[i];float dx=ArmholeOffset(p.x,p.y,sign);
                if(Mathf.Abs(dx)<.00002f)continue;
                delta[i].x=dx;
                if(i>=normals.Length)continue;
                const float e=.0005f;
                float ax=(ArmholeOffset(p.x+e,p.y,sign)-ArmholeOffset(p.x-e,p.y,sign))/(2f*e);
                float ay=(ArmholeOffset(p.x,p.y+e,sign)-ArmholeOffset(p.x,p.y-e,sign))/(2f*e);
                var n=normals[i];float nx=n.x/(1f+ax);
                dn[i]=new Vector3(nx,n.y-nx*ay,n.z).normalized-n;
            }
            int slot=rightPanel+1+side;b.keys[slot]=b.instance.blendShapeCount;
            b.instance.AddBlendShapeFrame(names[slot],100f,delta,dn,null);
        }
        renderer.sharedMesh=b.instance;
    }
    internal void Dispose(){
        foreach(var b in bindings)if(b.instance){
            if(b.skin && b.skin.sharedMesh==b.instance)b.skin.sharedMesh=b.original;
            UnityEngine.Object.Destroy(b.instance);
        }
    }
    void Write(){
        weight[7]=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.025f,.71f,weight[leftPanel]));
        weight[8]=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.025f,.71f,weight[rightPanel]));
        foreach(var b in bindings)if(b.skin)
            for(int i=0;i<names.Length;i++)
                if(b.keys[i]>=0)b.skin.SetBlendShapeWeight(b.keys[i],weight[i]*100f);
    }
    internal void Reset(){
        primed=wasCarried=false;
        Array.Clear(weight,0,weight.Length);Array.Clear(speed,0,speed.Length);Write();
    }
    static float Lift(Transform top,Transform end,Vector3 up){
        return Mathf.Clamp01((Vector3.Dot((end.position-top.position).normalized,up)+.94f)/1.65f);
    }
    static float SleeveTension(Transform shoulder,Transform elbow,Vector3 up,Vector3 outward){
        if(!shoulder || !elbow)return 0;
        Vector3 sleeve=(elbow.position-shoulder.position).normalized;
        float elevation=Mathf.Acos(Mathf.Clamp(Vector3.Dot(-up,sleeve),-1f,1f))*GazeRange.DegreesPerRadian;
        float pull=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(12f,113f,elevation));
        // A forward reach takes up some slack. Reaching straight out to the
        // side transmits the full pull, even when the wrist itself is bent.
        float across=Vector3.Dot(sleeve,outward);
        return pull*Mathf.Lerp(.64f,1f,Mathf.InverseLerp(-.40f,.68f,across));
    }
    void FollowSleeves(float dt,bool reclining){
        if(!neck || !leftArm || !rightArm)return;
        Vector3 up=(neck.position-hips.position).normalized;
        Vector3 across=leftArm.position-rightArm.position;
        Vector3 left=(across-up*Vector3.Dot(across,up)).normalized;
        float follow=primed && dt>0f && dt<=.18f ? 1f-Mathf.Exp(-20f*dt) : 1f;
        weight[leftPanel]=Mathf.Lerp(weight[leftPanel],SleeveTension(leftArm,leftElbow,up,left),follow);
        weight[rightPanel]=Mathf.Lerp(weight[rightPanel],SleeveTension(rightArm,rightElbow,up,-left),follow);
        if(reclining){
            // The side trapped beneath the resting torso cannot flare into
            // the desktop. Use the rendered roll to find the supported side.
            Vector3 screenUp=owner.View.transform.up;
            float lateral=Vector3.Dot(owner.AnimatorVector(left),screenUp);
            float vertical=Vector3.Dot(owner.AnimatorVector(up),screenUp);
            float depth=Mathf.Abs(Vector3.Dot(owner.AnimatorVector(Vector3.Cross(up,left)),screenUp));
            float clearance=vertical-.35f*depth;
            weight[leftPanel]=Mathf.Min(weight[leftPanel],Mathf.InverseLerp(.06f,.46f,clearance+.65f*lateral));
            weight[rightPanel]=Mathf.Min(weight[rightPanel],Mathf.InverseLerp(.06f,.46f,clearance-.65f*lateral));
        }
    }
    internal void Step(){
        if(bindings.Count==0 || !owner.View || !hips)return;
        var a=owner.Actor;
        var state=a.GetCurrentAnimatorStateInfo(0);
        bool reclining=owner.ReclinedOnEdge || ChibiRestPose.Sleeping(a,state);
        bool grounded=a.GetBool("isWindowSit") || a.GetBool("isSitting") || reclining;
        bool carried=a.GetBool("isDragging");
        Vector2 cursor=UniWindowController.GetCursorPosition();
        if(AmadeusProbe.WardrobeCheck)AmadeusProbe.HemInput(ref carried,ref cursor);
        var view=owner.View;Vector2 pelvis=view.WorldToScreenPoint(hips.position);
        float dt=Time.unscaledDeltaTime,frameHeight=Mathf.Max(60f,owner.Height);
        float left=Lift(leftArm,leftHand,view.transform.up),right=Lift(rightArm,rightHand,view.transform.up);
        FollowSleeves(dt,reclining);
        if(grounded || !primed || dt<=0 || dt>.18f){
            // Keep grounded edges settled while the material hanging from a
            // raised upper arm still follows its shoulder.
            Array.Clear(weight,0,looseEdges);Array.Clear(speed,0,speed.Length);Write();
            primed=true;lastHips=pelvis;lastCursor=cursor;lastLeft=left;lastRight=right;wasCarried=carried;return;
        }
        Vector2 movement=(pelvis-lastHips)/(dt*frameHeight);
        if(carried && wasCarried){
            var window=UniWindowController.current;
            float ratio=window && Screen.height>0 ? window.windowSize.y/Screen.height : 1f;
            movement+=(cursor-lastCursor)/(dt*frameHeight*Mathf.Max(.2f,ratio));
        }
        if(movement.sqrMagnitude>2.4f*2.4f)movement=movement.normalized*2.4f;
        float side=Mathf.Sign(Vector3.Dot(leftArm.position-rightArm.position,view.transform.right));
        float swing=-movement.x*side*.90f;
        float motion=Mathf.Abs(movement.x)*.13f+Mathf.Abs(movement.y)*.34f;
        target[0]=Mathf.Clamp01(swing);target[1]=Mathf.Clamp01(-swing);
        target[2]=Mathf.Clamp01(left*.28f+Mathf.Abs(left-lastLeft)/dt*.095f+Lift(leftThigh,leftKnee,view.transform.up)*.29f+motion);
        target[3]=Mathf.Clamp01(right*.28f+Mathf.Abs(right-lastRight)/dt*.095f+Lift(rightThigh,rightKnee,view.transform.up)*.29f+motion);
        target[4]=Mathf.Clamp01((left+right)*.09f+Mathf.Abs(movement.y)*.45f+Mathf.Abs(swing)*.28f);
        lastLeft=left;lastRight=right;lastHips=pelvis;lastCursor=cursor;wasCarried=carried;
        int steps=Mathf.CeilToInt(dt/.012f);float h=dt/steps;
        for(int i=0;i<looseEdges;i++){
            float omega=i<2?12f:i==4?8.8f:10.4f;
            for(int k=0;k<steps;k++){
                speed[i]+=(omega*omega*(target[i]-weight[i])-1.45f*omega*speed[i])*h;
                weight[i]=Mathf.Clamp01(weight[i]+speed[i]*h);
                if(weight[i]==0 && speed[i]<0 || weight[i]==1 && speed[i]>0)speed[i]=0;
            }
        }
        Write();
    }
}
