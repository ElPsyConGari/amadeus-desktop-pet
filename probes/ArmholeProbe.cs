using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    static Vector2 ArmBone(AmadeusCompanion c,HumanBodyBones bone,bool raw=false) {
        Transform joint=raw?c.Vrm.Humanoid.GetBoneTransform(bone):c.Actor.GetBoneTransform(bone);
        return c.View.WorldToScreenPoint(joint.position+c.RestOffset);
    }

    // Render only the coat fabric using the same weighted mesh and camera, so
    // hair and the underlying white shirt cannot bridge a torn sleeve on screen.
    static void CaptureCoat(AmadeusCompanion c,string filename) {
        WithCoatOnly(c,()=>CaptureDesktop(c.View,filename));
    }
    static void WithCoatOnly(AmadeusCompanion c,Action capture) {
        var fabric=new HashSet<string>{"Khaki canvas","Khaki inside","Khaki turned seam","Dark arm straps","Cotton hem tape"};
        var hidden=new List<SkinnedMeshRenderer>();
        var meshes=new Dictionary<SkinnedMeshRenderer,Mesh>();
        try {
            foreach(var r in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r=>r.enabled)) {
                if(!r.name.EndsWith(" [Khaki]")){r.enabled=false;hidden.Add(r);continue;}
                var original=r.sharedMesh;
                var slots=r.sharedMaterials;
                var selected=slots.Select(m=>m && fabric.Any(name=>m.name==name || m.name.StartsWith(name+" ("))).ToArray();
                if(!selected.Contains(true)){r.enabled=false;hidden.Add(r);continue;}
                var cloth=UnityEngine.Object.Instantiate(original);
                for(int i=0;i<cloth.subMeshCount;i++)
                    if(i>=selected.Length || !selected[i])cloth.SetTriangles(new List<int>(),i);
                meshes[r]=original;r.sharedMesh=cloth;
            }
            capture();
        }finally{
            foreach(var item in meshes) {
                Mesh cloth=item.Key.sharedMesh;item.Key.sharedMesh=item.Value;UnityEngine.Object.Destroy(cloth);
            }
            foreach(var r in hidden)r.enabled=true;
        }
    }

    static JObject CaptureBackOfCoat(AmadeusCompanion c,string prefix,bool left) {
        var cam=c.View;var orbit=cam.transform;
        var originalPosition=orbit.position;var originalRotation=orbit.rotation;
        var pivot=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Chest).position+c.RestOffset;
        var samples=new JObject();
        try{
            foreach(int angle in new[]{150,180}){
                orbit.SetPositionAndRotation(originalPosition,originalRotation);
                orbit.RotateAround(pivot,Vector3.up,angle*(left?1:-1));
                string view=angle==180?"rear":"rear-oblique";
                CaptureCoat(c,prefix+"-"+view+"-coat.png");
                samples[view]=new JObject{
                    {"shoulderPx",XY(ArmBone(c,left?HumanBodyBones.LeftUpperArm:HumanBodyBones.RightUpperArm,true))},
                    {"elbowPx",XY(ArmBone(c,left?HumanBodyBones.LeftLowerArm:HumanBodyBones.RightLowerArm,true))},
                    {"hipsPx",XY(ArmBone(c,HumanBodyBones.Hips,true))},{"viewHeight",Screen.height}};
            }
        }finally{orbit.SetPositionAndRotation(originalPosition,originalRotation);}
        return samples;
    }

    static IEnumerator CheckArmhole(AmadeusCompanion c) {
        Directory.CreateDirectory(Path.Combine(Output,"armhole-study","current"));
        string prefix="armhole-study/current/";
        var report=new JObject{{"version",c.Vrm.Vrm.Meta.Version}};
        var poses=new JObject();report["poses"]=poses;
        yield return new WaitForSecondsRealtime(2.4f);
        bool ok=c.Wardrobe && c.Wardrobe.WearsKhaki;
        report["khaki"]=ok;
        yield return new WaitForEndOfFrame();
        CaptureDesktop(c.View,prefix+"rest.png");CaptureCoat(c,prefix+"rest-coat.png");
        CaptureBackOfCoat(c,prefix+"rest",true);
        foreach(int index in new[]{0,1}){
            bool left=index==0;
            var upper=left?HumanBodyBones.LeftUpperArm:HumanBodyBones.RightUpperArm;
            var elbow=left?HumanBodyBones.LeftLowerArm:HumanBodyBones.RightLowerArm;
            var hand=left?HumanBodyBones.LeftHand:HumanBodyBones.RightHand;
            foreach(int wanted in new[]{45,90}) {
                Vector2 shoulder=ArmBone(c,upper), forearm=ArmBone(c,elbow), wrist=ArmBone(c,hand);
                float radius=Vector2.Distance(shoulder,forearm)+Vector2.Distance(forearm,wrist);
                float sign=Mathf.Sign(shoulder.x-ArmBone(c,left?HumanBodyBones.RightUpperArm:HumanBodyBones.LeftUpperArm).x);
                float rad=wanted/GazeRange.DegreesPerRadian;
                Vector2 delta=shoulder+new Vector2(sign*Mathf.Sin(rad),-Mathf.Cos(rad))*(radius*1.3f)-wrist;
                Vector2 anchor=c.Limbs.Anchor(index);
                int picked=c.Limbs.Pick(anchor);
                DetailPhase(anchor,delta,true);
                yield return new WaitForSecondsRealtime(.9f);
                yield return new WaitForEndOfFrame();
                Vector2 actualShoulder=ArmBone(c,upper,true),actualWrist=ArmBone(c,hand,true);
                Vector2 dir=actualWrist-actualShoulder;
                float actual=Mathf.Atan2(sign*dir.x,-dir.y)*GazeRange.DegreesPerRadian;
                string key=(left?"left-":"right-")+wanted;
                CaptureDesktop(c.View,prefix+key+".png");CaptureCoat(c,prefix+key+"-coat.png");
                bool pass=c.Limbs.Active==index && picked==index && Mathf.Abs(actual-wanted)<8f && !c.Actor.GetBool("isDragging");
                poses[key]=new JObject{{"actualAngle",actual},{"picked",picked},{"captured",c.Limbs.Active},
                    {"shoulderPx",XY(actualShoulder)},{"elbowPx",XY(ArmBone(c,elbow,true))},{"handPx",XY(actualWrist)},
                    {"hipsPx",XY(ArmBone(c,HumanBodyBones.Hips,true))},{"viewHeight",Screen.height},{"pass",pass}};
                if(wanted==90)poses[key]["coatBack"]=CaptureBackOfCoat(c,prefix+key,left);
                ok&=pass;
                DetailPhase(anchor+delta,Vector2.zero,false);
                yield return new WaitForSecondsRealtime(.72f);
                yield return new WaitForEndOfFrame();
            }
        }
        var constraints=new JObject();report["dragLimits"]=constraints;
        foreach(bool casual in new[]{true,false}) {
            typeof(ChibiWardrobe).GetMethod("Wear",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)
                .Invoke(c.Wardrobe,new object[]{casual,false});
            yield return null;
            for(int i=0;i<4;i++) {
                bool arm=i<2,left=i%2==0;
                string side=left?"Left":"Right",part=arm?"Arm":"Leg";
                Func<string,Transform> raw=s=>c.Vrm.Humanoid.GetBoneTransform((HumanBodyBones)Enum.Parse(typeof(HumanBodyBones),side+s));
                Transform root=raw("Upper"+part),joint=raw("Lower"+part),tip=raw(arm?"Hand":"Foot");
                var baseRotation=tip.rotation;
                float a=joint.localPosition.magnitude,b=tip.localPosition.magnitude;
                Vector2 from=c.Limbs.Anchor(i),screenTip=c.View.WorldToScreenPoint(tip.position+c.RestOffset);
                Vector2 aim=c.View.WorldToScreenPoint(root.position+c.RestOffset);
                DetailPhase(from,aim-screenTip,true);
                yield return new WaitForSecondsRealtime(.72f);yield return new WaitForEndOfFrame();
                float flex=Mathf.Acos(Mathf.Clamp(Vector3.Dot((joint.position-root.position).normalized,(tip.position-joint.position).normalized),-1f,1f))*GazeRange.DegreesPerRadian;
                float lengthError=Mathf.Max(Mathf.Abs(a-joint.localPosition.magnitude)/a,Mathf.Abs(b-tip.localPosition.magnitude)/b);
                Vector3 axis=(tip.position-root.position).normalized;
                Vector3 first=(joint.position-root.position).normalized;
                Vector3 bend=(first-axis*Vector3.Dot(axis,first)).normalized;
                float towardViewer=Vector3.Dot(bend,-c.View.transform.forward);
                float endRotation=2f*Mathf.Acos(Mathf.Clamp01(Mathf.Abs(Quaternion.Dot(tip.rotation,baseRotation))))*GazeRange.DegreesPerRadian;
                string key=(casual?"khaki-":"lab-")+side+part;
                CaptureDesktop(c.View,prefix+key+"-fold.png");
                bool pass=c.Limbs.Active==i && flex>25 && flex<(arm?118:106) && lengthError<.012f &&
                    endRotation<(arm?130:65) && (arm?towardViewer<.15f:towardViewer>0);
                constraints[key]=new JObject{{"flex",flex},{"relativeLengthError",lengthError},{"endRotation",endRotation},{"bendTowardViewer",towardViewer},{"pass",pass}};
                ok&=pass;
                DetailPhase(aim,Vector2.zero,false);
                yield return new WaitForSecondsRealtime(.53f);yield return new WaitForEndOfFrame();
            }
        }
        yield return CheckArmDragSweep(c,report);
        ok &= (bool)report["sweepPass"];
        detailDrive=detailHeld=detailPrevious=false;
        report["passed"]=ok;
        File.WriteAllText(Path.Combine(Output,"armhole-check.json"),report.ToString());
        Application.Quit();
    }
}
