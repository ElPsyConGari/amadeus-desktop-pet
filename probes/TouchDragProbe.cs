using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UniVRM10;
using UnityEngine;
using UnityEngine.EventSystems;

public static partial class AmadeusProbe
{
    static bool detailDrive,detailHeld,detailPrevious;
    internal static bool SimulatingPointer {get{return detailDrive;}}
    static Vector2 detailStart,detailOffset;
    static float detailBegan,detailTravelEnd=.46f;

    static void DetailPhase(Vector2 point,Vector2 offset,bool held) {
        detailDrive=true;detailHeld=held;detailStart=point;detailOffset=offset;
        detailBegan=Time.realtimeSinceStartup;
    }
    static bool DetailInput(ref Vector2 point,ref bool down,ref bool held,ref bool up) {
        if(!detailDrive)return false;
        float t=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.10f,detailTravelEnd,Time.realtimeSinceStartup-detailBegan));
        point=detailStart+detailOffset*t;
        held=detailHeld;down=held && !detailPrevious;up=!held && detailPrevious;detailPrevious=held;
        return true;
    }
    // The shipping window handle passes precisely this event to all of its initialization handlers.
    static bool RoutedToWindow(AmadeusCompanion c,Vector2 point) {
        string state;
        return RoutedToWindow(c,point,out state);
    }
    static bool RoutedToWindow(AmadeusCompanion c,Vector2 point,out string state) {
        var candidates=UnityEngine.Object.FindObjectsByType<AmadeusDrag>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .Where(h=>h.name=="WindowMoveHandle" && h.transform.parent && h.transform.parent.name=="DragMoveCanvas").ToArray();
        var handle=candidates.FirstOrDefault(h=>{
            var native=h.GetComponent<Kirurobo.UniWindowMoveHandle>();
            return native && native.isActiveAndEnabled;
        });
        if(!handle){state=candidates.Length>0 ? "inactive" : "missing";return false;}
        if(!EventSystem.current){state="no event system";return false;}
        var e=new PointerEventData(EventSystem.current){button=PointerEventData.InputButton.Left,pressPosition=point,pointerDrag=handle.gameObject};
        bool routed=ExecuteEvents.Execute(handle.gameObject,e,ExecuteEvents.initializePotentialDrag) && e.pointerDrag==handle.gameObject;
        state=routed ? "accepts" : "blocked";
        return routed;
    }
    static Vector2 PairPixel(JArray pixels,int index) {
        var p=pixels[index];return new Vector2((float)p[0],(float)p[1]);
    }
    // Sample the texture actually bound to the face. Imported VRM atlases may not be CPU-readable.
    static JArray FaceWarmth(AmadeusCompanion c) {
        var result=new JArray();
        var skin=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().SelectMany(r=>r.sharedMaterials)
            .FirstOrDefault(m=>m && m.name.StartsWith("Complexion",StringComparison.Ordinal) && m.mainTexture);
        if(!skin)return result;
        var rt=RenderTexture.GetTemporary(256,256,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        var previous=RenderTexture.active;
        var sample=new Texture2D(256,256,TextureFormat.RGBA32,false);
        try {
            Graphics.Blit(skin.mainTexture,rt);RenderTexture.active=rt;
            sample.ReadPixels(new Rect(0,0,256,256),0,0);sample.Apply();
            foreach(var uv in new[]{new Vector2(.397f,.202f),new Vector2(.603f,.202f),new Vector2(.5f,.55f)}) {
                var color=sample.GetPixelBilinear(uv.x,uv.y);
                result.Add(color.r-color.g);
            }
        } finally {
            RenderTexture.active=previous;RenderTexture.ReleaseTemporary(rt);UnityEngine.Object.Destroy(sample);
        }
        return result;
    }
    // Bake both versions in the same pose. This isolates cheek deformation from head movement.
    static float[] CheekPixels(AmadeusCompanion c,SkinnedMeshRenderer skin,int side,int fixedIndex,out int peakIndex,out Vector2 fixedMotion) {
        var peak=new float[2];
        peakIndex=-1;fixedMotion=Vector2.zero;
        if(!skin)return peak;
        var src=skin.sharedMesh;
        var shapes=Enumerable.Range(0,src.blendShapeCount).Where(i=>src.GetBlendShapeName(i).StartsWith("Cheek pinch",StringComparison.OrdinalIgnoreCase)).ToArray();
        var before=shapes.Select(skin.GetBlendShapeWeight).ToArray();
        var mesh=new Mesh();
        try {
            skin.BakeMesh(mesh);var posed=mesh.vertices;
            foreach(int shape in shapes)skin.SetBlendShapeWeight(shape,0f);
            skin.BakeMesh(mesh);var rest=mesh.vertices;
            Vector2 selected=c.CheekPoint(side),other=c.CheekPoint(-side);
            for(int i=0;i<posed.Length;i++){
                if((posed[i]-rest[i]).sqrMagnitude<1e-12f)continue;
                Vector2 original=c.View.WorldToScreenPoint(BakedToWorld(skin,rest[i]));
                Vector2 moved=c.View.WorldToScreenPoint(BakedToWorld(skin,posed[i]));
                int half=(original-selected).sqrMagnitude<(original-other).sqrMagnitude ? 0 : 1;
                float displacement=Vector2.Distance(original,moved);
                if(half==0 && displacement>peak[0])peakIndex=i;
                if(i==fixedIndex)fixedMotion=moved-original;
                peak[half]=Mathf.Max(peak[half],displacement);
            }
        } finally {
            for(int i=0;i<shapes.Length;i++)skin.SetBlendShapeWeight(shapes[i],before[i]);
            UnityEngine.Object.Destroy(mesh);
        }
        return peak;
    }
    // Compare a moving upper-lash vertex in the live rendered pose with its authored open/closed endpoints.
    sealed class PinchLidSample {
        readonly SkinnedMeshRenderer eye;
        readonly Mesh baked;
        readonly int blink,correction,vertex,correctionVertex;
        public bool HasCorrection {get{return correction>=0;}}
        public float Correction {get{return HasCorrection ? eye.GetBlendShapeWeight(correction)*.01f : 0f;}}
        public PinchLidSample(AmadeusCompanion c,string eyeName,ExpressionKey key) {
            eye=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().FirstOrDefault(r=>r.name.StartsWith(eyeName,StringComparison.Ordinal));
            blink=correction=vertex=correctionVertex=-1;
            if(!eye || !eye.sharedMesh)return;
            var source=eye.sharedMesh;
            for(int i=0;i<source.blendShapeCount;i++)if(source.GetBlendShapeName(i)=="Blink"){blink=i;break;}
            var expressions=c.Vrm.Vrm.Expression;
            var clip=expressions.CustomClips.FirstOrDefault(v=>v && expressions.CreateKey(v).Equals(key));
            if(clip && clip.MorphTargetBindings!=null)foreach(var bind in clip.MorphTargetBindings) {
                if(bind.Index<0 || bind.Index>=source.blendShapeCount || String.IsNullOrEmpty(bind.RelativePath))continue;
                if(c.Vrm.transform.Find(bind.RelativePath)==eye.transform || bind.RelativePath.Split('/').Last()==eye.name) {correction=bind.Index;break;}
            }
            int sub=Array.FindIndex(eye.sharedMaterials,m=>m && m.name.StartsWith("Espresso eyeliner",StringComparison.OrdinalIgnoreCase));
            if(blink<0 || sub<0)return;
            var delta=new Vector3[source.vertexCount];source.GetBlendShapeFrameVertices(blink,0,delta,null,null);
            var adjust=new Vector3[source.vertexCount];
            if(HasCorrection)source.GetBlendShapeFrameVertices(correction,0,adjust,null,null);
            float best=.000001f,bestCorrection=.00000001f;
            foreach(int i in source.GetTriangles(sub)) {
                float total=(delta[i]+adjust[i]).sqrMagnitude;
                if(total>best){best=total;vertex=i;}
                if(adjust[i].sqrMagnitude>bestCorrection){bestCorrection=adjust[i].sqrMagnitude;correctionVertex=i;}
            }
            if(vertex>=0)baked=new Mesh();
        }
        Vector3 Vertex() {eye.BakeMesh(baked);return baked.vertices[vertex];}
        public float Read(bool pinchEndpoint=true) {
            if(!baked)return -2f;
            float weight=eye.GetBlendShapeWeight(blink);
            float extra=HasCorrection?eye.GetBlendShapeWeight(correction):0f;
            try {
                var live=Vertex();
                if(HasCorrection)eye.SetBlendShapeWeight(correction,0);
                eye.SetBlendShapeWeight(blink,0);var open=Vertex();
                if(HasCorrection && pinchEndpoint)eye.SetBlendShapeWeight(correction,100);
                eye.SetBlendShapeWeight(blink,100);var travel=Vertex()-open;
                return travel.sqrMagnitude>1e-9f ? Vector3.Dot(live-open,travel)/travel.sqrMagnitude : -2f;
            } finally {
                eye.SetBlendShapeWeight(blink,weight);
                if(HasCorrection)eye.SetBlendShapeWeight(correction,extra);
            }
        }
        public float CurvedLashPixels(Camera camera) {
            if(!baked || correctionVertex<0)return 0f;
            eye.BakeMesh(baked);
            Vector2 sculpted=camera.WorldToScreenPoint(BakedToWorld(eye,baked.vertices[correctionVertex]));
            float w=eye.GetBlendShapeWeight(correction);
            try {
                eye.SetBlendShapeWeight(correction,0);eye.BakeMesh(baked);
                return Vector2.Distance(sculpted,camera.WorldToScreenPoint(BakedToWorld(eye,baked.vertices[correctionVertex])));
            } finally {eye.SetBlendShapeWeight(correction,w);}
        }
        public void Dispose() {if(baked)UnityEngine.Object.Destroy(baked);}
    }
    static bool OpenLid(float value) {return value>=-.02f && value<.025f;}
    static bool ClosedLid(float value) {return value>.985f && value<=1.02f;}
    // Read the already rendered game framebuffer. PNG compression happens after release sampling finishes.
    sealed class PullFrames {
        readonly Rect crop;
        readonly List<Texture2D> images=new List<Texture2D>();
        readonly JArray times=new JArray();
        readonly float epoch=Time.realtimeSinceStartup;
        public PullFrames(AmadeusCompanion c) {
            float h=c.Height;
            int side=Mathf.Min(Screen.width,Mathf.Min(Screen.height,Mathf.RoundToInt(h*.66f)));
            Vector2 center=c.Eyes+Vector2.up*h*.07f;
            crop=new Rect(Mathf.Clamp(Mathf.Round(center.x-side*.5f),0,Screen.width-side),
                Mathf.Clamp(Mathf.Round(center.y-side*.5f),0,Screen.height-side),side,side);
        }
        public void Take(string phase,Vector2 pointer) {
            var image=new Texture2D((int)crop.width,(int)crop.height,TextureFormat.RGBA32,false);
            var old=RenderTexture.active;
            try { RenderTexture.active=null;image.ReadPixels(crop,0,0);image.Apply(); }
            finally {RenderTexture.active=old;}
            images.Add(image);
            times.Add(new JObject{{"phase",phase},{"seconds",Time.realtimeSinceStartup-epoch},
                {"pointerTopLeft",XY(new Vector2(pointer.x-crop.x,crop.yMax-pointer.y))}});
        }
        public void Save(JObject data) {
            string folder=Path.Combine(Output,"cheek-pull-frames");
            Directory.CreateDirectory(folder);
            for(int i=0;i<images.Count;i++){
                var name=i.ToString("D2")+".png";
                File.WriteAllBytes(Path.Combine(folder,name),images[i].EncodeToPNG());
                times[i]["file"]=name;UnityEngine.Object.Destroy(images[i]);
            }
            data["previewFrames"]=times;
        }
    }
    static IEnumerator CheckTouchDrags(AmadeusCompanion c,JObject report) {
        var cheeks=new JObject();var limbs=new JObject();
        report["cheekPull"]=cheeks;report["limbDrag"]=limbs;
        if(c.Pinch==null || c.Limbs==null) {
            report["cheekPullPass"]=false;report["limbDragPass"]=false;report["bodyDragRoutePass"]=false;
            report["touchBindingError"]=c.Pinch==null ? "Cheek geometry missing" : "Limb controller missing";
            yield break;
        }
        bool pinchPass=true,limbPass=true;
        var face=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().FirstOrDefault(r=>r.name.StartsWith("Face") && r.name.IndexOf("cheek",StringComparison.OrdinalIgnoreCase)>=0);
        var leftEye=new PinchLidSample(c,"Gaze L",AmadeusCompanion.PinchWinkLeft);
        var rightEye=new PinchLidSample(c,"Gaze R",AmadeusCompanion.PinchWinkRight);
        bool needsCorrection=c.Vrm.Vrm.Meta.Version=="1.14" || leftEye.HasCorrection || rightEye.HasCorrection;
        foreach(int side in new[]{1,-1}){
            var pickedEye=side>0?leftEye:rightEye;var freeEye=side>0?rightEye:leftEye;
            Vector2 start=c.CheekPoint(side);
            Vector2 direction=(start-c.CheekPoint(-side)).normalized;
            Vector2 motion=(direction+Vector2.up*.22f)*(c.Height*.045f);
            DetailPhase(start,Vector2.zero,false);yield return new WaitForSecondsRealtime(.24f);
            bool hovered=c.Pinch.CapturedSide!=0;
            bool window=RoutedToWindow(c,start);
            float pressTestStarted=Time.unscaledTime;
            DetailPhase(start,Vector2.zero,true);yield return new WaitForSecondsRealtime(.54f);yield return new WaitForEndOfFrame();
            float heldLid=c.Vrm.Runtime.Expression.GetWeight(side==1?ExpressionKey.BlinkLeft:ExpressionKey.BlinkRight);
            float stillPicked=pickedEye.Read(),stillFree=freeEye.Read();
            float stillCurve=pickedEye.Correction,stillFreeCurve=freeEye.Correction;
            bool heldRecognized=c.Pinch.CapturedSide==side && !PatOccurred(c) && heldLid>.995f && ClosedLid(stillPicked) && OpenLid(stillFree);
            DetailPhase(start,Vector2.zero,false);
            bool opening=false;float intermediate=-2f,openingCorrection=-2f;
            do {
                yield return null;yield return new WaitForEndOfFrame();
                if(side==1)WinkFrame(c,"half");
                if(!opening){
                    float aperture=pickedEye.Read();
                    if(aperture>.025f && aperture<.975f && OpenLid(freeEye.Read())) {opening=true;intermediate=aperture;openingCorrection=pickedEye.Correction;}
                }
            } while(Time.realtimeSinceStartup-detailBegan<.50f);
            float stillReleased=pickedEye.Read(),stillFreeReleased=freeEye.Read();
            bool releasedStill=opening && OpenLid(stillReleased) && OpenLid(stillFreeReleased);
            start=c.CheekPoint(side);
            var frames=side==1 ? new PullFrames(c) : null;
            yield return new WaitForEndOfFrame();
            if(frames!=null)frames.Take("before",start);
            DetailPhase(start,motion,true);
            var holdTimes=new[]{.14f,.23f,.32f,.46f,.65f};
            int nextFrame=0;
            do {
                yield return null;yield return new WaitForEndOfFrame();
                float t=Time.realtimeSinceStartup-detailBegan;
                if(frames!=null && nextFrame<holdTimes.Length && t>=holdTimes[nextFrame]){
                    frames.Take("pull",start+motion*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.10f,.46f,t)));nextFrame++;
                }
            } while(Time.realtimeSinceStartup-detailBegan<.81f);
            int captured=c.Pinch.CapturedSide;
            bool pat=PatOccurred(c),dragged=c.Actor.GetBool("isDragging");
            int reference,ignore;Vector2 axis,unused;
            var moved=CheekPixels(c,face,side,-1,out reference,out unused);
            CheekPixels(c,face,side,reference,out ignore,out axis);
            float outwardPixels=Vector2.Dot(axis,(c.CheekPoint(side)-c.CheekPoint(-side)).normalized);
            float selectedLid=c.Vrm.Runtime.Expression.GetWeight(side==1?ExpressionKey.BlinkLeft:ExpressionKey.BlinkRight);
            float otherLid=c.Vrm.Runtime.Expression.GetWeight(side==1?ExpressionKey.BlinkRight:ExpressionKey.BlinkLeft);
            float pulledLid=pickedEye.Read(),freeLid=freeEye.Read();
            if(side==1)WinkFrame(c,"pinch");
            float pulledCurve=pickedEye.Correction,otherCurve=freeEye.Correction;
            float sculptedPixels=pickedEye.CurvedLashPixels(c.View);
            float mouth=ActualShape(c,"Speak");
            float pursed=ActualShape(c,"Expression Huffy");
            float roll=HeadRollOffset(c),eyeYaw=TrackingField(c,"eyeYaw"),headYaw=TrackingField(c,"yaw");
            int eyes,neutralEyes;
            Vector3 iris=c.View.WorldToScreenPoint(IrisInWorld(c,false,out eyes));
            Vector3 neutralIris=c.View.WorldToScreenPoint(IrisInWorld(c,true,out neutralEyes));
            float irisShift=(iris.x-neutralIris.x)*direction.x;
            if(side==1) {
                CaptureDesktop(c.View,"gesture-cheek-pull.png");
                // The full-frame screenshot can consume a long frame. Start measuring
                // the physical release after the game's normal simulation cadence resumes.
                yield return new WaitForSecondsRealtime(.25f);yield return new WaitForEndOfFrame();
            }
            DetailPhase(start+motion,Vector2.zero,false);
            var releaseTimes=new[]{.03f,.071f,.115f,.160f,.230f,.33f,.56f};
            nextFrame=0;var trajectory=new JArray();float minRatio=0;bool intermediateRelease=false;
            bool reopenedBeforeReply=false,sawReply=false;
            do {
                yield return null;yield return new WaitForEndOfFrame();
                float t=Time.realtimeSinceStartup-detailBegan;
                Vector2 displacement;
                CheekPixels(c,face,side,reference,out ignore,out displacement);
                float ratio=Vector2.Dot(displacement,axis)/Mathf.Max(.01f,axis.sqrMagnitude);
                minRatio=Mathf.Min(minRatio,ratio);
                intermediateRelease|=ratio>.04f && ratio<.96f;
                trajectory.Add(new JArray(t,ratio));
                // A pinched eyelid opens fully before the separate teasing reply
                // lowers both lids. Check the rendered lid geometry in that gap.
                if(!reopenedBeforeReply && c.Reactions.LidLeft+c.Reactions.LidRight<.001f &&
                   OpenLid(pickedEye.Read()) && OpenLid(freeEye.Read()))reopenedBeforeReply=true;
                sawReply|=c.Reactions.Kind==ChibiReactionKind.Flustered;
                if(frames!=null && nextFrame<releaseTimes.Length && t>=releaseTimes[nextFrame]){frames.Take("release",start+motion);nextFrame++;}
            } while(Time.realtimeSinceStartup-detailBegan<.76f);
            var relaxed=CheekPixels(c,face,side,-1,out ignore,out unused);
            // Keep the spring deadline above. Sample idle aperture and phonemes
            // separately, after the reply finishes and outside a natural blink.
            float idleSince=-1f;
            do {
                yield return null;yield return new WaitForEndOfFrame();
                bool idle=!c.Reactions.Active && c.Vrm.Runtime.Expression.GetWeight(ExpressionKey.Blink)<.012f;
                if(!idle)idleSince=-1f;
                else if(idleSince<0)idleSince=Time.unscaledTime;
            } while((idleSince<0f || Time.unscaledTime-idleSince<.14f) && Time.realtimeSinceStartup-detailBegan<4.5f);
            bool completedReply=sawReply && !c.Reactions.Active && !GameObject.Find("Kurisu aside");
            float mouthAfter=ActualShape(c,"Speak"),lidAfter=c.Vrm.Runtime.Expression.GetWeight(side==1?ExpressionKey.BlinkLeft:ExpressionKey.BlinkRight);
            float releasedLid=pickedEye.Read(),releasedFree=freeEye.Read();
            if(side==1)WinkFrame(c,"reopen");
            bool tapped=TrackingField(c,"pokeAt")>=pressTestStarted;
            bool passed=!hovered && heldRecognized && !window && captured==side && !pat && !dragged && !tapped &&
                c.Pinch.CapturedSide==0 && moved[0]>1.5f && moved[1]<Mathf.Max(.45f,moved[0]*.14f) && relaxed[0]<.5f;
            bool realRelease=reference>=0 && captured==side && moved[0]>1.5f && c.Pinch.CapturedSide==0 && relaxed[0]<.5f;
            bool correctSculpt=!needsCorrection || (pickedEye.HasCorrection && freeEye.HasCorrection &&
                ClosedLid(stillCurve) && OpenLid(stillFreeCurve) && ClosedLid(pulledCurve) && OpenLid(otherCurve) &&
                openingCorrection>0 && openingCorrection<1 && OpenLid(pickedEye.Correction) && OpenLid(freeEye.Correction) && sculptedPixels>.35f);
            bool lidGeometry=heldRecognized && releasedStill && reopenedBeforeReply && completedReply &&
                ClosedLid(pulledLid) && OpenLid(freeLid) && OpenLid(releasedLid) && OpenLid(releasedFree) && correctSculpt;
            bool responded=lidGeometry && selectedLid>.995f && otherLid<.025f && mouth<4f && pursed>55f && Mathf.Abs(roll)>.6f && eyeYaw*direction.x>3f &&
                eyes==2 && neutralEyes==2 && irisShift>.08f && headYaw*direction.x<-.35f && mouthAfter<4f && lidAfter<.10f;
            // Keep a fresh grip while moving from outside the cheek to the far side
            // of the press point. Measure only the skin displacement in each live pose.
            start=c.CheekPoint(side);
            direction=(start-c.CheekPoint(-side)).normalized;
            motion=direction*(c.Height*.05f);
            DetailPhase(start,motion,true);
            yield return new WaitForSecondsRealtime(.63f);yield return new WaitForEndOfFrame();
            var reversalStart=CheekPixels(c,face,side,-1,out reference,out unused);
            bool reversalCaptured=c.Pinch.CapturedSide==side;
            DetailPhase(start+motion,-2f*motion,true);
            float inwardMin=0f;
            do {
                yield return null;yield return new WaitForEndOfFrame();
                CheekPixels(c,face,side,reference,out ignore,out unused);
                float lateral=Vector2.Dot(unused,(c.CheekPoint(side)-c.CheekPoint(-side)).normalized);
                inwardMin=Mathf.Min(inwardMin,lateral);
            } while(Time.realtimeSinceStartup-detailBegan<.64f);
            var inward=CheekPixels(c,face,side,-1,out ignore,out unused);
            bool outwardOnly=reversalCaptured && c.Pinch.CapturedSide==side && reversalStart[0]>1.5f &&
                outwardPixels>1.5f && minRatio>=-.01f && inwardMin>=-.35f && inward[0]<.5f;
            bool elastic=realRelease && intermediateRelease;
            DetailPhase(detailStart+detailOffset,Vector2.zero,false);yield return new WaitForSecondsRealtime(.34f);
            var detail=new JObject{{"side",captured},{"hoverCaptured",hovered},{"stillHoldConfirmed",heldRecognized},{"stillHoldLid",heldLid},{"headPat",pat},{"nativeLift",dragged},
                {"squeezeSculpt",new JObject{{"required",needsCorrection},{"resolved",pickedEye.HasCorrection && freeEye.HasCorrection},{"still",new JArray(stillCurve,stillFreeCurve)},
                    {"opening",openingCorrection},{"pulled",new JArray(pulledCurve,otherCurve)},{"released",new JArray(pickedEye.Correction,freeEye.Correction)},
                    {"lashDeltaPixels",sculptedPixels},{"pass",correctSculpt}}},
                {"bakedLids",new JObject{{"still",new JArray(stillPicked,stillFree)},{"opening",intermediate},{"stillReleased",new JArray(stillReleased,stillFreeReleased)},
                    {"pulled",new JArray(pulledLid,freeLid)},{"released",new JArray(releasedLid,releasedFree)},{"pass",lidGeometry}}},
                {"routedToWindow",window},{"tapped",tapped},{"activePixels",moved[0]},{"otherPixels",moved[1]},{"releasePixels",relaxed[0]},
                {"lid",selectedLid},{"otherLid",otherLid},{"mouthSpeak",mouth},{"huffyWeight",pursed},{"eyeYaw",eyeYaw},{"irisTowardPx",irisShift},{"headYaw",headYaw},{"roll",roll},
                {"reopenedBeforeReply",reopenedBeforeReply},{"completedReply",completedReply},{"releaseMouth",mouthAfter},{"releaseLid",lidAfter},
                {"outwardPixels",outwardPixels},{"inwardDragPixels",inward[0]},{"inwardDragMinPixels",inwardMin},{"outwardOnly",outwardOnly},
                {"releaseMinRatio",minRatio},{"releaseTrajectory",trajectory},{"elastic",elastic},{"reaction",responded},
                {"pass",passed && outwardOnly && elastic && responded}};
            if(frames!=null)frames.Save(detail);
            cheeks[side==1?"left":"right"]=detail;
            passed&=outwardOnly && elastic && responded;
            pinchPass&=passed;
        }
        leftEye.Dispose();rightEye.Dispose();
        foreach(int id in new[]{0,1,2,3}){
            string meshName=id<2?"Little hands":"Round-toe shoes";
            Vector2 start=c.Limbs.Anchor(id);
            Vector2 side=(start-c.Limbs.Anchor(id^1)).normalized;
            Vector2 motion=(side*.65f+Vector2.up*.76f)*(c.Height*.105f);
            var pair=MeshHalves(c,meshName);
            if(pair.Count!=2){limbPass=false;continue;}
            int nearest=Vector2.Distance(start,PairPixel(pair,0))<Vector2.Distance(start,PairPixel(pair,1)) ? 0 : 1;
            Vector2 initial=PairPixel(pair,nearest),initialOther=PairPixel(pair,1-nearest);
            DetailPhase(start-side*(c.Height*.045f),side*(c.Height*.09f),false);
            bool hoverCaught=false;
            while(Time.realtimeSinceStartup-detailBegan<.59f){yield return new WaitForEndOfFrame();hoverCaught|=c.Limbs.Active>=0;yield return null;}
            start=c.Limbs.Anchor(id);
            int picked=c.Limbs.Pick(start);bool window=RoutedToWindow(c,start);
            DetailPhase(start,motion,true);yield return new WaitForSecondsRealtime(.77f);yield return new WaitForEndOfFrame();
            var posed=MeshHalves(c,meshName);int captured=c.Limbs.Active;
            bool lifted=c.Actor.GetBool("isDragging"),pat=PatOccurred(c);
            DetailPhase(start+motion,Vector2.zero,false);yield return new WaitForSecondsRealtime(.84f);yield return new WaitForEndOfFrame();
            var relaxed=MeshHalves(c,meshName);
            float toward=Vector2.Dot(PairPixel(posed,nearest)-initial,motion.normalized);
            float otherMotion=Vector2.Distance(PairPixel(posed,1-nearest),initialOther);
            float residual=Vector2.Distance(PairPixel(relaxed,nearest),initial);
            bool pass=picked==id && captured==id && !window && !hoverCaught && !lifted && !pat &&
                c.Limbs.Active<0 && toward>c.Height*.012f && otherMotion<Mathf.Max(5,toward*.28f) && residual<Mathf.Max(5,toward*.30f);
            limbs[new[]{"leftArm","rightArm","leftLeg","rightLeg"}[id]]=new JObject{{"picked",picked},{"captured",captured},
                {"routedToWindow",window},{"hoverCaptured",hoverCaught},{"nativeLift",lifted},{"headPat",pat},{"motionTowardPx",toward},
                {"oppositeMotionPx",otherMotion},{"releaseResidualPx",residual},{"pass",pass}};
            limbPass&=pass;
        }
        detailDrive=detailHeld=detailPrevious=false;
        Vector2 torso=c.View.WorldToScreenPoint(c.Actor.GetBoneTransform(HumanBodyBones.Spine).position);
        bool torsoPass=c.Limbs.Pick(torso)<0 && !c.AtHead(torso) && RoutedToWindow(c,torso);
        report["bodyDragRoutePass"]=torsoPass;report["cheekPullPass"]=pinchPass;report["limbDragPass"]=limbPass;
    }
}
