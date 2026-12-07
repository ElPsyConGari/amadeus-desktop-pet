using Kirurobo;
using UnityEngine;

public sealed partial class AmadeusCompanion
{
    static readonly ChibiReactionKind[] SeatedGestures={ChibiReactionKind.Think,ChibiReactionKind.Doze,
        ChibiReactionKind.CheckCuff,ChibiReactionKind.SketchNotes};
    static readonly ChibiReactionKind[] StandingGestures={ChibiReactionKind.Think,ChibiReactionKind.FoldArms,
        ChibiReactionKind.Doze,ChibiReactionKind.CheckCuff,ChibiReactionKind.TraceFormula,ChibiReactionKind.SketchNotes,ChibiReactionKind.LoosenShoulders};
    ChibiReactionKind lastIdleGesture;
    internal static bool CanPlaySeated(ChibiReactionKind kind){return System.Array.IndexOf(SeatedGestures,kind)>=0;}
    bool quietPeriod,wasSeated,allowStroll,wasStrolling;
    float nextIdleGesture,nextStroll,strollUntil;
    AvatarLocomotionController strollOwner;
    internal bool VisitingPointer {get;private set;}
    float nextVisit,visitStarted,visitSpeed;
    Vector2 visitPointer,visitTarget,visitPosition;

    void StopVisit(){
        if(!VisitingPointer)return;
        VisitingPointer=false;visitSpeed=0;
        Actor.SetBool("WalkLeft",false);Actor.SetBool("WalkRight",false);
    }

    bool UpdateVisit(float now,Vector2 cursor,bool free,bool near){
        var win=UniWindowController.current;
        if(!free || !win || !strollOwner || !strollOwner.EnableLocomotion || (!VisitingPointer && near)){
            StopVisit();nextVisit=0;return false;
        }
        if(nextVisit==0)nextVisit=now+Random.Range(180f,270f);
        if(!VisitingPointer && now<nextVisit)return false;
        Vector2 scale=new Vector2(win.clientSize.x/Mathf.Max(1,Screen.width),win.clientSize.y/Mathf.Max(1,Screen.height));
        Vector2 window=win.windowPosition,eyes=window+Vector2.Scale(Eyes,scale);
        Vector2 pointer=window+Vector2.Scale(cursor,scale);
        float h=Height*scale.y;
        if(!VisitingPointer){
            if(allowStroll || Actor.GetBool("WalkLeft") || Actor.GetBool("WalkRight") || Reactions.IdleGesture)return false;
            nextVisit=now+Random.Range(270f,390f);
            Rect monitor=new Rect();
            for(int i=0;i<UniWindowController.GetMonitorCount();i++){
                var rect=UniWindowController.GetMonitorRect(i);
                if(rect.Contains(eyes) && rect.Contains(pointer)){monitor=rect;break;}
            }
            if(monitor.width<1 || monitor.height<1)return false;
            float space=Mathf.Min(GazeRange.Radius(Height)*scale.x*.68f,h*.30f);
            float sign=eyes.x<pointer.x ? -1f : 1f;
            if(pointer.x+space*sign<monitor.xMin+h*.28f || pointer.x+space*sign>monitor.xMax-h*.28f)sign=-sign;
            Vector2 lookFrom=pointer+new Vector2(sign*space,-.04f*h);
            float marginX=Mathf.Min(h*.28f,monitor.width*.43f);
            lookFrom.x=Mathf.Clamp(lookFrom.x,monitor.xMin+marginX,monitor.xMax-marginX);
            lookFrom.y=Mathf.Clamp(lookFrom.y,monitor.yMin+Mathf.Min(h*.64f,monitor.height*.53f),monitor.yMax-Mathf.Min(h*.31f,monitor.height*.35f));
            if(Vector2.Distance(lookFrom,eyes)<Mathf.Max(16,h*.08f))return false;
            visitPointer=pointer;visitPosition=window;visitTarget=window+lookFrom-eyes;
            VisitingPointer=true;visitStarted=now;visitSpeed=0;allowStroll=false;
            Actor.SetBool(visitTarget.x<window.x ? "WalkLeft":"WalkRight",true);
        }
        float remaining=Vector2.Distance(visitPosition,visitTarget);
        if(remaining<1.5f || now-visitStarted>35f || Vector2.Distance(pointer,visitPointer)>Mathf.Max(48,h*.27f)){
            StopVisit();return false;
        }
        float dt=Mathf.Min(Time.unscaledDeltaTime,.10f);
        float cruise=Mathf.Clamp(h*.68f,115f,430f);
        visitSpeed=Mathf.MoveTowards(visitSpeed,Mathf.Min(cruise,Mathf.Sqrt(2f*cruise*remaining)),cruise*2.4f*dt);
        visitPosition=Vector2.Lerp(visitPosition,visitTarget,Mathf.Min(1f,visitSpeed*dt/remaining));
        win.windowPosition=new Vector2(Mathf.Round(visitPosition.x),Mathf.Round(visitPosition.y));
        return true;
    }

