using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.EventSystems;

public static partial class AmadeusProbe
{
    static readonly bool MaidCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-maid-check")>=0;
    public static readonly bool UtilitiesCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-utilities-check")>=0;
    static readonly bool ActionsCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-actions-check")>=0;
    static readonly bool ResetCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-reset-check")>=0;
    public static readonly bool WardrobeCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-wardrobe-check")>=0 || MaidCheck || RotationCheck || UtilitiesCheck || ActionsCheck || ResetCheck;
    static bool driveHem,holdHem;
    static Vector2 hemDesktop;
    public static void HemInput(ref bool carried,ref Vector2 desktop){
        if(driveHem){carried=holdHem;desktop=hemDesktop;}
    }
    public static void WardrobeInput(ref Vector2 cursor,ref bool down,ref bool held,ref bool up){
        DetailInput(ref cursor,ref down,ref held,ref up);
    }

    static readonly string[] HemKeys={"HemSweepRight","HemSweepLeft","HemFrontLeft","HemFrontRight","HemBack","JacketLiftLeft","JacketLiftRight"};
    // Capture both versions of the same skinned frame so breathing, the carry
    // animation, and any bone motion cancel out of the fabric measurement.
    static JObject MeasureHem(AmadeusCompanion c,SkinnedMeshRenderer[] skins){
        var groups=new[]{"frontLeft","frontRight","back","beltLevel","upperBody"};
        var count=new int[groups.Length];var sum=new Vector3[groups.Length];var peak=new float[groups.Length];
        var magnitude=new float[groups.Length];var keys=new JObject();float mismatch=0;
        var hips=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Hips);
        var left=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        var right=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var across=(left.position-right.position).normalized;float span=Vector3.Distance(left.position,right.position);
        var up=(c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Neck).position-hips.position).normalized;
        var front=Vector3.Cross(up,across).normalized;
        if(Vector3.Dot(front,c.View.transform.forward)>0)front=-front;
        var baked=new Mesh();
        try{
            foreach(var skin in skins){
                var mesh=skin.sharedMesh;var ids=new List<int>();var weights=new List<float>();
                for(int i=0;i<mesh.blendShapeCount;i++){
                    string name=mesh.GetBlendShapeName(i);
                    string key=HemKeys.FirstOrDefault(k=>name.EndsWith(k,StringComparison.Ordinal));
                    if(key==null)continue;
                    float weight=skin.GetBlendShapeWeight(i);
                    if(keys[key]!=null)mismatch=Mathf.Max(mismatch,Mathf.Abs((float)keys[key]-weight));
                    keys[key]=weight;ids.Add(i);weights.Add(weight);
                }
                if(ids.Count==0)continue;
                skin.BakeMesh(baked);var posed=baked.vertices;
                Vector3[] neutral;
                try{
                    foreach(var i in ids)skin.SetBlendShapeWeight(i,0f);
                    skin.BakeMesh(baked);neutral=baked.vertices;
                }finally{for(int i=0;i<ids.Count;i++)skin.SetBlendShapeWeight(ids[i],weights[i]);}
                var bind=mesh.vertices;
                for(int i=0;i<neutral.Length;i++){
                    int group;
                    if(bind[i].y<.515f){
                        var v=BakedToWorld(skin,neutral[i])-hips.position;
                        group=Vector3.Dot(v,front)<0f?2:Vector3.Dot(v,across)>0f?0:1;
                    }else if(bind[i].y>=.545f && bind[i].y<=.605f)group=3;
                    else if(bind[i].y>=.745f)group=4;
                    else continue;
                    var d=skin.transform.rotation*(posed[i]-neutral[i])*(100f/span);
                    var local=new Vector3(Vector3.Dot(d,across),Vector3.Dot(d,up),Vector3.Dot(d,front));
                    count[group]++;sum[group]+=local;magnitude[group]+=d.magnitude;
                    peak[group]=Mathf.Max(peak[group],d.magnitude);
                }
            }
        }finally{UnityEngine.Object.Destroy(baked);}
        var result=new JObject{{"shapeWeights",keys},{"betweenMeshWeightError",mismatch}};
        for(int i=0;i<count.Length;i++){
            var avg=sum[i]/Math.Max(count[i],1);
            result[groups[i]]=new JObject{{"vertices",count[i]},{"meanXYZPct",new JArray(avg.x,avg.y,avg.z)},
                {"meanDistancePct",magnitude[i]/Math.Max(count[i],1)},{"maxDistancePct",peak[i]}};
        }
        return result;
    }
    static Texture2D HemPhoto(AmadeusCompanion c){
        var vrm=c.Vrm.Humanoid;
        var hips=c.View.WorldToScreenPoint(vrm.GetBoneTransform(HumanBodyBones.Hips).position);
        float span=Vector2.Distance(c.View.WorldToScreenPoint(vrm.GetBoneTransform(HumanBodyBones.LeftUpperArm).position),
            c.View.WorldToScreenPoint(vrm.GetBoneTransform(HumanBodyBones.RightUpperArm).position));
        int w=Mathf.Clamp(Mathf.CeilToInt(span*2.4f),32,Screen.width),h=Mathf.Clamp(Mathf.CeilToInt(span*2.0f),32,Screen.height);
        var rect=new Rect(Mathf.Clamp(Mathf.RoundToInt(hips.x-w*.5f),0,Screen.width-w),
            Mathf.Clamp(Mathf.RoundToInt(hips.y-h*.47f),0,Screen.height-h),w,h);
        var old=RenderTexture.active;var photo=new Texture2D(w,h,TextureFormat.RGBA32,false);
        try{
            RenderTexture.active=null;photo.ReadPixels(rect,0,0);photo.Apply();return photo;
        }catch{UnityEngine.Object.Destroy(photo);throw;}
        finally{RenderTexture.active=old;}
    }
    static void HemPicture(AmadeusCompanion c,string folder,string name){
        var photo=HemPhoto(c);
        try{File.WriteAllBytes(Path.Combine(folder,name+".png"),photo.EncodeToPNG());}
        finally{UnityEngine.Object.Destroy(photo);}
    }
    sealed class HemMovie : IDisposable{
        readonly AmadeusCompanion owner;
        readonly List<Texture2D> images=new List<Texture2D>();
        readonly JArray frames=new JArray();
        readonly float began=Time.realtimeSinceStartup;
        float nextShot;string previous;
        public HemMovie(AmadeusCompanion c){owner=c;}
        public void Record(string phase){
            float time=Time.realtimeSinceStartup-began;
            if(phase==previous && time<nextShot)return;
            images.Add(HemPhoto(owner));frames.Add(new JObject{{"time",time},{"phase",phase}});
            nextShot=time+.075f;previous=phase;
        }
        public void Save(string folder){
            var path=Path.Combine(folder,"sequence");Directory.CreateDirectory(path);
            for(int i=0;i<images.Count;i++){
                var name=i.ToString("000")+".png";
                File.WriteAllBytes(Path.Combine(path,name),images[i].EncodeToPNG());frames[i]["file"]=name;
            }
            File.WriteAllText(Path.Combine(path,"frames.json"),frames.ToString());
        }
        public void Dispose(){foreach(var image in images)UnityEngine.Object.Destroy(image);}
    }
    static IEnumerator HemTravel(float dx,float seconds,HemMovie movie,string phase){
        var start=hemDesktop;
        float t=0f;
        while(t<seconds){
            t+=Time.unscaledDeltaTime;
            hemDesktop=start+Vector2.right*dx*Mathf.Clamp01(t/seconds);
            yield return new WaitForEndOfFrame();
            movie.Record(phase);
            yield return null;
        }
        yield return new WaitForEndOfFrame();
    }
    static IEnumerator CheckHem(AmadeusCompanion c,JObject result){
        var skins=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r=>r.enabled &&
            r.name.EndsWith(" [Khaki]") && r.sharedMesh && r.sharedMesh.blendShapeCount>0).ToArray();
        string folder=Path.Combine(Output,"wardrobe-hem");Directory.CreateDirectory(folder);
        var frames=new JObject();result["samples"]=frames;
        using(var movie=new HemMovie(c))
        try{
            driveHem=true;holdHem=false;hemDesktop=new Vector2(800,480);
            yield return new WaitForSecondsRealtime(.25f);yield return new WaitForEndOfFrame();
            Vector2 torso=c.View.WorldToScreenPoint(c.Actor.GetBoneTransform(HumanBodyBones.Spine).position);
            result["torsoRoutesToCarry"]=c.Limbs.Pick(torso)<0 && !c.AtHead(torso) && RoutedToWindow(c,torso);
            frames["rest"]=MeasureHem(c,skins);HemPicture(c,folder,"rest");
            yield return HemTravel(0f,.20f,movie,"rest");
            holdHem=true;
            yield return HemTravel(0f,.10f,movie,"rest");
            yield return HemTravel(350f,.36f,movie,"right");
            frames["right"]=MeasureHem(c,skins);HemPicture(c,folder,"right");
            yield return HemTravel(-440f,.42f,movie,"left");
            frames["left"]=MeasureHem(c,skins);HemPicture(c,folder,"left");
            holdHem=false;
            yield return HemTravel(0f,.09f,movie,"release");
            frames["release"]=MeasureHem(c,skins);
            yield return HemTravel(0f,1.45f,movie,"release");
            frames["settled"]=MeasureHem(c,skins);HemPicture(c,folder,"settled");
            movie.Save(folder);
        }finally{driveHem=holdHem=false;}
        bool pass=(bool)result["torsoRoutesToCarry"] && HemKeys.Where(k=>k.StartsWith("Hem",StringComparison.Ordinal))
            .All(k=>frames["right"]["shapeWeights"][k]!=null);
        var lateral=new List<float>();var spread=new List<float>();
        foreach(string side in new[]{"right","left"}){
            var m=frames[side];float low=1e6f,high=-1e6f,delta=0,hemDistance=0f;
            foreach(string group in new[]{"frontLeft","frontRight","back"}){
                float x=(float)m[group]["meanXYZPct"][0];
                low=Mathf.Min(low,x);high=Mathf.Max(high,x);delta+=x;
                hemDistance+=(float)m[group]["meanDistancePct"]/3f;
                pass &= (int)m[group]["vertices"]>=8 && (float)m[group]["meanDistancePct"]>.12f;
            }
            lateral.Add(delta/3f);spread.Add(high-low);
            // In a whole-body carry the waist follows the torso. A little
            // local give is consistent with that; this is a relative test.
            pass &= (float)m["betweenMeshWeightError"]<.001f && (int)m["beltLevel"]["vertices"]>8 &&
                (float)m["beltLevel"]["meanDistancePct"]<.75f*hemDistance+.3f &&
                (int)m["upperBody"]["vertices"]>8 && (float)m["upperBody"]["meanDistancePct"]<.25f*hemDistance+.2f;
        }
        float settled=0f;
        foreach(string group in new[]{"frontLeft","frontRight","back"})
            settled=Mathf.Max(settled,Mathf.Abs((float)frames["settled"][group]["meanDistancePct"]-
                (float)frames["rest"][group]["meanDistancePct"]));
        result["regionalSpreadPct"]=new JArray(spread);result["directionMeanPct"]=new JArray(lateral);
        result["settledPct"]=settled;
        result["carryPass"]=pass && lateral[0]*lateral[1]<0f && spread.Max()>.12f && settled<.16f;
    }

    // Track the same exterior fabric points from a relaxed stance through a
    // real one-wrist drag. This measures skin and morphs together relative
    // to the pelvis, independently from window movement and breathing.
    sealed class WaistCloth : IDisposable{
        sealed class Panel {
            public SkinnedMeshRenderer skin;
            public Vector3[] rest;
            public int[] ids,bands;
        }
        readonly List<Panel> panels=new List<Panel>();
        readonly Mesh baked=new Mesh();
        readonly Transform pelvis;
        readonly Vector3 up,across;
        readonly float span;
        public WaistCloth(AmadeusCompanion c){
            var rig=c.Vrm.Humanoid;
            pelvis=rig.GetBoneTransform(HumanBodyBones.Hips);
            var l=pelvis.InverseTransformPoint(rig.GetBoneTransform(HumanBodyBones.LeftUpperArm).position);
            var r=pelvis.InverseTransformPoint(rig.GetBoneTransform(HumanBodyBones.RightUpperArm).position);
            span=Vector3.Distance(l,r);across=(l-r).normalized;
            up=pelvis.InverseTransformPoint(rig.GetBoneTransform(HumanBodyBones.Neck).position).normalized;
            foreach(var skin in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(s=>s.enabled && s.name.EndsWith(" [Khaki]"))){
                var mesh=skin.sharedMesh;var local=mesh.vertices;var material=skin.sharedMaterials;
                var cloth=new HashSet<int>();
                for(int i=0;i<material.Length;i++){
                    if(material[i] && material[i].name.StartsWith("Khaki canvas"))cloth.UnionWith(mesh.GetTriangles(i));
                }
                if(cloth.Count==0)continue;
                var rest=Points(skin);var ids=new List<int>();var bands=new List<int>();
                foreach(int i in cloth){
                    var bind=local[i];float side=Vector3.Dot(rest[i],across)/span;
                    // Track the outer half of each actual body panel. The
                    // sleeve/cuff in bind pose is well above these zones.
                    if(Mathf.Abs(side)<.34f || Mathf.Abs(side)>.82f)continue;
                    int band=bind.y>=.54f && bind.y<=.615f ? 0 : bind.y>=.412f && bind.y<=.483f ? 1 : -1;
                    if(band<0)continue;
                    ids.Add(i);bands.Add((side>0?0:2)+band);
                }
                if(ids.Count>0)panels.Add(new Panel{skin=skin,rest=rest,ids=ids.ToArray(),bands=bands.ToArray()});
            }
        }
        Vector3[] Points(SkinnedMeshRenderer skin){
            skin.BakeMesh(baked);
            return baked.vertices.Select(v=>pelvis.InverseTransformPoint(BakedToWorld(skin,v))).ToArray();
        }
        public JObject Sample(){
            var bands=new[]{"leftWaist","leftHem","rightWaist","rightHem"};var result=new JObject();
            var count=new int[4];var rise=new float[4];var side=new float[4];var motion=new float[4];
            foreach(var panel in panels){
                var now=Points(panel.skin);
                for(int i=0;i<panel.ids.Length;i++){
                    int id=panel.ids[i],b=panel.bands[i];
                    var delta=(now[id]-panel.rest[id])*(100f/span);count[b]++;
                    rise[b]+=Vector3.Dot(delta,up);side[b]+=Vector3.Dot(delta,across)*(b<2?1f:-1f);
                    motion[b]+=delta.magnitude;
                }
            }
            for(int b=0;b<bands.Length;b++){
                int n=Math.Max(1,count[b]);result[bands[b]]=new JObject{{"vertices",count[b]},
                    {"risePct",rise[b]/n},{"outPct",side[b]/n},{"distancePct",motion[b]/n}};
            }
            return result;
        }
        public void Dispose(){UnityEngine.Object.Destroy(baked);}
    }
    static IEnumerator CheckRaisedWaist(AmadeusCompanion c,JObject report){
        var record=new JObject();report["armToWaist"]=record;bool passed=true;
        try{
            foreach(int arm in new[]{1,0}){
                bool left=arm==0;string own=left?"left":"right",other=left?"right":"left";
                var side=new JObject();record[own]=side;
                var upper=left?HumanBodyBones.LeftUpperArm:HumanBodyBones.RightUpperArm;
                var lower=left?HumanBodyBones.LeftLowerArm:HumanBodyBones.RightLowerArm;
                var hand=left?HumanBodyBones.LeftHand:HumanBodyBones.RightHand;
                yield return new WaitForEndOfFrame();
                Vector2 sh=ArmBone(c,upper,true),el=ArmBone(c,lower,true),wrist=ArmBone(c,hand,true);
                float length=Vector2.Distance(wrist,el)+Vector2.Distance(el,sh);
                float sign=Mathf.Sign(sh.x-ArmBone(c,HumanBodyBones.Chest,true).x);
                var start=c.Limbs.Anchor(arm);var cursor=start;bool route=true;
                using(var cloth=new WaistCloth(c)){
                    DetailPhase(start,Vector2.zero,true);yield return new WaitForSecondsRealtime(.10f);
                    foreach(int degrees in new[]{45,90,120}){
                        float radians=degrees/GazeRange.DegreesPerRadian;
                        var at=start+sh-wrist+new Vector2(sign*Mathf.Sin(radians),-Mathf.Cos(radians))*length*1.3f;
                        DetailPhase(cursor,at-cursor,true);cursor=at;
                        yield return new WaitForSecondsRealtime(.8f);yield return new WaitForEndOfFrame();
                        var direction=ArmBone(c,hand,true)-ArmBone(c,upper,true);
                        float angle=Mathf.Atan2(sign*direction.x,-direction.y)*GazeRange.DegreesPerRadian;
                        var sample=cloth.Sample();side[degrees.ToString()]=sample;
                        sample["angle"]=angle;sample["activeLimb"]=c.Limbs.Active;
                        route &= c.Limbs.Active==arm && !c.Actor.GetBool("isDragging") && Mathf.Abs(angle-degrees)<12f;
                    }
                    DetailPhase(cursor,Vector2.zero,false);yield return new WaitForSecondsRealtime(1.20f);
                    yield return new WaitForEndOfFrame();
                    side["release"]=cloth.Sample();
                }
                var high=side["120"];float waist=(float)high[own+"Waist"]["risePct"],hem=(float)high[own+"Hem"]["risePct"];
                bool follows=waist>=4f && hem>=7f && waist>(float)high[other+"Waist"]["risePct"]+2f &&
                    hem>(float)high[other+"Hem"]["risePct"]+3f;
                var bands=new[]{own+"Waist",own+"Hem",other+"Waist",other+"Hem"};
                bool returned=c.Limbs.Active<0 && bands.All(b=>(float)side["release"][b]["distancePct"]<1f);
                bool populated=bands.All(b=>(int)high[b]["vertices"]>=20);
                side["returned"]=returned;side["routed"]=route;side["pass"]=route && populated && follows && returned;
                passed &= (bool)side["pass"];
            }
        }finally{detailDrive=detailHeld=detailPrevious=false;}
        record["pass"]=passed;
    }

    static void ClothingState(AmadeusCompanion c,JObject result) {
        var visible=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r=>r.enabled).ToArray();
        result["khaki"]=c.Wardrobe.WearsKhaki;
        result["visibleMaid"]=visible.Count(r=>r.name.EndsWith(" [Maid]"));
        result["visibleKhaki"]=visible.Count(r=>r.name.EndsWith(" [Khaki]"));
        result["visibleOriginal"]=visible.Count(r=>!r.name.EndsWith(" [Khaki]") && !r.name.EndsWith(" [Maid]") &&
            new[]{"White coat","Coat sleeves","Lapel |","Round-toe shoes","Burgundy necktie","Shirt |"}.Any(k=>r.name.StartsWith(k)));
    }
    static void CaptureClothingTray(Vector2 center,string file="wardrobe-menu.png",int requestedWidth=440,int requestedHeight=255) {
        int width=Mathf.Min(Screen.width,requestedWidth),height=Mathf.Min(Screen.height,requestedHeight);
        var area=new Rect(Mathf.Clamp(Mathf.Round(center.x-width*.5f),0,Screen.width-width),
            Mathf.Clamp(Mathf.Round(center.y-height*.5f),0,Screen.height-height),width,height);
        var old=RenderTexture.active;
        var frame=new Texture2D(width,height,TextureFormat.RGBA32,false);
        try{
            RenderTexture.active=null;frame.ReadPixels(area,0,0);frame.Apply();
            File.WriteAllBytes(Path.Combine(Output,file),frame.EncodeToPNG());
        }finally{RenderTexture.active=old;UnityEngine.Object.Destroy(frame);}
    }
    static IEnumerator ClothingDrop(AmadeusCompanion c,Xamin.CircleSelector ring,int index,bool onActor,JObject result,string method) {
        bool isOutfit=index<2 || index==12;
        bool isAction=index==10 || index==11 || (index>=19 && index<=21);
        bool inventory=isOutfit || index<4;
        string entryId=inventory?ChibiWardrobe.EntryId:ChibiWardrobe.PerformanceEntryId;
        ring.Open();yield return new WaitForSecondsRealtime(.45f);
        var entries=ring.transform.Find("Buttons").GetComponentsInChildren<Xamin.Button>();
        var entry=entries.FirstOrDefault(b=>b.id==entryId);
        if(!entry || entries.Count(b=>b.id==ChibiWardrobe.EntryId)!=1 || entries.Count(b=>b.id==ChibiWardrobe.PerformanceEntryId)!=1){
            result["error"]="missing or duplicate inventory or performance entry";yield break;
        }
        result["entry"]=entryId;
        entry.ExecuteAction();yield return new WaitForSecondsRealtime(.24f);
        {
            string tabName=isOutfit?"Outfits tab":index<4?"Items tab":isAction?"Actions tab":"Expressions tab";
            var tab=GameObject.Find(tabName);
            var ee=EventSystem.current;
            if(!tab || !ee){result["error"]="missing "+tabName;yield break;}
            var activeTabs=tab.transform.parent.GetComponentsInChildren<UnityEngine.UI.Button>()
                .Where(b=>b.name.EndsWith(" tab")).OrderBy(b=>((RectTransform)b.transform).anchoredPosition.x)
                .Select(b=>b.name).ToArray();
            result["visibleTabs"]=new JArray(activeTabs);
            if(!activeTabs.SequenceEqual(inventory ? new[]{"Items tab","Outfits tab"} : new[]{"Expressions tab","Actions tab"})){
                result["error"]="mixed menu tabs";yield break;
            }
            var surface=tab.GetComponentInParent<Canvas>().rootCanvas;
            var click=new PointerEventData(ee){button=PointerEventData.InputButton.Left,
                position=RectTransformUtility.WorldToScreenPoint(surface.renderMode==RenderMode.ScreenSpaceOverlay?null:surface.worldCamera,tab.transform.position)};
            var activeHits=new List<RaycastResult>();ee.RaycastAll(click,activeHits);
            if(activeHits.Count==0 || !ExecuteEvents.ExecuteHierarchy(activeHits[0].gameObject,click,ExecuteEvents.pointerClickHandler)){
                result["error"]=tabName+" blocked";yield break;
            }
            yield return new WaitForEndOfFrame();
            var tiles=UnityEngine.Object.FindObjectsByType<KurisuClothingTile>(FindObjectsSortMode.None)
                .OrderByDescending(t=>Mathf.RoundToInt(((RectTransform)t.transform).anchoredPosition.y))
                .ThenBy(t=>((RectTransform)t.transform).anchoredPosition.x).ToArray();
            var ids=tiles.Select(t=>t.index).ToArray();
            bool hasMaid=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(r=>r.name.EndsWith(" [Maid]"));
            int[] expected=isOutfit?(hasMaid?new[]{0,1,12}:new[]{0,1}):index<4?new[]{2,3}:isAction?new[]{10,11,19,20,21}:new[]{5,6,7,13,8,14,9,4,15,16,17,18};
            bool distinct=ids.SequenceEqual(expected);
            result["page"]=tabName;result["visibleTiles"]=new JArray(ids);
            if(!distinct){result["error"]="mixed categories";yield break;}
            if(isAction && ActionsCheck){
                var icons=tiles.Select(t=>t.GetComponentsInChildren<UnityEngine.UI.RawImage>().FirstOrDefault(g=>g.name=="Icon")).ToArray();
                bool rendered=icons.All(icon=>icon && icon.isActiveAndEnabled && icon.texture && icon.uvRect.width>0f) &&
                    icons.Select(icon=>icon.uvRect).Distinct().Count()==tiles.Length;
                bool iconOnly=tiles.All(t=>!t.GetComponentsInChildren<UnityEngine.UI.Text>().Any());
                result["distinctIcons"]=rendered;result["iconOnly"]=iconOnly;
                if(!rendered || !iconOnly){result["error"]="missing action artwork or unexpected caption";yield break;}
            }
            var uiCam=surface.renderMode==RenderMode.ScreenSpaceOverlay?null:surface.worldCamera;
            var tray=(RectTransform)tab.transform.parent;
            var corners=new Vector3[4];tray.GetWorldCorners(corners);
            Vector2 lo=RectTransformUtility.WorldToScreenPoint(uiCam,corners[0]),hi=RectTransformUtility.WorldToScreenPoint(uiCam,corners[2]);
            CaptureClothingTray((lo+hi)*.5f,"menu-"+tabName.Split(' ')[0]+".png",Mathf.CeilToInt(hi.x-lo.x)+12,Mathf.CeilToInt(hi.y-lo.y)+12);
        }
        var tile=UnityEngine.Object.FindObjectsByType<KurisuClothingTile>(FindObjectsSortMode.None).FirstOrDefault(t=>t.index==index);
        if(!tile){result["error"]="tray";yield break;}
        var events=EventSystem.current;var canvas=tile.GetComponentInParent<Canvas>().rootCanvas;
        var p=new PointerEventData(events){button=PointerEventData.InputButton.Left};
        p.position=RectTransformUtility.WorldToScreenPoint(canvas.renderMode==RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera,tile.transform.position);
        var hits=new List<RaycastResult>();events.RaycastAll(p,hits);
        if(hits.Count==0 || hits[0].gameObject.GetComponentInParent<KurisuClothingTile>()!=tile){result["error"]="raycast";yield break;}
        var source=hits[0].gameObject;
        if(method=="drag") {
            if(!ExecuteEvents.ExecuteHierarchy(source,p,ExecuteEvents.beginDragHandler)){result["error"]="drag";yield break;}
            result["heldIcon"]=GameObject.Find(isOutfit ? "Held outfit":"Held prop")!=null;
            p.position=onActor ? FaceMeshPoint(c,2) : new Vector2(1,Screen.height-1);
            ExecuteEvents.ExecuteHierarchy(source,p,ExecuteEvents.dragHandler);
            ExecuteEvents.ExecuteHierarchy(source,p,ExecuteEvents.endDragHandler);
        }else{
            if(method=="cancel"){
                yield return new WaitForEndOfFrame();
                var center=RectTransformUtility.WorldToScreenPoint(canvas.renderMode==RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera,tile.transform.parent.position);
                CaptureClothingTray(center);
            }
            if(!ExecuteEvents.ExecuteHierarchy(source,p,ExecuteEvents.pointerClickHandler)){result["error"]="click";yield break;}
            result["heldIcon"]=GameObject.Find(isOutfit ? "Held outfit":"Held prop")!=null;
            yield return null;
            p.position=onActor ? FaceMeshPoint(c,2) : new Vector2(1,Screen.height-1);
            // Drive the same frame-input branch as LateUpdate without moving
            // the user's physical pointer off their active Windows desktop.
            if(isOutfit || index<4)c.Wardrobe.HandleInput(p.position,method=="click",method=="cancel");
        }
        yield return new WaitForEndOfFrame();
        ClothingState(c,result);
        result["noHeldIcon"]=!GameObject.Find(isOutfit ? "Held outfit":"Held prop");
    }
    public static IEnumerator CheckWardrobe(AmadeusCompanion c){
        if(ResetCheck){
            var loader=UnityEngine.Object.FindFirstObjectByType<VRMLoader>();
            if(!resetStarted && loader){resetStarted=true;loader.StartCoroutine(CheckReset(loader));}
            yield break;
        }
        if(ActionsCheck){yield return CheckActionMenu(c);yield break;}
        if(UtilitiesCheck){yield return CheckUtilities(c);yield break;}
        if(RotationCheck){yield return CheckRotation(c);yield break;}
        if(MaidCheck){yield return CheckMaid(c);yield break;}
        var report=new JObject{{"version",c.Vrm.Vrm.Meta.Version},{"passed",false}};
        bool restart=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-wardrobe-restart")>=0;
        string file=Path.Combine(Output,restart?"wardrobe-restart-check.json":"wardrobe-check.json");
        yield return new WaitForSecondsRealtime(2.0f);
        if(restart){
            var path=Path.Combine(PetChatProfile.DirectoryPath,"kurisu-outfit.txt");
            if(c.Wardrobe){
                ClothingState(c,report);
                report["savedKhaki"]=File.Exists(path) && File.ReadAllText(path).Trim()=="khaki";
                report["passed"]=(bool)report["savedKhaki"] && (bool)report["khaki"] &&
                    (int)report["visibleKhaki"]==6 && (int)report["visibleOriginal"]==0;
                CaptureDesktop(c.View,"outfit-khaki-restarted.png");
            }
            File.WriteAllText(file,report.ToString());Application.Quit();yield break;
        }
        var host=UnityEngine.Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(h=>h.enabled && h.radialMenuObject && h.radialMenuObject.activeInHierarchy);
        if(c.Wardrobe && host) {
            var ring=host.radialMenuObject.GetComponent<Xamin.CircleSelector>();
            var originalFace=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().First(r=>r.name.StartsWith("Face ·"));
            var cfg=Path.Combine(PetChatProfile.DirectoryPath,"kurisu-outfit.txt");
            var initial=c.Wardrobe.WearsKhaki;report["whiteOnFirstRun"]=!initial;
            bool ok=!initial;
            foreach(var key in new[]{"miss","khaki","lab","seatedKhaki","seatedLab","cancelKhaki","clickMiss","clickKhaki"}){
                if(key=="seatedKhaki"){
                    c.Actor.SetBool("isSitting",true);c.Actor.CrossFadeInFixedTime("Base Layer.Sitting",0f,0);
                    yield return new WaitForSecondsRealtime(.35f);
                }
                int index=(key=="lab" || key=="seatedLab") ? 0 : 1;
                string method=key.StartsWith("click")?"click":key=="cancelKhaki"?"cancel":"drag";
                bool onActor=key!="miss" && key!="clickMiss";
                bool change=onActor && method!="cancel",casual=change && index==1;
                string before=File.Exists(cfg)?File.ReadAllText(cfg):null;
                var sample=new JObject();report[key]=sample;
                sample["method"]=method;
                yield return ClothingDrop(c,ring,index,onActor,sample,method);
                string after=File.Exists(cfg)?File.ReadAllText(cfg):null;
                bool passed=(bool?)sample["khaki"]==casual && (bool?)sample["heldIcon"]==true && (bool?)sample["noHeldIcon"]==true &&
                    (int?)sample["visibleKhaki"]==(casual?6:0) && (int?)sample["visibleOriginal"]==(casual?0:6) &&
                    (change ? after!=null && after.Trim()==(casual?"khaki":"lab") : before==after) &&
                    c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Contains(originalFace);
                if(key.StartsWith("seated")){sample["sitting"]=c.Actor.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Sitting");passed &= (bool)sample["sitting"];}
                sample["pass"]=passed;ok &= passed;
                if(key=="khaki" || key=="lab")CaptureDesktop(c.View,"outfit-"+key+".png");
                if(key=="khaki" && passed){
                    var hem=new JObject();report["hemMotion"]=hem;
                    yield return CheckHem(c,hem);
                    yield return CheckRaisedWaist(c,hem);
                    hem["pass"]=(bool)hem["carryPass"] && (bool)hem["armToWaist"]["pass"];ok&=(bool)hem["pass"];
                }
            }
            report["passed"]=ok;
        }else report["error"]="wardrobe or native ring missing";
        File.WriteAllText(file,report.ToString());Application.Quit();
    }
}
