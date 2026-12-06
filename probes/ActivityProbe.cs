using System;
using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    public static bool IdleCheck {get{return Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-idle-check")>=0;}}
    public static readonly bool ActivityCheck=DetailCheck || IdleCheck || Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-activity-check")>=0 ||
        Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-edge-check")>=0 ||
        Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-hairline-check")>=0 ||
        Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-emotes-check")>=0 ||
        Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-laptop-check")>=0;

    // Capture the composited window, including the actual UI and transparent margins.
    static void ActivityFrame(string name){
        int w=Screen.width,h=Screen.height;
        var tex=new Texture2D(w,h,TextureFormat.RGBA32,false);
        var old=RenderTexture.active;
        try{
            RenderTexture.active=null;tex.ReadPixels(new Rect(0,0,w,h),0,0);tex.Apply();
            File.WriteAllBytes(Path.Combine(Output,"activity-"+name+".png"),tex.EncodeToPNG());
        }finally{RenderTexture.active=old;UnityEngine.Object.Destroy(tex);}
    }

    public static IEnumerator CheckActivities(AmadeusCompanion c){
        if(DetailCheck){yield return CheckDetails(c);yield break;}
        if(IdleCheck){yield return CheckIdleLife(c);yield break;}
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-hairline-check")>=0){yield return CheckHairline(c);yield break;}
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-edge-check")>=0){yield return CheckEdge(c);yield break;}
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-emotes-check")>=0){
            yield return CheckEmotes(c);yield break;
        }
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-laptop-check")>=0){
            yield return CheckLaptop(c);yield break;
        }
        yield return new WaitForSecondsRealtime(2.0f);
        var result=new JObject();
        var host=UnityEngine.Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(h=>h.enabled && h.radialMenuObject && h.radialMenuObject.activeInHierarchy);
        bool ok=c.Wardrobe && c.Reactions!=null && host;
        if(ok){
            var ring=host.radialMenuObject.GetComponent<Xamin.CircleSelector>();
            var r=c.Reactions;
            var lh=c.Actor.GetBoneTransform(HumanBodyBones.LeftHand);var rh=c.Actor.GetBoneTransform(HumanBodyBones.RightHand);
            var hip=c.Actor.GetBoneTransform(HumanBodyBones.Hips);
            // Click-to-equip on a miss and cancelling a picked prop must leave no model behind.
            foreach(string method in new[]{"click","cancel"}){
                var sample=new JObject();result[method]=sample;
                yield return ClothingDrop(c,ring,2,false,sample,method);
                bool pass=(bool?)sample["heldIcon"]==true && (bool?)sample["noHeldIcon"]==true && c.Wardrobe.ActiveProp<0;
                sample["pass"]=pass;ok &= pass;
            }
            foreach(int id in new[]{2,3,4}){
                var sample=new JObject();result["tile"+id]=sample;
                var originalHand=rh.position-hip.position;
                yield return ClothingDrop(c,ring,id,true,sample,id==2?"drag":"click");
                var kind=id==2?ChibiReactionKind.Drink:id==3?ChibiReactionKind.Type:ChibiReactionKind.Think;
                float age=Time.unscaledTime;float length=id==2?2.4f:id==3?2.25f:1.3f;
                float motion=0,minPress=1e5f,maxPress=-1e5f;
                while(Time.unscaledTime-age<length){
                    yield return new WaitForEndOfFrame();
                    motion=Mathf.Max(motion,Vector3.Distance(rh.position-hip.position,originalHand));
                    if(id==3 && Time.unscaledTime-age>.95f){
                        float dy=c.Actor.transform.InverseTransformPoint(lh.position).y-c.Actor.transform.InverseTransformPoint(rh.position).y;
                        minPress=Mathf.Min(minPress,dy);maxPress=Mathf.Max(maxPress,dy);
                    }
                }
                bool pass=r.Kind==kind && r.Strength>.5f && sample["error"]==null;
                sample["actual"]=r.Kind.ToString();sample["handMotion"]=motion;
                if(id<=3){
                    var obj=GameObject.Find(id==2?"Kurisu Dr Pepper":"Kurisu notebook");
                    pass &= (bool?)sample["heldIcon"]==true && (bool?)sample["noHeldIcon"]==true && obj && obj.GetComponent<MeshRenderer>() && motion>.005f;
                    if(id==2 && obj){
                        var opening=obj.transform.TransformPoint(new Vector3(0,.121f,.029f));
                        float gap=Vector3.Distance(opening,c.FaceTapWorld(2));
                        float px=Vector2.Distance(c.View.WorldToScreenPoint(opening),c.View.WorldToScreenPoint(c.FaceTapWorld(2)));
                        sample["lipGapScale"]=gap / Vector3.Distance(c.Actor.GetBoneTransform(HumanBodyBones.RightUpperArm).position,hip.position);
                        sample["lipGapPx"]=px;sample["sip"]=r.Sip;pass &= r.Sip>.9f && px<c.Height*.015f;
                    }
                    if(id==3){sample["alternatingHands"]=maxPress-minPress;pass &= maxPress-minPress>.004f;}
                }else{pass &= motion>.005f && Mathf.Abs(r.EyeYaw)>5f;}
                ActivityFrame(kind.ToString());
                if(id==2 || id==3){
                    float end=age+(id==2?4.8f:8f)+.30f;
                    var expected=id==2 ? ChibiReactionKind.Smile : ChibiReactionKind.Puzzled;
                    float expressionPeak=0f;
                    while(Time.unscaledTime<end){
                        yield return new WaitForEndOfFrame();
                        if(c.Wardrobe.ActiveProp==id && c.PresentedFace==expected && !ExpressionMarkVisible(c))
                            expressionPeak=Mathf.Max(expressionPeak,ActualShape(c,"Expression "+expected));
                    }
                    sample["propFace"]=expected.ToString();sample["renderedFacePeak"]=expressionPeak;
                    pass &=expressionPeak>35f;
                    bool finished=c.Wardrobe.ActiveProp<0 && !GameObject.Find(id==2?"Kurisu Dr Pepper":"Kurisu notebook");
                    sample["finished"]=finished;pass &=finished;
                }
                sample["pass"]=pass;ok &=pass;
            }
            // Pinch and release via the avatar's ordinary pointer input.
            yield return new WaitForSecondsRealtime(2f);
            Vector2 cheek=c.CheekPoint(1);
            var delta=(cheek-c.CheekPoint(-1)).normalized*c.Height*.05f;
            DetailPhase(cheek,delta,true);yield return new WaitForSecondsRealtime(.58f);
            bool captured=c.Pinch.CapturedSide!=0;
            DetailPhase(cheek+delta,Vector2.zero,false);yield return new WaitForSecondsRealtime(.9f);
            bool auto=captured && r.Kind==ChibiReactionKind.Flustered && !GameObject.Find("Kurisu aside") && r.Mouth==0f;
            result["pinchTriggersSilentReaction"]=auto;ok &=auto;
            yield return new WaitForSecondsRealtime(2.2f);
            bool cleared=r.Kind==ChibiReactionKind.None && !GameObject.Find("Kurisu aside");
            result["restored"]=cleared;ok &= cleared;
            bool original=c.Actor.GetBool("isDragging");
            bool startled=false;
            try{
                float until=Time.unscaledTime+.8f;
                while(Time.unscaledTime<until){
                    c.Actor.SetBool("isDragging",true);
                    yield return new WaitForEndOfFrame();
                    startled |=c.PresentedFace==ChibiReactionKind.Surprised && ActualShape(c,"Expression Surprised")>50f;
                }
            }finally{c.Actor.SetBool("isDragging",original);}
            yield return new WaitForSecondsRealtime(.34f);
            bool landed=startled && c.PresentedFace!=ChibiReactionKind.Surprised;
            result["pickupSurpriseClears"]=landed;ok &=landed;
        }
        result["passed"]=ok;
        File.WriteAllText(Path.Combine(Output,"activity-check.json"),result.ToString());
        Application.Quit();
    }

    static IEnumerator CheckIdleLife(AmadeusCompanion c){
        var report=new JObject();bool pass=false;
        var window=Kirurobo.UniWindowController.current;
        var far=new Vector2(-3000,-3000);
        DetailPhase(far,Vector2.zero,false);
        try{
            yield return new WaitForSecondsRealtime(2f);
            var handler=AvatarBigScreenHandler.ActiveHandlers.FirstOrDefault(x=>x && x.avatarAnimator==c.Actor);
            var movers=UnityEngine.Object.FindObjectsByType<AvatarLocomotionController>(FindObjectsSortMode.None)
                .Where(x=>x && x.isActiveAndEnabled && x.Animator==c.Actor).ToArray();
            if(!window || !handler || !BindProbeWindow(window,handler,report) || movers.Length==0){report["error"]="Missing native walking fixture";yield break;}
            bool enabledByProfile=movers.Any(m=>m.EnableLocomotion);
            report["enabledByProfile"]=enabledByProfile;
            foreach(var m in movers){
                typeof(AvatarLocomotionController).GetField("_hwnd",Private).SetValue(m,new IntPtr((long)report["unityWindow"]));
                m.EnableLocomotion=true;m.OnlyMoveWhenFocused=false;
            }
            var monitor=MonitorFor(WindowRect(window));
            window.windowPosition=monitor.center-(Vector2)c.View.WorldToScreenPoint(c.EyesWorld)*window.clientSize.x/Screen.width;
            yield return new WaitForSecondsRealtime(.35f);
            var start=window.windowPosition;
            foreach(var m in movers)m.DebugTriggerWalkNow=true;
            yield return new WaitForSecondsRealtime(.55f);
            bool quiet=Vector2.Distance(start,window.windowPosition)<2f && !c.Actor.GetBool("WalkLeft") && !c.Actor.GetBool("WalkRight");
            report["noEarlyWalk"]=quiet;
            foreach(var m in movers)m.DebugTriggerWalkNow=false;
            var walk=typeof(AmadeusCompanion).GetField("nextStroll",Private);
            var gestureTime=typeof(AmadeusCompanion).GetField("nextIdleGesture",Private);
            bool ambled=false,interrupted=false,gesture=false;
            if(walk!=null && gestureTime!=null){
                gestureTime.SetValue(c,Time.unscaledTime-1f);
                yield return new WaitForSecondsRealtime(.55f);
                gesture=c.Reactions.Active;
                DetailPhase(c.Eyes,Vector2.zero,false);yield return new WaitForSecondsRealtime(.55f);
                gesture &=!c.Reactions.Active;
                DetailPhase(far,Vector2.zero,false);yield return new WaitForSecondsRealtime(.3f);
                walk.SetValue(c,Time.unscaledTime-1f);start=window.windowPosition;
                foreach(var m in movers)typeof(AvatarLocomotionController).GetField("_nextDecisionTime",Private).SetValue(m,Time.unscaledTime-1f);
                float until=Time.unscaledTime+3f;
                while(Time.unscaledTime<until && !ambled){
                    yield return new WaitForEndOfFrame();
                    ambled=(c.Actor.GetBool("WalkLeft") || c.Actor.GetBool("WalkRight")) && Mathf.Abs(window.windowPosition.x-start.x)>3f;
                }
                DetailPhase(c.Eyes,Vector2.zero,false);yield return new WaitForSecondsRealtime(.35f);
                var stopped=window.windowPosition;yield return new WaitForSecondsRealtime(.45f);
                interrupted=ambled && Vector2.Distance(stopped,window.windowPosition)<2f && !c.Actor.GetBool("WalkLeft") && !c.Actor.GetBool("WalkRight");
            }
            report["idleGestureAndInterruption"]=gesture;report["walkMovedWindow"]=ambled;report["approachStopsWalk"]=interrupted;
            foreach(var m in movers)m.EnableLocomotion=false;
            DetailPhase(far,Vector2.zero,false);c.Reactions.Play(ChibiReactionKind.Doze);
            yield return new WaitForSecondsRealtime(1.4f);
            yield return SocialClick(c.Eyes+Vector2.up*c.Height*.13f);
            float end=Time.unscaledTime+.58f;bool woke=false;
            while(Time.unscaledTime<end){yield return new WaitForEndOfFrame();
                woke |= c.PresentedFace==ChibiReactionKind.Surprised && ActualShape(c,"Expression Surprised")>18f;}
            report["wokeWithSurprise"]=woke;
            DetailPhase(far,Vector2.zero,false);
            c.Actor.SetBool("isSitting",true);c.Actor.CrossFadeInFixedTime("Base Layer.Sitting",0f,0);
            yield return new WaitForSecondsRealtime(.45f);
            foreach(var m in movers)m.EnableLocomotion=true;
            if(gestureTime!=null)gestureTime.SetValue(c,Time.unscaledTime-1f);
            if(walk!=null)walk.SetValue(c,Time.unscaledTime-1f);
            var seatPos=window.windowPosition;yield return new WaitForSecondsRealtime(.55f);
            bool sits=c.Actor.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Sitting");
            bool sittingGesture=sits && AmadeusCompanion.CanPlaySeated(c.Reactions.Kind) &&
                !c.Actor.GetBool("WalkLeft") && !c.Actor.GetBool("WalkRight") && Mathf.Abs(window.windowPosition.x-seatPos.x)<2f;
            report["seated"]=sits;report["seatedGestureWithoutWalking"]=sittingGesture;
            pass=enabledByProfile && quiet && gesture && ambled && interrupted && woke && sittingGesture;
        }finally{
            detailDrive=detailHeld=detailPrevious=false;
            report["passed"]=pass;File.WriteAllText(Path.Combine(Output,"idle-check.json"),report.ToString());Application.Quit();
        }
    }
}
