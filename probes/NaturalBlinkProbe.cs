using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Kirurobo;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    public static readonly bool NaturalBlinkCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-blink-check")>=0;
    static float frozenBlinkTime=-1;
    public static void BlinkClock(float now,ref float began,ref float next){
        if(frozenBlinkTime<0)return;
        began=now-frozenBlinkTime;next=now+3.4f;
    }

    // Read the real transparent player buffer. Only the comparison images use an offscreen pass.
    static Texture2D BlinkRead(Rect crop,RenderTexture target){
        var previous=RenderTexture.active;
        try{
            RenderTexture.active=target;
            var image=new Texture2D((int)crop.width,(int)crop.height,TextureFormat.RGBA32,false);
            image.ReadPixels(crop,0,0);image.Apply();return image;
        }finally{RenderTexture.active=previous;}
    }
    static Rect BlinkCrop(AmadeusCompanion c){
        Vector2 left=c.FaceTapPoint(1),right=c.FaceTapPoint(-1),mid=(left+right)*.5f;
        float span=Vector2.Distance(left,right);
        int x=Mathf.Clamp(Mathf.FloorToInt(mid.x-span*.91f),0,Screen.width-2);
        int y=Mathf.Clamp(Mathf.FloorToInt(mid.y-span*.38f),0,Screen.height-2);
        int w=Mathf.Clamp(Mathf.CeilToInt(span*1.82f),1,Screen.width-x);
        int h=Mathf.Clamp(Mathf.CeilToInt(span*.80f),1,Screen.height-y);
        return new Rect(x,y,w,h);
    }
    static bool IsViolet(Color32 p){return p.a>170 && p.r>65 && p.b>p.g+10 && p.r>p.g+7 && p.b>p.r+2;}
    static bool IsSkin(Color32 p){return p.a>170 && p.r>145 && p.r>p.g+5 && p.r>p.b+2;}
    sealed class BlinkSkinReference : IDisposable {
        public readonly SkinnedMeshRenderer eye;
        readonly Mesh original,uncovered;
        readonly int blink;
        public float Travel{get{return eye.GetBlendShapeWeight(blink);}}
        public BlinkSkinReference(SkinnedMeshRenderer skin){
            eye=skin;original=eye.sharedMesh;uncovered=UnityEngine.Object.Instantiate(original);
            blink=Enumerable.Range(0,original.blendShapeCount).First(i=>original.GetBlendShapeName(i)=="Blink");
            for(int i=0;i<eye.sharedMaterials.Length;i++)
                if(eye.sharedMaterials[i].name.StartsWith("Eyelid skin"))uncovered.SetTriangles(new System.Collections.Generic.List<int>(),i);
        }
        public void RemoveCover(){eye.sharedMesh=uncovered;}
        public void Restore(){eye.sharedMesh=original;}
        public void SetTestCaster(bool enabled){eye.shadowCastingMode=enabled ?
            UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;}
        public void Dispose(){UnityEngine.Object.Destroy(uncovered);}
    }
    static JObject BlinkEyeStats(Color32[] game,Color32[] whole,Color32[] without,Rect crop,Vector2 eye,Vector2 eyeAxis) {
        int w=(int)crop.width,violet=0,skinDiff=0,maxDiff=0,total=0;
        float distance=eyeAxis.magnitude;
        Vector2 right=eyeAxis/distance;Vector2 up=new Vector2(-right.y,right.x);
        float minX=1e8f,minY=1e8f,maxX=-1e8f,maxY=-1e8f;
        Vector2 center=eye-crop.min;
        for(int i=0;i<game.Length;i++){
            float x=i%w-center.x,y=i/w-center.y;
            if(Mathf.Abs(x)>distance*.34f || y>distance*.25f || y< -distance*.32f)continue;
            total++;
            if(IsViolet(game[i])){
                violet++;
                float u=x*right.x+y*right.y,v=x*up.x+y*up.y;
                minX=Mathf.Min(minX,u);maxX=Mathf.Max(maxX,u);minY=Mathf.Min(minY,v);maxY=Mathf.Max(maxY,v);
            }
            if(whole==null || !IsSkin(whole[i]) || !IsSkin(without[i]))continue;
            var a=whole[i];var b=without[i];
            int d=Math.Max(Math.Abs(a.r-b.r),Math.Max(Math.Abs(a.g-b.g),Math.Abs(a.b-b.b)));
            if(d>3)skinDiff++;maxDiff=Math.Max(maxDiff,d);
        }
        return new JObject{{"actualVioletPixels",violet},{"violetWidth",violet>0?maxX-minX+1:0},{"violetHeight",violet>0?maxY-minY+1:0},
            {"skinDifferencePixels",skinDiff},{"maxSkinDifference",maxDiff},{"eyeRegionPixels",total}};
    }
    static JObject BlinkShot(AmadeusCompanion c,BlinkSkinReference[] refs,string folder,string phase,bool compare){
        Rect rect=BlinkCrop(c);var frame=BlinkRead(rect,null);
        var a=c.FaceTapPoint(1);var b=c.FaceTapPoint(-1);float distance=Vector2.Distance(a,b);
        Color32[] full=null,uncovered=null,withCaster=null;
        var cam=c.View;
        var previous=cam.targetTexture;var target=RenderTexture.GetTemporary(Screen.width,Screen.height,24,RenderTextureFormat.ARGB32);
        try{
            if(compare){
                cam.targetTexture=target;cam.Render();
                var original=BlinkRead(rect,target);full=original.GetPixels32();UnityEngine.Object.Destroy(original);
                foreach(var r in refs)r.RemoveCover();
                cam.Render();var bare=BlinkRead(rect,target);uncovered=bare.GetPixels32();UnityEngine.Object.Destroy(bare);
                if(phase=="closed"){
                    foreach(var r in refs){r.Restore();r.SetTestCaster(true);}
                    cam.Render();var cast=BlinkRead(rect,target);withCaster=cast.GetPixels32();
                    File.WriteAllBytes(Path.Combine(folder,"closed-forced-eye-cast.png"),cast.EncodeToPNG());UnityEngine.Object.Destroy(cast);
                }
            }
        }finally{
            if(compare)foreach(var r in refs){r.Restore();if(phase=="closed")r.SetTestCaster(false);}
            cam.targetTexture=previous;RenderTexture.ReleaseTemporary(target);
        }
        var game=frame.GetPixels32();File.WriteAllBytes(Path.Combine(folder,phase+".png"),frame.EncodeToPNG());UnityEngine.Object.Destroy(frame);
        var result=new JObject{{"left",BlinkEyeStats(game,full,uncovered,rect,a,a-b)},
            {"right",BlinkEyeStats(game,full,uncovered,rect,b,a-b)},{"shape",new JArray(refs[0].Travel,refs[1].Travel)},{"eyeSpacingPx",distance}};
        if(withCaster!=null){
            result["left"]["extraCasterPixelsWhenForcedOn"]=BlinkEyeStats(game,full,withCaster,rect,a,a-b)["skinDifferencePixels"];
            result["right"]["extraCasterPixelsWhenForcedOn"]=BlinkEyeStats(game,full,withCaster,rect,b,a-b)["skinDifferencePixels"];
        }
        return result;
    }
    public static IEnumerator CheckNaturalBlink(AmadeusCompanion c){
        string file=Path.Combine(Output,"blink-check.json"),folder=Path.Combine(Output,"natural-blink");
        Directory.CreateDirectory(folder);
        var report=new JObject{{"version",c.Vrm.Vrm.Meta.Version},{"passed",false}};
        yield return new WaitForSecondsRealtime(1.3f);
        var window=UniWindowController.current;
        var big=AvatarBigScreenHandler.ActiveHandlers.FirstOrDefault(h=>h && h.isActiveAndEnabled && h.avatarAnimator==c.Actor);
        var host=UnityEngine.Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(h=>h.enabled && h.radialMenuObject && h.transform.parent && h.transform.parent.name=="CircleMenu");
        if(!big || !host || !BindProbeWindow(window,big,report)){
            File.WriteAllText(file,report.ToString());Application.Quit();yield break;
        }
        var open=new JObject();report["portrait"]=open;
        yield return PressPortraitSegment(host.radialMenuObject.GetComponent<Xamin.CircleSelector>(),open);
        if(!(bool)open["clicked"]){File.WriteAllText(file,report.ToString());Application.Quit();yield break;}
        yield return WaitForCamera(big,true);
        var refs=new[]{"Gaze L","Gaze R"}.Select(prefix=>new BlinkSkinReference(c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().First(r=>r.name.StartsWith(prefix)))).ToArray();
        var actual=new JArray();report["automaticFrames"]=actual;
        var samples=new JObject();report["samples"]=samples;
        // Some idle clips also move the lids. Start on the timer edge from
        // the actual ordinary blink, then keep every frame through reopening.
        float until=Time.realtimeSinceStartup+9f,initialStart=TrackingField(c,"blinkAt");
        var liveFrames=new List<Texture2D>();
        var liveRects=new List<Rect>();var liveCenters=new List<Vector2[]>();
        do{
            yield return new WaitForEndOfFrame();
            float start=TrackingField(c,"blinkAt");
            if(start>initialStart){
                var rect=BlinkCrop(c);
                liveFrames.Add(BlinkRead(rect,null));liveRects.Add(rect);
                liveCenters.Add(new[]{c.FaceTapPoint(1),c.FaceTapPoint(-1)});
                actual.Add(new JObject{{"elapsed",Time.unscaledTime-start},{"shape",new JArray(refs[0].Travel,refs[1].Travel)}});
                if(Time.unscaledTime-start>.34f)break;
            }
            yield return null;
        }while(Time.realtimeSinceStartup<until);
        // PNG compression and two-eye pixel counts happen after the blink so
        // the probe does not skip the short closed hold on a 45 Hz monitor.
        for(int i=0;i<liveFrames.Count;i++){
            var image=liveFrames[i];var pixels=image.GetPixels32();var points=liveCenters[i];
            var axis=points[0]-points[1];
            actual[i]["left"]=BlinkEyeStats(pixels,null,null,liveRects[i],points[0],axis);
            actual[i]["right"]=BlinkEyeStats(pixels,null,null,liveRects[i],points[1],axis);
            File.WriteAllBytes(Path.Combine(folder,"automatic-"+i.ToString("D2")+".png"),image.EncodeToPNG());
            UnityEngine.Object.Destroy(image);
        }
        // Freeze elapsed time, leaving the shipping expression graph, skinned mesh
        // and shaders active. This includes late closure between real display ticks.
        string[] labels={"open","shut25","shut50","shut76","shut84","shut90","shut95","closed","lift90","lift65","lift35","reopen"};
        float[] seconds={.4f,.0246f,.0375f,.051f,.0561f,.0603f,.0648f,.086f,.1293f,.164f,.200f,.29f};
        bool pass=true;
        try{
            for(int i=0;i<labels.Length;i++){
                frozenBlinkTime=seconds[i];
                yield return null;yield return null;yield return new WaitForEndOfFrame();
                var record=BlinkShot(c,refs,folder,labels[i],true);samples[labels[i]]=record;
                bool clean=true;
                foreach(string side in new[]{"left","right"}){
                    var eye=record[side];int violet=(int)eye["actualVioletPixels"];
                    if(i==0 || i==labels.Length-1)clean &= violet>60;
                    // The reported purple rail occupies 40% of the open iris
                    // at .76 and 28% at .84. A tapering sliver may remain; a
                    // wide, full-colour band under a nearly shut lash may not.
                    if(i>0){
                        var baseline=samples["open"][side];
                        float frac=violet/(float)Mathf.Max(1,(int)baseline["actualVioletPixels"]);
                        float height=(float)eye["violetHeight"]/Mathf.Max(1,(float)baseline["violetHeight"]);
                        eye["openIrisFraction"]=frac;eye["openIrisHeightFraction"]=height;
                        if(labels[i]=="shut50")clean &= frac>.12f && height>.20f;
                        if(labels[i]=="shut76")clean &= frac<=.20f;
                        if(labels[i]=="shut84")clean &= frac<=.06f;
                    }
                    if(i>=6 && i<=7)clean &= violet<=2;
                    if(i>0 && i<labels.Length-1)clean &= (int)eye["skinDifferencePixels"]<=6;
                }
                record["pass"]=clean;pass &= clean;
            }
        }finally{frozenBlinkTime=-1;foreach(var r in refs)r.Dispose();}
        report["passed"]=pass && actual.Count>=2 && actual.Any(frame=>(float)frame["shape"][0]>=90f) &&
            (float)samples["open"]["eyeSpacingPx"]>120f;
        File.WriteAllText(file,report.ToString());Application.Quit();
    }
}
