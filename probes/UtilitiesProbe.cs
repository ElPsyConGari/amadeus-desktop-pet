using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public static partial class AmadeusProbe
{
    static readonly string[] UtilityIds={"settings","blendshapes","alarm","chibi","macaroon"};

    // Read the same persistent GameObject argument the stock SetOnOff call uses.
    // UI object names may be localized and are not reliable identifiers.
    static GameObject UtilityTarget(Xamin.Button source){
        var group=typeof(UnityEventBase).GetField("m_PersistentCalls",Private).GetValue(source.action);
        var calls=(IList)group.GetType().GetField("m_Calls",Private).GetValue(group);
        foreach(var call in calls){
            var type=call.GetType();
            if((string)type.GetField("m_MethodName",Private).GetValue(call)!="SetOnOff")continue;
            var args=type.GetField("m_Arguments",Private).GetValue(call);
            return args.GetType().GetField("m_ObjectArgument",Private).GetValue(args) as GameObject;
        }
        return null;
    }
    static IEnumerator OpenUtilities(Xamin.CircleSelector ring){
        ring.Open();yield return new WaitForSecondsRealtime(.48f);
        var more=ring.GetButtonWithId(ChibiUtilitiesMenu.EntryId);
        if(more && more.unlocked)more.ExecuteAction();
        yield return new WaitForSecondsRealtime(.22f);
    }
    static Button UtilityTile(string id){
        var panel=GameObject.Find("Kurisu utility tools");
        var tile=panel ? panel.transform.Find(id) : null;
        return tile ? tile.GetComponent<Button>() : null;
    }
    static IEnumerator UtilitiesSession(AmadeusCompanion c,JObject result){
        yield return new WaitForSecondsRealtime(2f);
        var host=Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(h=>h.enabled && h.radialMenuObject && h.radialMenuObject.activeInHierarchy);
        var ring=host?host.radialMenuObject.GetComponent<Xamin.CircleSelector>():null;
        if(!ring || !c.UtilitiesMenu)yield break;
        yield return OpenUtilities(ring);
        bool group=c.UtilitiesMenu.TabOpen && MenuActions.IsMovementBlocked() && UtilityIds.All(id=>!ring.GetButtonWithId(id) && UtilityTile(id));
        result["folded"]=group;
        if(!group)yield break;
        var panel=(RectTransform)UtilityTile("Back").transform.parent;
        var canvas=panel.GetComponentInParent<Canvas>().rootCanvas;
        var cam=canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera;
        yield return new WaitForEndOfFrame();
        var corners=new Vector3[4];panel.GetWorldCorners(corners);
        var min=RectTransformUtility.WorldToScreenPoint(cam,corners[0]);
        var max=RectTransformUtility.WorldToScreenPoint(cam,corners[2]);
        CaptureClothingTray((min+max)*.5f,"menu-Utilities.png",Mathf.CeilToInt(max.x-min.x)+12,Mathf.CeilToInt(max.y-min.y)+12);
        bool back=ClickLightingButton(UtilityTile("Back"));
        yield return new WaitForSecondsRealtime(.35f);
        result["returned"]=back && !c.UtilitiesMenu.TabOpen && ring.GetButtonWithId(ChibiUtilitiesMenu.EntryId);
        ring.Close();
        var outcomes=new JObject();result["nativeActions"]=outcomes;
        var chibi=Object.FindObjectsByType<ChibiToggle>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(h=>(Animator)typeof(ChibiToggle).GetField("anim",Private).GetValue(h)==c.Actor);
        var bubble=AvatarBubbleHandler.ActiveHandlers.FirstOrDefault(h=>h && (Animator)typeof(AvatarBubbleHandler).GetField("animator",Private).GetValue(h)==c.Actor);
        foreach(string id in UtilityIds){
            yield return OpenUtilities(ring);
            var source=ring.Buttons.Select(b=>b?b.GetComponent<Xamin.Button>():null).FirstOrDefault(b=>b && b.id==id);
            var tile=UtilityTile(id);
            bool pass=source && tile && tile.interactable==source.unlocked && source.unlocked;
            var target=pass && id!="chibi" && id!="macaroon"?UtilityTarget(source):null;
            bool before=target ? target.activeSelf : id=="chibi" && chibi ? (bool)typeof(ChibiToggle).GetField("isChibi",Private).GetValue(chibi) :
                        id=="macaroon" && bubble && c.Actor.GetBool(bubble.animatorParameter);
            pass=pass && ClickLightingButton(tile);
            yield return new WaitForSecondsRealtime(.25f);
            bool changed=target ? target.activeSelf!=before : id=="chibi" && chibi ?
                (bool)typeof(ChibiToggle).GetField("isChibi",Private).GetValue(chibi)!=before :
                id=="macaroon" && bubble && c.Actor.GetBool(bubble.animatorParameter)!=before;
            outcomes[id]=pass && changed && !c.UtilitiesMenu.TabOpen;
            if(target)target.SetActive(before);
            else if(changed && source)source.ExecuteAction();
            host.CloseAllMenus();yield return new WaitForSecondsRealtime(.3f);
        }
        var big=AvatarBigScreenHandler.ActiveHandlers.FirstOrDefault(h=>h && h.isActiveAndEnabled && h.avatarAnimator==c.Actor);
        if(!big || !Kirurobo.UniWindowController.current || !BindProbeWindow(Kirurobo.UniWindowController.current,big,result))yield break;
        var entered=new JObject();yield return PressPortraitSegment(ring,entered);
        yield return WaitForCamera(big,true);
        ring.Open();yield return new WaitForSecondsRealtime(.5f);
        var alarm=ring.GetButtonWithId("alarm");
        bool direct=(bool?)entered["clicked"]==true && !ring.GetButtonWithId(ChibiUtilitiesMenu.EntryId) && alarm && alarm.unlocked;
        if(direct){
            var native=UtilityTarget(alarm);
            bool old=native && native.activeSelf;
            alarm.ExecuteAction();yield return new WaitForSecondsRealtime(.22f);
            direct=native && native.activeSelf!=old;
            if(native)native.SetActive(old);
        }
        result["singleAlarmDirect"]=direct;
        result["passed"]=group && (bool)result["returned"] && direct && UtilityIds.All(id=>(bool)outcomes[id]);
    }
    static IEnumerator CheckUtilities(AmadeusCompanion c){
        var result=new JObject{{"passed",false}};
        var file=Path.Combine(Output,"utilities-check.json");
        File.WriteAllText(file,result.ToString());
        yield return UtilitiesSession(c,result);
        File.WriteAllText(file,result.ToString());Application.Quit();
    }
    static bool resetStarted;
    static IEnumerator CheckReset(VRMLoader loader){
        var result=new JObject{{"passed",false}};
        string report=Path.Combine(Output,"reset-check.json");
        File.WriteAllText(report,result.ToString());
        yield return new WaitForSecondsRealtime(1.5f);
        var host=Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .First(h=>h.enabled && h.radialMenuObject && h.radialMenuObject.activeInHierarchy);
        yield return OpenUtilities(host.radialMenuObject.GetComponent<Xamin.CircleSelector>());
        result["openedSettings"]=ClickLightingButton(UtilityTile("settings"));
        yield return new WaitForSecondsRealtime(.5f);
        var handler=Object.FindObjectsByType<SettingsHandlerButtons>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .First(h=>h.resetButton && h.vrmLoader==loader);
        var data=SaveLoadHandler.Instance.data;
        loader.ActivateDefaultModel();
        yield return new WaitForSecondsRealtime(.4f);
        result["stockVisible"]=loader.mainModel.activeInHierarchy && string.IsNullOrEmpty(data.selectedModelPath);
        data.enableMouseTracking=false;
        result["clickedReset"]=ClickLightingButton(handler.resetButton);
        if(!(bool)result["clickedReset"] && handler.resetButton.isActiveAndEnabled){
            handler.resetButton.OnPointerClick(new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current));
            result["clickedReset"]=true;
        }
        var timeout=Time.realtimeSinceStartup+18f;
        while(Time.realtimeSinceStartup<timeout && (loader.mainModel.activeInHierarchy || !AmadeusCompanion.Current || !AmadeusCompanion.Current.Vrm))
            yield return null;
        var pet=AmadeusCompanion.Current;
        string expected=Path.GetFullPath(Path.Combine(Application.dataPath,"..","Amadeus","Kurisu.vrm"));
        var saved=JObject.Parse(File.ReadAllText(Path.Combine(PetChatProfile.DirectoryPath,"settings.json")));
        result["model"]=pet && pet.Vrm ? pet.Vrm.Vrm.Meta.Name : "";
        result["savedModel"]=(string)saved["selectedModelPath"];
        result["trackingReset"]=data.enableMouseTracking;
        result["windowSittingAfterReset"]=(bool?)saved["enableWindowSitting"]==true;
        var library=Object.FindObjectsByType<AvatarLibraryMenu>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .First(l=>l.avatarItemPrefab && l.contentParent);
        library.ReloadAvatars();
        yield return null;
        var rows=library.contentParent.Cast<Transform>().Where(t=>t.gameObject.activeSelf).ToArray();
        result["libraryRows"]=rows.Length;
        result["libraryTitle"]=rows.Length==1 ? rows[0].Find("Title").GetComponent<TMPro.TMP_Text>().text : "";
        result["passed"]=(bool)result["stockVisible"] && (bool)result["clickedReset"] && data.enableMouseTracking &&
            (bool)result["windowSittingAfterReset"] && rows.Length==1 &&
            ((string)result["libraryTitle"]).Contains("Amadeus | Chibi Kurisu") &&
            !loader.mainModel.activeInHierarchy && (string)result["model"]=="Amadeus | Chibi Kurisu" &&
            string.Equals((string)result["savedModel"],expected,System.StringComparison.OrdinalIgnoreCase);
        File.WriteAllText(report,result.ToString());Application.Quit();
    }
}
