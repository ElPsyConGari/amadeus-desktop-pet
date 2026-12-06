using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;
using UniVRM10;

public static partial class AmadeusProbe
{
    public static readonly bool ArmholeCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-armhole-check")>=0;
    public static readonly bool SleeveCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-sleeve-check")>=0;
    public static readonly bool SocialCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-social-check")>=0;
    public static readonly bool GestureCheck=DetailCheck || IdleCheck || SocialCheck || SleeveCheck || ArmholeCheck || Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-activity-check")>=0 || Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-gesture-check")>=0;
    static string gesture="settle";
    static float began;
    static bool buttonBefore;
    static Vector2 lastFace;

    static void Phase(string phase) { gesture=phase;began=Time.realtimeSinceStartup; }

    public static void GestureInput(AmadeusCompanion c,ref Vector2 cursor,ref bool down,ref bool pressed,ref bool up) {
        if(closePressArm>=0 && c==closeArmActor){
            if(c.WindowSeatMenu){
                if(closePressEvidence["blockedBy"]==null)closePressEvidence["blockedBy"]=PortraitInputBlocks();
                down=pressed=up=false;
                return;
            }
            // The portrait idle moves the cuffs between rendered frames. Aim on the
            // input frame just as a click on the visible cuff would be delivered.
            var cuff=c.Limbs.Anchor(closePressArm);
            closePressStartsHair=c.Limbs.StartsHairTouch(cuff);
            closePressEvidence["picked"]=c.Limbs.Pick(cuff);
            closePressEvidence["windowSeatMenu"]=c.WindowSeatMenu;
            closePressEvidence["menuOwnsPointer"]=(c.Wardrobe && c.Wardrobe.OwnsPointer) || (c.RotationMenu && c.RotationMenu.OwnsPointer) || (c.UtilitiesMenu && c.UtilitiesMenu.OwnsPointer);
            closePressEvidence["nativeDragOrDance"]=c.Actor.GetBool("isDragging") || c.Actor.GetBool("isDancing");
            closePressEvidence["previousHeld"]=detailPrevious;
            DetailPhase(cuff,Vector2.zero,true);
            closePressArm=-1;
        }
        if(DetailInput(ref cursor,ref down,ref pressed,ref up))return;
        float age=Time.realtimeSinceStartup-began;
        bool left=gesture=="tapLeft" || gesture=="hoverLeft";
        bool tapping=gesture=="tapLeft" || gesture=="tapRight";
        pressed=tapping && age<.13f;
        down=pressed && !buttonBefore;up=!pressed && buttonBefore;
        cursor=left || tapping ? c.CheekPoint(left ? 1 : -1) : c.Eyes+Vector2.right*2500;
        if(up) cursor=lastFace;
        if(pressed) lastFace=cursor;
        buttonBefore=pressed;
    }

    public static void HairInput(AmadeusCompanion c,ref bool carried,ref Vector2 desktop) {
        float t=Time.realtimeSinceStartup-began;
        carried=gesture=="pickup" || gesture=="swing" || gesture=="brake" || gesture=="carried";
        desktop=new Vector2(700,500);
        if(gesture=="pickup")desktop+=new Vector2(100,760)*Mathf.Min(t,.42f);
        if(gesture=="swing")desktop+=new Vector2(42,319)+Vector2.right*(780*Mathf.Min(t,.50f));
        if(gesture=="brake")desktop+=new Vector2(432,319)-Vector2.right*(850*Mathf.Min(t,.50f));
        if(gesture=="carried")desktop+=new Vector2(7,319);
    }

    sealed class HairSample {
        public SkinnedMeshRenderer renderer;
        public int[] tips, roots;
        public Vector3[] rest;
        public int tipCount,rootCount;
        public float tipDelta,rootDelta;
        static int[] Spread(List<int> list) {
            if(list.Count<=32)return list.ToArray();
            return Enumerable.Range(0,32).Select(i=>list[i*(list.Count-1)/31]).ToArray();
        }
        public static HairSample Create(SkinnedMeshRenderer renderer) {
            if(!renderer.sharedMesh || !renderer.name.StartsWith("Hair",StringComparison.OrdinalIgnoreCase))return null;
            var mesh=renderer.sharedMesh;var bones=renderer.bones;
            var tip=new List<int>();var root=new List<int>();
            var skin=mesh.boneWeights;
            for(int i=0;i<skin.Length;i++) {
                var w=skin[i];if(!bones[w.boneIndex0])continue;
                string name=bones[w.boneIndex0].name;
                if(w.weight0>.51f && (name.Contains("hairSide") || name.Contains("hairBack")) && name.EndsWith("1"))tip.Add(i);
                if(w.weight0>.995f && name.Equals("head",StringComparison.OrdinalIgnoreCase))root.Add(i);
            }
            if(tip.Count==0 && root.Count==0)return null;
            return new HairSample{renderer=renderer,tips=Spread(tip),roots=Spread(root)};
        }
        public void Measure(Transform head,bool warm) {
            var mesh=new Mesh();renderer.BakeMesh(mesh);var vertices=mesh.vertices;
            UnityEngine.Object.Destroy(mesh);
            int n=tips.Length+roots.Length;
            if(warm)rest=new Vector3[n];
            tipDelta=rootDelta=0;tipCount=tips.Length;rootCount=roots.Length;
            for(int i=0;i<n;i++) {
                int index=i<tipCount?tips[i]:roots[i-tipCount];
                Vector3 p=head.InverseTransformPoint(BakedToWorld(renderer,vertices[index]));
                if(warm)rest[i]=p;
                float delta=(p-rest[i]).magnitude;
                if(i<tipCount)tipDelta+=delta;else rootDelta+=delta;
            }
        }
    }

    static JObject CoverResult(AmadeusCompanion c) {
        var result=new JObject();
        var handler=c.Actor.GetComponentsInChildren<PetVoiceReactionHandler>(true).FirstOrDefault(h=>h.avatarAnimator==c.Actor);
        if(!handler)return result;
        var cover=handler.regions.FirstOrDefault(r=>r.hoverAnimationParameter=="IntimeRegion");
        var normal=handler.regions.FirstOrDefault(r=>r.name=="Head");
        var method=typeof(PetVoiceReactionHandler).GetMethod("IsRegionAllowedByGender",Private);
        result["found"]=cover!=null && normal!=null && method!=null;
        if((bool)result["found"]){
            result["coverAllowed"]=(bool)method.Invoke(handler,new object[]{cover});
            result["headAllowed"]=(bool)method.Invoke(handler,new object[]{normal});
        }
        return result;
    }

    public static IEnumerator CheckGestures(AmadeusCompanion c) {
        if(SocialCheck){yield return CheckSocial(c);yield break;}
        if(SleeveCheck){yield return CheckSleeve(c);yield break;}
        if(ArmholeCheck){yield return CheckArmhole(c);yield break;}
        string path=Path.Combine(Output,"gesture-check.json");
        var data=new JObject{{"model",c.Vrm.Vrm.Meta.Name},{"version",c.Vrm.Vrm.Meta.Version}};
        var cheek=new JObject();data["cheeks"]=cheek;
        var hair=new JObject();data["hair"]=hair;
        yield return new WaitForSecondsRealtime(2.2f);
        data["cover"]=CoverResult(c);
        foreach(var name in new[]{"hoverLeft","tapLeft","release","tapRight","rest"}) {
            Phase(name);
            float left=0,right=0,maxAsymLeft=0,maxAsymRight=0,singleLid=0,openAgain=100;
            float initial=TrackingField(c,"pokeAt");
            var eye=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().FirstOrDefault(r=>r.name.StartsWith(name=="tapRight"?"Gaze R":"Gaze L"));
            int key=-1;
            if(eye)for(int i=0;i<eye.sharedMesh.blendShapeCount;i++)
                if(eye.sharedMesh.GetBlendShapeName(i)=="Blink"){key=i;break;}
            int frames=0;
            while(Time.realtimeSinceStartup-began<(name=="release" ? 1f : .72f) || frames<7) {
                yield return new WaitForEndOfFrame();
                float l=c.Vrm.Runtime.Expression.GetWeight(ExpressionKey.BlinkLeft);
                float r=c.Vrm.Runtime.Expression.GetWeight(ExpressionKey.BlinkRight);
                left=Mathf.Max(left,l);right=Mathf.Max(right,r);
                maxAsymLeft=Mathf.Max(maxAsymLeft,l-r);maxAsymRight=Mathf.Max(maxAsymRight,r-l);
                if(key>=0) {
                    float lid=eye.GetBlendShapeWeight(key);
                    if(name=="hoverLeft" && lid<2f)WinkFrame(c,"open");
                    if(name=="tapLeft" && l>.99f)WinkFrame(c,"tap");
                    singleLid=Mathf.Max(singleLid,lid);
                    if(Time.realtimeSinceStartup-began>.44f)openAgain=Mathf.Min(openAgain,lid);
                }
                frames++;yield return null;
            }
            cheek[name]=new JObject{{"left",left},{"right",right},{"leftDelta",maxAsymLeft},
                {"rightDelta",maxAsymRight},{"renderedLidPeak",singleLid},{"renderedOpenAfter",openAgain},
                {"triggered",TrackingField(c,"pokeAt")!=initial}};
        }
        yield return CheckTouchDrags(c,data);
        FinishBlinkAppearance(data);
        Phase("baseline");yield return new WaitForSecondsRealtime(1.4f);
        var head=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Head);
        var tracks=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Select(HairSample.Create).Where(s=>s!=null).ToArray();
        foreach(var item in tracks)item.Measure(head,true);
        var tipCount=tracks.Sum(v=>v.tipCount);var rootCount=tracks.Sum(v=>v.rootCount);
        data["sampledTips"]=tipCount;data["sampledRoots"]=rootCount;
        foreach(var name in new[]{"pickup","swing","brake","carried","releaseHair"}) {
            Phase(name);float peak=0,rootPeak=0,finalTip=0;int samples=0;
            float duration=name=="releaseHair" ? 2.25f : name=="carried" ? 1.15f : name=="pickup" ? .42f : .5f;
            do {
                yield return new WaitForEndOfFrame();
                float totalTip=0,totalRoot=0;
                foreach(var v in tracks){v.Measure(head,false);totalTip+=v.tipDelta;totalRoot+=v.rootDelta;}
                finalTip=totalTip/Mathf.Max(1,tipCount);
                peak=Mathf.Max(peak,finalTip);
                rootPeak=Mathf.Max(rootPeak,totalRoot/Mathf.Max(1,rootCount));
                samples++;yield return null;
            } while(Time.realtimeSinceStartup-began<duration);
            hair[name]=new JObject{{"peakTip",peak},{"endTip",finalTip},{"rootPeak",rootPeak},{"samples",samples}};
        }
        Phase("neutral");
        yield return CheckAppearance(c,data);
        yield return CheckZoomLimit(c,data);
        yield return CheckFaceTaps(c,data,false);
        data["faceTapPass"]=((bool?)data["desktopFaceTap"]?["pass"]??false) && ((bool?)data["portraitFaceTap"]?["pass"]??false);
        data["cheekPass"]=!(bool)cheek["hoverLeft"]["triggered"] && (bool)cheek["tapLeft"]["triggered"] && (bool)cheek["tapRight"]["triggered"] &&
            (float)cheek["tapLeft"]["leftDelta"]>.65f && (float)cheek["tapRight"]["rightDelta"]>.65f &&
            new[]{"tapLeft","tapRight"}.All(k=>(float)cheek[k]["renderedLidPeak"]>=90f && (float)cheek[k]["renderedOpenAfter"]<8f) &&
            !(bool)cheek["rest"]["triggered"];
        float swing=Mathf.Max((float)hair["swing"]["peakTip"],(float)hair["brake"]["peakTip"]);
        data["hairPass"]=tipCount>0 && rootCount>0 && swing>.008f &&
            (float)hair["swing"]["rootPeak"]<swing*.35f &&
            (float)hair["releaseHair"]["endTip"]<Mathf.Max(.012f,swing*.65f);
        data["coverPass"]=((bool?)data["cover"]["found"]??false) && !(bool)data["cover"]["coverAllowed"] && (bool)data["cover"]["headAllowed"];
        File.WriteAllText(path,data.ToString());
        Debug.Log("[Amadeus gestures] completed "+path);
        Application.Quit();
    }
    static IEnumerator CheckAppearance(AmadeusCompanion c,JObject data) {
        var decal=GameObject.Find("Kurisu contact shadow");
        var receiver=GameObject.Find("Shadow");
        var shadow=decal ? decal.GetComponent<MeshRenderer>() : null;
        var oldShadow=receiver ? receiver.GetComponent<MeshRenderer>() : null;
        data["shadowPass"]=shadow && shadow.enabled && oldShadow && !oldShadow.enabled;
        var lighting=ChibiLighting.Current;
        var appearance=c.RotationMenu;
        if(!lighting || !appearance){data["lightingPass"]=false;yield break;}
        int original=lighting.Level;
        var host=UnityEngine.Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(h=>h.enabled && h.radialMenuObject && h.radialMenuObject.activeInHierarchy);
        var circle=host ? host.radialMenuObject.GetComponent<Xamin.CircleSelector>() : null;
        if(!circle){data["lightingPass"]=false;yield break;}
        circle.Open();
        yield return new WaitForSecondsRealtime(.5f);
        var segments=circle.transform.Find("Buttons").GetComponentsInChildren<Xamin.Button>().Where(b=>b.id==ChibiRotationMenu.EntryId).ToArray();
        bool hasOldEntry=circle.transform.Find("Buttons").GetComponentsInChildren<Xamin.Button>().Any(b=>b.id=="amadeus-lighting");
        bool entryOnly=segments.Length==1 && !hasOldEntry && !appearance.TabOpen && (!appearance.BrightnessSlider || !appearance.BrightnessSlider.isActiveAndEnabled);
        data["lightingEntryOnly"]=entryOnly;
        if(entryOnly)segments[0].ExecuteAction();
        yield return new WaitForSecondsRealtime(.35f);
        bool visible=appearance.TabOpen && appearance.AngleSlider && appearance.AngleSlider.isActiveAndEnabled && appearance.BrightnessSlider && appearance.BrightnessSlider.isActiveAndEnabled;
        data["brightnessControls"]=visible;
        bool navigated=false;
        if(visible) {
            lighting.SetLevel(3,false);
            bool reached=TurnSlider(appearance.BrightnessSlider,4f/8f);
            bool up=lighting.Level==4 && ChibiLighting.ReadLevel()==4;
            reached=TurnSlider(appearance.BrightnessSlider,3f/8f) && reached;
            data["persistedChanges"]=up && lighting.Level==3 && ChibiLighting.ReadLevel()==3;
            data["percentLabel"]=appearance.BrightnessValue ? appearance.BrightnessValue.text : "";
            reached=ClickLightingButton(appearance.BackButton) && reached;
            yield return new WaitForSecondsRealtime(.45f);
            segments=circle.transform.Find("Buttons").GetComponentsInChildren<Xamin.Button>().Where(b=>b.id==ChibiRotationMenu.EntryId).ToArray();
            bool back=!appearance.TabOpen && circle.transform.localScale.x>.05f && segments.Length==1;
            if(back)segments[0].ExecuteAction();
            yield return new WaitForSecondsRealtime(.35f);
            navigated=reached && back && appearance.TabOpen && lighting.Level==3 && appearance.BrightnessValue.text=="95%";
            if(appearance.TabOpen)ClickLightingButton(appearance.BackButton);
        }
        data["lightingTabNavigation"]=navigated;
        circle.Close();
        yield return new WaitForSecondsRealtime(.4f);
        lighting.SetLevel(0,false);float low=lighting.PortraitIntensity;CaptureDesktop(c.View,"gesture-light-low.png");
        lighting.SetLevel(8,false);float high=lighting.PortraitIntensity;CaptureDesktop(c.View,"gesture-light-high.png");
        lighting.SetLevel(original,true);CaptureDesktop(c.View,"gesture-appearance.png");
        data["portraitIntensities"]=new JArray(low,lighting.PortraitIntensity,high);
        data["lightingPass"]=entryOnly && visible && navigated && ((bool?)data["persistedChanges"]??false) && lighting.Level==original && high>low && low>0;
        if(shadow) {
            bool initialDrag=c.Actor.GetBool("isDragging");
            float until=Time.realtimeSinceStartup+.55f;
            do {c.Actor.SetBool("isDragging",true);yield return null;} while(Time.realtimeSinceStartup<until);
            yield return new WaitForEndOfFrame();
            bool hidden=!shadow.enabled;
            c.Actor.SetBool("isDragging",initialDrag);
            yield return new WaitForSecondsRealtime(.65f);
            data["shadowLiftAndReturn"]=hidden && shadow.enabled;
        }
    }
    static bool ClickLightingButton(Button button) {
        var events=UnityEngine.EventSystems.EventSystem.current;
        if(!events || !button || !button.isActiveAndEnabled)return false;
        var canvas=button.GetComponentInParent<Canvas>().rootCanvas;
        var camera=canvas.renderMode==RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var pointer=new UnityEngine.EventSystems.PointerEventData(events);
        pointer.position=RectTransformUtility.WorldToScreenPoint(camera,button.transform.position);
        var hits=new List<UnityEngine.EventSystems.RaycastResult>();
        events.RaycastAll(pointer,hits);
        if(hits.Count==0 || hits[0].gameObject.GetComponentInParent<Button>()!=button)return false;
        button.OnPointerClick(pointer);
        return true;
    }
}
