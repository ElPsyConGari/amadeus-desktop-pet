using System;
using System.Collections;
using System.IO;
using System.Linq;
using Kirurobo;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    static bool MaidVisible(JObject state,int maidCount,string outfit){
        return maidCount>=3 && (int?)state["visibleMaid"]==(outfit=="maid"?maidCount:0) &&
            (int?)state["visibleKhaki"]==(outfit=="khaki"?6:0) && (int?)state["visibleOriginal"]==(outfit=="lab"?6:0);
    }

    static float MaidViews(AmadeusCompanion c,string outfit){
        var camera=c.View;var t=camera.transform;var original=t.position;var orientation=t.rotation;
        var pivot=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Hips).position;
        var rig=c.Vrm.Humanoid;
        float hipWidth=Vector3.Distance(rig.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position,
                                        rig.GetBoneTransform(HumanBodyBones.RightUpperLeg).position);
        float px=Vector2.Distance(camera.WorldToScreenPoint(pivot),camera.WorldToScreenPoint(pivot+t.right*hipWidth));
        string stem=outfit=="lab"?"maid/lab-":"maid/";
        CaptureDesktop(camera,stem+"front.png");
        try{
            var side=Quaternion.AngleAxis(-90f,Vector3.up);
            t.SetPositionAndRotation(pivot+side*(original-pivot),side*orientation);
            CaptureDesktop(camera,stem+"side.png");
            if(outfit=="lab")return px;
            var yaw=Quaternion.AngleAxis(-38f,Vector3.up);
            t.SetPositionAndRotation(pivot+yaw*(original-pivot),yaw*orientation);
            CaptureDesktop(camera,"maid/three-quarter.png");
            var rear=Quaternion.AngleAxis(153f,Vector3.up);
            t.SetPositionAndRotation(pivot+rear*(original-pivot),rear*orientation);
            CaptureDesktop(camera,"maid/rear-quarter.png");
        }finally{t.SetPositionAndRotation(original,orientation);}
        return px;
    }

    static IEnumerator MaidSeat(AmadeusCompanion c,string folder,JObject report){
        var actor=c.Actor;var win=UniWindowController.current;
        var big=UnityEngine.Object.FindObjectsByType<AvatarBigScreenHandler>(FindObjectsInactive.Include,FindObjectsSortMode.None).FirstOrDefault(h=>h.avatarAnimator==actor);
        if(!big || !BindProbeWindow(win,big,report)){report["error"]="private window not bound";yield break;}
        restWindow=new IntPtr((long)report["unityWindow"]);
        MoveRestWindow(win,0);
        float until=Time.realtimeSinceStartup+1.2f;
        do{
            actor.SetBool("isSitting",true);actor.SetBool("isWindowSit",false);actor.SetBool("isTaskbarSit",false);
            actor.CrossFadeInFixedTime(Animator.StringToHash("Base Layer.Sitting"),0f,0,3.6f,0f);yield return null;
        }while(Time.realtimeSinceStartup<until);
        yield return new WaitForEndOfFrame();
        var seated=RestSample(c,folder,"seated","Sitting",.18f);report["seated"]=seated;
        var gaps=(JObject)seated["taskbarClearanceByMesh"];
        var skirt=gaps.Properties().FirstOrDefault(x=>x.Name.StartsWith("White coat") && x.Name.EndsWith(" [Maid]"));
        report["hemClearancePx"]=skirt==null ? (JToken)null : skirt.Value;
        report["seatPass"]=(bool?)seated["stateMatched"]==true && (bool?)seated["contact"]["seatPass"]==true &&
            (bool?)seated["framebuffer"]["pass"]==true && skirt!=null && (float)skirt.Value>=-2f;
    }

    static IEnumerator CheckMaid(AmadeusCompanion c){
        bool restart=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-wardrobe-restart")>=0;
        string file=Path.Combine(Output,restart?"maid-restart-check.json":"maid-check.json");
        string folder=Path.Combine(Output,"maid");Directory.CreateDirectory(folder);
        var result=new JObject{{"passed",false},{"version",c.Vrm.Vrm.Meta.Version}};
        yield return new WaitForSecondsRealtime(2f);
        var raw=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var names=raw.Where(r=>r.name.EndsWith(" [Maid]")).Select(r=>r.name).ToArray();
        result["maidPieces"]=new JArray(names);
        var cfg=Path.Combine(PetChatProfile.DirectoryPath,"kurisu-outfit.txt");
        if(!c.Wardrobe || names.Length<3){
            result["error"]="missing wardrobe or maid renderers";
        }else if(restart){
            ClothingState(c,result);
            result["passed"]=File.Exists(cfg) && File.ReadAllText(cfg).Trim()=="maid" && MaidVisible(result,names.Length,"maid");
        }else{
            var host=UnityEngine.Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
                .First(h=>h.enabled && h.radialMenuObject && h.radialMenuObject.activeInHierarchy);
            var ring=host.radialMenuObject.GetComponent<Xamin.CircleSelector>();
            var face=raw.First(r=>r.name.StartsWith("Face ·"));
            var initial=new JObject();ClothingState(c,initial);result["initial"]=initial;
            bool ok=MaidVisible(initial,names.Length,"lab");
            yield return new WaitForEndOfFrame();initial["hipWidthPx"]=MaidViews(c,"lab");
            foreach(string key in new[]{"miss","maid","khaki","maidAgain","lab","savedMaid"}){
                int index=key=="lab"?0:key=="khaki"?1:12;
                string expected=key=="miss" || index==0?"lab":index==1?"khaki":"maid";
                var item=new JObject();result[key]=item;
                string before=File.Exists(cfg)?File.ReadAllText(cfg):null;
                yield return ClothingDrop(c,ring,index,key!="miss",item,"drag");
                string after=File.Exists(cfg)?File.ReadAllText(cfg):null;
                bool matches=MaidVisible(item,names.Length,expected) && (bool?)item["heldIcon"]==true &&
                    (bool?)item["noHeldIcon"]==true && face.enabled && face.gameObject.activeInHierarchy &&
                    (key=="miss"?before==after:after!=null && after.Trim()==expected);
                item["pass"]=matches;ok &= matches;
                if(key=="maid" && matches){
                    yield return new WaitForSecondsRealtime(.42f);yield return new WaitForEndOfFrame();item["hipWidthPx"]=MaidViews(c,"maid");
                }
            }
            if(ok)yield return MaidSeat(c,folder,result);
            result["passed"]=ok && (bool?)result["seatPass"]==true;
        }
        File.WriteAllText(file,result.ToString());Application.Quit();
    }
}
