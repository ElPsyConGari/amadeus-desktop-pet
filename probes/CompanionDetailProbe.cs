using System;
using System.Collections;
using System.Linq;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Kirurobo;

public static partial class AmadeusProbe {
    internal static bool DetailCheck {get{return Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-detail-check")>=0;}}
    static IEnumerator CheckDetails(AmadeusCompanion c){
        var info=new JObject();var win=UniWindowController.current;
        var big=AvatarBigScreenHandler.ActiveHandlers.First(h=>h.avatarAnimator==c.Actor);
        var far=new Vector2(-3000,-3000);DetailPhase(far,Vector2.zero,false);
        try{
            yield return new WaitForSecondsRealtime(1.8f);
            if(!BindProbeWindow(win,big,info))yield break;
            var mon=MonitorFor(WindowRect(win));var scale=new Vector2(win.clientSize.x/Screen.width,win.clientSize.y/Screen.height);
            win.windowPosition=mon.center-Vector2.Scale(c.Eyes,scale);
            var wear=typeof(ChibiWardrobe).GetMethod("Wear",Private);
            wear.Invoke(c.Wardrobe,new object[]{12,false});
            yield return new WaitForSecondsRealtime(.55f);
            var ears=new JObject();info["ears"]=ears;
            foreach(var side in new[]{1,-1}){
                var p=c.Ears.SamplePoint(side);var sideData=new JObject();ears[side.ToString()]=sideData;
                sideData["hit"]=c.Ears.Hit(p);sideData["p"]=XY(p);
                DetailPhase(p,Vector2.zero,true);float until=Time.unscaledTime+2.15f;bool released=false;
                float opposite=0,peak1=0,peak2=0,minBetween=100,blush=0;int pulses=0;bool above=false;
                while(Time.unscaledTime<until){
                    yield return new WaitForEndOfFrame();
                    float w=c.Ears.Weight(side);bool raised=w>15;
                    if(raised && !above)pulses++;
                    above=raised;if(pulses==1){peak1=Mathf.Max(peak1,w);if(!raised)minBetween=Mathf.Min(minBetween,w);}
                    if(pulses==2)peak2=Mathf.Max(peak2,w);
                    opposite=Mathf.Max(opposite,c.Ears.Weight(-side));blush=Mathf.Max(blush,c.GetComponent<ChibiPatBlush>().Weight);
                    if(detailPrevious && !released){DetailPhase(far,Vector2.zero,false);released=true;}
                }
                sideData["pulses"]=pulses;sideData["peaks"]=new JArray(peak1,peak2);sideData["opposite"]=opposite;sideData["blush"]=blush;
            }
            wear.Invoke(c.Wardrobe,new object[]{0,false});
            info["labMiss"]=c.Ears.Hit(c.Ears.SamplePoint(1))==0;
            var idle=new JObject();info["idle"]=idle;
            foreach(var k in new[]{ChibiReactionKind.CheckCuff,ChibiReactionKind.TraceFormula,ChibiReactionKind.SketchNotes,ChibiReactionKind.LoosenShoulders}){
                var wrist=c.Actor.GetBoneTransform(HumanBodyBones.RightHand);
                var hip=c.Actor.GetBoneTransform(HumanBodyBones.Hips);var rest=hip.InverseTransformPoint(wrist.position);
                c.Reactions.PlayIdle(k);yield return new WaitForSecondsRealtime(1.18f);
                idle[k.ToString()]=c.Reactions.Kind==k && Vector3.Distance(rest,hip.InverseTransformPoint(wrist.position))>.03f;
                bool writing=k==ChibiReactionKind.TraceFormula || k==ChibiReactionKind.SketchNotes;
                if(writing){
                    var prop=GameObject.Find("Kurisu study props");
                    idle[k.ToString()]=(bool)idle[k.ToString()] && prop && prop.GetComponent<MeshFilter>().sharedMesh.vertexCount>20;
                }
                DetailPhase(c.Eyes,Vector2.zero,false);yield return new WaitForSecondsRealtime(.45f);
                if(writing)idle[k.ToString()]=(bool)idle[k.ToString()] && !GameObject.Find("Kurisu study props");
                DetailPhase(far,Vector2.zero,false);yield return new WaitForSecondsRealtime(.20f);
            }
            var target=mon.center+new Vector2(mon.width*.30f,mon.height*.10f);
            var clock=typeof(AmadeusCompanion).GetField("nextVisit",Private);
            float end=Time.unscaledTime+10f;bool visited=false;Vector2 initial=win.windowPosition;
            DetailPhase((target-win.windowPosition)/scale,Vector2.zero,false);yield return new WaitForSecondsRealtime(.15f);
            clock.SetValue(c,Time.unscaledTime-.01f);
            while(Time.unscaledTime<end){
                DetailPhase((target-win.windowPosition)/scale,Vector2.zero,false);yield return new WaitForEndOfFrame();
                if(c.VisitingPointer)visited=true;else if(visited)break;
            }
            info["visit"]=new JObject{{"started",visited},{"arrived",visited&&!c.VisitingPointer},{"windowMoved",(win.windowPosition-initial).magnitude},
              {"distanceToPointer",Vector2.Distance(win.windowPosition+Vector2.Scale(c.Eyes,scale),target)},{"gazeRadius",GazeRange.Radius(c.Height)*scale.x}};
            DetailPhase(far,Vector2.zero,false);win.windowPosition=mon.center-Vector2.Scale(c.Eyes,scale);
            var bubble=AvatarBubbleHandler.ActiveHandlers.First(h=>(Animator)typeof(AvatarBubbleHandler).GetField("animator",Private).GetValue(h)==c.Actor);
            if(!c.Actor.GetBool(bubble.animatorParameter))bubble.ToggleBubbleFromUI();
            yield return new WaitForSecondsRealtime(1.2f);
            var seat=GameObject.Find("BarObject/Macaroon");var rows=new JArray();info["cushion"]=rows;
            var hips=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Hips);
            float untilPad=Time.unscaledTime+9f;
            while(Time.unscaledTime<untilPad){
                yield return new WaitForEndOfFrame();
                var anims=c.Actor.GetCurrentAnimatorClipInfo(0);
                rows.Add(new JArray(Math.Round(Time.unscaledTime,3),XY(c.Eyes),XY(c.View.WorldToScreenPoint(hips.position)),
                    seat?XY(c.View.WorldToScreenPoint(seat.transform.position)):null,XY(win.windowPosition),anims.Length>0?anims[0].clip.name:"",
                    c.RestSkinOffset.y,c.ReclinedOnEdge));
            }
            if(c.Actor.GetBool(bubble.animatorParameter))bubble.ToggleBubbleFromUI();
            wear.Invoke(c.Wardrobe,new object[]{12,false});
            big.ToggleBigScreenFromUI();yield return WaitForCamera(big,true);
            yield return new WaitForSecondsRealtime(.4f);
            yield return new WaitForEndOfFrame();
            var bounds=AvatarPixels(c);var rect=WindowRect(win);
            info["portrait"]=new JObject{{"client",new JArray(Screen.width,Screen.height)},{"window",BoundsData(rect)},
                {"actor",BoundsData(bounds)},{"eyes",XY(c.Eyes)}};
            CaptureDesktop(c.View,"detail-portrait.png");
            var frames=new JArray();info["portraitViews"]=frames;
            foreach(int angle in new[]{0,-55,55}){
                c.Turntable.SetYaw(angle);c.Reactions.Play(ChibiReactionKind.Cute);
                yield return new WaitForSecondsRealtime(.78f);yield return new WaitForEndOfFrame();
                var r=AvatarPixels(c);ActivityFrame("portrait-client-"+angle);
                frames.Add(new JObject{{"yaw",angle},{"bounds",BoundsData(r)},{"height",Screen.height},{"width",Screen.width}});
            }
            info["passed"]=ears.Properties().All(x=>(int)x.Value["pulses"]==2 && (float)x.Value["opposite"]==0 &&
                (float)x.Value["blush"]>0) && (bool)info["labMiss"] && idle.Properties().All(x=>(bool)x.Value) && (bool)info["visit"]["arrived"];
        }finally{
            detailDrive=detailHeld=detailPrevious=false;
            File.WriteAllText(Path.Combine(Output,"detail-check.json"),info.ToString());Application.Quit();
        }
    }
}
