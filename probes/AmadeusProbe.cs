using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using LLMUnitySamples;
using Newtonsoft.Json.Linq;
using UniVRM10;
using UnityEngine;
using UnityEngine.UI;

public static partial class AmadeusProbe
{
    static readonly string Output=Path.GetFullPath(Path.Combine(Application.dataPath,"..","..","qa"));
    static readonly BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
    static readonly FieldInfo ClipWeight=typeof(AnimatorClipInfo).GetField("m_Weight",Private);
    static readonly FieldInfo StatePath=typeof(AnimatorStateInfo).GetField("m_FullPath",Private);
    static readonly MethodInfo LayerWeight=typeof(Animator).GetMethod("GetLayerWeight",new[]{typeof(int)});
    static int StateHash(AnimatorStateInfo state) { return StatePath==null ? state.shortNameHash : (int)StatePath.GetValue(state); }

    public static readonly bool PointerCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-pointer-check")>=0;
    static string pointerPhase="warmup";
    static bool pressedPreviously;
    static Vector2 fixedPoint,lastCursor;
    static float phaseStart;

    // Supply virtual mouse samples only to the avatar interaction code. No OS input is sent.
    public static void PointerInput(AmadeusCompanion c,ref Vector2 cursor,ref bool down,ref bool pressed,ref bool up) {
        if(!PointerCheck) return;
        pressed=pointerPhase=="headHold" || pointerPhase=="headStroke" || pointerPhase=="bodyHold";
        down=pressed && !pressedPreviously;
        up=!pressed && pressedPreviously;
        var eyes=c.Eyes;float height=c.Height;
        var far=eyes+Vector2.right*Mathf.Max(1000,height*2);
        var forehead=eyes+new Vector2(pointerPhase=="headStroke"?-.073f:.073f,.10f)*height;
        if(down) fixedPoint=pointerPhase=="bodyHold" ? (Vector2)c.View.WorldToScreenPoint(c.Actor.GetBoneTransform(HumanBodyBones.Hips).position) : forehead;
        if(pressed) {
            cursor=fixedPoint;
            if(pointerPhase=="headStroke") cursor.x+=Mathf.Sin((Time.realtimeSinceStartup-phaseStart)*12f)*Mathf.Clamp(height*.027f,8f,23f);
        } else if(up) cursor=lastCursor;
        else if(pointerPhase=="nearRight" || pointerPhase=="nearLeft")
            cursor=eyes+Vector2.right*(pointerPhase=="nearRight" ? 1f : -1f)*Mathf.Min(height*.22f,92f);
        else cursor=far;
        lastCursor=cursor;pressedPreviously=pressed;
    }

