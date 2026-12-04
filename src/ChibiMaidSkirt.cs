using System;
using UnityEngine;

// A flared skirt bridges both legs. Skinning each half to the closest femur
// alone folds the apron through itself when one knee crosses the other.
internal sealed class ChibiMaidSkirt
{
    readonly AmadeusCompanion owner;
    internal readonly SkinnedMeshRenderer Skin;
    internal readonly Mesh Source;
    readonly Transform[] bones;
    readonly Matrix4x4[] bind,pose;
    readonly Vector3[] rest,vertices;
    readonly BoneWeight[] weights;
    readonly Transform hips,left,right,kneeL,kneeR,footL,footR,head;
    readonly int pelvis;
    readonly float[] along,side,front,pleat;
    readonly bool highWaist;
    readonly bool shortBell;
    Mesh seated;
    Vector3 floorNormal;
    float floorOffset;
    int floorFrame=-1;

    internal ChibiMaidSkirt(AmadeusCompanion c,SkinnedMeshRenderer skin){
        owner=c;Skin=skin;Source=skin.sharedMesh;
        var rig=c.Vrm.Humanoid;
        hips=rig.GetBoneTransform(HumanBodyBones.Hips);head=rig.GetBoneTransform(HumanBodyBones.Head);
        left=rig.GetBoneTransform(HumanBodyBones.LeftUpperLeg);right=rig.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        kneeL=rig.GetBoneTransform(HumanBodyBones.LeftLowerLeg);kneeR=rig.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        footL=rig.GetBoneTransform(HumanBodyBones.LeftFoot);footR=rig.GetBoneTransform(HumanBodyBones.RightFoot);
        bones=skin.bones;bind=Source.bindposes;pose=new Matrix4x4[bones.Length];pelvis=Array.IndexOf(bones,hips);
        rest=Source.vertices;weights=Source.boneWeights;vertices=new Vector3[rest.Length];
        along=new float[rest.Length];side=new float[rest.Length];front=new float[rest.Length];pleat=new float[rest.Length];
        int leftIndex=Array.IndexOf(bones,left),rightIndex=Array.IndexOf(bones,right);
        if(pelvis<0 || leftIndex<0 || rightIndex<0){pelvis=-1;return;}
        var bindLeft=bind[leftIndex].inverse.MultiplyPoint3x4(Vector3.zero);
        var bindRight=bind[rightIndex].inverse.MultiplyPoint3x4(Vector3.zero);
        var across=(bindLeft-bindRight).normalized;
        var facing=Vector3.Cross(Vector3.up,across).normalized;
        int dress=Array.FindIndex(skin.sharedMaterials,m=>m && m.name.StartsWith("Wool crepe"));
        if(dress>=0){
            float bottom=1e10f;
            foreach(int i in Source.GetTriangles(dress)){
                if(rest[i].y>.75f)highWaist=true;
                bottom=Mathf.Min(bottom,rest[i].y);
            }
            shortBell=highWaist && bottom>.35f;
        }
        float length=shortBell?.398f:highWaist?.495f:.338f;
        float waist=highWaist?.817f:.675f;
        for(int i=0;i<rest.Length;i++){
            // Same bell profile as the standing draft in Pattern.skirt.
            // Preserve deviations from that profile so the posed apron and
            // gathered petticoat keep their folds and stay registered.
            var p=rest[i];float t=(waist-p.y)/length;
            float s=Mathf.Pow(Mathf.Sin(Mathf.Clamp01(t)*1.5707963f),highWaist?1.20f:1.48f);
            float lip=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.78f,1f,t));
            float rx=shortBell?.187f+.217f*s-.011f*lip:highWaist?.187f+.277f*s-.013f*lip:.184f+.218f*s;
            float rz=shortBell?.147f+.153f*s-.010f*lip:highWaist?.147f+.170f*s-.011f*lip:.142f+.139f*s;
            var polar=new Vector2(Vector3.Dot(p,across)/rx,Vector3.Dot(p,facing)/rz);
            float radius=Mathf.Max(.01f,polar.magnitude);
            along[i]=t;side[i]=polar.x/radius;front[i]=polar.y/radius;pleat[i]=radius;
        }
    }
    internal void SeatFloor(Camera camera,Vector3 hipsPosition,float row){
        var at=camera.WorldToScreenPoint(hipsPosition);at.y=row;
        var ray=camera.ScreenPointToRay(at);
        floorNormal=Vector3.Cross(ray.direction,camera.transform.right).normalized;
        floorOffset=Vector3.Dot(floorNormal,camera.ScreenToWorldPoint(at));floorFrame=Time.frameCount;
    }
    Vector3 Authored(int i){
        var w=weights[i];var p=rest[i];
        var point=pose[w.boneIndex0].MultiplyPoint3x4(p)*w.weight0;
        if(w.weight1>0f)point+=pose[w.boneIndex1].MultiplyPoint3x4(p)*w.weight1;
        if(w.weight2>0f)point+=pose[w.boneIndex2].MultiplyPoint3x4(p)*w.weight2;
        if(w.weight3>0f)point+=pose[w.boneIndex3].MultiplyPoint3x4(p)*w.weight3;
        return point;
    }

    // A raised knee supports the cloth along the thigh and upper shin. Work in
    // the direction the leg actually lifts, including a sideways mouse drag.
    struct RaisedLeg {
        public Vector3 direction;
        public float amount;
        Vector3 lateral,up,thigh,knee,shin;

        Vector3 Project(Vector3 p){return new Vector3(Vector3.Dot(p,lateral),Vector3.Dot(p,up),Vector3.Dot(p,direction));}
        public RaisedLeg(Transform hip,Transform lower,Transform foot,Vector3 center,Vector3 vertical,float scale){
            this=new RaisedLeg();
            var upper=lower.position-hip.position;
            amount=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.14f,.53f,1f+Vector3.Dot(upper.normalized,vertical)));
            if(amount<=0f || !foot){amount=0f;return;}
            direction=(upper-vertical*Vector3.Dot(upper,vertical)).normalized;
            if(direction.sqrMagnitude<.5f){amount=0f;return;}
            up=vertical;lateral=Vector3.Cross(vertical,direction);
            thigh=Project((hip.position-center)/scale);
            knee=Project((lower.position-center)/scale);
            shin=Project((Vector3.Lerp(lower.position,foot.position,.73f)-center)/scale);
        }
        static float Clearance(Vector3 fabric,Vector3 a,Vector3 b,float layer){
            var segment=b-a;
            float t=Mathf.Clamp01(((fabric.x-a.x)*segment.x+(fabric.y-a.y)*segment.y)/
                                  Mathf.Max(.000001f,segment.x*segment.x+segment.y*segment.y));
            var joint=a+segment*t;
            float x=fabric.x-joint.x,y=fabric.y-joint.y,r2=x*x+y*y;
            if(r2>=.0324f)return 0f;
            // Taper outside the stocking's measured 7–9 cm section to spread
            // the load into the adjacent pleats. Keep the lining behind them.
            float taper=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.0090f,.0324f,r2));
            float target=joint.z+.110f-.036f*Mathf.Clamp01(r2/.010f)+layer;
            return Mathf.Max(0f,target-fabric.z)*taper;
        }
        public Vector3 Drape(Vector3 point,Vector3 radial,float layer){
            float facing=Vector3.Dot(radial,direction);
            if(amount<=0f || facing<=.06f)return Vector3.zero;
            var p=Project(point);
            float offset=Mathf.Max(Clearance(p,thigh,knee,layer),Clearance(p,knee,shin,layer));
            float wrap=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.06f,.48f,facing));
            return direction*(offset*wrap*amount);
        }
    }
    internal void Step(){
        var state=owner.Actor.GetCurrentAnimatorStateInfo(0);
        bool native=(state.IsName("Base Layer.Sitting") || state.IsName("Base Layer.WindowSit")) &&
            (owner.Actor.GetBool("isWindowSit") || owner.Actor.GetBool("isSitting"));
        float typing=owner.Reactions==null ? 0f : owner.Reactions.SeatBlend;
        var up=owner.Actor.transform.up;
        if(pelvis<0 || !head || owner.Actor.GetBool("isDragging") ||
           Vector3.Dot((head.position-hips.position).normalized,up)<.67f){Reset();return;}
        var center=(left.position+right.position)*.5f;
        float scale=(Vector3.Distance(left.position,kneeL.position)+Vector3.Distance(right.position,kneeR.position))/.44f;
        if(scale<.0001f){Reset();return;}
        bool standing=!native && typing<=.01f;
        var liftL=new RaisedLeg();var liftR=new RaisedLeg();
        if(standing){
            liftL=new RaisedLeg(left,kneeL,footL,center,up,scale);
            liftR=new RaisedLeg(right,kneeR,footR,center,up,scale);
            if(liftL.amount<=0f && liftR.amount<=0f){Reset();return;}
        }
        if(!seated){
            seated=UnityEngine.Object.Instantiate(Source);seated.name=Source.name;
            var rigid=new BoneWeight[rest.Length];
            for(int i=0;i<rigid.Length;i++)rigid[i]=new BoneWeight{boneIndex0=pelvis,weight0=1f};
            seated.boneWeights=rigid;
        }
        for(int i=0;i<bones.Length;i++)if(bones[i])pose[i]=bones[i].localToWorldMatrix*bind[i];
        var inverse=pose[pelvis].inverse;
        var axis=left.position-right.position;axis=(axis-up*Vector3.Dot(axis,up)).normalized;
        var forward=Vector3.Cross(up,axis).normalized;
        if(standing){
            for(int i=0;i<vertices.Length;i++){
                var sewn=Authored(i);
                if(along[i]>.1f){
                    var radial=axis*side[i]+forward*front[i];
                    float layer=Mathf.Clamp((pleat[i]-1f)*.17f,-.060f,.027f);
                    var point=(sewn-center)/scale;
                    var a=liftL.Drape(point,radial,layer);var b=liftR.Drape(point,radial,layer);
                    sewn+=(a.sqrMagnitude>b.sqrMagnitude?a:b)*scale;
                }
                vertices[i]=inverse.MultiplyPoint3x4(sewn);
            }
            UpdateMesh();return;
        }
        var l=(kneeL.position-center)/scale;var r=(kneeR.position-center)/scale;
        float lx=Vector3.Dot(l,axis),rx=Vector3.Dot(r,axis);
        float radius=Mathf.Max(shortBell?.380f:highWaist?.431f:.382f,Mathf.Max(Mathf.Abs(lx),Mathf.Abs(rx))+.105f);
        float depth=Mathf.Max(shortBell?.284f:highWaist?.304f:.284f,Mathf.Max(KneeDepth(l,lx,radius,forward),KneeDepth(r,rx,radius,forward)));
        float leftHeight=Vector3.Dot(l,up),rightHeight=Vector3.Dot(r,up);
        float top=Mathf.Max(leftHeight,rightHeight)+.103f;
        float highX=leftHeight>=rightHeight ? lx : rx,lowX=leftHeight>=rightHeight ? rx : lx;
        float slope=lowX>=highX ? 1f : -1f;
        float drop=Mathf.Min(.056f,Mathf.Abs(leftHeight-rightHeight))*
            Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.025f,.14f,Mathf.Abs(highX-lowX)));
        bool grounded=floorFrame==Time.frameCount;
        for(int i=0;i<vertices.Length;i++){
            var sewn=Authored(i);float t=along[i];
            if(t>.045f){
                float u=Mathf.Clamp01(t),span=Mathf.SmoothStep(0f,1f,Mathf.Clamp01(u/.83f));
                float fx=side[i],fz=front[i],fold=pleat[i];
                float width=Mathf.Lerp(.184f,radius,span);
                float reach=Mathf.Lerp(.142f,fz>0f?depth:.264f,span);
                float turn=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.61f,1.12f,t));
                float supported=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(-.22f,.65f,fz));
                // Bridge the higher kneecap, then let the cloth relax toward
                // the lower knee. Coincident or level knees give a level lap.
                float towardLow=(fx*width-highX)*slope;
                float drapedTop=top-drop*Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.072f,.24f,towardLow));
                float rise=highWaist?.276f:.145f;
                float frontY=Mathf.Lerp(rise,drapedTop,Mathf.Clamp01(u/.63f))-(shortBell?.100f:.143f)*turn;
                float height=Mathf.Lerp(rise-(rise+(shortBell?.073f:.135f))*t,frontY,supported);
                var shell=center+(axis*(fx*width*fold)+forward*(fz*reach*fold)+up*height)*scale;
                float blend=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.045f,.47f,t))*(native?1f:typing);
                sewn=Vector3.Lerp(sewn,shell,blend);
            }
            if(grounded){
                float below=floorOffset-Vector3.Dot(floorNormal,sewn);
                if(below>0f)sewn+=floorNormal*below;
            }
            vertices[i]=inverse.MultiplyPoint3x4(sewn);
        }
        UpdateMesh();
    }
    void UpdateMesh(){seated.vertices=vertices;seated.RecalculateNormals();seated.RecalculateBounds();Skin.sharedMesh=seated;}
    static float KneeDepth(Vector3 knee,float x,float width,Vector3 forward){
        // The rim is elliptical; give the outside of each knee room as well.
        float relative=Mathf.Clamp(Mathf.Abs(x)/width,0f,.85f);
        return (Vector3.Dot(knee,forward)+.107f)/Mathf.Sqrt(1f-relative*relative);
    }
    internal void Reset(){if(seated && Skin.sharedMesh==seated)Skin.sharedMesh=Source;}
    internal void Dispose(){Reset();if(seated)UnityEngine.Object.Destroy(seated);}
}
