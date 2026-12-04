using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using System.Runtime.InteropServices;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    static JObject LaptopSoleAtEdge(AmadeusCompanion c){
        IntPtr hwnd=IntPtr.Zero;uint pid=GetCurrentProcessId();var cls=new StringBuilder(64);
        EnumDesktopWindows(GetThreadDesktop(GetCurrentThreadId()),delegate(IntPtr window,IntPtr ignored){
            uint owner;GetWindowThreadProcessId(window,out owner);
            if(owner!=pid || GetClassName(window,cls,64)==0 || cls.ToString()!="UnityWndClass")return true;
            hwnd=window;return false;
        },IntPtr.Zero);
        var monitor=new RestMonitor{size=Marshal.SizeOf(typeof(RestMonitor))};RestRect client;RestPixel point=new RestPixel();
        if(hwnd==IntPtr.Zero || !GetClientRect(hwnd,out client) || !ClientToScreen(hwnd,ref point) || !GetMonitorInfoW(MonitorFromWindow(hwnd,2),ref monitor))return null;
        var shoe=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().First(r=>r.enabled && r.name.StartsWith("Round-toe shoes"));
        var baked=new Mesh();float sole=1e8f;
        try{shoe.BakeMesh(baked);foreach(var v in baked.vertices)sole=Mathf.Min(sole,c.View.WorldToScreenPoint(BakedToWorld(shoe,v)).y);}
        finally{UnityEngine.Object.Destroy(baked);}
        float toPixels=client.bottom/(float)Screen.height;
        return new JObject{{"soleVisibleMargin",sole*toPixels-Mathf.Max(0f,point.y+client.bottom-monitor.monitor.bottom)},
            {"clientBottom",point.y+client.bottom},{"taskbarTop",monitor.work.bottom},{"screenBottom",monitor.monitor.bottom}};
    }
    static Vector3 LaptopBone(AmadeusCompanion c,HumanBodyBones bone){
        return c.Vrm.Humanoid.GetBoneTransform(bone).position;
    }

    // Distance of the uppermost visible hosiery under each half of the laptop
    // from the actual bottom face, in the laptop mesh's local units.
    static float[] LapClearance(AmadeusCompanion c,Transform computer){
        float[] top={-99,-99};
        var tights=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().First(r=>r.enabled && r.name.StartsWith("Charcoal tights"));
        var baked=new Mesh();
        try {
            tights.BakeMesh(baked);
            foreach(var v in baked.vertices){
                Vector3 p=computer.InverseTransformPoint(BakedToWorld(tights,v));
                if(Mathf.Abs(p.x)>.28f || Mathf.Abs(p.z)>.135f)continue;
                int half=p.x<0 ? 0:1;
                top[half]=Mathf.Max(top[half],p.y);
            }
        }finally{UnityEngine.Object.Destroy(baked);}
        return new[]{-top[0],-top[1]};
    }

    static void LaptopSide(AmadeusCompanion c,string name){
        var v=c.View;var t=v.transform;Vector3 p=t.position;Quaternion q=t.rotation;
        var pivot=LaptopBone(c,HumanBodyBones.Hips);
        var turn=Quaternion.AngleAxis(-55f,Vector3.up);
        try{t.SetPositionAndRotation(pivot+turn*(p-pivot),turn*q);CaptureDesktop(v,"laptop-"+name+"-side.png");}
        finally{t.SetPositionAndRotation(p,q);}
    }
    static IEnumerator CheckLaptop(AmadeusCompanion c){
        yield return new WaitForSecondsRealtime(2f);
        var report=new JObject();bool ok=true;
        var host=UnityEngine.Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .First(h=>h.enabled && h.radialMenuObject && h.radialMenuObject.activeInHierarchy);
        var ring=host.radialMenuObject.GetComponent<Xamin.CircleSelector>();
        var up=c.Actor.transform.up;
        foreach(string mode in new[]{"lab","khaki","existing-seat","window-seat","window-reclined","interrupt"}){
            bool window=mode.StartsWith("window-"),native=mode=="existing-seat" || window,interrupt=mode=="interrupt";
            if(mode=="khaki")yield return ClothingDrop(c,ring,1,true,new JObject(),"drag");
            if(native){
                if(window)c.Actor.SetFloat("WindowSitIndex",mode=="window-reclined"?10:0);
                c.Actor.SetBool("isSitting",!window);c.Actor.SetBool("isWindowSit",window);c.Actor.SetBool("isTaskbarSit",window);
                c.Actor.CrossFadeInFixedTime(window?"Base Layer.WindowSit":"Base Layer.Sitting",0f,0);
            }
            if(interrupt){
                c.Actor.SetBool("isSitting",false);c.Actor.SetBool("isWindowSit",false);c.Actor.SetBool("isTaskbarSit",false);
                c.Actor.CrossFadeInFixedTime("Base Layer.Idle",0f,0);
            }
            float settleBy=Time.unscaledTime+.6f;
            do {
                if(window)c.Actor.SetFloat("WindowSitIndex",mode=="window-reclined"?10:0);
                yield return null;
            }while(Time.unscaledTime<settleBy);
            yield return new WaitForEndOfFrame();
            if(mode=="lab" || mode=="khaki")ActivityFrame(mode+"-standing");
            float hipY=Vector3.Dot(up,LaptopBone(c,HumanBodyBones.Hips));
            var picked=new JObject();yield return ClothingDrop(c,ring,3,true,picked,"click");
            yield return new WaitForSecondsRealtime(2.05f);yield return new WaitForEndOfFrame();
            var chair=GameObject.Find("Kurisu study chair");var computer=GameObject.Find("Kurisu notebook");
            var sample=new JObject();report[mode]=sample;
            var thigh=LaptopBone(c,HumanBodyBones.RightUpperLeg);var knee=LaptopBone(c,HumanBodyBones.RightLowerLeg);
            var foot=LaptopBone(c,HumanBodyBones.RightFoot);var hip=LaptopBone(c,HumanBodyBones.Hips);
            float len=Vector3.Distance(thigh,knee);
            float drop=(hipY-Vector3.Dot(up,hip))/len;
            float vertical=Mathf.Abs(Vector3.Dot(up,(knee-thigh).normalized));
            float shin=Vector3.Dot(-up,(foot-knee).normalized);
            bool pass=computer && (bool)chair!=native && c.Reactions.AlreadySeated==native &&
                c.Reactions.SeatBlend>.95f && vertical<.35f && shin>.8f && (native || drop>.3f);
            sample["pelvisDropInThighLengths"]=drop;sample["thighVerticalFraction"]=vertical;sample["shinDown"]=shin;
            sample["chair"]=(bool)chair;sample["notebook"]=(bool)computer;
            if(computer){
                var gap=LapClearance(c,computer.transform);sample["lapGaps"]=new JArray(gap[0],gap[1]);
                pass &= gap.All(g=>g>-.050f && g<.035f);
                var gloveLeft=computer.transform.InverseTransformPoint(LaptopBone(c,HumanBodyBones.LeftHand));
                var gloveRight=computer.transform.InverseTransformPoint(LaptopBone(c,HumanBodyBones.RightHand));
                sample["wristLocal"]=new JArray(RestXYZ(gloveLeft),RestXYZ(gloveRight));
                pass &= gloveLeft.x>.04f && gloveRight.x<-.04f &&
                     Mathf.Abs(gloveLeft.z)<.19f && Mathf.Abs(gloveRight.z)<.19f;
                if(window){
                    var clips=c.Actor.GetCurrentAnimatorClipInfo(0).OrderByDescending(x=>ClipWeight==null?1f:(float)ClipWeight.GetValue(x));
                    var clip=clips.FirstOrDefault().clip;sample["nativeClip"]=clip?clip.name:"";
                    sample["restOffsets"]=new JArray(RestXYZ(c.RestOffset),RestXYZ(c.RestSkinOffset));
                    sample["screen"]=new JArray(Screen.width,Screen.height);
                    var edge=LaptopSoleAtEdge(c);
                    sample["edge"]=edge;
                    pass &= edge!=null && (float)edge["soleVisibleMargin"]>=-.5f;
                    var points=new JObject();
                    foreach(var bone in new[]{HumanBodyBones.Hips,HumanBodyBones.LeftUpperLeg,HumanBodyBones.RightUpperLeg,
                        HumanBodyBones.LeftLowerLeg,HumanBodyBones.RightLowerLeg,HumanBodyBones.LeftUpperArm,HumanBodyBones.RightUpperArm,
                        HumanBodyBones.LeftHand,HumanBodyBones.RightHand,HumanBodyBones.Head}){
                        points[bone.ToString()]=new JArray(RestXYZ(LaptopBone(c,bone)),RestXYZ(c.Actor.GetBoneTransform(bone).position));
                    }
                    sample["bones"]=points;
                    File.WriteAllText(Path.Combine(Output,"laptop-"+mode+"-points.json"),sample.ToString());
                }
                if(chair){
                    var seat=chair.transform;
                    float seatDepth=seat.InverseTransformPoint(thigh).y;
                    sample["hipAboveCushion"]=seatDepth;
                    pass &= seatDepth>-.015f && seatDepth<.18f;
                }
            }
            if(!interrupt){
                ActivityFrame(mode+"-lap");LaptopSide(c,mode);
            }
            if(interrupt){
                var replay=new JObject();
                yield return ClothingDrop(c,ring,3,true,replay,"click");
                bool same=c.Wardrobe.PropAge>2f && GameObject.Find("Kurisu study chair")==chair;
                sample["sameSessionOnRepeatedDrop"]=same;pass &=same;
                c.Wardrobe.StopProp();
            }
            yield return new WaitForSecondsRealtime(interrupt?.42f:6.15f);yield return new WaitForEndOfFrame();
            bool cleared=!GameObject.Find("Kurisu study chair") && !GameObject.Find("Kurisu notebook") && c.Wardrobe.ActiveProp<0;
            float recovered=Mathf.Abs(Vector3.Dot(up,LaptopBone(c,HumanBodyBones.Hips))-hipY)/len;
            sample["recovered"]=recovered;sample["cleared"]=cleared;
            pass &= cleared && c.Actor.GetBool("isSitting")==(native && !window) && (native || recovered<.25f);
            sample["pass"]=pass;ok &= pass;
        }
        report["passed"]=ok;
        File.WriteAllText(Path.Combine(Output,"laptop-check.json"),report.ToString());Application.Quit();
    }
}
