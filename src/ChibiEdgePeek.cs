using Kirurobo;
using UnityEngine;

// The window is free throughout a drag. Only an intentional drop at an exposed
// monitor edge takes ownership of its x coordinate. Coordinates are desktop
// pixels with the same bottom-left origin as UniWindowController.
public sealed class ChibiEdgePeek
{
    readonly AmadeusCompanion owner;
    readonly ChibiReactions.Arm left,right;
    readonly Transform hips,skinLeft,skinRight,skinUpperLeft,skinUpperRight;
    readonly Vector3 palmLeft,palmRight;
    bool dragging,released,useLeft;
    float border,weight;
    internal int Side {get;private set;}
    internal bool IsDragging {get{return dragging;}}
    internal HumanBodyBones Hand {get{return useLeft?HumanBodyBones.LeftHand:HumanBodyBones.RightHand;}}

    internal ChibiEdgePeek(AmadeusCompanion c) {
        owner=c;left=new ChibiReactions.Arm(c.Actor,true);right=new ChibiReactions.Arm(c.Actor,false);
        hips=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Hips);
        skinLeft=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.LeftHand);
        skinRight=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.RightHand);
        skinUpperLeft=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        skinUpperRight=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.RightUpperArm);
        foreach(var mesh in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>(true)){
            if(!mesh.sharedMesh || !mesh.sharedMesh.name.StartsWith("Little hands"))continue;
            palmLeft=PalmAnchor(mesh,skinLeft);palmRight=PalmAnchor(mesh,skinRight);break;
        }
    }

    static Vector3 PalmAnchor(SkinnedMeshRenderer skin,Transform wrist){
        var mesh=skin.sharedMesh;int bone=System.Array.IndexOf(skin.bones,wrist);
        if(bone<0)return Vector3.zero;
        var weights=mesh.boneWeights;var vertices=mesh.vertices;
        Vector3 mean=Vector3.zero;int n=0;
        for(int i=0;i<vertices.Length;i++)if(weights[i].boneIndex0==bone){mean+=vertices[i];n++;}
        return n>0 ? mesh.bindposes[bone].MultiplyPoint3x4(mean/n) : Vector3.zero;
    }

    public static bool OwnsNative(Animator actor){
        var c=AmadeusCompanion.Current;
        return c && c.isActiveAndEnabled && c.Actor==actor && c.Edge!=null;
    }
    internal void BeginBodyDrag(){Cancel();dragging=true;}
    internal void EndBodyDrag(){if(dragging){dragging=false;released=true;}}
    internal void Cancel(){dragging=false;released=false;Side=0;weight=0;}
    internal void RestorePose(){left.Restore();right.Restore();}

    internal static int FindEdge(Rect[] monitors,Vector2 point,float reach,out float edge){
        edge=0;int side=0;float closest=reach;
        for(int i=0;i<monitors.Length;i++){
            var m=monitors[i];
            if(point.y<=m.yMin+12 || point.y>=m.yMax-12)continue;
            for(int sign=-1;sign<=1;sign+=2){
                float line=sign<0?m.xMin:m.xMax;
                float distance=Mathf.Abs(point.x-line);
                if(distance>closest)continue;
                var across=new Vector2(line+sign,point.y);bool seam=false;
                for(int j=0;j<monitors.Length;j++)if(j!=i && monitors[j].Contains(across)){seam=true;break;}
                if(!seam){closest=distance;side=sign;edge=line;}
            }
        }
        return side;
    }

    internal void Step(){
        if(dragging || (!released && Side==0))return;
        var a=owner.Actor;var window=UniWindowController.current;
        if(!window || !hips || !skinLeft || !skinRight || !skinUpperLeft || !skinUpperRight ||
           a.GetBool("isBigScreen") || a.GetBool("isDancing") || a.GetBool("isWindowSit") ||
           a.GetBool("isTaskbarSit") || a.GetBool("isSitting") || ChibiRestPose.Sleeping(a,a.GetCurrentAnimatorStateInfo(0))){
            Cancel();return;
        }
        var size=window.clientSize;
        if(Screen.width<1 || Screen.height<1 || size.x<2 || size.y<2){Cancel();return;}
        var pos=window.windowPosition;var view=owner.View;
        var rootPixel=view.WorldToScreenPoint(hips.position);
        var mid=new Vector2(rootPixel.x,owner.Eyes.y);
        float sx=size.x/Screen.width,sy=size.y/Screen.height;
        var desktop=pos+new Vector2(mid.x*sx,mid.y*sy);
        float width=owner.Height*.49f*sx;
        if(released){
            released=false;
            var monitors=new Rect[UniWindowController.GetMonitorCount()];
            for(int i=0;i<monitors.Length;i++)monitors[i]=UniWindowController.GetMonitorRect(i);
            Side=FindEdge(monitors,desktop,width*.46f,out border);
            if(Side==0)return;
            useLeft=(view.WorldToScreenPoint(skinUpperLeft.position).x>view.WorldToScreenPoint(skinUpperRight.position).x)==(Side<0);
        }
        float cut=mid.x*sx+Side*.035f*width;
        float newX=Mathf.Round(border-cut);
        if(Mathf.Abs(newX-pos.x)>=1f)window.windowPosition=new Vector2(newX,pos.y);
        // The exposed arm crosses the chest to grip the edge. Move the visual
        // palm centre, accounting for the difference between skin and control rig.
        if(owner.Reactions.Active || (owner.Limbs!=null && owner.Limbs.Active>=0))return;
        var arm=useLeft?left:right;
        var wrist=useLeft?skinLeft:skinRight;
        var shoulder=useLeft?skinUpperLeft:skinUpperRight;
        var palm=wrist.TransformPoint(useLeft?palmLeft:palmRight);
        var grip=view.WorldToScreenPoint(shoulder.position);
        grip.x=(border-newX-Side*width*.052f)/sx;
        grip.y-=owner.Height*.018f;
        var span=Vector3.Distance(arm.shoulder.position,arm.elbow.position)+Vector3.Distance(arm.elbow.position,arm.hand.position);
        var goal=view.ScreenToWorldPoint(grip)-view.transform.forward*span*.56f;
        goal+=arm.shoulder.position-shoulder.position-(palm-wrist.position);
        var pole=-Side*view.transform.right-view.transform.up*.95f+view.transform.forward*.55f;
        weight=Mathf.MoveTowards(weight,1f,Mathf.Min(.1f,Time.unscaledDeltaTime)*5f);
        arm.Reach(goal,pole,weight);
    }
}
