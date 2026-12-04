using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    // Derive the input coordinates independently of the hit tester from the rendered mesh.
    static Vector2 FaceMeshPoint(AmadeusCompanion c,int zone) {
        string prefix=zone==2 ? "Petite mouth" : zone==1 ? "Gaze L" : "Gaze R";
        var r=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().First(v=>v.name.StartsWith(prefix,StringComparison.Ordinal));
        var mesh=new Mesh();
        try {
            r.BakeMesh(mesh);
            var vertices=mesh.vertices;
            var indices=zone==2 ? Enumerable.Range(0,vertices.Length) :
                r.sharedMesh.GetTriangles(Array.FindIndex(r.sharedMaterials,m=>m && m.name.StartsWith("Violet irises"))).Distinct();
            Vector2 min=new Vector2(1e6f,1e6f),max=-min;
            foreach(int index in indices) {
                Vector2 p=c.View.WorldToScreenPoint(BakedToWorld(r,vertices[index]));
                min=Vector2.Min(min,p);max=Vector2.Max(max,p);
            }
            return (min+max)*.5f;
        } finally {UnityEngine.Object.Destroy(mesh);}
    }

    sealed class FaceTapFrames : IDisposable {
        readonly Rect crop;
        readonly Dictionary<string,Texture2D> pictures=new Dictionary<string,Texture2D>();
        public FaceTapFrames(AmadeusCompanion c) {
            var l=FaceMeshPoint(c,1);var r=FaceMeshPoint(c,-1);var mouth=FaceMeshPoint(c,2);
            float span=Vector2.Distance(l,r);
            int w=Mathf.Clamp(Mathf.RoundToInt(span*2.9f),1,Screen.width);
            int h=Mathf.Clamp(Mathf.RoundToInt(span*2.6f),1,Screen.height);
            var center=(l+r)*.5f+((l+r)*.5f-mouth)*.15f;
            crop=new Rect(Mathf.Clamp(Mathf.Round(center.x-w*.5f),0,Screen.width-w),
                Mathf.Clamp(Mathf.Round(center.y-h*.5f),0,Screen.height-h),w,h);
        }
        public void Take(string name) {
            if(pictures.ContainsKey(name))return;
            var prev=RenderTexture.active;
            try {
                RenderTexture.active=null;
                var tex=new Texture2D((int)crop.width,(int)crop.height,TextureFormat.RGBA32,false);
                tex.ReadPixels(crop,0,0);tex.Apply();pictures[name]=tex;
            } finally {RenderTexture.active=prev;}
        }
        public bool Has(string name){return pictures.ContainsKey(name);}
        public void Dispose() {
            foreach(var pair in pictures){
                File.WriteAllBytes(Path.Combine(Output,"face-tap-"+pair.Key+".png"),pair.Value.EncodeToPNG());
                UnityEngine.Object.Destroy(pair.Value);
            }
        }
    }

    // Measure how far the upper and lower lip actually separate in the posed mesh.
    sealed class LipGap : IDisposable {
        readonly SkinnedMeshRenderer skin;
        readonly Mesh baked;
        readonly int shape,upper,lower;
        readonly List<KeyValuePair<SkinnedMeshRenderer,int>> closeShapes=new List<KeyValuePair<SkinnedMeshRenderer,int>>();
        public float OpenWeight {get{return skin.GetBlendShapeWeight(shape)*.01f;}}
        public float CloseWeight {
            get{
                float value=0;
                foreach(var pair in closeShapes)if(pair.Key.enabled)value=Mathf.Max(value,pair.Key.GetBlendShapeWeight(pair.Value));
                return value;
            }
        }
        public LipGap(AmadeusCompanion c) {
            var renderers=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>();
            skin=renderers.First(r=>r.name.StartsWith("Petite mouth"));
            foreach(var renderer in renderers) {
                var source=renderer.sharedMesh;
                if(!source)continue;
                for(int i=0;i<source.blendShapeCount;i++)if(source.GetBlendShapeName(i).EndsWith("Close",StringComparison.OrdinalIgnoreCase))
                    closeShapes.Add(new KeyValuePair<SkinnedMeshRenderer,int>(renderer,i));
            }
            var mesh=skin.sharedMesh;
            shape=Enumerable.Range(0,mesh.blendShapeCount).First(i=>mesh.GetBlendShapeName(i)=="Speak");
            var deltas=new Vector3[mesh.vertexCount];
            mesh.GetBlendShapeFrameVertices(shape,0,deltas,null,null);
            float best=0;
            for(int i=0;i<deltas.Length;i++)for(int j=0;j<i;j++){
                float distance=(deltas[i]-deltas[j]).sqrMagnitude;
                if(distance>best){best=distance;upper=i;lower=j;}
            }
            baked=new Mesh();
        }
        Vector3 Gap(){skin.BakeMesh(baked);var v=baked.vertices;return v[upper]-v[lower];}
        public float Read() {
            float weight=skin.GetBlendShapeWeight(shape);
            try {
                var current=Gap();
                skin.SetBlendShapeWeight(shape,0);var zero=Gap();
                skin.SetBlendShapeWeight(shape,100);var full=Gap()-zero;
                return Vector3.Dot(current-zero,full)/Mathf.Max(1e-10f,full.sqrMagnitude);
            } finally {skin.SetBlendShapeWeight(shape,weight);}
        }
        public void Dispose(){UnityEngine.Object.Destroy(baked);}
    }

    // Framebuffer readback can stall a foreground frame for longer than an entire blink.
    // Record each photo on its own real click, once the numeric checks have finished.
    static bool FaceMenuOwnsPointer(AmadeusCompanion c){
        return (c.Wardrobe && c.Wardrobe.OwnsPointer) || (c.RotationMenu && c.RotationMenu.OwnsPointer) ||
            (c.UtilitiesMenu && c.UtilitiesMenu.OwnsPointer);
    }
    static IEnumerator PhotographFaceTaps(AmadeusCompanion c,FaceTapFrames photos,LipGap mouth) {
        yield return new WaitForEndOfFrame();photos.Take("ready");
        foreach(string cue in new[]{"eye","bite-open","bite-close","bite-rest"}){
            for(int attempt=0;attempt<2 && !photos.Has(cue);attempt++){
                int zone=cue=="eye" ? 1 : 2;
                Vector2 p=FaceMeshPoint(c,zone);
                DetailPhase(p,Vector2.zero,false);yield return new WaitForSecondsRealtime(.25f);
                yield return new WaitForEndOfFrame();
                p=FaceMeshPoint(c,zone);
                float previous=TrackingField(c,"faceTapAt");
                DetailPhase(p,Vector2.zero,true);yield return new WaitForEndOfFrame();
                DetailPhase(p,Vector2.zero,false);
                bool sawBite=false;
                float end=Time.unscaledTime+.88f;
                do{
                    yield return new WaitForEndOfFrame();
                    if(TrackingField(c,"faceTapAt")<=previous)continue;
                    float reach=TrackingField(c,"biteReach");
                    sawBite|=reach>.24f || mouth.OpenWeight>.70f;
                    bool match=cue=="eye" ? c.Vrm.Runtime.Expression.GetWeight(UniVRM10.ExpressionKey.BlinkLeft)>.95f :
                        cue=="bite-open" ? mouth.OpenWeight>.77f :
                        cue=="bite-close" ? mouth.OpenWeight<.16f && mouth.CloseWeight>10f && reach>.24f :
                        sawBite && mouth.OpenWeight<.04f && reach<.02f;
                    if(match)photos.Take(cue);
                }while(Time.unscaledTime<end);
            }
        }
    }

    static IEnumerator CheckFaceTaps(AmadeusCompanion c,JObject data,bool portrait) {
        var outRow=new JObject();data[portrait?"portraitFaceTap":"desktopFaceTap"]=outRow;
        outRow["pass"]=false;
        var left=new PinchLidSample(c,"Gaze L",AmadeusCompanion.PinchWinkLeft);
        var right=new PinchLidSample(c,"Gaze R",AmadeusCompanion.PinchWinkRight);
        var head=c.Actor.GetBoneTransform(HumanBodyBones.Head);
        var mouth=new LipGap(c);
        FaceTapFrames photos=portrait ? new FaceTapFrames(c) : null;
        try {
            bool pass=true;
            var exclusions=new JArray();outRow["cancelled"]=exclusions;
            foreach(int zone in new[]{1,2}){
                Vector2 center=FaceMeshPoint(c,zone);
                float previous=TrackingField(c,"faceTapAt");
                DetailPhase(center,Vector2.zero,false);yield return new WaitForSecondsRealtime(.18f);
                center=FaceMeshPoint(c,zone);
                var other=FaceMeshPoint(c,zone==2 ? 1 : 2);
                DetailPhase(center,Vector2.zero,true);yield return new WaitForSecondsRealtime(.05f);
                // For the eye, leave and re-enter before releasing. For the mouth, hold in place.
                if(zone==1){
                    DetailPhase(other,Vector2.zero,true);yield return new WaitForSecondsRealtime(.055f);
                    DetailPhase(center,Vector2.zero,true);yield return new WaitForSecondsRealtime(.035f);
                } else yield return new WaitForSecondsRealtime(.41f);
                bool noOtherGesture=!PatOccurred(c) && c.Pinch.CapturedSide==0 && c.Limbs.Active<0;
                DetailPhase(center,Vector2.zero,false);yield return new WaitForSecondsRealtime(.08f);
                bool cancelled=TrackingField(c,"faceTapAt")==previous && noOtherGesture;
                exclusions.Add(new JObject{{"zone",zone},{"pass",cancelled}});pass&=cancelled;
            }
            foreach(int zone in new[]{1,-1,2}) {
              for(int attempt=1;attempt<=3;attempt++){
                Vector2 point=FaceMeshPoint(c,zone);
                DetailPhase(point,Vector2.zero,false);yield return new WaitForSecondsRealtime(.25f);
                yield return new WaitForEndOfFrame();
                point=FaceMeshPoint(c,zone);
                int detected=c.FaceTapAt(point);
                string handleState;
                bool routes=RoutedToWindow(c,point,out handleState);
                bool centerOK=detected==zone && !routes && (handleState=="blocked" || (portrait && handleState=="inactive"));
                float prior=TrackingField(c,"faceTapAt"),cheekStamp=TrackingField(c,"pokeAt");
                var baseRotation=head.localRotation;
                DetailPhase(point,Vector2.zero,true);yield return new WaitForEndOfFrame();
                int downZone=(int)typeof(AmadeusCompanion).GetField("pressedFaceTap",Private).GetValue(c);
                bool deliveredDown=detailPrevious,menuAtDown=c.WindowSeatMenu,panelAtDown=FaceMenuOwnsPointer(c);
                float downTime=Time.unscaledTime,upTime=-1f;
                int downFrame=Time.frameCount,upFrame=-1;
                bool menuAtUp=false,panelAtUp=false,deliveredUp=false;
                bool pressOK=deliveredDown && downZone==zone && TrackingField(c,"faceTapAt")==prior &&
                    !PatOccurred(c) && c.Pinch.CapturedSide==0 && c.Limbs.Active<0;
                DetailPhase(point,Vector2.zero,false);
                float observed=0,bakedPeak=0,freeAtPeak=1,pinchAtPeak=1,peakGap=0,smallAfterOpen=1,headTurn=0,reach=0,lipsPressed=0;
                bool recovered=false,closedAfterOpen=false;
                bool sampledPeak=false,sampledPress=false;
                var ages=new JArray();
                float end=Time.unscaledTime+(zone==2 ? .84f : .50f);
                do {
                    yield return new WaitForEndOfFrame();
                    if(upFrame<0){
                        upFrame=Time.frameCount;upTime=Time.unscaledTime;
                        deliveredUp=!detailPrevious;menuAtUp=c.WindowSeatMenu;panelAtUp=FaceMenuOwnsPointer(c);
                    }
                    float stamp=TrackingField(c,"faceTapAt");
                    if(stamp<=prior)continue;
                    float age=Time.unscaledTime-stamp;
                    ages.Add(Mathf.RoundToInt(age*1000f));
                    sampledPeak|=zone==2 ? age>=.115f && age<=.205f : age>=.065f && age<=.145f;
                    sampledPress|=age>=.29f && age<=.36f;
                    if(zone==2){
                        float weight=mouth.OpenWeight,progress=TrackingField(c,"biteReach");
                        reach=Mathf.Max(reach,progress);
                        lipsPressed=Mathf.Max(lipsPressed,mouth.CloseWeight);
                        if(weight>peakGap+.001f)peakGap=Mathf.Max(peakGap,mouth.Read());
                        if(progress>.20f)headTurn=Mathf.Max(headTurn,
                            2f*Mathf.Acos(Mathf.Clamp01(Mathf.Abs(Quaternion.Dot(baseRotation,head.localRotation))))*GazeRange.DegreesPerRadian);
                        if(peakGap>.70f && weight<.16f && !recovered){
                            float gap=mouth.Read();
                            smallAfterOpen=Mathf.Min(smallAfterOpen,gap);
                            if(gap<.16f && progress>.24f)closedAfterOpen=true;
                            if(closedAfterOpen && progress<.02f && gap<.04f)recovered=true;
                        }
                    }else{
                        var chosen=zone==1 ? left : right;var free=zone==1 ? right : left;
                        float weight=c.Vrm.Runtime.Expression.GetWeight(zone==1 ? UniVRM10.ExpressionKey.BlinkLeft : UniVRM10.ExpressionKey.BlinkRight);
                        if(weight>observed){
                            observed=weight;
                            if(weight>.95f){
                                freeAtPeak=free.Read(false);pinchAtPeak=chosen.Correction;
                                bakedPeak=Mathf.Max(bakedPeak,chosen.Read(false));
                            }
                        }
                        if(!recovered && observed>.95f && OpenLid(weight) && OpenLid(chosen.Read()) && OpenLid(free.Read()))recovered=true;
                    }
                } while(Time.unscaledTime<end);
                bool fired=TrackingField(c,"faceTapAt")>prior && TrackingField(c,"pokeAt")<=cheekStamp;
                bool motion=zone==2 ? peakGap>.70f && lipsPressed>10f && smallAfterOpen<.16f && reach>.50f && headTurn>.9f && closedAfterOpen :
                    observed>.95f && bakedPeak>.95f && OpenLid(freeAtPeak) && pinchAtPeak<.01f;
                bool ok=centerOK && pressOK && deliveredUp && upFrame==downFrame+1 && fired && motion && recovered;
                // A real sampled plateau that fails its checks is a failure. Retry only if a
                // slow render skipped a required plateau and all routing checks passed.
                bool missedPeak=!sampledPeak && (zone==2 ? peakGap<=.70f : observed<=.95f);
                bool missedPress=zone==2 && !sampledPress && (lipsPressed<=10f || !closedAfterOpen);
                if(!ok && attempt<3 && centerOK && pressOK && fired && (missedPeak || missedPress))continue;
                outRow[zone==2 ? "mouth" : zone==1 ? "leftEye" : "rightEye"]=new JObject{
                    {"point",XY(point)},{"zoneHit",detected==zone},{"detectedZone",detected},{"windowDrag",routes},{"dragHandle",handleState},
                    {"downZone",downZone},{"deliveredDown",deliveredDown},{"deliveredUp",deliveredUp},{"heldFrames",upFrame-downFrame},
                    {"heldMs",Mathf.RoundToInt((upTime-downTime)*1000f)},{"nativeMenuDown",menuAtDown},{"nativeMenuUp",menuAtUp},
                    {"panelOwnsDown",panelAtDown},{"panelOwnsUp",panelAtUp},
                    {"pressOnly",pressOK},{"triggered",fired},{"restored",recovered},{"attempt",attempt},{"frameAgeMs",ages},
                    {"eyePeak",observed},{"bakedEyePeak",bakedPeak},{"otherEyeAtPeak",freeAtPeak},{"cheekWinkAtPeak",pinchAtPeak},
                    {"maxLipGap",peakGap},{"maxLipPress",lipsPressed},{"minGapAfterOpening",smallAfterOpen},{"peakReach",reach},{"headTurnDegrees",headTurn},{"pass",ok}};
                pass&=ok;
                break;
              }
            }
            outRow["pass"]=pass;
            if(photos!=null)yield return PhotographFaceTaps(c,photos,mouth);
        } finally {
            detailDrive=detailPrevious=detailHeld=false;
            left.Dispose();right.Dispose();mouth.Dispose();if(photos!=null)photos.Dispose();
        }
    }
}
