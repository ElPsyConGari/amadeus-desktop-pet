using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Kirurobo;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    public static readonly bool WorkCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-work-check")>=0;
    static bool workNearby;
    static Vector2 workPoint;
    static int workSeatClip=-1;

    public static void WorkInput(AmadeusCompanion c,ref Vector2 point,ref bool down,ref bool held,ref bool up){
        point=workNearby ? workPoint : c.Eyes+Vector2.right*2500;
        // TrySnap chooses an idle clip randomly. Pin only the fixture's
        // requested clip so both upright and reclined cases are repeatable.
        if(workSeatClip>=0 && c.Actor.GetBool("isWindowSit"))c.Actor.SetFloat("WindowSitIndex",workSeatClip);
        down=held=up=false;
    }

    static IEnumerator WorkOnAlreadyNarrow(AmadeusCompanion c,JObject sample){
        float until=Time.realtimeSinceStartup+2.7f;
        while(c.Reactions.PerchBlend<.94f && Time.realtimeSinceStartup<until)yield return null;
        yield return new WaitForEndOfFrame();
        var frame=WorkFrame(c,null);sample["frame"]=frame;
        sample["pass"]=c.NarrowWindowSeat && (bool)frame["nativeWindow"] && !(bool)frame["nativeTaskbar"] &&
            (float)frame["perch"]>.83f && !(bool)frame["laptop"] && c.Wardrobe.ActiveProp<0;
    }

    [DllImport("user32.dll",EntryPoint="SetWindowPos")]
    static extern bool ResizeWorkFixture(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);

    static Xamin.CircleSelector WorkMenu(AmadeusCompanion c){
        var host=UnityEngine.Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .First(h=>h.enabled && h.radialMenuObject && h.radialMenuObject.activeInHierarchy);
        return host.radialMenuObject.GetComponent<Xamin.CircleSelector>();
    }

    static JObject WorkFrame(AmadeusCompanion c,string name){
        int eyes;
        var iris=c.View.WorldToScreenPoint(IrisInWorld(c,false,out eyes));
        var neutral=c.View.WorldToScreenPoint(IrisInWorld(c,true,out eyes));
        var laptop=GameObject.Find("Kurisu notebook");
        var record=new JObject{{"head",c.Reactions.WorkHeadAttention},{"eyes",c.Reactions.WorkEyeAttention},
            {"workTime",c.Wardrobe.PropAge},{"headPitch",TrackingField(c,"pitch")},{"eyeYaw",TrackingField(c,"eyeYaw")},
            {"irisShiftPx",iris.x-neutral.x},{"irisCount",eyes},{"laptop",laptop!=null},{"seat",c.Reactions.SeatBlend},
            {"perch",c.Reactions.PerchBlend},{"dragging",c.Actor.GetBool("isDragging")},
            {"narrow",c.NarrowWindowSeat},{"gesture",c.WindowSeatGesture},{"menu",c.WindowSeatMenu},
            {"nativeSeatIndex",c.Actor.GetFloat(Animator.StringToHash("WindowSitIndex"))},
            {"nativeWindow",c.Actor.GetBool("isWindowSit")},{"nativeTaskbar",c.Actor.GetBool("isTaskbarSit")}};
        record["clips"]=new JArray(c.Actor.GetCurrentAnimatorClipInfo(0).Where(info=>info.clip)
            .Select(info=>new JObject{{"name",info.clip.name},{"weight",ClipWeight==null ? 1f : (float)ClipWeight.GetValue(info)}}));
        if(laptop){
            var wrist=laptop.transform.InverseTransformPoint(LaptopBone(c,HumanBodyBones.RightHand));
            record["wrist"]=RestXYZ(wrist);
        }
        if(name!=null)CaptureDesktop(c.View,"work/"+name+".png");
        return record;
    }

    static IEnumerator WorkAtBar(AmadeusCompanion c,JObject report){
        var picked=new JObject();
        yield return ClothingDrop(c,WorkMenu(c),3,true,picked,"click");
        report["barPick"]=picked;
        yield return new WaitForSecondsRealtime(1.78f);yield return new WaitForEndOfFrame();
        var baseline=WorkFrame(c,"typing");report["typing"]=baseline;
        report["taskbarTyping"]=c.Actor.GetBool("isTaskbarSit") && (bool)baseline["laptop"] &&
            (float)baseline["seat"]>.90f && (float)baseline["perch"]<.03f;

        workNearby=true;
        workPoint=c.Eyes+new Vector2(.57f,.17f)*GazeRange.Radius(c.Height);
        yield return new WaitForSecondsRealtime(.14f);yield return new WaitForEndOfFrame();
        var glance=WorkFrame(c,"glance");report["glance"]=glance;
        report["briefGlance"]=(float)glance["eyes"]>.20f && (float)glance["head"]<.12f &&
            (float)glance["eyeYaw"]>(float)baseline["eyeYaw"]+2f &&
            (int)glance["irisCount"]==2 && (float)glance["irisShiftPx"]>(float)baseline["irisShiftPx"]+.12f;
        workNearby=false;
        yield return new WaitForSecondsRealtime(.40f);
        workPoint=c.Eyes+new Vector2(.54f,.22f)*GazeRange.Radius(c.Height);workNearby=true;
        float deadline=Time.realtimeSinceStartup+1.4f;
        while(c.Reactions.WorkHeadAttention<.91f && Time.realtimeSinceStartup<deadline)yield return null;
        yield return new WaitForEndOfFrame();
        var look=WorkFrame(c,null);report["lookUp"]=look;
        yield return new WaitForSecondsRealtime(.18f);yield return new WaitForEndOfFrame();
        var paused=WorkFrame(c,"look-up");report["pause"]=paused;
        report["dwellLook"]=(float)look["head"]>.82f && (float)paused["headPitch"]>(float)baseline["headPitch"]+3f;
        bool handsStill=look["wrist"]!=null && paused["wrist"]!=null &&
            Vector3.Distance(ReadWorkVector(look["wrist"]),ReadWorkVector(paused["wrist"]))<.032f;
        report["pauseTyping"]=(bool)paused["laptop"] && (float)paused["workTime"]-(float)look["workTime"]<.08f && handsStill;
        workNearby=false;
        yield return new WaitForSecondsRealtime(.78f);yield return new WaitForEndOfFrame();
        var resumed=WorkFrame(c,"resume");report["resume"]=resumed;
        var keyboard=GameObject.Find("Kurisu notebook");
        float low=1e6f,high=-1e6f;
        // The original animation includes a short reading pause. Sample the
        // next typing phrase and verify physical keystrokes in keyboard space.
        float end=Time.realtimeSinceStartup+2.8f;
        while(keyboard && c.Wardrobe.PropAge<5.42f && Time.realtimeSinceStartup<end){
            yield return new WaitForEndOfFrame();
            float y=keyboard.transform.InverseTransformPoint(LaptopBone(c,HumanBodyBones.RightHand)).y;
            low=Mathf.Min(low,y);high=Mathf.Max(high,y);
            yield return null;
        }
        resumed["wristTravel"]=Mathf.Max(0f,high-low);
        report["resumeTyping"]=(bool)resumed["laptop"] && (float)resumed["head"]<.1f && (float)resumed["eyes"]<.15f &&
            (float)resumed["headPitch"]<(float)paused["headPitch"]-3f &&
            (float)resumed["workTime"]>(float)paused["workTime"]+.23f && (float)resumed["wristTravel"]>.010f;
        yield return WorkWithParkedCursor(c,report);
    }
    static Vector3 ReadWorkVector(JToken value){return new Vector3((float)value[0],(float)value[1],(float)value[2]);}

    static IEnumerator WorkWithParkedCursor(AmadeusCompanion c,JObject report){
        c.Wardrobe.StopProp();yield return new WaitForSecondsRealtime(.35f);
        workNearby=true;workPoint=c.Eyes+Vector2.right*.28f*GazeRange.Radius(c.Height);
        var picked=new JObject();yield return ClothingDrop(c,WorkMenu(c),3,true,picked,"click");
        // Her seated pose settles as the notebook opens. Keep this last
        // delivery position stationary throughout the rest of this case.
        yield return new WaitForSecondsRealtime(1.12f);
        workPoint=c.Eyes+Vector2.right*.28f*GazeRange.Radius(c.Height);
        yield return new WaitForSecondsRealtime(1.18f);yield return new WaitForEndOfFrame();
        var delivered=WorkFrame(c,null);report["delivery"]=delivered;
        bool undisturbed=c.Evaluate(workPoint).Weight>.5f && (float)delivered["head"]<.03f &&
            (float)delivered["eyes"]<.08f && (bool)delivered["laptop"];
        workPoint+=Vector2.right*Mathf.Clamp(.18f*GazeRange.Radius(c.Height),15f,44f);
        float end=Time.realtimeSinceStartup+1.35f;
        while(c.Reactions.WorkHeadAttention<.90f && Time.realtimeSinceStartup<end)yield return null;
        yield return new WaitForEndOfFrame();
        var raised=WorkFrame(c,null);report["deliveryLook"]=raised;
        report["deliveryRearm"]=undisturbed && (float)raised["head"]>.85f;
        yield return new WaitForSecondsRealtime(2.05f);yield return new WaitForEndOfFrame();
        var settled=WorkFrame(c,null);report["parkedResume"]=settled;
        report["hoverTimeout"]=(bool)settled["laptop"] && c.Evaluate(workPoint).Weight>.5f &&
            (float)raised["head"]>.85f && (float)settled["head"]<.03f && (float)settled["eyes"]<.07f &&
            (float)settled["workTime"]>(float)raised["workTime"]+.30f;
        workNearby=false;
    }

    static IEnumerator WorkAtWindow(AmadeusCompanion c,JObject report){
        var app=RestTarget("app");RestRect rect;
        if(!GetWindowRect(app,out rect)){report["fixtureError"]="missing app rectangle";yield break;}
        int width=rect.right-rect.left,height=rect.bottom-rect.top;
        var picked=new JObject();yield return ClothingDrop(c,WorkMenu(c),3,true,picked,"click");report["appPick"]=picked;
        yield return new WaitForSecondsRealtime(1.8f);yield return new WaitForEndOfFrame();
        var wide=WorkFrame(c,null);report["wide"]=wide;
        report["wideWindow"]=!c.Actor.GetBool("isTaskbarSit") && c.Actor.GetBool("isWindowSit") &&
            (float)wide["perch"]<.03f && (bool)wide["laptop"];
        int narrow=Math.Min(320,width/2);
        // A real external HWND changes size while it still supports the avatar.
        // Keep its centre and top fixed; taskbar and user desktop are untouched.
        bool resized=ResizeWorkFixture(app,IntPtr.Zero,rect.left+(width-narrow)/2,rect.top,narrow,height,0x0014);
        var lid=GameObject.Find("Notebook hinge and display");
        float hingeClosedDegrees=0f,until=Time.realtimeSinceStartup+4f;
        do{
            yield return new WaitForEndOfFrame();
            if(lid && lid.activeInHierarchy)
                hingeClosedDegrees=Mathf.Max(hingeClosedDegrees,2f*Mathf.Acos(Mathf.Clamp01(Mathf.Abs(lid.transform.localRotation.w)))*GazeRange.DegreesPerRadian);
            yield return null;
        }while(c.Reactions.PerchBlend<.94f && Time.realtimeSinceStartup<until);
        yield return new WaitForEndOfFrame();
        var chin=WorkFrame(c,"chin");report["chin"]=chin;
        var vrm=c.Vrm.Humanoid;
        var hand=vrm.GetBoneTransform(HumanBodyBones.RightHand).position;
        float shoulders=Vector3.Distance(vrm.GetBoneTransform(HumanBodyBones.LeftUpperArm).position,
                                        vrm.GetBoneTransform(HumanBodyBones.RightUpperArm).position);
        float handGap=Vector3.Distance(hand,c.FaceTapWorld(2))/Mathf.Max(.00001f,shoulders);
        foreach(bool left in new[]{true,false}){
            var knee=vrm.GetBoneTransform(left?HumanBodyBones.LeftLowerLeg:HumanBodyBones.RightLowerLeg);
            var foot=vrm.GetBoneTransform(left?HumanBodyBones.LeftFoot:HumanBodyBones.RightFoot);
            chin[left?"leftShinDown":"rightShinDown"]=Vector3.Dot((foot.position-knee.position).normalized,-c.Actor.transform.up);
        }
        chin["handMouthInShoulderSpans"]=handGap;
        chin["hingeClosedDegrees"]=hingeClosedDegrees;
        chin["widePixels"]=width;chin["narrowPixels"]=narrow;
        var contact=RestSample(c,Path.Combine(Output,"work"),"app-snapped-perch","WindowSit",-1)["contact"];
        chin["pelvisSurface"]=contact["pelvisSurface"].DeepClone();
        chin["screenFloorRow"]=contact["screenFloorRow"];
        chin["physicalEdge"]=contact["physicalEdge"];
        var seat=contact["pelvisSurface"];
        report["windowSeatContact"]=((float?)seat["minimumPx"]??-1e5f)>=-2f &&
            ((float?)seat["broadPx"]??1e5f)<=2.5f && (int?)seat["columnsWithin3px"]>=4;
        report["narrowSeat"]=resized && !c.Actor.GetBool("isTaskbarSit") && c.Actor.GetBool("isWindowSit") &&
            (float)chin["perch"]>.83f && !(bool)chin["laptop"] && c.Wardrobe.ActiveProp!=3 &&
            hingeClosedDegrees>40f && handGap<.9f && (float)chin["leftShinDown"]>.72f && (float)chin["rightShinDown"]>.72f;

        workSeatClip=10;
        yield return new WaitForSecondsRealtime(1.25f);yield return new WaitForEndOfFrame();
        var lay=WorkFrame(c,null);report["reclined"]=lay;
        var clip=c.Actor.GetCurrentAnimatorClipInfo(0).Where(f=>f.clip)
            .OrderByDescending(f=>ClipWeight==null ? 1f : (float)ClipWeight.GetValue(f)).FirstOrDefault();
        report["narrowReclineYields"]=clip.clip && clip.clip.name.EndsWith("_WINDOW_LAY",StringComparison.Ordinal) &&
            (bool)lay["nativeWindow"] && !(bool)lay["nativeTaskbar"] && (float)lay["perch"]<.06f;
        workSeatClip=0;until=Time.realtimeSinceStartup+3f;
        while(c.Reactions.PerchBlend<.9f && Time.realtimeSinceStartup<until)yield return null;
        float beforeDrag=c.Reactions.PerchBlend;
        c.Actor.SetBool("isDragging",true);
        yield return new WaitForSecondsRealtime(.28f);yield return new WaitForEndOfFrame();
        var drag=WorkFrame(c,null);report["drag"]=drag;
        report["dragPriority"]=beforeDrag>.83f && (float)drag["perch"]<.1f && !(bool)drag["laptop"] &&
            c.Reactions.Kind!=ChibiReactionKind.Type;
        c.Actor.SetBool("isDragging",false);
        ResizeWorkFixture(app,IntPtr.Zero,rect.left,rect.top,width,height,0x0014);
    }

    public static IEnumerator CheckWork(AmadeusCompanion c){
        Directory.CreateDirectory(Path.Combine(Output,"work"));workNearby=false;
        var report=new JObject{{"version",c.Vrm.Vrm.Meta.Version},{"passed",false}};
        var flags=new[]{"taskbarTyping","briefGlance","dwellLook","pauseTyping","resumeTyping","deliveryRearm","hoverTimeout",
                        "narrowSeat","wideWindow","windowSeatContact","narrowReclineYields","directNarrowDrop","dragPriority"};
        foreach(var flag in flags)report[flag]=false;
        yield return new WaitForSecondsRealtime(2f);
        var win=UniWindowController.current;
        var big=UnityEngine.Object.FindObjectsByType<AvatarBigScreenHandler>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .FirstOrDefault(h=>h.avatarAnimator==c.Actor);
        if(win && big && BindProbeWindow(win,big,report) && report["unityWindow"]!=null){
            restWindow=new IntPtr((long)report["unityWindow"]);
            workSeatClip=0;
            yield return NativeSnap(c,win,null,"bar",report,null,()=>WorkAtBar(c,report));
            yield return NativeSnap(c,win,null,"app",report,null,()=>WorkAtWindow(c,report));
            var app=RestTarget("app");RestRect rect;
            var direct=new JObject();report["alreadyNarrow"]=direct;
            if(GetWindowRect(app,out rect)){
                int wide=rect.right-rect.left,narrow=Math.Min(320,wide/2);
                if(ResizeWorkFixture(app,IntPtr.Zero,rect.left+(wide-narrow)/2,rect.top,narrow,rect.bottom-rect.top,0x0014)){
                    yield return NativeSnap(c,win,null,"app",direct,null,()=>WorkOnAlreadyNarrow(c,direct));
                    report["directNarrowDrop"]=(bool?)direct["pass"]==true && (bool?)direct["appSnap"]["matchedTarget"]==true;
                    ResizeWorkFixture(app,IntPtr.Zero,rect.left,rect.top,wide,rect.bottom-rect.top,0x0014);
                }
            }
            workSeatClip=-1;
            report["passed"]=flags.All(k=>(bool)report[k]) && (bool?)report["barSnap"]["matchedTarget"]==true &&
                (bool?)report["appSnap"]["matchedTarget"]==true;
        }else report["fixtureError"]="private Unity window unavailable";
        File.WriteAllText(Path.Combine(Output,"work-check.json"),report.ToString());Application.Quit();
    }
}
