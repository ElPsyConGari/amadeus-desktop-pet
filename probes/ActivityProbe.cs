using System;
using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    public static readonly bool ActivityCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-activity-check")>=0 ||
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
}
