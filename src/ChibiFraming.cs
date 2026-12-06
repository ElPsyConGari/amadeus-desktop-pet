using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Linq;
using Kirurobo;
using UnityEngine;
using UnityEngine.UI;

[DefaultExecutionOrder(32000)]
public sealed class ChibiFraming : MonoBehaviour
{
    static ChibiFraming current;
    AmadeusCompanion companion;
    Slider sizeSlider;
    float originalMin, originalMax, nextMeasure;
    float portraitX;
    int previousWidth, previousHeight;
    // The former view showed 1.48 model units across 2/3 of the monitor.
    // Scale that pixel density across the new window, retaining the shoulders.
    const float ModelUnitsPerDesktop=1.48f/(2f/3f)/1.6f;
    const float WindowHeightFraction=.985f, TopMargin=.025f, CrownAboveEyes=.78f;

    struct WindowRect { public int left, top, right, bottom; }
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hwnd, out WindowRect rect);
    [DllImport("user32.dll")]
    static extern bool MoveWindow(IntPtr hwnd, int x, int y, int width, int height, bool repaint);

    internal void Bind(AmadeusCompanion owner) { companion=owner; current=this; }
    sealed class HeadExtent {
        internal SkinnedMeshRenderer mesh;
        internal Transform head;
        internal Vector3[] points;
    }
    readonly List<HeadExtent> headBounds=new List<HeadExtent>();
    bool measuredHead;
    void CacheHeadBounds(){
        measuredHead=true;
        foreach(var skin in companion.Actor.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
            if(!skin.sharedMesh || !(skin.name.StartsWith("Maid headpiece") || skin.name.Contains("chestnut crown") || skin.name.StartsWith("Face ·")))continue;
            var mesh=skin.sharedMesh;var v=mesh.vertices;var weights=mesh.boneWeights;
            var bone=companion.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Head);
            int j=Array.IndexOf(skin.bones,bone);
            if(j<0 || v.Length!=weights.Length)continue;
            var bind=mesh.bindposes[j];
            var points=new List<Vector3>();
            for(int i=0;i<v.Length;i++)if(weights[i].boneIndex0==j && weights[i].weight0>.85f)points.Add(bind.MultiplyPoint3x4(v[i]));
            if(points.Count==0)continue;
            var hull=new HashSet<Vector3>();
            for(int y=-1;y<=3;y++)for(int k=0;k<16;k++){
                float a=k*.39269908f;var axis=new Vector3(Mathf.Cos(a),y*.50f,Mathf.Sin(a));float best=-1e20f;Vector3 top=points[0];
                foreach(var vtx in points){float t=Vector3.Dot(vtx,axis);if(t>best){best=t;top=vtx;}}
                hull.Add(top);
            }
            headBounds.Add(new HeadExtent{mesh=skin,head=bone,points=hull.ToArray()});
        }
    }
    void FitPortrait(Camera cam){
        if(!companion || cam!=companion.View || !cam.orthographic || !companion.Actor.GetBool("isBigScreen"))return;
        if(!measuredHead)CacheHeadBounds();
        float xmin=1e20f,xmax=-1e20f,top=-1e20f;
        foreach(var bound in headBounds){
            if(!bound.mesh.enabled || !bound.mesh.gameObject.activeInHierarchy)continue;
            foreach(var p in bound.points){
                var eye=cam.transform.InverseTransformPoint(companion.SkinPoint(bound.head.TransformPoint(p)));
                xmin=Mathf.Min(xmin,eye.x);xmax=Mathf.Max(xmax,eye.x);top=Mathf.Max(top,eye.y);
            }
        }
        if(xmax<xmin)return;
        float aspect=Mathf.Max(.1f,cam.aspect);
        float half=Mathf.Max(cam.orthographicSize,(xmax-xmin)/(.94f*2f*aspect));
        cam.orthographicSize=half;
        float sideMargin=half*aspect*.95f;
        float x=Mathf.Clamp(0f,xmax-sideMargin,xmin+sideMargin);
        float y=Mathf.Max(0f,top-half*.94f);
        cam.transform.position+=cam.transform.right*x+cam.transform.up*y;
    }
    void LateUpdate(){if(companion && companion.View)FitPortrait(companion.View);}
    void OnEnable() { if(companion)current=this; Camera.onPreCull+=FitPortrait; }
    void OnDisable() {
        Camera.onPreCull-=FitPortrait;
        if(sizeSlider) {sizeSlider.maxValue=originalMax;sizeSlider.minValue=originalMin;sizeSlider=null;}
        if(current==this)current=null;
    }

    // Native wheel smoothing and the settings UI both write to this slider.
    // Keep their limits, the pending wheel target and a restored profile in sync.
    public static void RefreshRange(Slider slider, ref float min, ref float max, ref float target) {
        if(!slider)return;
        var self=current;
        if(self && self.isActiveAndEnabled && self.companion && self.companion.Actor &&
           self.companion.Actor.gameObject.activeInHierarchy && !self.companion.Actor.GetBool("isBigScreen"))
            self.MeasureRange(slider);
        min=slider.minValue;max=slider.maxValue;target=Mathf.Clamp(target,min,max);
    }
    void MeasureRange(Slider slider) {
        if(sizeSlider!=slider) {
            if(sizeSlider){sizeSlider.maxValue=originalMax;sizeSlider.minValue=originalMin;}
            sizeSlider=slider;originalMin=slider.minValue;originalMax=slider.maxValue;nextMeasure=0;
        }
        if(!companion.View || !companion.View.orthographic || Screen.height<2)return;
        if(Time.unscaledTime<nextMeasure && previousWidth==Screen.width && previousHeight==Screen.height)return;
        previousWidth=Screen.width;previousHeight=Screen.height;nextMeasure=Time.unscaledTime+.35f;
        float windowHeight=Screen.height, monitorHeight=Screen.currentResolution.height;
        var window=UniWindowController.current;
        if(window && window.windowSize.y>1) {
            var rect=new Rect(window.windowPosition,window.windowSize);
            windowHeight=rect.height;
            float best=0;
            for(int i=0;i<UniWindowController.GetMonitorCount();i++){
                var monitor=UniWindowController.GetMonitorRect(i);
                float w=Mathf.Min(rect.xMax,monitor.xMax)-Mathf.Max(rect.xMin,monitor.xMin);
                float h=Mathf.Min(rect.yMax,monitor.yMax)-Mathf.Max(rect.yMin,monitor.yMin);
                if(w>0 && h>0 && w*h>best){best=w*h;monitorHeight=monitor.height;}
            }
        }
        // In rest pose the projected body is 2.20 model units tall.
        float bodyPerScale=1.10f/companion.View.orthographicSize;
        float fraction=Mathf.Min(.80f,.60f*monitorHeight/Mathf.Max(1f,windowHeight));
        float limit=Mathf.Clamp(fraction/bodyPerScale,.04f,originalMax);
        float floor=limit<=originalMin ? limit*.68f : originalMin;
        var save=SaveLoadHandler.Instance;
        slider.minValue=floor;slider.maxValue=limit;
        if(!save || save.data==null)return;
        float fitted=Mathf.Clamp(save.data.avatarSize,floor,limit);
        if(Mathf.Abs(save.data.avatarSize-fitted)>.0001f){
            slider.SetValueWithoutNotify(fitted);
            save.data.avatarSize=fitted;
            SaveLoadHandler.ApplyAllSettingsToAllAvatars();
            save.SaveToDisk();
        }
    }
    public static Vector2 ScrollDelta() {
        var value=Input.mouseScrollDelta;
        if(AmadeusProbe.GestureCheck && AmadeusProbe.ZoomScroll!=Vector2.zero){
            value=AmadeusProbe.ZoomScroll;AmadeusProbe.ZoomScroll=Vector2.zero;
        }
        var self=current;
        if(self && self.sizeSlider && self.originalMax>self.originalMin)
            value.y*=Mathf.Clamp01((self.sizeSlider.maxValue-self.sizeSlider.minValue)/(self.originalMax-self.originalMin));
        return value;
    }

    static bool Owns(AvatarBigScreenHandler handler) {
        return current && current.companion && handler && handler.avatarAnimator==current.companion.Actor;
    }
    public static void BeginPortrait(AvatarBigScreenHandler handler) {
        if(Owns(handler) && handler.MainCamera){
            Vector3 point=handler.MainCamera.WorldToScreenPoint(current.companion.EyesWorld);
            current.portraitX=point.x/Mathf.Max(1,Screen.width);
        }
    }
    static float PortraitHalfHeight(Camera camera) {
        float vertical=ModelUnitsPerDesktop*WindowHeightFraction*.5f;
        // Very narrow portrait monitors still need room for the sides of the hair.
        return Mathf.Max(vertical,.58f/Mathf.Max(.1f,camera.aspect));
    }
    public static float Zoom(AvatarBigScreenHandler handler) {
        if(!Owns(handler) || !handler.MainCamera)return handler.TargetZoom;
        float halfHeight=PortraitHalfHeight(handler.MainCamera);
        if(handler.MainCamera.orthographic)return halfHeight;
        float distance=Vector3.Dot(current.companion.EyesWorld-handler.MainCamera.transform.position,handler.MainCamera.transform.forward);
        return 2f*Mathf.Atan(halfHeight*handler.avatarAnimator.transform.lossyScale.y/Mathf.Max(.1f,distance))*GazeRange.DegreesPerRadian;
    }
    public static float Offset(AvatarBigScreenHandler handler) {
        if(!Owns(handler) || !handler.MainCamera)return handler.YOffset;
        var head=handler.avatarAnimator.GetBoneTransform(handler.attachBone);
        if(!head)return handler.YOffset;
        float aboveEyes=CrownAboveEyes-(1f-2f*TopMargin)*PortraitHalfHeight(handler.MainCamera);
        return (current.companion.EyesWorld.y-head.position.y)/Mathf.Max(.01f,handler.avatarAnimator.transform.lossyScale.y)+aboveEyes;
    }
    public static float Fade(AvatarBigScreenHandler handler) {
        return Owns(handler) ? .12f*handler.avatarAnimator.transform.lossyScale.y : handler.FadeYOffset;
    }
    public static Rect CloseupRect(Rect monitor, Vector2 center) {
        float height=Mathf.Max(1,Mathf.Round(monitor.height*WindowHeightFraction));
        float width=Mathf.Max(1,Mathf.Round(Mathf.Min(height*1.05f,monitor.width)));
        float x=Mathf.Clamp(Mathf.Round(center.x-width*.5f),monitor.xMin,monitor.xMax-width);
        return new Rect(x,monitor.yMax-height,width,height);
    }
    public static bool MovePortrait(IntPtr hwnd,int x,int y,int width,int height,bool repaint,AvatarBigScreenHandler handler) {
        if(!Owns(handler))return MoveWindow(hwnd,x,y,width,height,repaint);
        var monitor=new Rect(x,y,width,height);
        WindowRect old;
        Vector2 center=monitor.center;
        if(GetWindowRect(hwnd,out old)){
            center.x=old.left+(old.right-old.left)*current.portraitX;
        }
        var bounds=CloseupRect(monitor,center);
        return MoveWindow(hwnd,(int)bounds.x,(int)bounds.y,(int)bounds.width,(int)bounds.height,repaint);
    }
}
