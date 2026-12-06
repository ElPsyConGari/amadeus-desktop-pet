using System.Collections;
using System.IO;
using System.Linq;
using Kirurobo;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.EventSystems;

public static partial class AmadeusProbe
{
    static PointerEventData EdgeBodyPress(AmadeusCompanion c,AmadeusDrag move,int inside){
        var hip=c.View.WorldToScreenPoint(c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Hips).position);
        var eventData=new PointerEventData(EventSystem.current){button=PointerEventData.InputButton.Left,pointerDrag=move.gameObject};
        foreach(float dy in new[]{.04f,.07f,.10f,.015f})
            foreach(float dx in new[]{.008f,.025f,.04f}){
                var point=new Vector2(hip.x+c.Height*dx*inside,hip.y+c.Height*dy);
                if(c.BlocksBodyDrag(point))continue;
                eventData.pressPosition=eventData.position=point;
                move.OnInitializePotentialDrag(eventData);
                if(eventData.pointerDrag)move.OnBeginDrag(eventData);
                return eventData;
            }
        return eventData;
    }

    static Vector2 PalmPixel(AmadeusCompanion c,HumanBodyBones joint){
        var wrist=c.Vrm.Humanoid.GetBoneTransform(joint);
        var skin=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().First(x=>x.enabled && x.sharedMesh.name.StartsWith("Little hands"));
        var mesh=new Mesh();Vector2 sum=Vector2.zero;int count=0;
        try{
            skin.BakeMesh(mesh);var verts=mesh.vertices;var bones=skin.bones;var weights=skin.sharedMesh.boneWeights;
            for(int i=0;i<verts.Length;i++){
                if(bones[weights[i].boneIndex0]!=wrist)continue;
                sum+=(Vector2)c.View.WorldToScreenPoint(BakedToWorld(skin,verts[i]));count++;
            }
        }finally{Object.Destroy(mesh);}
        return count==0?new Vector2(-1e8f,-1e8f):sum/count;
    }

    static float SaveEdgeCapture(int side,float cut,Rect body,Vector2 palm){
        float margin=Mathf.Max(3,body.width*.08f);
        int x0=Mathf.Clamp(Mathf.FloorToInt(side<0?cut:body.xMin-margin),0,Screen.width-1);
        int x1=Mathf.Clamp(Mathf.CeilToInt(side<0?body.xMax+margin:cut),x0+1,Screen.width);
        int y0=Mathf.Clamp(Mathf.FloorToInt(body.yMin-margin),0,Screen.height-1);
        int y1=Mathf.Clamp(Mathf.CeilToInt(body.yMax+margin),y0+1,Screen.height);
        var tex=new Texture2D(x1-x0,y1-y0,TextureFormat.RGBA32,false);
        var old=RenderTexture.active;
        try{
            RenderTexture.active=null;tex.ReadPixels(new Rect(x0,y0,x1-x0,y1-y0),0,0);tex.Apply();
            File.WriteAllBytes(Path.Combine(Output,side<0?"edge-left.png":"edge-right.png"),tex.EncodeToPNG());
            var pixels=tex.GetPixels32();float radius=Mathf.Max(2f,body.width*.022f);int total=0,skin=0;
            for(int y=Mathf.Clamp(Mathf.FloorToInt(palm.y-radius)-y0,0,tex.height);y<Mathf.Min(tex.height,palm.y+radius-y0);y++)
                for(int x=Mathf.Clamp(Mathf.FloorToInt(palm.x-radius)-x0,0,tex.width);x<Mathf.Min(tex.width,palm.x+radius-x0);x++){
                    var color=pixels[y*tex.width+x];
                    if(color.a>180 && color.r>110 && color.r-color.g>5 && color.r-color.g<52 && color.r>color.b && color.g>color.b-12)skin++;
                    total++;
                }
            return (float)skin/Mathf.Max(1,total);
        }finally{RenderTexture.active=old;Object.Destroy(tex);}
    }

    static IEnumerator CheckEdge(AmadeusCompanion c){
        yield return new WaitForSecondsRealtime(2.2f);
        var report=new JObject();bool ok=true,finished=false;
        var window=UniWindowController.current;
        var move=Object.FindObjectsByType<AmadeusDrag>(FindObjectsInactive.Exclude,FindObjectsSortMode.None).FirstOrDefault();
        var handler=AvatarBigScreenHandler.ActiveHandlers.FirstOrDefault(x=>x && x.avatarAnimator==c.Actor);
        var start=window?window.windowPosition:Vector2.zero;
        try{
            if(!move || !window || !handler || !BindProbeWindow(window,handler,report)){report["error"]="Missing live Unity window or handle";ok=false;yield break;}
            start=window.windowPosition;
            var rect=MonitorFor(WindowRect(window));
            var setup=new[]{new Rect(-1200,-100,1200,900),new Rect(0,0,1280,800)};
            float border;
            bool fixture=ChibiEdgePeek.FindEdge(setup,new Vector2(-1196,240),40,out border)==-1 && border==-1200 &&
                ChibiEdgePeek.FindEdge(setup,new Vector2(1,240),40,out border)==0 &&
                ChibiEdgePeek.FindEdge(setup,new Vector2(1271,240),40,out border)==1;
            report["negativeMonitorAndSeam"]=fixture;ok&=fixture;
            for(int side=-1;side<=1;side+=2){
                var result=new JObject();report[side<0?"left":"right"]=result;
                var sx=window.clientSize.x/Screen.width;var sy=window.clientSize.y/Screen.height;
                float edge=side<0?rect.xMin:rect.xMax;
                float x=c.View.WorldToScreenPoint(c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Hips).position).x*sx;
                var center=new Vector2(Mathf.Round(rect.center.x-x),Mathf.Round(rect.center.y-c.Eyes.y*sy));
                window.windowPosition=center;
                yield return new WaitForEndOfFrame();
                var e=EdgeBodyPress(c,move,-side);result["bodyGrabbed"]=c.Edge.IsDragging;
                window.windowPosition=new Vector2(Mathf.Round(edge-x-side*c.Height*.09f*sx),center.y);
                yield return new WaitForEndOfFrame();
                bool free=c.Edge.Side==0 && c.Edge.IsDragging;
                move.OnEndDrag(e);yield return new WaitForSecondsRealtime(.8f);yield return new WaitForEndOfFrame();
                var body=AvatarPixels(c);var pos=window.windowPosition;
                float width=body.width*sx,low=pos.x+body.xMin*sx,high=pos.x+body.xMax*sx;
                float fraction=Mathf.Clamp01((side<0?high-edge:edge-low)/width);
                var palmPoint=PalmPixel(c,c.Edge.Hand);
                float palm=pos.x+palmPoint.x*sx;float palmInside=-side*(palm-edge);
                result["monitor"]=BoundsData(rect);result["window"]=BoundsData(WindowRect(window));
                result["skinRange"]=new JArray(low,high);result["visibleFraction"]=fraction;
                result["side"]=c.Edge.Side;result["hand"]=c.Edge.Hand.ToString();result["handPixelsInside"]=palmInside;
                bool pass=free && c.Edge.Side==side && fraction>=.45f && fraction<=.60f &&
                    palmInside>=-2 && palmInside<=Mathf.Max(4f,width*.075f);
                float skinRatio=SaveEdgeCapture(side,(edge-pos.x)/sx,body,palmPoint);
                bool curious=c.PresentedFace==ChibiReactionKind.Puzzled && ActualShape(c,"Expression Puzzled")>20f;
                result["curiousPeek"]=curious;pass&=curious;
                result["visiblePalmSkin"]=skinRatio;pass&=skinRatio>.30f;
                e=EdgeBodyPress(c,move,-side);
                bool freed=c.Edge.IsDragging && c.Edge.Side==0;
                window.windowPosition=center;move.OnEndDrag(e);
                yield return new WaitForSecondsRealtime(.35f);
                freed&=c.Edge.Side==0 && Mathf.Abs(window.windowPosition.x-center.x)<=2;
                result["draggedOut"]=freed;result["pass"]=pass && freed;ok&=pass && freed;
            }
            finished=true;
        }finally{
            if(c.Edge!=null)c.Edge.Cancel();
            if(window)window.windowPosition=start;
            report["passed"]=ok && finished;File.WriteAllText(Path.Combine(Output,"edge-check.json"),report.ToString());Application.Quit();
        }
    }
}
