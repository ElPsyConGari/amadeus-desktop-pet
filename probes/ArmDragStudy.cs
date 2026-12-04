using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    // Track actual sleeve diameters across the elbow's 50/50 skinning zone.
    // Opposite points are chosen in the model's T-pose and followed through
    // BakeMesh so twisting a bone without changing its length remains visible.
    sealed class ElbowCloth : IDisposable
    {
        readonly SkinnedMeshRenderer skin;
        readonly Mesh baked=new Mesh();
        readonly int[] ring=new int[12];
        readonly float[] initial=new float[6];
        internal bool Found {get;private set;}
        internal ElbowCloth(AmadeusCompanion c,Transform upper,Transform lower){
            skin=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().FirstOrDefault(r=>r.enabled && r.name.StartsWith("Coat sleeves"));
            if(!skin)return;
            int a=Array.IndexOf(skin.bones,upper),b=Array.IndexOf(skin.bones,lower);
            if(a<0||b<0)return;
            var mesh=skin.sharedMesh;var v=mesh.vertices;var weights=mesh.boneWeights;
            var ids=new List<int>();
            for(int i=0;i<v.Length;i++){
                var w=weights[i];
                if(((w.boneIndex0==a && w.boneIndex1==b)||(w.boneIndex0==b && w.boneIndex1==a)) &&
                        w.weight1>.27f && w.weight0+w.weight1>.95f)ids.Add(i);
            }
            if(ids.Count<12)return;
            Vector3 center=Vector3.zero;foreach(int i in ids)center+=v[i];center/=ids.Count;
            for(int k=0;k<ring.Length;k++){
                float angle=k*6.2831853f/ring.Length;var axis=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
                float best=-100f;
                foreach(var i in ids){
                    var p=v[i]-center;var direction=new Vector2(p.y,p.z).normalized;
                    float score=Vector2.Dot(axis,direction)-1.3f*Mathf.Abs(p.x);
                    if(score>best){best=score;ring[k]=i;}
                }
            }
            skin.BakeMesh(baked);var baseline=baked.vertices;
            for(int k=0;k<6;k++)initial[k]=Vector3.Distance(baseline[ring[k]],baseline[ring[k+6]]);
            Found=initial.All(length=>length>.0001f);
        }
        internal float Narrowest(){
            if(!Found)return 0f;
            skin.BakeMesh(baked);var v=baked.vertices;float ratio=2f;
            for(int k=0;k<6;k++)ratio=Mathf.Min(ratio,Vector3.Distance(v[ring[k]],v[ring[k+6]])/initial[k]);
            return ratio;
        }
        public void Dispose(){UnityEngine.Object.Destroy(baked);}
    }
    static float AxialTwist(Quaternion neutral, Quaternion posed, Vector3 axis){
        var q=Quaternion.Inverse(neutral)*posed;
        float along=Mathf.Abs(q.x*axis.x+q.y*axis.y+q.z*axis.z);
        return 2f*Mathf.Atan2(along,Mathf.Abs(q.w))*GazeRange.DegreesPerRadian;
    }
    static IEnumerator CheckArmDragSweep(AmadeusCompanion c,JObject report){
        bool ok=true;var samples=new JObject();report["armSweeps"]=samples;
        string folder="armhole-study/current/";
        foreach(bool khaki in new[]{true,false}){
            typeof(ChibiWardrobe).GetMethod("Wear",Private).Invoke(c.Wardrobe,new object[]{khaki,false});
            yield return null;
            for(int i=0;i<2;i++){
                var side=i==0?"Left":"Right";
                Func<string,Transform> bone=name=>c.Vrm.Humanoid.GetBoneTransform((HumanBodyBones)Enum.Parse(typeof(HumanBodyBones),side+name));
                var u=bone("UpperArm");var l=bone("LowerArm");var e=bone("Hand");
                var uq=u.localRotation;var lq=l.localRotation;var old=lq;
                var uaxis=l.localPosition.normalized;var laxis=e.localPosition.normalized;
                var tip0=c.View.WorldToScreenPoint(e.position);var root=c.View.WorldToScreenPoint(u.position);var mid=c.View.WorldToScreenPoint(l.position);
                float length=Vector2.Distance(tip0,mid)+Vector2.Distance(mid,root);
                float sign=Mathf.Sign(root.x-c.View.WorldToScreenPoint(c.Actor.GetBoneTransform(HumanBodyBones.Chest).position).x);
                Vector2 start=c.Limbs.Anchor(i),target=start;
                float upper=0,lower=0,step=0,thin=2;bool captured=true;
                var bendAxes=new List<Vector3>();float spread=0;
                var detail=new JObject();string key=(khaki?"khaki-":"lab-")+side;samples[key]=detail;
                var path=new[]{new Vector2(-.74f,.14f),new Vector2(-.08f,.85f),new Vector2(.82f,.28f),new Vector2(-.82f,.28f)};
                string[] names={"cross","raise","out","reverse"};
                using(var cloth=new ElbowCloth(c,u,l)){
                    DetailPhase(start,Vector2.zero,true);yield return new WaitForSecondsRealtime(.09f);
                    for(int pos=0;pos<path.Length;pos++){
                        var next=start+(Vector2)(root-tip0)+new Vector2(sign*path[pos].x,path[pos].y)*length;
                        DetailPhase(target,next-target,true);target=next;
                        float until=Time.unscaledTime+.69f;
                        do{
                            yield return new WaitForEndOfFrame();
                            captured &= c.Limbs.Active==i && !c.Actor.GetBool("isDragging");
                            upper=Mathf.Max(upper,AxialTwist(uq,u.localRotation,uaxis));
                            lower=Mathf.Max(lower,AxialTwist(lq,l.localRotation,laxis));
                            float jump=2f*Mathf.Acos(Mathf.Clamp01(Mathf.Abs(Quaternion.Dot(old,l.localRotation))))*GazeRange.DegreesPerRadian;
                            step=Mathf.Max(step,jump);old=l.localRotation;
                            var forearm=u.InverseTransformDirection((e.position-l.position).normalized);
                            if(Vector3.Dot(uaxis,forearm)<.82f){
                                var axis=Vector3.Cross(uaxis,forearm).normalized;
                                foreach(var previous in bendAxes)
                                    spread=Mathf.Max(spread,Mathf.Acos(Mathf.Clamp(Vector3.Dot(previous,axis),-1f,1f))*GazeRange.DegreesPerRadian);
                                if(bendAxes.Count==0 || Vector3.Dot(bendAxes[bendAxes.Count-1],axis)<.995f)bendAxes.Add(axis);
                            }
                            thin=Mathf.Min(thin,cloth.Narrowest());
                            yield return null;
                        }while(Time.unscaledTime<until);
                        detail[names[pos]]=new JObject{{"upperTwist",AxialTwist(uq,u.localRotation,uaxis)},
                            {"lowerTwist",AxialTwist(lq,l.localRotation,laxis)},{"sleeveDiameterRatio",cloth.Narrowest()}};
                        if(pos<2)CaptureDesktop(c.View,folder+key+"-"+names[pos]+".png");
                    }
                    detail["foundSleeve"]=cloth.Found;
                }
                DetailPhase(target,Vector2.zero,false);yield return new WaitForSecondsRealtime(.62f);yield return new WaitForEndOfFrame();
                float residual=Vector2.Distance(tip0,c.View.WorldToScreenPoint(e.position));
                detail["peakUpperTwist"]=upper;detail["peakLowerTwist"]=lower;detail["peakFrameTurn"]=step;detail["minSleeveDiameterRatio"]=thin;
                detail["captured"]=captured;detail["releasePixels"]=residual;detail["bendAxisSpread"]=spread;
                bool pass=captured && (bool)detail["foundSleeve"] && spread<30f && lower<46f && thin>.50f &&
                    c.Limbs.Active<0 && residual<7.5f;
                detail["pass"]=pass;ok &=pass;
            }
        }
        report["sweepPass"]=ok;
    }
}