    static float ActualShape(AmadeusCompanion c,params string[] names) {
        float highest=0;
        foreach(var renderer in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>()) {
            var mesh=renderer.sharedMesh;
            if(!renderer.enabled || !mesh) continue;
            for(int i=0;i<mesh.blendShapeCount;i++) {
                var name=mesh.GetBlendShapeName(i);
                if(names.Any(candidate=>name.EndsWith(candidate,StringComparison.OrdinalIgnoreCase)))
                    highest=Mathf.Max(highest,renderer.GetBlendShapeWeight(i));
            }
        }
        return highest;
    }
    static Vector3 BakedToWorld(SkinnedMeshRenderer renderer,Vector3 v) {
        // This Unity player already bakes the avatar's uniform instance scale.
        // Applying TransformPoint here halves the projected bounds at avatarSize=.5.
        return renderer.transform.position+renderer.transform.rotation*v;
    }
    static Vector3 IrisInWorld(AmadeusCompanion c,bool neutral,out int eyes) {
        Vector3 center=Vector3.zero;
        eyes=0;
        foreach(var renderer in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>()) {
            var mesh=renderer.sharedMesh;
            if(!renderer.enabled || !mesh || mesh.blendShapeCount==0)continue;
            var materials=renderer.sharedMaterials;
            int sub=Array.FindIndex(materials,m=>m && m.name.IndexOf("Violet irises",StringComparison.OrdinalIgnoreCase)>=0);
            if(sub<0 || sub>=mesh.subMeshCount)continue;
            var indices=mesh.GetTriangles(sub).Distinct().ToArray();
            if(indices.Length==0)continue;
            var baked=new Mesh();
            // Bake the reference at this exact frame and skin pose. The Animator's
            // normalized humanoid head and the original rendered skin can be a frame apart.
            float[] saved=neutral ? new float[mesh.blendShapeCount] : null;
            try {
                if(neutral)for(int i=0;i<mesh.blendShapeCount;i++) {
                    saved[i]=renderer.GetBlendShapeWeight(i);
                    var name=mesh.GetBlendShapeName(i);
                    if(name.EndsWith("LookLeft",StringComparison.OrdinalIgnoreCase) || name.EndsWith("LookRight",StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith("LookUp",StringComparison.OrdinalIgnoreCase) || name.EndsWith("LookDown",StringComparison.OrdinalIgnoreCase))
                        renderer.SetBlendShapeWeight(i,0f);
                }
                renderer.BakeMesh(baked);
            } finally {
                if(neutral)for(int i=0;i<saved.Length;i++)renderer.SetBlendShapeWeight(i,saved[i]);
            }
            var vertices=baked.vertices;Vector3 sum=Vector3.zero;
            foreach(int i in indices)sum+=vertices[i];
            center+=BakedToWorld(renderer,sum/indices.Length);eyes++;
            UnityEngine.Object.Destroy(baked);
        }
        return eyes>0 ? center/eyes : c.EyesWorld;
    }
    static JObject LandmarkScreen(AmadeusCompanion c,bool raw) {
        var result=new JObject();
        foreach(var bone in new[]{HumanBodyBones.Hips,HumanBodyBones.LeftHand,HumanBodyBones.RightHand,HumanBodyBones.LeftFoot,HumanBodyBones.RightFoot}) {
            var t=raw ? c.Vrm.Humanoid.GetBoneTransform(bone) : c.Actor.GetBoneTransform(bone);
            if(t)result[bone.ToString()]=XY(c.View.WorldToScreenPoint(t.position));
        }
        return result;
    }
    static JArray MeshHalves(AmadeusCompanion c,string name) {
        var result=new JArray();
        var renderer=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().FirstOrDefault(r=>r.sharedMesh &&
            (r.name.StartsWith(name,StringComparison.OrdinalIgnoreCase) || r.sharedMesh.name.StartsWith(name,StringComparison.OrdinalIgnoreCase)));
        if(!renderer)return result;
        var rest=renderer.sharedMesh.vertices;
        var baked=new Mesh();renderer.BakeMesh(baked);var vertices=baked.vertices;
        Vector3[] sums={Vector3.zero,Vector3.zero};int[] counts={0,0};
        for(int i=0;i<rest.Length;i++){
            int half=rest[i].x<0 ? 0 : 1;
            sums[half]+=vertices[i];counts[half]++;
        }
        UnityEngine.Object.Destroy(baked);
        for(int k=0;k<2;k++)if(counts[k]>0)result.Add(XY(c.View.WorldToScreenPoint(BakedToWorld(renderer,sums[k]/counts[k]))));
        return result;
    }
    static JArray ScreenRect(AmadeusCompanion c) {
        var lo=new Vector2(1e20f,1e20f);
        var hi=new Vector2(-1e20f,-1e20f);
        foreach(var renderer in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>()) {
            if(!renderer.enabled || !renderer.sharedMesh)continue;
            var baked=new Mesh();renderer.BakeMesh(baked);
            foreach(var v in baked.vertices) {
                var pixel=c.View.WorldToScreenPoint(BakedToWorld(renderer,v));
                if(pixel.z<=0)continue;
                lo=Vector2.Min(lo,pixel);hi=Vector2.Max(hi,pixel);
            }
            UnityEngine.Object.Destroy(baked);
        }
        return new JArray(Mathf.FloorToInt(lo.x),Screen.height-Mathf.CeilToInt(hi.y),
                          Mathf.CeilToInt(hi.x),Screen.height-Mathf.FloorToInt(lo.y));
    }
    static float TrackingField(AmadeusCompanion c,string name) {
        return (float)typeof(AmadeusCompanion).GetField(name,Private).GetValue(c);
    }
    static bool PatOccurred(AmadeusCompanion c) {
        return (bool)typeof(AmadeusCompanion).GetField("wasPat",Private).GetValue(c);
    }
    static float HeadRollOffset(AmadeusCompanion c) {
        var head=c.Actor.GetBoneTransform(HumanBodyBones.Head);
        var baseLocal=(Quaternion)typeof(AmadeusCompanion).GetField("animated",Private).GetValue(c);
        var baseline=head.parent.rotation*baseLocal;
        var up=head.rotation*Quaternion.Inverse(baseline)*c.View.transform.up;
        return Mathf.Atan2(Vector3.Dot(up,c.View.transform.right),Vector3.Dot(up,c.View.transform.up))*GazeRange.DegreesPerRadian;
    }
    static JArray XY(Vector2 position) {
        return new JArray(Mathf.RoundToInt(position.x),Mathf.RoundToInt(position.y));
    }

    public static IEnumerator CheckPointer(AmadeusCompanion c) {
        string path=Path.Combine(Output,"pointer-check.json");
        var phases=new JObject();
        var startup=new JArray();
        bool nativeIntroSeen=false;
        var report=new JObject {
            {"model",c.Vrm.Vrm.Meta.Name},{"version",c.Vrm.Vrm.Meta.Version},{"screenSize",new JArray(Screen.width,Screen.height)},
            {"screenOrigin","Unity bottom left"},{"startupAnimator",startup},{"phases",phases}
        };
        File.WriteAllText(path,report.ToString());
        foreach(var phase in new[]{"warmup","nearRight","nearLeft","far","headHold","release","headStroke","releaseStroke","bodyHold","finish"}) {
            pointerPhase=phase;phaseStart=Time.realtimeSinceStartup;
            float effective=0,peakSmile=0,peakLids=0,peakLook=0,maxPointerTravel=0,peakMouth=0,peakRoll=0,smileBegan=-1;
            int samples=0;
            bool pat=false;
            var settledLids=new System.Collections.Generic.List<float>();
            Vector2 firstCursor=Vector2.zero;
            float duration=phase=="warmup" ? 2.1f : phase=="nearRight" || phase=="nearLeft" ? .9f :
                phase=="headHold" || phase=="headStroke" || phase=="release" || phase=="releaseStroke" ? 1.8f : 1.15f;
            while(effective<duration && Time.realtimeSinceStartup-phaseStart<12f) {
                yield return new WaitForEndOfFrame();
                if(samples==0) firstCursor=lastCursor;
                maxPointerTravel=Mathf.Max(maxPointerTravel,Vector2.Distance(firstCursor,lastCursor));
                var smile=c.Vrm.Runtime.Expression.GetWeight(ExpressionKey.Happy);
                var mouth=ActualShape(c,"Smile");
                peakSmile=Mathf.Max(peakSmile,smile);
                peakMouth=Mathf.Max(peakMouth,mouth);
                peakRoll=Mathf.Max(peakRoll,Mathf.Abs(HeadRollOffset(c)));
                if(smileBegan<0 && smile>.035f)smileBegan=Time.realtimeSinceStartup-phaseStart;
                if(phase=="warmup" && Time.realtimeSinceStartup-phaseStart<=2.15f && (startup.Count==0 || (float)startup[startup.Count-1]["seconds"]+.105f<=Time.realtimeSinceStartup-phaseStart)) {
                    var state=c.Actor.GetCurrentAnimatorStateInfo(0);
                    var layers=new JArray();
                    for(int layer=0;layer<c.Actor.layerCount;layer++) {
                        var s=c.Actor.GetCurrentAnimatorStateInfo(layer);
                        var clips=c.Actor.GetCurrentAnimatorClipInfo(layer).Where(v=>v.clip && (ClipWeight==null || (float)ClipWeight.GetValue(v)>.01f)).Select(v=>v.clip.name).Distinct().ToArray();
                        bool intro=s.IsName("Base Layer.Intro") || s.IsName("Locomotion Layer.Intro") ||
                            clips.Any(n=>n.IndexOf("PET_INTRO",StringComparison.OrdinalIgnoreCase)>=0);
                        bool active=layer==0 || (LayerWeight==null ? clips.Length>0 : (float)LayerWeight.Invoke(c.Actor,new object[]{layer})>.01f);
                        if(active && intro)nativeIntroSeen=true;
                        layers.Add(new JObject{{"layer",c.Actor.GetLayerName(layer)},{"active",active},{"state",StateHash(s)},
                            {"intro",intro},{"clips",new JArray(clips)}});
                    }
                    startup.Add(new JObject{{"seconds",Time.realtimeSinceStartup-phaseStart},{"state",StateHash(state)},
                        {"shortState",state.shortNameHash},{"idle",state.IsName("Idle")},{"layers",layers},{"happy",smile},
                        {"mouthSmile",mouth},{"lookYaw",TrackingField(c,"yaw")},{"headRoll",HeadRollOffset(c)}});
                }
                peakLids=Mathf.Max(peakLids,ActualShape(c,"Happy","Blink"));
                if((phase=="headHold" || phase=="headStroke") && effective>duration-.5f)settledLids.Add(ActualShape(c,"Blink"));
                peakLook=Mathf.Max(peakLook,ActualShape(c,"LookLeft","LookRight"));
                if(pressedPreviously)pat|=PatOccurred(c);
                effective+=Mathf.Min(Time.unscaledDeltaTime,.12f);samples++;
                yield return null;
            }
            var pt=lastCursor;var eye=c.Eyes;var intent=c.Evaluate(pt);
            var head=c.Actor.GetBoneTransform(HumanBodyBones.Head);
            int irisMeshes;var iris=IrisInWorld(c,false,out irisMeshes);
            var actualPixel=c.View.WorldToScreenPoint(iris);
            int baselineCount;var neutralPixel=c.View.WorldToScreenPoint(IrisInWorld(c,true,out baselineCount));
            if(phase=="far") {
                report["characterRectTopLeftLTRB"]=ScreenRect(c);
                report["foreheadPixelTopLeft"]=XY(new Vector2(eye.x,Screen.height-(eye.y+c.Height*.10f)));
            }
            phases[phase]=new JObject {
                {"pointer",XY(pt)},{"eye",XY(eye)},{"height",c.Height},{"hitHead",c.AtHead(pt)},
                {"rangeWeight",intent.Weight},{"targetYaw",intent.Yaw},{"headYaw",TrackingField(c,"yaw")},
                {"irisMeshes",irisMeshes},{"irisXChangePixels",actualPixel.x-neutralPixel.x},{"irisPixel",XY(actualPixel)},
                {"eyeYaw",TrackingField(c,"eyeYaw")},{"headRotation",new JArray(head.rotation.x,head.rotation.y,head.rotation.z,head.rotation.w)},
                {"actualLookShape",ActualShape(c,"LookLeft","LookRight")},{"peakLookShape",peakLook},{"peakHappy",peakSmile},
                {"lookLeftShape",ActualShape(c,"LookLeft")},{"lookRightShape",ActualShape(c,"LookRight")},
                {"peakEyelidShape",peakLids},{"pat",pat},{"maxPointerTravel",maxPointerTravel},{"samples",samples}
            };
            File.WriteAllText(path,report.ToString());
            phases[phase]["peakHeadRollDegrees"]=peakRoll;
            if(phase=="warmup" || phase=="far" || phase=="headHold" || phase=="release") {
                phases[phase]["normalizedBody"]=LandmarkScreen(c,false);
                phases[phase]["originalBody"]=LandmarkScreen(c,true);
                phases[phase]["visibleHands"]=MeshHalves(c,"Little hands");
                phases[phase]["visibleShoes"]=MeshHalves(c,"Round-toe shoes");
            }
            phases[phase]["peakMouthSmile"]=peakMouth;
            phases[phase]["smileBeganSeconds"]=smileBegan;
            phases[phase]["endHappy"]=c.Vrm.Runtime.Expression.GetWeight(ExpressionKey.Happy);
            if(phase=="far" || phase=="headHold" || phase=="headStroke" || phase=="release" || phase=="releaseStroke") {
                var look=c.Vrm.Runtime.LookAt;
                var eyeOrigin=look.LookAtOriginTransform;
                Vector3 ray=c.View.orthographic?-c.View.transform.forward:(c.View.transform.position-eyeOrigin.position).normalized;
                var direct=look.CalculateYawPitchFromLookAtPosition(eyeOrigin.position+ray);
                var blush=c.GetComponent<ChibiPatBlush>();
                phases[phase]["blushWeight"]=blush ? blush.Weight : -1f;
                phases[phase]["cheekAndForeheadWarmth"]=FaceWarmth(c);
                phases[phase]["lensYawError"]=Mathf.Abs(Mathf.DeltaAngle(look.Yaw,direct.Item1));
                phases[phase]["lensPitchError"]=Mathf.Abs(Mathf.DeltaAngle(look.Pitch,direct.Item2));
                settledLids.Sort();
                phases[phase]["settledLid"]=settledLids.Count>0 ? settledLids[settledLids.Count/2] : ActualShape(c,"Blink");
                phases[phase]["endRoll"]=HeadRollOffset(c);
            }
            if(phase=="warmup")CaptureDesktop(c.View,"pointer-check-arrival.png");
            if(phase=="headHold")CaptureDesktop(c.View,"pointer-check-petting.png");
            if(phase=="release")CaptureDesktop(c.View,"pointer-check-release.png");
            if(phase=="far")CaptureDesktop(c.View,"pointer-check-idle.png");
        }
        var right=phases["nearRight"];var left=phases["nearLeft"];var far=phases["far"];
        report["nearGaze"]=(float)right["headYaw"]>1f && (float)left["headYaw"]<-1f &&
            (float)right["actualLookShape"]>1f && (float)left["actualLookShape"]>1f;
        report["irisFollowsPointer"]=(int)right["irisMeshes"]==2 && (int)left["irisMeshes"]==2 &&
            (float)right["irisXChangePixels"]>.05f && (float)left["irisXChangePixels"]<-.05f;
        report["farReturns"]=(float)far["rangeWeight"]<.01f && Mathf.Abs((float)far["headYaw"])<1f && (float)far["actualLookShape"]<5f;
        foreach(var phase in new[]{"headHold","headStroke"}) {
            var data=phases[phase];
            report[phase]=(bool)data["pat"] && (bool)data["hitHead"] && (float)data["peakHappy"]<.35f &&
                (float)data["peakEyelidShape"]>10f;
        }
        report["quietFaceOnArrival"]=(float)phases["warmup"]["peakHappy"]<.15f;
        report["introSkipped"]=startup.Count>0 && !nativeIntroSeen;
        report["looksAtViewerWhilePetted"]=new[]{"headHold","headStroke"}.All(p=>
            (float)phases[p]["lensYawError"]<3.5f && (float)phases[p]["lensPitchError"]<3.5f && Mathf.Abs((float)phases[p]["endRoll"])<2.5f &&
            (float)phases[p]["settledLid"]>17f && (float)phases[p]["settledLid"]<48f && (float)phases[p]["peakMouthSmile"]<4f);
        var restingTint=(JArray)far["cheekAndForeheadWarmth"];
        report["patLocalBlush"]=new[]{"headHold","headStroke"}.All(p=>{
            var tint=(JArray)phases[p]["cheekAndForeheadWarmth"];
            return tint.Count==3 && restingTint.Count==3 && (float)phases[p]["blushWeight"]>.45f &&
                Enumerable.Range(0,2).All(i=> (float)tint[i]-(float)restingTint[i]>=2.9f/255f && (float)tint[i]-(float)restingTint[i]<=16f/255f) &&
                Mathf.Abs((float)tint[2]-(float)restingTint[2])<.012f;
        });
        report["calmAfterRelease"]=new[]{"release","releaseStroke"}.All(p=>{
            var tint=(JArray)phases[p]["cheekAndForeheadWarmth"];
            return tint.Count==3 && restingTint.Count==3 && (float)phases[p]["blushWeight"]>=0f && (float)phases[p]["blushWeight"]<.08f &&
                Enumerable.Range(0,2).All(i=>Mathf.Abs((float)tint[i]-(float)restingTint[i])<.012f) &&
                (float)phases[p]["peakHappy"]<.10f && (float)phases[p]["peakMouthSmile"]<4f;
        });
        report["stationaryPress"]=(float)phases["headHold"]["maxPointerTravel"]<.01f;
        report["strokeMoved"]=(float)phases["headStroke"]["maxPointerTravel"]>5f;
        report["bodyExcluded"]=!(bool)phases["bodyHold"]["pat"] && !(bool)phases["bodyHold"]["hitHead"];
        report["passed"]=new[]{"nearGaze","irisFollowsPointer","farReturns","headHold","headStroke","stationaryPress","strokeMoved","bodyExcluded",
            "quietFaceOnArrival","introSkipped","looksAtViewerWhilePetted","patLocalBlush","calmAfterRelease"}.All(k=>(bool)report[k]);
        File.WriteAllText(path,report.ToString());
        Debug.Log("[Amadeus pointer check] passed="+report["passed"]+" output="+path);
        Application.Quit();
    }
    static void Store(JObject info) { File.WriteAllText(Path.Combine(Output,"runtime-check.json"),info.ToString()); }
    static IEnumerator MeasureIdles(AmadeusCompanion c) {
        var actor=c.Actor;
        var setting=actor.GetComponent<AvatarAnimatorController>();
        int count=setting ? Mathf.Min(setting.totalIdleAnimations,10) : 1;
        var observations=new JArray();float best=100;int index=0;
        for(int i=0;i<count;i++) {
            float until=Time.realtimeSinceStartup+.55f;
            do { actor.SetFloat("IdleIndex",i);yield return null; } while(Time.realtimeSinceStartup<until);
            Vector3 hips=actor.GetBoneTransform(HumanBodyBones.Hips).position;
            Vector3 head=actor.GetBoneTransform(HumanBodyBones.Head).position;
            Vector3 arms=(actor.GetBoneTransform(HumanBodyBones.LeftHand).position+actor.GetBoneTransform(HumanBodyBones.RightHand).position)*.5f;
            var column=(head-hips).normalized;
            float roll=Mathf.Abs(Vector3.Dot(column,c.View.transform.right)),lean=Mathf.Abs(Vector3.Dot(column,c.View.transform.forward));
            float raised=Mathf.Max(0,Vector3.Dot(arms-hips,c.View.transform.up)/Vector3.Distance(hips,head));
            float score=roll+lean*.74f+raised*.6f;observations.Add(new JObject{{"index",i},{"roll",roll},{"lean",lean},{"raised",raised},{"score",score}});
            if(score<best) {best=score;index=i;}
        }
        actor.SetFloat("IdleIndex",index);
        File.WriteAllText(Path.Combine(Output,"idle-report.json"),new JObject{{"best",index},{"observations",observations}}.ToString());
    }
    static void CaptureDesktop(Camera camera,string filename="desktop-camera.png") {
        var original=camera.targetTexture;var prev=RenderTexture.active;
        var rt=new RenderTexture(Screen.width,Screen.height,24,RenderTextureFormat.ARGB32);
        camera.targetTexture=rt;camera.Render();RenderTexture.active=rt;
        var image=new Texture2D(rt.width,rt.height,TextureFormat.RGBA32,false);
        image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);image.Apply();
        File.WriteAllBytes(Path.Combine(Output,filename),image.EncodeToPNG());
        camera.targetTexture=original;RenderTexture.active=prev;rt.Release();UnityEngine.Object.Destroy(rt);UnityEngine.Object.Destroy(image);
    }
    static void Photo(AmadeusCompanion c,bool portrait) {
        int w=portrait ? 540 : 580,h=portrait ? 540 : 820;
        var go=new GameObject("QA Camera");var cam=go.AddComponent<Camera>();cam.enabled=false;
        cam.transform.rotation=Quaternion.LookRotation(c.View.transform.forward,c.View.transform.up);
        var right=cam.transform.right;var up=cam.transform.up;var forward=cam.transform.forward;
        var lo=new Vector2(10000,10000);var hi=-lo;float depth=Vector3.Dot(c.EyesWorld,forward);
        foreach(var r in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>()) {
            if(!r.enabled || !r.gameObject.activeInHierarchy || !r.sharedMesh)continue;
            var m=new Mesh();r.BakeMesh(m);
            foreach(var p in m.vertices) {
                var v=r.transform.TransformPoint(p);var pt=new Vector2(Vector3.Dot(v,right),Vector3.Dot(v,up));
                lo=Vector2.Min(lo,pt);hi=Vector2.Max(hi,pt);
            }
            UnityEngine.Object.Destroy(m);
        }
        Vector3 center=right*((lo.x+hi.x)*.5f)+up*((lo.y+hi.y)*.5f)+forward*depth;
        var eyeHeight=Vector3.Dot(c.EyesWorld,up);
        var feet=(c.Actor.GetBoneTransform(HumanBodyBones.LeftFoot).position+c.Actor.GetBoneTransform(HumanBodyBones.RightFoot).position)*.5f;
        float footHeight=Vector3.Dot(feet,up),span=Mathf.Abs(eyeHeight-footHeight);
        hi.y=Mathf.Max(hi.y,eyeHeight+span*.13f);lo.y=Mathf.Min(lo.y,footHeight-span*.11f);
        center+=up*((hi.y+lo.y)*.5f-Vector3.Dot(center,up));
        float half=Mathf.Max((hi.y-lo.y)*.62f,(hi.x-lo.x)*h/w*.60f);
        if(portrait) {center=c.EyesWorld-up*(span*.025f);half=span*.198f;}
        cam.transform.position=center-forward*4;cam.nearClipPlane=.01f;cam.farClipPlane=15;
        cam.fieldOfView=2*Mathf.Atan(half/4)*GazeRange.DegreesPerRadian;
        cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=new Color(.78f,.795f,.78f,1);
        var rt=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32);cam.targetTexture=rt;cam.Render();
        var prev=RenderTexture.active;RenderTexture.active=rt;
        var png=new Texture2D(w,h,TextureFormat.RGB24,false);
        png.ReadPixels(new Rect(0,0,w,h),0,0);png.Apply();
        File.WriteAllBytes(Path.Combine(Output,portrait ? "Kurisu-portrait.png" : "Kurisu-desktop.png"),png.EncodeToPNG());
        RenderTexture.active=prev;cam.targetTexture=null;rt.Release();
        UnityEngine.Object.Destroy(rt);UnityEngine.Object.Destroy(png);UnityEngine.Object.Destroy(go);
    }
    public static IEnumerator Run(AmadeusCompanion c) {
        yield return new WaitForSecondsRealtime(3);
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-idles")>=0)yield return MeasureIdles(c);
        var report=new JObject();report["model"]=c.Vrm.Vrm.Meta.Name;report["version"]=c.Vrm.Vrm.Meta.Version;
        report["meshNames"]=new JArray(c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r=>r.enabled && r.sharedMesh).Select(r=>r.sharedMesh.name).Distinct());
        report["humanoid"]=c.Actor.isHuman && c.Actor.GetBoneTransform(HumanBodyBones.Head) && c.Actor.GetBoneTransform(HumanBodyBones.RightHand);
        var eyes=c.Eyes;var near=c.Evaluate(eyes+Vector2.right*c.Height*.15f);
        report["nearGaze"]=near.Weight>.9f && near.Yaw>0;
        report["farGazeOff"]=c.Evaluate(eyes+Vector2.right*1000).Weight==0;
        report["canBlink"]=c.Vrm.Runtime.Expression.ExpressionKeys.Contains(ExpressionKey.Blink);
        report["shaders"]=new JArray(c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(x=>x.sharedMaterial).Select(x=>x.sharedMaterial.shader.name).Distinct());
        report["lights"]=new JArray(UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude,FindObjectsSortMode.None).Select(l=>l.name+" "+l.enabled+" "+l.type+" "+l.intensity+" "+l.color));
        Photo(c,false);Photo(c,true);CaptureDesktop(c.View);
        report["hitHead"]=c.AtHead(c.Eyes);report["missTorso"]=!c.AtHead(c.Eyes-Vector2.up*c.Height*.25f);
        float smile=0,blink=0;
        for(int frame=0;frame<6;frame++) {
            c.Pat(Time.unscaledTime);yield return new WaitForEndOfFrame();
            smile=Mathf.Max(smile,c.Vrm.Runtime.Expression.GetWeight(ExpressionKey.Happy));
            blink=Mathf.Max(blink,c.Vrm.Runtime.Expression.GetWeight(ExpressionKey.Blink));yield return null;
        }
        report["patSmile"]=smile;report["patBlink"]=blink;
        report["headTouch"]=(bool)report["hitHead"] && (bool)report["missTorso"] &&
            (c.Vrm.Vrm.Meta.Name==AmadeusCompanion.ChibiModelName ? blink>.1f : smile>.1f);
        Store(report);
        yield return c.OpenChat();yield return new WaitForSecondsRealtime(.7f);
        var bot=UnityEngine.Object.FindObjectsByType<ChatBot>(FindObjectsInactive.Exclude,FindObjectsSortMode.None).FirstOrDefault(b=>b.enabled && b.llmCharacter);
        if(!bot) { Debug.LogError("[Amadeus test] Chat menu did not open.");yield break; }
        var character=bot.llmCharacter;var llm=character.llm;
        float until=Time.realtimeSinceStartup+125;
        var warm=typeof(ChatBot).GetField("warmUpDone",Private);
        while((!llm.started || !(bool)warm.GetValue(bot)) && !llm.failed && Time.realtimeSinceStartup<until)yield return null;
        report["chatLocal"]=llm.started && !llm.failed && !llm.remote && !character.remote;
        var field=bot.inputContainer.GetComponentInChildren<InputField>();report["inputReady"]=field && field.interactable && (bool)warm.GetValue(bot);
        Store(report);
        if(!(bool)report["inputReady"]) yield break;
        var bubbles=(IList)typeof(ChatBot).GetField("chatBubbles",Private).GetValue(bot);
        var busy=typeof(ChatBot).GetField("blockInput",Private);
        character.numPredict=100;
        string[] turns={"你好，你叫什么名字？我想给这次实验取个代号，叫蓝莓。","我刚才给实验取的两个字的代号是什么？"};
        for(int i=0;i<3;i++) {
            int count=bubbles.Count;
            if(i<2){field.text=turns[i];field.onSubmit.Invoke(field.text);}
            else {
                var gift=bot.transform.GetComponentInParent<Canvas>().rootCanvas.GetComponentsInChildren<Button>()
                    .FirstOrDefault(x=>x.name=="Dr Pepper" && x.interactable);
                report["giftButton"]=(bool)gift;Store(report);
                if(!gift)break;
                gift.onClick.Invoke();
            }
            until=Time.realtimeSinceStartup+100;
            while((bubbles.Count<count+2 || (bool)busy.GetValue(bot)) && Time.realtimeSinceStartup<until)yield return null;
            if(bubbles.Count<count+2 || (bool)busy.GetValue(bot)) {Debug.LogError("[Amadeus test] No reply at "+i);yield break;}
            var response=bubbles[bubbles.Count-1];report["reply"+(i+1)]=((string)response.GetType().GetMethod("GetText").Invoke(response,null)).Trim();
            Store(report);yield return null;
        }
        Debug.Log("[Amadeus test] Chat and model probe finished");
        Application.Quit();
    }
}
