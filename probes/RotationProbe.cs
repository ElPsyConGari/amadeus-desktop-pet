using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kirurobo;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public static partial class AmadeusProbe
{
    static bool RotationCheck {get{return Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-rotation-check")>=0;}}

    static Vector2 TurnPixels(RectTransform element,Vector3 local,Camera camera){
        return RectTransformUtility.WorldToScreenPoint(camera,element.TransformPoint(local));
    }

    // Press the actual slider handle, raycast through the canvas, and let the
    // UI consume a drag. Neither the slider.value setter nor SetYaw is used here.
    static bool TurnSlider(Slider slider,float normalized){
        if(!slider || !slider.isActiveAndEnabled || !slider.handleRect || !EventSystem.current)return false;
        var frame=slider.handleRect.parent as RectTransform;
        if(!frame)return false;
        var canvas=slider.GetComponentInParent<Canvas>().rootCanvas;
        var cam=canvas.renderMode==RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var p=new PointerEventData(EventSystem.current){button=PointerEventData.InputButton.Left};
        p.position=TurnPixels(slider.handleRect,slider.handleRect.rect.center,cam);p.pressPosition=p.position;
        var hits=new List<RaycastResult>();EventSystem.current.RaycastAll(p,hits);
        if(hits.Count==0 || hits[0].gameObject.GetComponentInParent<Slider>()!=slider)return false;
        p.pointerCurrentRaycast=hits[0];p.pointerPressRaycast=hits[0];p.pointerDrag=slider.gameObject;
        ExecuteEvents.Execute(slider.gameObject,p,ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(slider.gameObject,p,ExecuteEvents.initializePotentialDrag);
        var destination=TurnPixels(frame,new Vector3(Mathf.Lerp(frame.rect.xMin,frame.rect.xMax,normalized),frame.rect.center.y),cam);
        p.delta=destination-p.position;p.position=destination;p.dragging=true;
        ExecuteEvents.Execute(slider.gameObject,p,ExecuteEvents.dragHandler);
        ExecuteEvents.Execute(slider.gameObject,p,ExecuteEvents.pointerUpHandler);
        return true;
    }

    static IEnumerator OpenTurnTab(AmadeusCompanion c,Xamin.CircleSelector ring,JObject report,bool capture=false,bool portrait=false){
        ring.Open();yield return new WaitForSecondsRealtime(.5f);
        var segments=ring.transform.Find("Buttons").GetComponentsInChildren<Xamin.Button>()
            .Where(b=>b.id==ChibiRotationMenu.EntryId).ToArray();
        report["matchingEntries"]=segments.Length;
        if(segments.Length!=1 || !segments[0].unlocked)yield break;
        var canvas=ring.GetComponentInParent<Canvas>().rootCanvas;
        var cam=canvas.renderMode==RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var visible=ring.transform.Find("Buttons").GetComponentsInChildren<Xamin.Button>();
        report["entries"]=new JArray(visible.Select(button=>new JObject{{"id",button.id},{"icon",button.image?button.image.name:""}}));
        // The native menu can shift the button group relative to its parent,
        // especially near the edge of a portrait window.
        var center=Vector2.zero;
        foreach(var button in visible)center+=RectTransformUtility.WorldToScreenPoint(cam,button.transform.position);
        center/=visible.Length;
        var offset=RectTransformUtility.WorldToScreenPoint(cam,segments[0].transform.position)-center;
        // An even number of sectors has two equally low centers, either half
        // a sector from six o'clock. Compare actual screen space after layout.
        var angle=Mathf.Abs(Mathf.Atan2(offset.x,-offset.y)*GazeRange.DegreesPerRadian);
        float slotY=center.y+offset.y;
        int lower=visible.Count(button=>RectTransformUtility.WorldToScreenPoint(cam,button.transform.position).y<slotY-1f);
        report["degreesFromBottom"]=angle;
        report["visibleSectors"]=visible.Length;
        report["bottomSlot"]=offset.y<0f && lower<=(visible.Length%2==0 ? 1 : 0);
        if(capture || portrait){
            yield return new WaitForEndOfFrame();
            int size=Mathf.RoundToInt(Mathf.Clamp(Screen.height*.30f,360,600));
            CaptureClothingTray(center,portrait?"rotation/portrait-ring.png":"rotation/ring.png",size,size);
        }
        segments[0].ExecuteAction();yield return new WaitForSecondsRealtime(.24f);
        report["opened"]=c.RotationMenu.TabOpen;
        if((capture || portrait) && c.RotationMenu.TabOpen){
            var appearance=c.RotationMenu;
            var light=c.GetComponent<ChibiLighting>();
            int original=light.Level;
            int step=original==8 ? -1 : 1;
            float yaw=c.Turntable.Yaw;
            bool up=ClickLightingButton(step==1 ? appearance.Brighter : appearance.Dimmer) &&
                light.Level==original+step && ChibiLighting.ReadLevel()==light.Level;
            bool restored=ClickLightingButton(step==1 ? appearance.Dimmer : appearance.Brighter) && light.Level==original;
            report["sharedBrightness"]=up && restored && Mathf.Abs(c.Turntable.Yaw-yaw)<.1f &&
                appearance.BrightnessValue.text==(50+original*15)+"%" && appearance.AngleSlider.isActiveAndEnabled;
            yield return new WaitForEndOfFrame();
            var point=RectTransformUtility.WorldToScreenPoint(cam,appearance.AngleSlider.transform.parent.position);
            CaptureClothingTray(point,portrait?"rotation/portrait-appearance.png":"rotation/slider.png",370,250);
        }
    }

    static JObject TurnFrame(AmadeusCompanion c,string name){
        var rig=c.Vrm.Humanoid;
        var a=rig.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position;
        var b=rig.GetBoneTransform(HumanBodyBones.RightUpperLeg).position;
        var axis=(a-b).normalized;
        var anchor=c.View.WorldToScreenPoint((a+b)*.5f);
        CaptureDesktop(c.View,"rotation/"+name+".png");
        return new JObject{{"yaw",c.Turntable.Yaw},{"widthDirection",Vector3.Dot(axis,c.View.transform.right)},
            {"depthDirection",Vector3.Dot(axis,c.View.transform.forward)},{"hips",XY(anchor)},{"root",XY(c.View.WorldToScreenPoint(c.Actor.transform.position))}};
    }

    static IEnumerator RotationSession(AmadeusCompanion c,JObject r){
        yield return new WaitForSecondsRealtime(1.8f);
        var host=UnityEngine.Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(h=>h.enabled && h.radialMenuObject && h.radialMenuObject.activeInHierarchy);
        var ring=host ? host.radialMenuObject.GetComponent<Xamin.CircleSelector>() : null;
        var menu=c.RotationMenu;
        if(!ring || !menu || c.Turntable==null){r["error"]="Rotation menu or avatar controller missing";yield break;}
        var binding=typeof(MenuActions).GetField("radialMenuKey",Private|System.Reflection.BindingFlags.Public);
        if(binding!=null)r["menuKey"]=Convert.ToString(binding.GetValue(host));
        yield return new WaitForEndOfFrame();
        var front=TurnFrame(c,"front");r["front"]=front;
        var entry=new JObject();r["entry"]=entry;yield return OpenTurnTab(c,ring,entry,true);
        bool available=menu.TabOpen && menu.AngleSlider && menu.ResetButton && menu.BackButton;
        r["menuPass"]=available && (bool?)entry["bottomSlot"]==true && (bool?)entry["sharedBrightness"]==true && MenuActions.IsMovementBlocked();
        if(!available)yield break;
        bool sideInput=TurnSlider(menu.AngleSlider,.75f);
        yield return new WaitForSecondsRealtime(.16f);
        bool backToRing=ClickLightingButton(menu.BackButton);
        yield return new WaitForSecondsRealtime(.4f);
        r["menuClosed"]=!menu.TabOpen;ring.Close();
        yield return new WaitForSecondsRealtime(.30f);yield return new WaitForEndOfFrame();
        var side=TurnFrame(c,"side");r["side"]=side;
        r["sidePass"]=sideInput && backToRing && !menu.TabOpen && Mathf.Abs((float)side["yaw"]-90f)<2f &&
            Mathf.Abs((float)side["widthDirection"])<.20f && Mathf.Abs((float)side["depthDirection"])>.9f;
        var second=new JObject();r["reopen"]=second;yield return OpenTurnTab(c,ring,second);
        if(!menu.TabOpen)yield break;
        bool rearInput=TurnSlider(menu.AngleSlider,1f);
        ClickLightingButton(menu.BackButton);yield return new WaitForSecondsRealtime(.40f);ring.Close();
        yield return new WaitForSecondsRealtime(.35f);yield return new WaitForEndOfFrame();
        var rear=TurnFrame(c,"back");r["back"]=rear;
        r["rearFacePass"]=new[]{1,-1,2}.All(zone=>c.FaceTapAt(c.FaceTapPoint(zone))==0) &&
            new[]{1,-1}.All(zone=>c.CheekAt(c.CheekPoint(zone))==0);
        r["backPass"]=rearInput && Mathf.Abs(Mathf.Abs((float)rear["yaw"])-180f)<2f &&
            (float)rear["widthDirection"]*(float)front["widthDirection"]<-.85f && (bool)r["rearFacePass"];
        var resetMenu=new JObject();r["resetMenu"]=resetMenu;yield return OpenTurnTab(c,ring,resetMenu);
        if(!menu.TabOpen)yield break;
        bool resetClick=ClickLightingButton(menu.ResetButton);
        ClickLightingButton(menu.BackButton);yield return new WaitForSecondsRealtime(.4f);ring.Close();
        yield return new WaitForSecondsRealtime(.35f);yield return new WaitForEndOfFrame();
        var reset=TurnFrame(c,"reset");r["reset"]=reset;
        r["resetPass"]=resetClick && Mathf.Abs((float)reset["yaw"])<.5f &&
            (float)reset["widthDirection"]*(float)front["widthDirection"]>.85f &&
            c.FaceTapAt(c.FaceTapPoint(2))==2;
        float drift=0f;
        foreach(var frame in new[]{side,rear,reset}){
            var start=front["root"];var now=frame["root"];
            drift=Mathf.Max(drift,Vector2.Distance(new Vector2((float)start[0],(float)start[1]),new Vector2((float)now[0],(float)now[1])));
        }
        r["rootDriftPx"]=drift;r["positionPass"]=drift<3f;
        var big=AvatarBigScreenHandler.ActiveHandlers.FirstOrDefault(h=>h && h.isActiveAndEnabled && h.avatarAnimator==c.Actor);
        var win=UniWindowController.current;
        if(!big || !win || !BindProbeWindow(win,big,r))yield break;
        yield return new WaitForSecondsRealtime(.35f);
        var portrait=new JObject();r["portrait"]=portrait;
        var open=new JObject();portrait["enter"]=open;yield return PressPortraitSegment(ring,open);
        if((bool?)open["clicked"]!=true)yield break;
        yield return WaitForCamera(big,true);
        var portraitMenu=new JObject();portrait["menu"]=portraitMenu;yield return OpenTurnTab(c,ring,portraitMenu,false,true);
        if(!menu.TabOpen)yield break;
        bool portraitInput=TurnSlider(menu.AngleSlider,.25f);
        yield return new WaitForSecondsRealtime(.35f);yield return new WaitForEndOfFrame();
        var close=TurnFrame(c,"portrait");portrait["sample"]=close;
        r["portraitPass"]=portraitInput && (bool?)portraitMenu["bottomSlot"]==true && (bool?)portraitMenu["sharedBrightness"]==true && (bool)typeof(AvatarBigScreenHandler).GetField("isBigScreenActive",Private).GetValue(big) &&
            Mathf.Abs((float)close["yaw"]+90f)<2f && Mathf.Abs((float)close["widthDirection"])<.20f &&
            (float)close["depthDirection"]*(float)side["depthDirection"]<-.8f;
        ClickLightingButton(menu.ResetButton);ClickLightingButton(menu.BackButton);
        r["passed"]=new[]{"menuPass","sidePass","backPass","resetPass","positionPass","portraitPass"}.All(key=>(bool?)r[key]==true);
    }

    static IEnumerator CheckRotation(AmadeusCompanion c){
        Directory.CreateDirectory(Path.Combine(Output,"rotation"));
        var report=new JObject{{"version",c.Vrm.Vrm.Meta.Version},{"passed",false}};
        string path=Path.Combine(Output,"rotation-check.json");
        File.WriteAllText(path,report.ToString());
        yield return RotationSession(c,report);
        File.WriteAllText(path,report.ToString());Application.Quit();
    }
}