    static Vector2 DesktopPointer(){
        var win=UniWindowController.current;
        if(!win || win.clientSize.x<1 || win.clientSize.y<1)return Input.mousePosition;
        var p=UniWindowController.GetCursorPosition()-win.windowPosition;
        return new Vector2(p.x*Screen.width/win.clientSize.x,p.y*Screen.height/win.clientSize.y);
    }

    bool HasChatFocus(float now){
        if(now>=nextFocusChatCheck){focusChatVisible=ChatVisible();nextFocusChatCheck=now+.25f;}
        return focusChatVisible;
    }

    void ResetIdleLife(){quietPeriod=allowStroll=wasStrolling=false;}

    void UpdateIdleLife(float now,Vector2 cursor,bool resting,AnimatorStateInfo state){
        bool near=cursor.x>=0 && cursor.x<Screen.width && cursor.y>=0 && cursor.y<Screen.height && Evaluate(cursor).Weight>0;
        bool seated=state.IsName("Base Layer.Sitting") || state.IsName("Base Layer.WindowSit");
        bool standing=state.IsName("Base Layer.Idle") && !Actor.GetBool("isSitting") &&
            !Actor.GetBool("isTaskbarSit") && !Actor.GetBool("isWindowSit");
        bool free=resting && (Ears==null || Ears.Attention<=0f) && !near && !held && !chatOpening && !MenuOwnsPointer && !MenuActions.IsMovementBlocked() &&
            !Actor.GetBool("isBigScreen") && !ReclinedOnEdge && (standing || seated) && Edge.Side==0 && !Edge.IsDragging && Limbs.Active<0 &&
            (!Wardrobe || Wardrobe.ActiveProp<0) && !Reactions.HasChosenReaction && !HasChatFocus(now);
        bool visitFree=resting && !held && !chatOpening && !MenuOwnsPointer && !MenuActions.IsMovementBlocked() &&
            !Actor.GetBool("isBigScreen") && !Actor.GetBool("isSitting") && !Actor.GetBool("isWindowSit") && !Actor.GetBool("isTaskbarSit") &&
            (standing || VisitingPointer || wasStrolling || allowStroll) && Edge.Side==0 && !Edge.IsDragging && Limbs.Active<0 &&
            (!Wardrobe || Wardrobe.ActiveProp<0) && !Reactions.HasChosenReaction && !HasChatFocus(now) &&
            (Ears==null || Ears.Selected==0) && !Input.GetMouseButton(0) && !Input.GetMouseButton(1);
        if(UpdateVisit(now,cursor,visitFree,near))return;
        if(!free){ResetIdleLife();Reactions.FadeIdle(now);return;}
        if(!quietPeriod || seated!=wasSeated){
            quietPeriod=true;wasSeated=seated;allowStroll=wasStrolling=false;
            nextIdleGesture=now+Random.Range(45f,75f);nextStroll=now+Random.Range(120f,180f);
        }
        bool walking=Actor.GetBool("WalkLeft") || Actor.GetBool("WalkRight");
        if(allowStroll){
            if(walking && !wasStrolling)strollUntil=now+Random.Range(2f,3.2f);
            if((wasStrolling && !walking) || now>=strollUntil){
                allowStroll=false;nextStroll=now+Random.Range(240f,360f);
            }
            wasStrolling=walking && allowStroll;
        }else if(standing && now>=nextStroll && !Reactions.IdleGesture){
            allowStroll=true;wasStrolling=false;strollUntil=now+6f;
        }
        if(now<nextIdleGesture || allowStroll || walking || Reactions.IdleGesture)return;
        var options=seated ? SeatedGestures : StandingGestures;
        int previous=System.Array.IndexOf(options,lastIdleGesture);
        int index=previous<0 ? Random.Range(0,options.Length) : (previous+Random.Range(1,options.Length))%options.Length;
        lastIdleGesture=options[index];
        Reactions.PlayIdle(lastIdleGesture);
        nextIdleGesture=now+Random.Range(60f,105f);
    }

    // Mate Engine owns the walk cycle, window displacement and monitor bounds.
    // As in the Miku pet, gate its existing mover and stop a walk on interaction.
    public static bool PauseNativeStroll(AvatarLocomotionController mover){
        var c=Current;
        if(!c || !c.isActiveAndEnabled || !c.chibi)return mover.Animator && mover.Animator.GetComponent<QuietArrival>();
        if(mover.Animator!=c.Actor)return true;
        if(!c.strollOwner || !c.strollOwner.isActiveAndEnabled || !c.strollOwner.EnableLocomotion)c.strollOwner=mover;
        return c.VisitingPointer || c.strollOwner!=mover || !c.allowStroll;
    }
}
