using System.Collections.Generic;
using UnityEngine;

// A short-lived pose on the normalized VRM skeleton, before UniVRM copies
// it to the skin. Native sitting, docking and locomotion remain in charge
// of the animator, including when this action is interrupted.
internal sealed class ChibiLaptopPose
{
    // Native window-sitting clips include crossed legs, a tilted pelvis and
    // fully reclining poses. Reuse her authored relaxed skeleton as the base
    // of the typing pose while keeping the animation's seat position.
    sealed class SeatedJoint {
        internal Transform bone;
        internal Vector3 restPosition;
        internal Quaternion restRotation;
        Vector3 previousPosition,appliedPosition;
        Quaternion previousRotation,appliedRotation;
        bool set;

        internal void BlendToRest(float blend,bool preservePosition){
            previousPosition=bone.localPosition;previousRotation=bone.localRotation;
            if(!preservePosition)bone.localPosition=Vector3.Lerp(previousPosition,restPosition,blend);
            bone.localRotation=Quaternion.Slerp(previousRotation,restRotation,blend);
            appliedPosition=bone.localPosition;appliedRotation=bone.localRotation;set=true;
        }
        internal void Restore(){
            if(!set)return;
            if((bone.localPosition-appliedPosition).sqrMagnitude<1e-10f)bone.localPosition=previousPosition;
            if(Same(bone.localRotation,appliedRotation))bone.localRotation=previousRotation;
            set=false;
        }
    }
    internal sealed class Leg
    {
        internal readonly Transform thigh,shin,foot;
        Quaternion thighBase,shinBase,footBase,thighWrite,shinWrite,footWrite;
        bool posed;
        internal Leg(Animator actor,bool left){
            thigh=actor.GetBoneTransform(left?HumanBodyBones.LeftUpperLeg:HumanBodyBones.RightUpperLeg);
            shin=actor.GetBoneTransform(left?HumanBodyBones.LeftLowerLeg:HumanBodyBones.RightLowerLeg);
            foot=actor.GetBoneTransform(left?HumanBodyBones.LeftFoot:HumanBodyBones.RightFoot);
        }
        internal float ThighLength {get{return Vector3.Distance(thigh.position,shin.position);}}
        internal float CalfLength {get{return Vector3.Distance(shin.position,foot.position);}}
        internal void Restore(){
            if(!posed)return;
            if(Same(thigh.localRotation,thighWrite))thigh.localRotation=thighBase;
            if(Same(shin.localRotation,shinWrite))shin.localRotation=shinBase;
            if(Same(foot.localRotation,footWrite))foot.localRotation=footBase;
            posed=false;
        }
        internal void Apply(Vector3 femur,Vector3 tibia,float w){
            thighBase=thigh.localRotation;shinBase=shin.localRotation;footBase=foot.localRotation;
            var relaxedFoot=foot.rotation;
            thigh.rotation=Quaternion.FromToRotation(shin.position-thigh.position,femur)*thigh.rotation;
            shin.rotation=Quaternion.FromToRotation(foot.position-shin.position,tibia)*shin.rotation;
            // Save the fully solved ankle in the rotated parent frame. Blend
            // each local joint only once, or a half-sit over-bends the knee.
            foot.rotation=relaxedFoot;
            var thighTarget=thigh.localRotation;var shinTarget=shin.localRotation;var footTarget=foot.localRotation;
            thigh.localRotation=Quaternion.Slerp(thighBase,thighTarget,w);
            shin.localRotation=Quaternion.Slerp(shinBase,shinTarget,w);
            foot.localRotation=Quaternion.Slerp(footBase,footTarget,w);
            thighWrite=thigh.localRotation;shinWrite=shin.localRotation;footWrite=foot.localRotation;posed=true;
        }
    }
    readonly Animator actor;
    readonly Leg left,right;
    readonly Transform hips;
    readonly List<SeatedJoint> windowJoints=new List<SeatedJoint>();
    readonly Vector3 authoredLeft;
    Vector3 plantedLocal,leftAxisLocal,hipsBase,hipsWrite;
    Quaternion hipsBaseRotation,hipsWriteRotation;
    bool started,posed,usesWindowSeat;
    float soleDepth;

    internal float Blend {get;private set;}
    internal bool AlreadySeated {get;private set;}
    internal Vector3 Pivot {get;private set;}
    internal Vector3 Floor {get;private set;}
    internal Quaternion Rotation {get;private set;}

