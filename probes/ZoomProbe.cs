using System.Collections;
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Kirurobo;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

public static partial class AmadeusProbe
{
    // Consumed by the native wheel input hook only in a gesture-check process.
    public static Vector2 ZoomScroll;

    delegate bool WindowVisitor(IntPtr hwnd, IntPtr state);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint tid);
    [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr desktop,WindowVisitor visit,IntPtr state);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int length);

    // The private, non-input desktop also has Unity helper windows. Mono's
    // MainWindowHandle and UniWinCore's automatic selection can choose one.
    static bool BindProbeWindow(UniWindowController window,AvatarBigScreenHandler handler,JObject report) {
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-isolated-window")<0)return true;
        IntPtr unity=IntPtr.Zero;
        uint owner=GetCurrentProcessId();
        var name=new StringBuilder(64);
        EnumDesktopWindows(GetThreadDesktop(GetCurrentThreadId()),delegate(IntPtr hwnd,IntPtr unused) {
            uint pid;
            GetWindowThreadProcessId(hwnd,out pid);
            if(pid!=owner || GetClassName(hwnd,name,name.Capacity)==0 || name.ToString()!="UnityWndClass")return true;
            unity=hwnd;return false;
        },IntPtr.Zero);
        report["unityWindow"]=unity.ToInt64();
        if(unity==IntPtr.Zero)return false;
        var core=typeof(UniWindowController).GetField("_uniWinCore",Private).GetValue(window);
        if(core==null || !(bool)core.GetType().GetMethod("AttachWindowHandle").Invoke(core,new object[]{unity}))return false;
        typeof(AvatarBigScreenHandler).GetField("unityHWND",Private).SetValue(handler,unity);
        return true;
    }

    static Rect WindowRect(UniWindowController window) {
        var p=window.windowPosition;var size=window.windowSize;
        return new Rect(p.x,p.y,size.x,size.y);
    }

    static Rect MonitorFor(Rect window) {
        Rect best=new Rect();float bestArea=0;
        for(int i=0;i<UniWindowController.GetMonitorCount();i++) {
            var m=UniWindowController.GetMonitorRect(i);
            float width=Mathf.Max(0,Mathf.Min(window.xMax,m.xMax)-Mathf.Max(window.xMin,m.xMin));
            float height=Mathf.Max(0,Mathf.Min(window.yMax,m.yMax)-Mathf.Max(window.yMin,m.yMin));
            if(width*height>bestArea){best=m;bestArea=width*height;}
        }
        return best;
    }

    static JArray BoundsData(Rect r) {return new JArray(r.x,r.y,r.width,r.height);}
    static bool Inside(Rect outer,Rect inner,float tolerance) {
        return inner.xMin>=outer.xMin-tolerance && inner.xMax<=outer.xMax+tolerance &&
            inner.yMin>=outer.yMin-tolerance && inner.yMax<=outer.yMax+tolerance;
    }

    // Screen pixels from the deformed mesh, including crown and shoe soles.
    static Rect AvatarPixels(AmadeusCompanion c,bool headOnly=false) {
        Vector2 lo=new Vector2(1e9f,1e9f),hi=-lo;
        var baked=new Mesh();
        try {
            foreach(var skin in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>()) {
                if(!skin.enabled || !skin.sharedMesh)continue;
                if(headOnly && !(skin.name.StartsWith("Face") || skin.name.StartsWith("Ear")))continue;
                skin.BakeMesh(baked);
                foreach(var v in baked.vertices) {
                    Vector2 p=c.View.WorldToScreenPoint(BakedToWorld(skin,v));
                    lo=Vector2.Min(lo,p);hi=Vector2.Max(hi,p);
                }
            }
        } finally {UnityEngine.Object.Destroy(baked);}
        return Rect.MinMaxRect(lo.x,lo.y,hi.x,hi.y);
    }

    static bool FixtureWindows(JObject report) {
        bool all=true;var fixtures=new JArray();report["layouts"]=fixtures;
        foreach(var m in new[]{new Rect(0,0,800,600),new Rect(-1280,0,1280,720),new Rect(1920,-320,768,1024)}) {
            foreach(var center in new[]{m.center,new Vector2(m.xMin,m.yMax),new Vector2(m.xMax+80,m.yMin-100)}) {
                var r=ChibiFraming.CloseupRect(m,center);
                // CloseupRect uses Win32 screen coordinates; yMax is the desktop's lower edge.
                bool pass=Inside(m,r,1) && Mathf.Abs(r.yMax-m.yMax)<=1f && r.height>=.975f*m.height && r.height<=.995f*m.height &&
                    Mathf.Abs(r.width-Mathf.Min(r.height*1.05f,m.width))<=1f;
                fixtures.Add(new JObject{{"monitor",BoundsData(m)},{"window",BoundsData(r)},{"pass",pass}});
                all&=pass;
            }
        }
        return all;
    }

    static IEnumerator WheelToEnd(AvatarScaleController wheel,Slider slider,UniWindowController window,
                                  int direction,JObject sample) {
        var update=typeof(AvatarScaleController).GetMethod("Update",Private);
        var target=typeof(AvatarScaleController).GetField("targetSize",Private);
        float start=Time.realtimeSinceStartup;int consumed=0;
        do {
            yield return new WaitForEndOfFrame();
            // The physical cursor is elsewhere in an unattended run. Inside the pet,
            // native hit testing clears click-through before delivering these ticks.
            bool clickThrough=window.isClickThrough;
            try {
                if(clickThrough)window.isClickThrough=false;
                ZoomScroll=Vector2.up*direction;
                update.Invoke(wheel,null);
                if(ZoomScroll.y==0)consumed++;
            } finally {ZoomScroll=Vector2.zero;if(clickThrough)window.isClickThrough=true;}
            if(consumed>=5 && Mathf.Abs(slider.value-(direction>0 ? slider.maxValue : slider.minValue))<.002f)break;
            yield return null;
        } while(Time.realtimeSinceStartup-start<3.5f);
        sample["consumed"]=consumed;sample["value"]=slider.value;sample["target"]=(float)target.GetValue(wheel);
    }

    static IEnumerator WaitForCamera(AvatarBigScreenHandler h,bool active) {
        var t=typeof(AvatarBigScreenHandler);
        FieldInfo state=t.GetField("isBigScreenActive",Private),fade=t.GetField("isFading",Private),
            glide=t.GetField("isInDesktopTransition",Private);
        float start=Time.realtimeSinceStartup,quietAt=-1f;
        float minDuration=.4f+(active ? h.FadeInDuration : h.FadeOutDuration);
        do {
            yield return null;
            float now=Time.realtimeSinceStartup;
            if((bool)state.GetValue(h)==active && !(bool)fade.GetValue(h) && !(bool)glide.GetValue(h)) {
                if(quietAt<0f)quietAt=now;
                if(now-start>minDuration && now-quietAt>.22f)break;
            }else quietAt=-1f;
        } while(Time.realtimeSinceStartup-start<5f);
        yield return new WaitForEndOfFrame();
    }

    static IEnumerator PressPortraitSegment(Xamin.CircleSelector circle,JObject evidence) {
        evidence["clicked"]=false;
        if(!circle || !circle.Open())yield break;
        yield return new WaitForSecondsRealtime(.48f);
        var head=circle.GetButtonWithId("bigscreen");
        var instances=typeof(Xamin.CircleSelector).GetField("instancedButtons",Private).GetValue(circle) as System.Collections.IDictionary;
        if(!head || instances==null){circle.Close();yield break;}
        GameObject sector=null;
        foreach(System.Collections.DictionaryEntry item in instances)
            if((Xamin.Button)item.Value==head){sector=item.Key as GameObject;break;}
        var branch=circle.transform.Find("Buttons");
        var chibi=circle.GetButtonWithId("chibi");
        evidence["id"]=head.id;evidence["sprite"]=head.image ? head.image.name : "";
        evidence["chibiSprite"]=chibi && chibi.image ? chibi.image.name : "";
        bool valid=head.gameObject.activeInHierarchy && sector && branch && sector.transform.IsChildOf(branch) &&
            head.unlocked && head.image && head.image.name=="Head";
        if(valid) {
            // Dispatch the live instance's serialized UnityEvent exactly as CircleSelector
            // does on Fire1 release. No operating-system input leaves the test player.
            head.ExecuteAction();evidence["clicked"]=true;
        }
        circle.Close();
    }

    sealed class CloseHandFrame {
        public readonly Vector2[] arm=new Vector2[2];
        public readonly JObject diagnostic=new JObject();
        public CloseHandFrame(AmadeusCompanion c,Matrix4x4 reference,Vector3 right,Vector3 up,float pixels) {
            var chest=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Chest);
            var skin=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().First(s=>s.name.StartsWith("Little hands"));
            var baked=new Mesh();skin.BakeMesh(baked);
            var local=baked.vertices;var bind=skin.sharedMesh.vertices;var centers=new Vector3[2];var counts=new int[2];
            for(int i=0;i<local.Length;i++){
                int side=bind[i].x<0f ? 0 : 1;centers[side]+=local[i];counts[side]++;
            }
            UnityEngine.Object.Destroy(baked);
            for(int i=0;i<2;i++){
                var world=BakedToWorld(skin,centers[i]/counts[i]);
                var basis=reference.MultiplyVector(chest.InverseTransformPoint(world));
                arm[i]=new Vector2(Vector3.Dot(basis,right),Vector3.Dot(basis,up))*pixels;
            }
            var clips=new JArray();
            for(int i=0;i<c.Actor.layerCount;i++)
                foreach(var entry in c.Actor.GetCurrentAnimatorClipInfo(i))
                    if(entry.clip && (ClipWeight==null || (float)ClipWeight.GetValue(entry)>.03f))clips.Add(entry.clip.name);
            diagnostic["at"]=Time.realtimeSinceStartup;
            diagnostic["cameraY"]=c.View.transform.position.y;diagnostic["ortho"]=c.View.orthographicSize;
            diagnostic["chestPx"]=XY(c.View.WorldToScreenPoint(chest.position));diagnostic["handsLocalPx"]=new JArray(XY(arm[0]),XY(arm[1]));
            diagnostic["clips"]=clips;
        }
    }
    // MenuActions scans all registered hosts and treats radial scale > .01
    // as open. Report the same predicate even on inactive radial objects.
    static JArray PortraitInputBlocks(){
        var result=new JArray();
        var hosts=(System.Collections.Generic.List<MenuActions>)typeof(MenuActions)
            .GetField("Instances",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        foreach(var host in hosts){
            if(!host)continue;
            var ring=host.radialMenuObject;
            if(host.radialBlockMovement && ring && ring.transform.localScale.x>.01f)
                result.Add(new JObject{{"radial",ring.name},{"host",host.name},{"parent",host.transform.parent ? host.transform.parent.name : ""},
                    {"active",ring.activeInHierarchy},{"scale",ring.transform.localScale.x}});
            foreach(var entry in host.menuEntries)
                if(entry.menu && entry.blockMovement && entry.menu.activeInHierarchy)result.Add(new JObject{{"menu",entry.menu.name},{"host",host.name}});
        }
        foreach(var chat in UnityEngine.Object.FindObjectsByType<LLMUnitySamples.ChatBot>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))
            if(chat.enabled && chat.llmCharacter)result.Add(new JObject{{"chat",chat.name}});
        return result;
    }
    static int closePressArm=-1;
    static bool closePressStartsHair;
    static AmadeusCompanion closeArmActor;
    static JObject closePressEvidence;
    static IEnumerator CheckCloseArms(AmadeusCompanion c,JObject report) {
        var rows=new JArray();report["closeArms"]=rows;
        bool passed=true;
        try {
            closeArmActor=c;
            for(int id=0;id<2;id++) {
                closePressEvidence=new JObject();closePressArm=id;
                float deadline=Time.realtimeSinceStartup+3.5f;
                do {yield return null;yield return new WaitForEndOfFrame();}
                while(closePressArm>=0 && Time.realtimeSinceStartup<deadline);
                Vector2 start=detailStart;
                if(closePressArm>=0)closePressEvidence["timeoutBlocks"]=PortraitInputBlocks();
                var row=new JObject{{"id",id},{"anchor",XY(start)},{"press",closePressEvidence},{"pressCaptured",c.Limbs.Active}};rows.Add(row);
                bool visible=start.x>=0 && start.y>=0 && start.x<Screen.width && start.y<Screen.height;
                var before=MeshHalves(c,"Little hands");
                if(closePressArm>=0 || !visible || before.Count!=2 || c.Limbs.Active!=id){
                    closePressArm=-1;row["pass"]=false;passed=false;
                    DetailPhase(start,Vector2.zero,false);yield return null;yield return new WaitForEndOfFrame();continue;
                }
                int side=Vector2.Distance(start,PairPixel(before,0))<Vector2.Distance(start,PairPixel(before,1)) ? 0 : 1;
                Matrix4x4 basis=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Chest).localToWorldMatrix;
                var right=c.View.transform.right;var up=c.View.transform.up;float pixels=Screen.height/(2*c.View.orthographicSize);
                var basePose=new CloseHandFrame(c,basis,right,up,pixels);row["before"]=basePose.diagnostic;
                Vector2 resting=PairPixel(before,side);
                float sign=resting.x<c.Eyes.x ? -1f : 1f;
                Vector2 shift=new Vector2(sign*.7f,.7f)*(Screen.height*.115f);
                Vector2 target=start+shift;
                target=new Vector2(Mathf.Clamp(target.x,3,Screen.width-3),Mathf.Clamp(target.y,3,Screen.height-3));
                shift=target-start;
                DetailPhase(start,shift,true);
                yield return new WaitForSecondsRealtime(.66f);yield return new WaitForEndOfFrame();
                int captured=c.Limbs.Active;
                var heldPose=new CloseHandFrame(c,basis,right,up,pixels);row["held"]=heldPose.diagnostic;
                var held=MeshHalves(c,"Little hands");
                float travel=Vector2.Dot(PairPixel(held,side)-resting,shift.normalized);
                float other=Vector2.Distance(PairPixel(held,1-side),PairPixel(before,1-side));
                DetailPhase(target,Vector2.zero,false);yield return null;yield return new WaitForEndOfFrame();
                var releasedPose=new CloseHandFrame(c,basis,right,up,pixels);row["released"]=releasedPose.diagnostic;
                float first=Vector2.Dot(PairPixel(MeshHalves(c,"Little hands"),side)-resting,shift.normalized);
                yield return new WaitForSecondsRealtime(.5f);yield return new WaitForEndOfFrame();
                var finalPose=new CloseHandFrame(c,basis,right,up,pixels);row["rest"]=finalPose.diagnostic;
                float final=Vector2.Distance(PairPixel(MeshHalves(c,"Little hands"),side),resting);
                bool startsHair=closePressStartsHair;
                float localTravel=Vector2.Dot(heldPose.arm[side]-basePose.arm[side],shift.normalized);
                float localOther=Vector2.Distance(heldPose.arm[1-side],basePose.arm[1-side]);
                float localEarly=Vector2.Dot(releasedPose.arm[side]-basePose.arm[side],shift.normalized);
                // BIG_SCREEN_01 rolls both shoulders around the chest while the
                // dragged arm returns. Measure residual drag against the idle
                // rotation observed on the untouched arm over the same frames.
                Vector2 freeStart=basePose.arm[1-side],freeEnd=finalPose.arm[1-side];
                float idleRoll=Mathf.Atan2(freeStart.x*freeEnd.y-freeStart.y*freeEnd.x,Vector2.Dot(freeStart,freeEnd))*GazeRange.DegreesPerRadian;
                Vector2 idleEnd=Quaternion.AngleAxis(idleRoll,Vector3.forward)*(Vector3)basePose.arm[side];
                float localFinal=Vector2.Distance(finalPose.arm[side],idleEnd);
                bool ok=captured==id && c.Limbs.Active<0 && travel>Screen.height*.025f &&
                    localTravel>Screen.height*.025f && localOther<Mathf.Max(5,localTravel*.25f) &&
                    !startsHair && !c.Limbs.ArmReturning && localEarly>localTravel*.45f && localFinal<Mathf.Max(6,localTravel*.25f);
                row["idleShoulderRoll"]=idleRoll;
                row["rawRestDistance"]=Vector2.Distance(finalPose.arm[side],basePose.arm[side]);
                row["chestRelative"]=new JArray(localTravel,localOther,localEarly,localFinal);
                row["captured"]=captured;row["travel"]=travel;row["other"]=other;row["firstRelease"]=first;row["restored"]=final;
                row["startsNativeHair"]=startsHair;
                row["pass"]=ok;passed&=ok;
            }
        } finally {closePressArm=-1;closeArmActor=null;closePressEvidence=null;detailDrive=detailHeld=detailPrevious=false;}
        report["closeArmsPass"]=passed;
    }

    static IEnumerator CheckZoomLimit(AmadeusCompanion c,JObject data) {
        var report=new JObject();data["zoom"]=report;data["zoomPass"]=false;
        report["layoutPass"]=FixtureWindows(report);
        var window=UniWindowController.current;
        var wheel=UnityEngine.Object.FindObjectsByType<AvatarScaleController>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(x=>x.isActiveAndEnabled);
        var slider=wheel ? typeof(AvatarScaleController).GetField("avatarSizeSlider",Private).GetValue(wheel) as Slider : null;
        var big=AvatarBigScreenHandler.ActiveHandlers.FirstOrDefault(h=>h && h.isActiveAndEnabled && h.avatarAnimator==c.Actor);
        var host=UnityEngine.Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(h=>h.enabled && h.radialMenuObject && h.transform.parent && h.transform.parent.name=="CircleMenu");
        var circle=host ? host.radialMenuObject.GetComponent<Xamin.CircleSelector>() : null;
        if(!window || !wheel || !slider || !big || !circle){report["error"]="Missing native window, wheel or portrait radial menu";yield break;}
        if(!BindProbeWindow(window,big,report)){report["error"]="Could not bind the test player's Unity window";yield break;}
        yield return new WaitForEndOfFrame();
        var originalWindow=WindowRect(window);var monitor=MonitorFor(originalWindow);
        if(monitor.height<=0){report["error"]="Could not match the test window to a physical monitor";yield break;}
        var low=new JObject();report["down"]=low;var high=new JObject();report["up"]=high;
        float original=slider.value;
        bool opened=false;
        try {
            yield return WheelToEnd(wheel,slider,window,1,high);
            yield return new WaitForEndOfFrame();
            var highBody=AvatarPixels(c);
            float highFraction=highBody.height/Screen.height;
            float desktopFraction=highFraction*window.clientSize.y/monitor.height;
            float expectedFraction=Mathf.Min(.60f,.8f*window.clientSize.y/monitor.height);
            report["maxBodyPixels"]=BoundsData(highBody);report["windowBodyFraction"]=highFraction;report["desktopBodyFraction"]=desktopFraction;
            yield return WheelToEnd(wheel,slider,window,-1,low);
            yield return new WaitForEndOfFrame();
            var lowBody=AvatarPixels(c);report["minBodyPixels"]=BoundsData(lowBody);
            report["sliderRange"]=new JArray(slider.minValue,slider.maxValue);
            float expectedFloor=slider.maxValue>.5f ? .5f : slider.minValue;
            report["wheelPass"]=(int)high["consumed"]>0 && (int)low["consumed"]>0 &&
                Mathf.Abs((float)high["value"]-slider.maxValue)<.005f && Mathf.Abs((float)high["target"]-slider.maxValue)<.005f &&
                expectedFloor>0 && expectedFloor<slider.maxValue &&
                Mathf.Abs((float)low["target"]-expectedFloor)<.005f && Mathf.Abs((float)low["value"]-expectedFloor)<.005f &&
                highBody.height>lowBody.height*1.02f && highFraction<=.83f && desktopFraction<=.63f &&
                desktopFraction>=expectedFraction*.90f;
            slider.value=original;
            yield return new WaitForEndOfFrame();
            float ortho=c.View.orthographicSize,fov=c.View.fieldOfView;
            Vector3 cameraPos=c.View.transform.position;Quaternion cameraRot=c.View.transform.rotation;
            var openUI=new JObject();report["portraitButtonEnter"]=openUI;
            yield return PressPortraitSegment(circle,openUI);
            if(!(bool)openUI["clicked"])yield break;
            opened=true;
            yield return WaitForCamera(big,true);
            var close=WindowRect(window);var closeBody=AvatarPixels(c);var face=AvatarPixels(c,true);
            Vector2 eyes=c.Eyes,left=c.CheekPoint(1),right=c.CheekPoint(-1);
            var safe=new Rect(Screen.width*.02f,Screen.height*.02f,Screen.width*.96f,Screen.height*.96f);
            report["monitor"]=BoundsData(monitor);report["before"]=BoundsData(originalWindow);report["close"]=BoundsData(close);
            report["closeBodyPixels"]=BoundsData(closeBody);report["facePixels"]=BoundsData(face);report["closeScreen"]=new JArray(Screen.width,Screen.height);
            report["eyesAndCheeks"]=new JArray(XY(eyes),XY(left),XY(right));
            report["faceHitTests"]=new JArray(c.AtHead(eyes),c.CheekAt(left),c.CheekAt(right));
            var chest=c.View.WorldToScreenPoint(c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Chest).position);
            var hips=c.View.WorldToScreenPoint(c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Hips).position);
            float visibleHeight=Mathf.Max(0, Mathf.Min(Screen.height,closeBody.yMax)-Mathf.Max(0,closeBody.yMin));
            float desktopSilhouette=visibleHeight*window.clientSize.y/Screen.height/monitor.height;
            float bottomGap=close.yMin-monitor.yMin; // UniWindowController uses bottom-left coordinates.
            float margin=(Screen.height-closeBody.yMax)/Screen.height;
            report["desktopSilhouetteFraction"]=desktopSilhouette;report["bottomGapPx"]=bottomGap;
            report["topMarginFraction"]=margin;report["chestPixel"]=XY(chest);report["hipsPixel"]=XY(hips);
            // Compare a camera-facing model-space unit in physical screen pixels
            // against the 1.14 framing (1.48 units occupied 2/3 of the desktop).
            Vector3 unit=c.View.transform.right*c.Actor.transform.lossyScale.y;
            float physicalUnit=Vector3.Distance(c.View.WorldToScreenPoint(c.EyesWorld+unit),c.View.WorldToScreenPoint(c.EyesWorld))
                *window.clientSize.x/Screen.width;
            float magnification=physicalUnit/(monitor.height*(2f/3f)/1.48f);
            report["magnification"]=magnification;
            report["chestUpFraming"]=magnification>=1.50f && magnification<=1.70f && desktopSilhouette>=.90f && desktopSilhouette<=1f && Mathf.Abs(bottomGap)<=5f &&
                margin>=-.11f && margin<=.04f && closeBody.yMin<0f && chest.y>=0f && chest.y<Screen.height*.24f &&
                hips.y<0f && closeBody.width>=visibleHeight*.65f;
            report["closePass"]=Inside(monitor,close,5f) && close.height>=.975f*monitor.height && close.height<=.995f*monitor.height &&
                Mathf.Abs(close.width-Mathf.Min(close.height*1.05f,monitor.width))<=2f && safe.Contains(eyes) && safe.Contains(left) && safe.Contains(right) &&
                face.height>Screen.height*.15f && Inside(new Rect(0,0,Screen.width,Screen.height),face,1f) &&
                c.AtHead(eyes) && c.CheekAt(left)==1 && c.CheekAt(right)==-1 &&
                closeBody.yMax>eyes.y && Mathf.Abs(left.x-right.x)>Screen.width*.12f;
            CaptureDesktop(c.View,"gesture-closeup.png");
            yield return CheckCloseArms(c,report);
            yield return CheckFaceTaps(c,data,true);
            var exitUI=new JObject();report["portraitButtonExit"]=exitUI;
            yield return PressPortraitSegment(circle,exitUI);
            if(!(bool)exitUI["clicked"])yield break;
            opened=false;
            yield return WaitForCamera(big,false);
            var restored=WindowRect(window);report["after"]=BoundsData(restored);
            report["beforeCamera"]=new JArray(cameraPos.x,cameraPos.y,cameraPos.z,ortho,fov,original);
            Vector3 afterCamera=c.View.transform.position;
            report["afterCamera"]=new JArray(afterCamera.x,afterCamera.y,afterCamera.z,c.View.orthographicSize,c.View.fieldOfView,slider.value);
            report["cameraAlignment"]=new JArray(Vector3.Dot(c.View.transform.forward,cameraRot*Vector3.forward),
                Vector3.Dot(c.View.transform.up,cameraRot*Vector3.up));
            report["restorePass"]=Vector2.Distance(restored.center,originalWindow.center)<5f && Vector2.Distance(restored.size,originalWindow.size)<5f &&
                Vector3.Distance(c.View.transform.position,cameraPos)<.025f &&
                Vector3.Dot(c.View.transform.forward,cameraRot*Vector3.forward)>.99985f &&
                Vector3.Dot(c.View.transform.up,cameraRot*Vector3.up)>.99985f &&
                Mathf.Abs(c.View.orthographicSize-ortho)<.005f && Mathf.Abs(c.View.fieldOfView-fov)<.08f && Mathf.Abs(slider.value-original)<.005f;
            data["zoomPass"]=new[]{"wheelPass","layoutPass","closePass","closeArmsPass","chestUpFraming","restorePass"}.All(k=>(bool)report[k]);
        } finally {
            ZoomScroll=Vector2.zero;
            if(opened)big.ToggleBigScreenFromUI();
            if(slider)slider.value=original;
        }
    }
}
