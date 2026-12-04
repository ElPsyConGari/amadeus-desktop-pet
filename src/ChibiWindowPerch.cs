using UnityEngine;

// Sit on the existing window animation's pelvis. Only the knees, ankles
// and supporting arm change; the native controller still owns the seat.
internal sealed class ChibiWindowPerch
{
    readonly AmadeusCompanion owner;
    readonly ChibiReactions.Arm leftArm,rightArm;
    readonly ChibiLaptopPose.Leg leftLeg,rightLeg;
    float settleAt=-1f,weight,nextMenuCheck;
    bool menuOpen,wasNarrow;
    int previousItem=-1;
    internal float Blend {get;private set;}

    internal ChibiWindowPerch(AmadeusCompanion owner,ChibiReactions.Arm left,ChibiReactions.Arm right){
        this.owner=owner;leftArm=left;rightArm=right;
        leftLeg=new ChibiLaptopPose.Leg(owner.Actor,true);
        rightLeg=new ChibiLaptopPose.Leg(owner.Actor,false);
    }
    internal void Restore(){leftLeg.Restore();rightLeg.Restore();}

    internal void Step(float now,bool available,bool manual,int item){
        var a=owner.Actor;
        bool onApp=a.GetBool("isWindowSit") && !a.GetBool("isTaskbarSit") && !a.GetBool("isBigScreen");
        bool narrow=onApp && owner.NarrowWindowSeat;
        // A newly offered notebook takes precedence even on a narrow window.
        // Only close one which was already in use when the support changed.
        if(narrow && !wasNarrow && item==3 && previousItem==3)owner.Wardrobe.PutNotebookAway();
        previousItem=item;wasNarrow=narrow;
        if(narrow && now>=nextMenuCheck){
            menuOpen=owner.WindowSeatMenu;nextMenuCheck=now+.20f;
        }
        bool idle=available && !manual && item<0 && onApp && !owner.WindowSeatGesture && !menuOpen;
        if(!narrow || !idle)settleAt=-1f;
        else if(settleAt<0f)settleAt=now+.35f;
        bool rest=idle && settleAt>=0f && now>=settleAt;
        // Relinquish the joints on the frame that a user interaction starts.
        // A change in window width alone can instead blend back to its clip.
        if(!idle)weight=0f;
        else weight=Mathf.MoveTowards(weight,rest?1f:0f,Mathf.Min(.12f,Time.unscaledDeltaTime)*(rest?1.65f:3.8f));
        Blend=Mathf.SmoothStep(0f,1f,weight);
        if(Blend<.001f || !leftArm.shoulder || !rightArm.shoulder ||
           !leftLeg.thigh || !rightLeg.thigh || !leftLeg.shin || !rightLeg.shin || !leftLeg.foot || !rightLeg.foot)return;
        var up=a.transform.up;
        var shoulders=leftArm.shoulder.position-rightArm.shoulder.position;
        var across=(shoulders-up*Vector3.Dot(shoulders,up)).normalized;
        var forward=Vector3.Cross(up,across).normalized;
        if(Vector3.Dot(forward,a.transform.forward)<0f)forward=-forward;
        leftLeg.Apply((forward+across*.13f-up*.08f).normalized,(-up+forward*.09f).normalized,Blend);
        rightLeg.Apply((forward-across*.14f-up*.13f).normalized,(-up-forward*.10f).normalized,Blend);
        float span=Vector3.Distance(leftArm.shoulder.position,rightArm.shoulder.position);
        var chin=owner.MouthForPose-across*(span*.29f)-up*(span*.15f)+forward*(span*.05f);
        rightArm.Reach(chin,-across*.33f-up*.85f+forward*.36f,Blend);
        var lap=Vector3.Lerp(leftLeg.thigh.position,leftLeg.shin.position,.69f)+up*(span*.22f);
        leftArm.Reach(lap,across*.63f-up*.56f-forward*.11f,Blend);
    }
}
