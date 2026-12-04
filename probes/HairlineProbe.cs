using System;
using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UObject=UnityEngine.Object;

public static partial class AmadeusProbe
{
    // Both captures render the same native animator pose in one frame, so the
    // close comparison retains the actual desktop skinning and MToon passes.
    static string HairBonePath(Transform bone,Transform root){
        string path=bone.name;
        while(bone.parent && bone.parent!=root){bone=bone.parent;path=bone.name+"/"+path;}
        return path;
    }
    static void HairPose(AmadeusCompanion c,SkinnedMeshRenderer[] skins,string file,bool after){
        var pose=after?JObject.Parse(File.ReadAllText(file)):new JObject();
        foreach(var bone in skins.SelectMany(s=>s.bones).Where(b=>b).Distinct()){
            if(bone==c.Actor.transform)continue;
            string path=HairBonePath(bone,c.Actor.transform);var p=bone.localPosition;var r=bone.localRotation;
            if(after){
                var v=(JArray)pose[path];if(v==null)continue;
                bone.localPosition=new Vector3((float)v[0],(float)v[1],(float)v[2]);
                bone.localRotation=new Quaternion((float)v[3],(float)v[4],(float)v[5],(float)v[6]);
            }else pose[path]=new JArray(p.x,p.y,p.z,r.x,r.y,r.z,r.w);
        }
        if(!after)File.WriteAllText(file,pose.ToString());
        // A timed blink must never erase the eye-corner reference marks.
        foreach(var s in skins)for(int j=0;j<s.sharedMesh.blendShapeCount;j++)s.SetBlendShapeWeight(j,0);
    }

    static JObject HairPhoto(AmadeusCompanion c,Camera camera,string file,float angle,float roll,bool macro){
        const int width=1920;
        int height=macro?1160:1880;
        var eyes=c.EyesWorld;
        var eyeLine=c.FaceTapWorld(1)-c.FaceTapWorld(-1);
        var right=eyeLine.normalized;
        if(Vector3.Dot(right,c.View.transform.right)<0)right=-right;
        var vertical=Vector3.Cross(c.View.transform.forward,right).normalized;
        var forward=Vector3.Cross(right,vertical).normalized;
        float unit=eyeLine.magnitude/.398f;
        var pivot=eyes+forward*((macro?.09f:.19f)*unit)-vertical*((macro?.105f:.015f)*unit);
        var look=Quaternion.AngleAxis(angle,vertical)*forward;
        var up=Quaternion.AngleAxis(roll,look)*vertical;
        camera.transform.SetPositionAndRotation(pivot-look*4,Quaternion.LookRotation(look,up));
        camera.nearClipPlane=.01f;camera.farClipPlane=15f;
        float half=(macro?.286f:.696f)*unit,across=half*width/height;
        camera.projectionMatrix=Matrix4x4.Ortho(-across,across,-half,half,.01f,15f);
        camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.89f,.88f,.86f,1);
        var rt=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32);
        var prev=RenderTexture.active;var tex=new Texture2D(width,height,TextureFormat.RGB24,false);
        try{
            camera.targetTexture=rt;camera.Render();RenderTexture.active=rt;
            tex.ReadPixels(new Rect(0,0,width,height),0,0);tex.Apply();File.WriteAllBytes(file,tex.EncodeToPNG());
            var a=camera.WorldToScreenPoint(c.FaceTapWorld(1));var b=camera.WorldToScreenPoint(c.FaceTapWorld(-1));
            return new JObject{{"yaw",angle},{"roll",roll},{"resolution",new JArray(width,height)},
                               {"interEyePixels",Vector2.Distance(a,b)}};
        }finally{
            RenderTexture.active=prev;camera.targetTexture=null;rt.Release();UObject.Destroy(rt);UObject.Destroy(tex);
        }
    }

    static IEnumerator CheckHairline(AmadeusCompanion c){
        yield return new WaitForSecondsRealtime(2.5f);yield return new WaitForEndOfFrame();
        bool after=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-hairline-after")>=0;
        string stage=after?"after":"before",folder=Path.Combine(Output,"hairline-"+stage);
        Directory.CreateDirectory(folder);
        var result=new JObject{{"stage",stage},{"model",c.Vrm.Vrm.Meta.Name},{"version",c.Vrm.Vrm.Meta.Version}};
        var go=new GameObject("QA hairline camera");var camera=go.AddComponent<Camera>();camera.enabled=false;
        try{
            var skins=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(s=>s.enabled && s.sharedMesh).ToArray();
            // The private player renders the avatar on its normal layer with
            // the same light settings. Screen-space canvases use their own cameras.
            string frozen=Path.Combine(Output,"hairline-before","pose.json");
            HairPose(c,skins,frozen,after || File.Exists(frozen));
            var photos=new JObject();result["views"]=photos;
            foreach(var i in new[]{0,1,2,3}){
                string name=i==0?"front":i==1?"left-oblique":i==2?"right-oblique":"cheeks-tilt";
                photos[name]=HairPhoto(c,camera,Path.Combine(folder,name+".png"),i==0?0:i==1?-27:i==2?27:7,i==3?7:0,i==3);
            }
            if(!after){
                var crown=skins.Single(s=>s.sharedMesh.name.Contains("chestnut crown"));
                var face=skins.Single(s=>s.sharedMesh.name.StartsWith("Face ·"));
                try{
                    crown.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                    HairPhoto(c,camera,Path.Combine(folder,"front-crown-cast-off.png"),0,0,false);
                }finally{crown.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.On;}
                try{
                    face.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                    HairPhoto(c,camera,Path.Combine(folder,"front-face-cast-off.png"),0,0,false);
                }finally{face.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.On;}
                try{
                    face.receiveShadows=false;
                    HairPhoto(c,camera,Path.Combine(folder,"front-face-receive-off.png"),0,0,false);
                }finally{face.receiveShadows=true;}
            }
            result["passed"]=(float)photos["front"]["interEyePixels"]>450 && (float)photos["cheeks-tilt"]["interEyePixels"]>680;
        }catch(Exception ex){result["error"]=ex.ToString();result["passed"]=false;}
        finally{
            UObject.Destroy(go);
            File.WriteAllText(Path.Combine(folder,"report.json"),result.ToString());
            File.WriteAllText(Path.Combine(Output,"hairline-check.json"),result.ToString());Application.Quit();
        }
    }
}
