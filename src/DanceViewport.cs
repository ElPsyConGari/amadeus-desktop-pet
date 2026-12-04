using UnityEngine;
using Kirurobo;

// Frame once for the limits of a song. Only an actual change of view, window or avatar size can move the stage.
sealed class DanceViewport
{
    Rect visible;
    float nextWindowCheck;
    int width,height;
    Camera sized;
    float originalSize,writtenSize;

    public void Release()
    {
        if(sized && Mathf.Abs(sized.orthographicSize-writtenSize)<.0002f)sized.orthographicSize=originalSize;
        sized=null;
    }

    public Rect VisibleRect()
    {
        if(width==Screen.width && height==Screen.height && Time.unscaledTime<nextWindowCheck)return visible;
        width=Screen.width;height=Screen.height;nextWindowCheck=Time.unscaledTime+.35f;
        visible=new Rect(0,0,width,height);
        var window=UniWindowController.current;
        if(!window) return visible;
        var pos=window.windowPosition;
        var size=window.windowSize;
        if(size.x<1 || size.y<1)return visible;
        float best=0;
        for(int i=0;i<UniWindowController.GetMonitorCount();i++) {
            var m=UniWindowController.GetMonitorRect(i);
            float l=Mathf.Max(0,(m.xMin-pos.x)*width/size.x),r=Mathf.Min(width,(m.xMax-pos.x)*width/size.x);
            float b=Mathf.Max(0,(m.yMin-pos.y)*height/size.y),t=Mathf.Min(height,(m.yMax-pos.y)*height/size.y);
            if(r-l<32 || t-b<32)continue;
            float area=(r-l)*(t-b);
            if(area>best){visible=new Rect(l,b,r-l,t-b);best=area;}
        }
        return visible;
    }

    static Vector2 AtDepth(Camera cam,float x,float y,float depth)
    {
        var p=cam.ScreenToWorldPoint(new Vector3(x,y,depth))-cam.transform.position;
        return new Vector2(Vector3.Dot(p,cam.transform.right),Vector3.Dot(p,cam.transform.up));
    }

    public Vector3 Fit(Camera cam,Vector3 preferred,Bounds travel,float size)
    {
        Rect r=VisibleRect();
        float pad=Mathf.Clamp(r.height*.035f,8,38);
        float l=r.xMin+pad,b=r.yMin+pad,h=r.xMax-pad,t=r.yMax-pad;
        if(h<=l || t<=b)return preferred;
        Vector3 lo=travel.min*size,hi=travel.max*size;
        Vector3 p=preferred-cam.transform.position;
        float depth=Mathf.Max(Vector3.Dot(p,cam.transform.forward),hi.z+.1f);
        float x=Vector3.Dot(p,cam.transform.right),y=Vector3.Dot(p,cam.transform.up);
        if(sized && (sized!=cam || !cam.orthographic))Release();
        if(cam.orthographic) {
            float zoom=cam.orthographicSize;
            if(!sized || Mathf.Abs(zoom-writtenSize)>.0002f)originalSize=zoom;
            sized=cam;
            var space=AtDepth(cam,h,t,depth)-AtDepth(cam,l,b,depth);
            writtenSize=Mathf.Max(originalSize,zoom*Mathf.Max((hi.x-lo.x)/space.x,(hi.y-lo.y)/space.y));
            if(Mathf.Abs(zoom-writtenSize)>.0001f)cam.orthographicSize=writtenSize;
            var leftBottom=AtDepth(cam,l,b,depth);var rightTop=AtDepth(cam,h,t,depth);
            return cam.transform.position+cam.transform.forward*depth+
                cam.transform.right*Mathf.Clamp(x,leftBottom.x+hi.x,rightTop.x+lo.x)+
                cam.transform.up*Mathf.Clamp(y,leftBottom.y-lo.y,rightTop.y-hi.y);
        }
        Vector2 lower=Vector2.zero,upper=Vector2.zero;
        for(int i=0;i<4;i++) {
            float near=depth-hi.z,far=depth-lo.z;
            var a=AtDepth(cam,l,b,near);var af=AtDepth(cam,l,b,far);
            var z=AtDepth(cam,h,t,near);var zf=AtDepth(cam,h,t,far);
            lower=new Vector2(Mathf.Max(a.x,af.x)+hi.x,Mathf.Max(a.y,af.y)-lo.y);
            upper=new Vector2(Mathf.Min(z.x,zf.x)+lo.x,Mathf.Min(z.y,zf.y)-hi.y);
            if(i==3 || (upper.x>=lower.x && upper.y>=lower.y))break;
            // A perspective camera can fit an oversize performance by moving its stage back.
            float extra=Mathf.Max((lower.x-upper.x)/Mathf.Max(.001f,z.x-a.x),(lower.y-upper.y)/Mathf.Max(.001f,z.y-a.y));
            depth+=near*Mathf.Max(0,extra)+.001f;
        }
        return cam.transform.position+cam.transform.forward*depth+
            cam.transform.right*Mathf.Clamp(x,lower.x,upper.x)+cam.transform.up*Mathf.Clamp(y,lower.y,upper.y);
    }
}