    internal ChibiLaptopPose(Animator actor){
        this.actor=actor;hips=actor.GetBoneTransform(HumanBodyBones.Hips);
        left=new Leg(actor,true);right=new Leg(actor,false);
        var quiet=actor.GetComponent<QuietArrival>();
        if(quiet){
            authoredLeft=quiet.AuthoredLeft;
            quiet.VisitRelaxedPose((bone,p,q)=>windowJoints.Add(new SeatedJoint{bone=bone,restPosition=p,restRotation=q}));
        }
    }
    static bool Same(Quaternion a,Quaternion b){return Mathf.Abs(Quaternion.Dot(a,b))>.999999f;}
    internal void Restore(){
        left.Restore();right.Restore();
        if(!posed)return;
        if((hips.localPosition-hipsWrite).sqrMagnitude<1e-10f)hips.localPosition=hipsBase;
        if(Same(hips.localRotation,hipsWriteRotation))hips.localRotation=hipsBaseRotation;
        foreach(var joint in windowJoints)joint.Restore();
        posed=false;
    }
    internal void End(){Restore();started=false;Blend=0f;AlreadySeated=false;}
    static bool NativeSeat(AnimatorStateInfo s){return s.IsName("Base Layer.Sitting") || s.IsName("Base Layer.WindowSit");}
    internal void Apply(float age,float footroom){
        if(!hips || !left.thigh || !left.shin || !left.foot || !right.thigh || !right.shin || !right.foot)return;
        var actorRoot=actor.transform;
        var up=actorRoot.up;
        if(!started){
            started=true;
            var next=actor.IsInTransition(0) && NativeSeat(actor.GetNextAnimatorStateInfo(0));
            AlreadySeated=actor.GetBool("isSitting") || actor.GetBool("isWindowSit") || NativeSeat(actor.GetCurrentAnimatorStateInfo(0)) || next;
            usesWindowSeat=actor.GetBool("isWindowSit") || actor.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.WindowSit") ||
                (actor.IsInTransition(0) && actor.GetNextAnimatorStateInfo(0).IsName("Base Layer.WindowSit"));
            plantedLocal=actorRoot.InverseTransformPoint((left.foot.position+right.foot.position)*.5f);
            leftAxisLocal=usesWindowSeat && authoredLeft.sqrMagnitude>.5f ? authoredLeft :
                actorRoot.InverseTransformDirection(left.thigh.position-right.thigh.position).normalized;
            var shadow=actor.GetComponent<ChibiContactShadow>();
            float sole;
            float length=(left.CalfLength+right.CalfLength)*.5f;
            soleDepth=.43f;
            if(shadow && shadow.TrySolePlane(up,out sole) && length>.00001f)
                soleDepth=Mathf.Clamp((Vector3.Dot(up,actorRoot.TransformPoint(plantedLocal))-sole)/length,.18f,.64f);
        }
        Blend=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.16f,1.03f,age))*
              (1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(7.19f,7.93f,age)));
        if(usesWindowSeat && Blend>0f)foreach(var joint in windowJoints)joint.BlendToRest(Blend,joint.bone==hips);
        var planted=actorRoot.TransformPoint(plantedLocal);
        var across=actorRoot.TransformDirection(leftAxisLocal);
        across=(across-up*Vector3.Dot(across,up)).normalized;
        var yaw=Quaternion.AngleAxis(AlreadySeated?8f:25f,up);
        var leftAxis=yaw*across;
        var forward=Vector3.Cross(up,leftAxis).normalized;
        Rotation=Quaternion.LookRotation(forward,up);
        float calf=(left.CalfLength+right.CalfLength)*.5f;
        float thigh=(left.ThighLength+right.ThighLength)*.5f;
        Floor=planted-up*(calf*soleDepth);
        // A small divergence prevents the knees touching under the computer.
        // At a narrow screen edge lift the knees a little so the notebook
        // rests on both thighs and the shins can still hang comfortably.
        float kneeRise=AlreadySeated && footroom>=0f ? Mathf.Clamp(1.06f-footroom/Mathf.Max(.0001f,calf),0f,.41f) : 0f;
        var femur=forward+up*(kneeRise-.09f);
        var leftFemur=(femur+leftAxis*.11f).normalized;
        var rightFemur=(femur-leftAxis*.11f).normalized;
        var tibia=(-up+forward*.095f).normalized;
        var hipsCenter=(left.thigh.position+right.thigh.position)*.5f;
        Pivot=AlreadySeated?hipsCenter:planted-(leftFemur+rightFemur)*(.5f*thigh)-tibia*calf;
        if(Blend<=0f)return;
        hipsBase=hips.localPosition;hipsBaseRotation=hips.localRotation;
        hips.rotation=Quaternion.Slerp(Quaternion.identity,yaw,Blend)*hips.rotation;
        left.Apply(leftFemur,tibia,Blend);right.Apply(rightFemur,tibia,Blend);
        if(!AlreadySeated){
            // Lower/move the pelvis backwards exactly as the two feet bend.
            // The anchor lives on the avatar, so resizing or moving the pet
            // behaves the same as dragging a normally posed character.
            var ankles=(left.foot.position+right.foot.position)*.5f;
            hips.position+=(planted-ankles)*Mathf.Clamp01(Blend*8f);
        }
        hipsWrite=hips.localPosition;hipsWriteRotation=hips.localRotation;posed=true;
    }
}
