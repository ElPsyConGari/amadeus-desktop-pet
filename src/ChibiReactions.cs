using UnityEngine;

internal enum ChibiReactionKind { None, Think, Flustered, Drink, Type, Smile, Tsundere, Surprised, Cute, Wave, Nod, Shy, Puzzled,
    Huffy, Glower, SideEye, Unimpressed, MaidFlustered, Doze, FoldArms, ThumbsUp, CheckCuff, TraceFormula, LoosenShoulders, SketchNotes }

// A temporary layer over the current humanoid pose. The gaze and eyelids are
// handed to the companion's existing compositor so touch and natural blinks
// continue to use the authored lid correction.
internal sealed class ChibiReactions
{
    internal sealed class Arm
    {
        internal readonly Transform shoulder, elbow, hand;
        Quaternion upperBase, lowerBase, lastUpper, lastLower;
        bool written;

        internal Arm(Animator actor,bool left) : this(
            actor.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm),
            actor.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm),
            actor.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand)) {}

        internal Arm(Transform upper,Transform lower,Transform wrist)
        {
            shoulder=upper;elbow=lower;hand=wrist;
        }

        internal void Restore()
        {
            if(!written)return;
            if(Mathf.Abs(Quaternion.Dot(shoulder.localRotation,lastUpper))>.999999f)shoulder.localRotation=upperBase;
            if(Mathf.Abs(Quaternion.Dot(elbow.localRotation,lastLower))>.999999f)elbow.localRotation=lowerBase;
            written=false;
        }

        internal void Reach(Vector3 goal,Vector3 elbowGuide,float amount)
        {
            if(amount<.001f || !shoulder || !elbow || !hand)return;
            var first=elbow.position-shoulder.position;
            var second=hand.position-elbow.position;
            float a=first.magnitude,b=second.magnitude;
            var delta=goal-shoulder.position;
            if(Mathf.Min(a,b)<.00001f || delta.sqrMagnitude<1e-9f)return;
            var direction=delta.normalized;
            float d=Mathf.Clamp(delta.magnitude,Mathf.Max(Mathf.Abs(a-b)+.00001f,(a+b)*.39f),(a+b)*.985f);
            var bend=elbowGuide-direction*Vector3.Dot(elbowGuide,direction);
            if(bend.sqrMagnitude<.0001f)bend=first-direction*Vector3.Dot(first,direction);
            if(bend.sqrMagnitude<1e-9f)return;
            float along=(a*a-b*b+d*d)/(2*d);
            var joint=direction*along+bend.normalized*Mathf.Sqrt(Mathf.Max(0f,a*a-along*along));
            upperBase=shoulder.localRotation;
            lowerBase=elbow.localRotation;
            shoulder.rotation=Quaternion.FromToRotation(first,joint)*shoulder.rotation;
            elbow.rotation=Quaternion.FromToRotation(hand.position-elbow.position,direction*d-joint)*elbow.rotation;
            var lowerSolved=elbow.localRotation;
            shoulder.localRotation=Quaternion.Slerp(upperBase,shoulder.localRotation,amount);
            elbow.localRotation=Quaternion.Slerp(lowerBase,lowerSolved,amount);
            lastUpper=shoulder.localRotation;lastLower=elbow.localRotation;written=true;
        }
    }

    readonly AmadeusCompanion owner;
    readonly Arm left,right;
    readonly ChibiLaptopPose laptop;
    readonly ChibiTypingAttention workLook=new ChibiTypingAttention();
    internal readonly ChibiStudy Study=new ChibiStudy();
    internal float WorkEyeAttention {get{return workLook.Eyes;}}
    internal float WorkHeadAttention {get{return workLook.Head;}}
    readonly ChibiWindowPerch perch;
    internal float PerchBlend {get{return perch.Blend;}}
    readonly Transform hips,neck,upperChest;
    Quaternion chestBase,chestLast;
    bool chestWritten;
    ChibiReactionKind manual;
    internal bool IdleGesture {get;private set;}
    internal bool HasChosenReaction {get{return manual!=ChibiReactionKind.None && !IdleGesture;}}
    float idleFadeAt=-1f;
    readonly MaidAttention maidAttention=new MaidAttention();
    bool outfitReaction;
    float began;
    float turnSide=-1f;
    internal ChibiReactionKind Kind {get;private set;}
    internal ChibiReactionKind ActivityFace {get;private set;}
    internal float ActivityFaceStrength {get;private set;}
    internal float MaidProtestMark {get;private set;}
    internal float Strength,HeadYaw,HeadPitch,HeadRoll,EyeYaw,EyePitch,LidLeft,LidRight,Happy,Mouth,Blush,Sip,ThumbPose;
    internal bool Active {get{return Kind!=ChibiReactionKind.None;}}
    internal float SeatBlend {get{return laptop.Blend;}}
    internal bool AlreadySeated {get{return laptop.AlreadySeated;}}
    internal Vector3 SeatPivot {get{return laptop.Pivot;}}
    internal Vector3 SeatFloor {get{return laptop.Floor;}}
    internal Quaternion SeatRotation {get{return laptop.Rotation;}}

    internal ChibiReactions(AmadeusCompanion companion)
    {
        owner=companion;
        left=new Arm(owner.Actor,true);right=new Arm(owner.Actor,false);
        laptop=new ChibiLaptopPose(owner.Actor);
        perch=new ChibiWindowPerch(owner,left,right);
        hips=owner.Actor.GetBoneTransform(HumanBodyBones.Hips);
        neck=owner.Actor.GetBoneTransform(HumanBodyBones.Neck);
        upperChest=owner.Actor.GetBoneTransform(HumanBodyBones.UpperChest);
    }

    internal void Play(ChibiReactionKind which,int awayFromScreenSide=0)
    {
        IdleGesture=false;idleFadeAt=-1f;
        if(which==ChibiReactionKind.None){
            manual=ChibiReactionKind.None;
            outfitReaction=false;
            maidAttention.Dismiss(Time.unscaledTime);
            return;
        }
        if(which==ChibiReactionKind.Drink || which==ChibiReactionKind.Type)return;
        if(owner.Wardrobe)owner.Wardrobe.StopProp();
        outfitReaction=false;
        manual=which;
        // Let the pinched eye finish opening and the cheek spring release
        // before she turns away. A menu-triggered performance starts at once.
        began=Time.unscaledTime+(awayFromScreenSide==0 ? 0f : .20f);
        turnSide=awayFromScreenSide==0 ? -1f : -Mathf.Sign(awayFromScreenSide);
    }

    internal void PlayIdle(ChibiReactionKind which){
        Play(which);IdleGesture=true;
    }
    internal void FadeIdle(float now){
        if(IdleGesture && idleFadeAt<0f)idleFadeAt=now;
    }

    // A dress change is explicit. A lingering pointer gets one response per
    // visit, with a cooldown between visits. Neither queues an interrupted act.
    internal sealed class MaidAttention
    {
        float changedUntil=-1f,nearSince=-1f,nextVisit;
        bool answered;

        internal void Dismiss(float now){
            changedUntil=nearSince=-1f;answered=true;nextVisit=now+22f;
        }

        internal void OutfitChanged(float now,bool react)
        {
            changedUntil=react ? now+1.2f : -1f;
            nearSince=-1f;answered=false;nextVisit=now;
        }

        internal ChibiReactionKind TryStart(float now,bool free,bool nearFace)
        {
            if(!nearFace){nearSince=-1f;answered=false;}
            if(!free){nearSince=-1f;return ChibiReactionKind.None;}
            if(now<=changedUntil){
                changedUntil=-1f;answered=true;nextVisit=now+22f;
                return ChibiReactionKind.MaidFlustered;
            }
            if(!nearFace || answered || now<nextVisit)return ChibiReactionKind.None;
            if(nearSince<0f)nearSince=now;
            if(now-nearSince<2.2f)return ChibiReactionKind.None;
            answered=true;nextVisit=now+22f;return ChibiReactionKind.Shy;
        }
    }

    internal void OutfitChanged(bool maid)
    {
        if(maid || outfitReaction){manual=ChibiReactionKind.None;outfitReaction=false;IdleGesture=false;}
        maidAttention.OutfitChanged(Time.unscaledTime,maid);
    }

    internal void RestorePose(){
        left.Restore();right.Restore();laptop.Restore();perch.Restore();
        if(chestWritten && upperChest && Mathf.Abs(Quaternion.Dot(upperChest.localRotation,chestLast))>.999999f)
            upperChest.localRotation=chestBase;
        chestWritten=false;
    }

    static float Ramp(float age,float a,float b)
    {
        return Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(a,b,age));
    }
    static float Phrase(float age,float enter,float full,float leave,float end)
    {
        return Ramp(age,enter,full)*(1f-Ramp(age,leave,end));
    }

    void SetActivityFace(ChibiReactionKind face,float amount)
    {
        ActivityFaceStrength=Strength*amount;
        ActivityFace=ActivityFaceStrength>0f ? face : ChibiReactionKind.None;
    }

    internal void Step(float now,bool available,Vector2 cursor,GazeTarget workGaze,bool maidAvailable,bool nearFace)
    {
        Kind=ChibiReactionKind.None;
        ActivityFace=ChibiReactionKind.None;
        ActivityFaceStrength=MaidProtestMark=0f;
        Strength=HeadYaw=HeadPitch=HeadRoll=EyeYaw=EyePitch=LidLeft=LidRight=Happy=Mouth=Blush=Sip=ThumbPose=0f;
        var props=owner.Wardrobe;
        int item=props ? props.ActiveProp : -1;
        bool canReact=maidAvailable && available && item<0 && props && props.WearsMaid;
        if(outfitReaction && !canReact){manual=ChibiReactionKind.None;outfitReaction=false;}
        if(props && props.WearsMaid){
            var response=maidAttention.TryStart(now,canReact && manual==ChibiReactionKind.None,nearFace);
            if(response!=ChibiReactionKind.None){
                manual=response;outfitReaction=true;began=now;
                turnSide=cursor.x>owner.Eyes.x ? -1f : 1f;
            }
        }
        perch.Step(now,available,manual!=ChibiReactionKind.None,item);
        if(item!=3 || !available){laptop.End();workLook.Reset();}
        if(!available){
            manual=ChibiReactionKind.None;IdleGesture=false;
            if(item==2 || item==3)props.StopProp();
            return;
        }
        if(item==2 || item==3){manual=ChibiReactionKind.None;IdleGesture=false;}
        var choice=item==2 ? ChibiReactionKind.Drink : item==3 ? ChibiReactionKind.Type : manual;
        if(choice==ChibiReactionKind.None || !left.shoulder || !right.shoulder || !hips || !neck)return;
        float age=item>=2 ? props.PropAge : now-began;
        float duration=choice==ChibiReactionKind.Doze ? 5.60f : choice==ChibiReactionKind.FoldArms ? 4.20f :
                       choice==ChibiReactionKind.ThumbsUp ? 3.0f : choice==ChibiReactionKind.Wave ? 2.0f : choice==ChibiReactionKind.Nod ? 2.05f :
                       choice==ChibiReactionKind.Type ? 8f : choice==ChibiReactionKind.Drink ? 4.8f :
                       choice==ChibiReactionKind.TraceFormula || choice==ChibiReactionKind.SketchNotes ? 7.8f :
                       choice==ChibiReactionKind.Think ? 3.8f : choice==ChibiReactionKind.Flustered ? 2.65f : 3.35f;
        if(age<0f)return;
        if(age>=duration || (IdleGesture && idleFadeAt>=0f && now>=idleFadeAt+.30f)){
            manual=ChibiReactionKind.None;outfitReaction=false;IdleGesture=false;laptop.End();return;
        }
        Kind=choice;
        Strength=Phrase(age,0f,.40f,duration-.65f,duration);
        if(IdleGesture && idleFadeAt>=0f)Strength*=1f-Ramp(now,idleFadeAt,idleFadeAt+.30f);
        if(choice==ChibiReactionKind.Type){
            workLook.Step(now,age,cursor,workGaze,owner.Height);
            props.PauseNotebook(workLook.Head>.05f);
            laptop.Apply(age,owner.SeatFootroom);
        }
        var up=(neck.position-hips.position).normalized;
        var shoulderLine=left.shoulder.position-right.shoulder.position;
        var across=(shoulderLine-up*Vector3.Dot(shoulderLine,up)).normalized;
        var forward=Vector3.Cross(up,across).normalized;
        if(Vector3.Dot(forward,owner.Actor.transform.forward)<0f)forward=-forward;
        var rightElbow=-across*.85f-up*.70f-forward*.22f;
        var leftElbow=across*.85f-up*.70f-forward*.22f;
        float span=Vector3.Distance(left.shoulder.position,right.shoulder.position);
        switch(choice){
            case ChibiReactionKind.CheckCuff:
                float inspect=Phrase(age,.08f,.79f,2.18f,3.06f);
                float smoothCuff=Phrase(age,.72f,1.20f,1.43f,1.72f)+.65f*Phrase(age,1.75f,2.01f,2.14f,2.48f);
                var cuff=(neck.position+hips.position)*.5f + span*(across*.19f+forward*.68f);
                left.Reach(cuff,leftElbow,inspect*Strength);
                right.Reach(cuff+span*(-across*(.23f+.10f*smoothCuff)+up*.07f+forward*.12f),rightElbow,inspect*Strength);
                EyePitch=-11f*inspect;HeadPitch=-6f*inspect;HeadYaw=3f*inspect;
                break;
            case ChibiReactionKind.TraceFormula:
            case ChibiReactionKind.SketchNotes:
                float pause,penX;
                Study.Draw(owner,choice==ChibiReactionKind.TraceFormula,age,Strength,left,right,across,up,forward,rightElbow,leftElbow,out pause,out penX);
                EyeYaw=Mathf.Lerp(-9,4,penX)*(1-pause);EyePitch=Mathf.Lerp(-12,2,pause);
                HeadPitch=Mathf.Lerp(-7,2,pause);HeadYaw=EyeYaw*.45f;HeadRoll=-2;
                break;
            case ChibiReactionKind.LoosenShoulders:
                float spread=Phrase(age,.12f,.94f,1.82f,2.92f);
                left.Reach(left.shoulder.position+span*(across*.75f-up*.41f+forward*.30f),leftElbow,spread*Strength);
                right.Reach(right.shoulder.position+span*(-across*.75f-up*.44f+forward*.26f),rightElbow,spread*Strength);
                HeadPitch=4f*spread;HeadRoll=2.6f*spread;LidLeft=LidRight=.41f*spread;
                break;
            case ChibiReactionKind.Wave:
                SetActivityFace(ChibiReactionKind.Smile,.67f*Phrase(age,.30f,.64f,1.12f,1.60f));
                if(right.elbow && right.hand){
                    // Keep the elbow on the same side while the forearm waves twice.
                    float sway=Mathf.Sin((age-.38f)*10.5f);
                    var upper=(-across*.84f+up*.12f+forward*.48f).normalized;
                    var lower=(across*(.22f+.28f*sway)+up*.94f+forward*.27f).normalized;
                    float armLength=Vector3.Distance(right.shoulder.position,right.elbow.position);
                    float forearmLength=Vector3.Distance(right.elbow.position,right.hand.position);
                    right.Reach(right.shoulder.position+upper*armLength+lower*forearmLength,upper,Strength);
                }
                break;
            case ChibiReactionKind.Nod:
                float dip=Phrase(age,.10f,.43f,.54f,.86f);
                float afterbeat=Phrase(age,.91f,1.20f,1.26f,1.58f);
                HeadPitch=-13f*dip-8f*afterbeat;
                LidLeft=LidRight=.18f*dip+.10f*afterbeat;
                break;
            case ChibiReactionKind.Doze:
                // The first nod catches her by surprise. She drifts more deeply on the second.
                float drowsy=Phrase(age,.18f,1.16f,3.95f,4.32f);
                float firstNod=Phrase(age,.30f,1.18f,1.29f,1.72f);
                float deepNod=Phrase(age,1.77f,2.66f,3.94f,4.40f);
                float catchHead=Phrase(age,3.96f,4.32f,4.44f,4.84f);
                LidLeft=LidRight=drowsy;
                HeadPitch=-4f*drowsy-5f*firstNod-8f*deepNod+3.5f*catchHead;
                HeadRoll=-2.6f*drowsy-2.5f*deepNod;
                EyePitch=-6f*drowsy;
                if(upperChest){
                    chestBase=upperChest.localRotation;
                    float settle=Strength*(1.4f*drowsy+2.4f*deepNod);
                    upperChest.rotation=Quaternion.AngleAxis(settle,Vector3.Cross(up,forward))*upperChest.rotation;
                    chestLast=upperChest.localRotation;chestWritten=true;
                }
                break;
            case ChibiReactionKind.FoldArms:
                // Bring the elbows forward first. The lower sleeve settles before
                // the upper sleeve crosses it; the reverse path opens the arms.
                var collar=(left.shoulder.position+right.shoulder.position)*.5f;
                float lowerFold=Phrase(age,.18f,.86f,3.38f,3.99f);
                float upperFold=Phrase(age,.42f,1.13f,3.10f,3.72f);
                var lowGoal=collar+span*(across*Mathf.Lerp(.50f,-.24f,lowerFold)
                    -up*Mathf.Lerp(.74f,.66f,lowerFold)+forward*Mathf.Lerp(.47f,.57f,lowerFold));
                var highGoal=collar+span*(across*Mathf.Lerp(-.52f,.21f,upperFold)
                    -up*Mathf.Lerp(.68f,.30f,upperFold)+forward*Mathf.Lerp(.55f,.75f,upperFold));
                left.Reach(lowGoal,across*.88f-up*.88f+forward*.60f,Strength);
                right.Reach(highGoal,-across*.92f-up*.72f+forward*.76f,Strength);
                HeadPitch=2.4f*upperFold;
                HeadYaw=-4.0f*upperFold;EyeYaw=4.7f*upperFold;
                LidLeft=LidRight=.10f*upperFold;
                break;
            case ChibiReactionKind.ThumbsUp:
                if(right.elbow && right.hand){
                    float lift=Phrase(age,.05f,.57f,2.32f,2.83f);
                    float accent=Phrase(age,.59f,.79f,.83f,1.05f);
                    var upper=(-across*.34f-up*(.83f-.13f*accent)+forward*.54f).normalized;
                    var forearm=(across*.06f+up*.94f+forward*.30f).normalized;
                    var wrist=right.shoulder.position+upper*Vector3.Distance(right.shoulder.position,right.elbow.position)
                        +forearm*Vector3.Distance(right.elbow.position,right.hand.position);
                    right.Reach(wrist,upper,lift);
                    ThumbPose=Phrase(age,.28f,.64f,2.27f,2.62f);
                    SetActivityFace(ChibiReactionKind.Smile,.48f*ThumbPose);
                    HeadPitch=-3f*accent;HeadRoll=1.7f*ThumbPose;
                }
                break;
            case ChibiReactionKind.Smile:
                HeadPitch=1.1f;HeadRoll=.85f;
                EyePitch=.8f;
                break;
            case ChibiReactionKind.Tsundere:
                HeadYaw=-3f;HeadPitch=-1.5f;EyeYaw=3.5f;
                LidLeft=.055f;LidRight=.075f;
                break;
            case ChibiReactionKind.Shy:
                // A brief sidelong glance, then she meets the viewer's gaze.
                float shyTurn=Phrase(age,.12f,.62f,1.35f,2.12f);
                float facing=outfitReaction ? turnSide : 1f;
                HeadYaw=facing*(outfitReaction?6f:2.0f)*shyTurn;
                HeadPitch=-1.65f;HeadRoll=-facing*.75f;
                EyeYaw=facing*(outfitReaction?8f:3.5f)*shyTurn;EyePitch=-1.4f;
                Blush=(outfitReaction ? .40f : .48f)*Phrase(age,.08f,.58f,2.65f,3.30f);
                break;
            case ChibiReactionKind.MaidFlustered:
                // She gives the viewer a look before the embarrassment catches up.
                // Her hands hover over the two apron bows, well below her chin.
                float protest=Phrase(age,.03f,.31f,.83f,1.51f);
                float aside=Phrase(age,.79f,1.27f,2.43f,3.17f);
                float returnLook=Ramp(age,1.72f,2.11f);
                SetActivityFace(ChibiReactionKind.Tsundere,.68f+.27f*protest);
                MaidProtestMark=.78f*Strength*Phrase(age,.06f,.29f,.68f,.97f);
                HeadPitch=1.4f*protest-2.4f*aside;
                HeadRoll=-turnSide*1.9f*aside;HeadYaw=turnSide*11f*aside;
                EyeYaw=turnSide*aside*Mathf.Lerp(15f,-10f,returnLook);
                EyePitch=.65f*protest+aside*Mathf.Lerp(-2.3f,.7f,returnLook);
                LidLeft=.25f*protest+.095f*aside;LidRight=.21f*protest+.12f*aside;
                Blush=.44f*Phrase(age,.23f,.95f,2.43f,3.18f);
                float gather=Phrase(age,.41f,.99f,2.06f,2.90f)*Strength;
                var apron=Vector3.Lerp(hips.position,neck.position,.28f)+forward*span*.54f;
                left.Reach(apron+across*span*.28f,leftElbow,gather*.87f);
                right.Reach(apron-across*span*.32f+up*span*.045f,rightElbow,gather*.84f);
                break;
            case ChibiReactionKind.Surprised:
                HeadPitch=2.5f+1.5f*Phrase(age,.06f,.24f,.34f,.72f);
                EyePitch=1.1f;
                break;
            case ChibiReactionKind.Puzzled:
                var knuckles=owner.MouthForPose-up*span*.19f-across*span*.21f+forward*span*.10f;
                right.Reach(knuckles,rightElbow,Strength*.98f);
                HeadRoll=-4.5f;HeadYaw=1.5f;EyeYaw=-4f;
                LidLeft=.08f;LidRight=.025f;
                break;
            case ChibiReactionKind.Huffy:
                HeadPitch=-1.6f;EyePitch=.8f;
                LidLeft=.24f;LidRight=.26f;Blush=.38f*Strength;
                break;
            case ChibiReactionKind.Glower:
                HeadPitch=-2.4f;EyePitch=1.2f;
                LidLeft=LidRight=.25f;
                break;
            case ChibiReactionKind.SideEye:
                HeadYaw=-1.4f;EyeYaw=22f;EyePitch=.6f;
                LidLeft=.37f;LidRight=.39f;
                break;
            case ChibiReactionKind.Unimpressed:
                HeadRoll=-1.75f;EyeYaw=8f;
                LidLeft=.18f;LidRight=.23f;
                break;
            case ChibiReactionKind.Cute:
                float wink=Phrase(age,.30f,.57f,1.92f,2.25f);
                HeadRoll=10.5f;HeadPitch=-1.5f;HeadYaw=-5f;
                EyeYaw=5f;EyePitch=3f;LidLeft=wink;LidRight=.035f;
                right.Reach(owner.MouthForPose-across*span*.61f-up*span*.08f+forward*span*.12f,
                    rightElbow,Strength*.95f);
                Blush=.65f*Strength;
                break;
            case ChibiReactionKind.Think:
                // Her knuckles hover under her chin, with the other hand relaxed.
                var chin=owner.MouthForPose-up*span*.27f-across*span*.34f+forward*span*.08f;
                right.Reach(chin,rightElbow,Strength);
                HeadYaw=-3.5f;HeadRoll=-4f;HeadPitch=-2.1f;
                EyeYaw=13f;EyePitch=9f;LidLeft=.11f;LidRight=.08f;
                break;
            case ChibiReactionKind.Flustered:
                // She looks away first, then peeks back while her head is still turned.
                float turn=Phrase(age,.07f,.51f,1.93f,2.60f);
                float peek=Ramp(age,1.48f,1.94f);
                HeadYaw=turnSide*10f*turn;HeadRoll=-turnSide*1.7f*turn;HeadPitch=-1.8f*turn;
                EyeYaw=turnSide*turn*Mathf.Lerp(15f,-11f,peek);
                EyePitch=turn*Mathf.Lerp(-2f,.7f,peek);
                float squint=turn*(1f-.5f*peek);
                LidLeft=squint*(turnSide<0 ? .17f : .11f);LidRight=squint*(turnSide<0 ? .11f : .17f);
                Blush=.46f*Phrase(age,.11f,.78f,1.94f,2.62f);
                break;
            case ChibiReactionKind.Drink:
                Sip=Phrase(age,.62f,1.65f,2.85f,4f);
                right.Reach(props.DrinkGripPoint(Sip),rightElbow,Strength);
                HeadYaw=-3f;HeadRoll=-2f;HeadPitch=4.3f*Sip;
                EyeYaw=-6f*(1f-Sip);EyePitch=-7f*(1f-Sip);
                LidLeft=LidRight=.16f+.43f*Sip;
                Mouth=.28f*Sip;
                float savor=Phrase(age,3.25f,3.55f,4f,4.5f);
                Happy=.20f*savor;
                SetActivityFace(ChibiReactionKind.Smile,.73f*savor);
                break;
            case ChibiReactionKind.Type:
                // Different fingers take staggered strokes, then pause to read.
                float handsAtKeys=Phrase(age,1.07f,1.55f,6.42f,6.94f);
                float typing=Phrase(age,1.42f,1.64f,3.34f,3.56f)+Phrase(age,4.25f,4.49f,6.37f,6.61f);
                float readPause=Phrase(age,3.34f,3.65f,4.08f,4.46f)*(1f-typing);
                SetActivityFace(ChibiReactionKind.Puzzled,.74f*readPause*(1f-Mathf.Max(workLook.Head,workLook.Eyes)));
                typing*=1f-workLook.Head;
                float rhythm=age*12.4f;
                float tapL=typing*(.5f+.5f*Mathf.Sin(rhythm));
                float tapR=typing*(.5f+.5f*Mathf.Sin(rhythm+2.68f));
                left.Reach(props.WorldKeyboardPoint(1f)+up*span*(.035f+.10f*tapL),leftElbow,handsAtKeys);
                right.Reach(props.WorldKeyboardPoint(-1f)+up*span*(.035f+.10f*tapR),rightElbow,handsAtKeys);
                HeadPitch=(-15f-2f*typing)*SeatBlend;HeadYaw=1.8f*Mathf.Sin(age*1.7f)*SeatBlend;
                EyePitch=-17f+4f*(1f-typing);
                EyeYaw=5f*Mathf.Sin(age*(1.25f+typing*.14f));LidLeft=LidRight=.16f;
                HeadPitch=Mathf.Lerp(HeadPitch,workLook.Target.Pitch*.47f+2f,workLook.Head);
                HeadYaw=Mathf.Lerp(HeadYaw,workLook.Target.Yaw*.52f,workLook.Head);
                EyePitch=Mathf.Lerp(EyePitch,workLook.Target.Pitch,workLook.Eyes);
                EyeYaw=Mathf.Lerp(EyeYaw,workLook.Target.Yaw,workLook.Eyes);
                LidLeft=LidRight=Mathf.Lerp(.16f,.04f,workLook.Eyes);
                break;
        }
        LidLeft*=Strength;LidRight*=Strength;Happy*=Strength;Mouth*=Strength;
    }
}
