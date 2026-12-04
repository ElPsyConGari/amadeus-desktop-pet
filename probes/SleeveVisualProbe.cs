using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UObject=UnityEngine.Object;

public static partial class AmadeusProbe
{
    sealed class SleeveStudio : IDisposable {
        readonly AmadeusCompanion owner;
        readonly string folder;
        readonly GameObject root;
        readonly Camera camera;
        readonly RenderTexture target;
        readonly Texture2D picture;
        readonly Vector3 pivot,up,forward;
        readonly int sign;
        const int width=1280,height=1040;
        public SleeveStudio(AmadeusCompanion c,string path,int armSide){
            owner=c;folder=path;sign=armSide;
            float unit=Vector3.Distance(c.FaceTapWorld(1),c.FaceTapWorld(-1))/.398f;
            var hips=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Hips).position;
            var collar=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Neck).position;
            up=c.View.transform.up;forward=c.View.transform.forward;
            pivot=Vector3.Lerp(hips,collar,.51f)+up*.022f*unit+c.View.transform.right*armSide*.060f*unit;
            root=new GameObject("QA fixed sleeve camera");camera=root.AddComponent<Camera>();camera.enabled=false;
            camera.nearClipPlane=.01f;camera.farClipPlane=15;
            float half=.572f*unit,across=half*width/height;
            camera.projectionMatrix=Matrix4x4.Ortho(-across,across,-half,half,.01f,15);
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.84f,.86f,.88f,1);
            target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32);camera.targetTexture=target;
            picture=new Texture2D(width,height,TextureFormat.RGB24,false);
        }
        void Views(string pose,string type){
            int[] angles={0,-90*sign,-145*sign,180};string[] views={"front","side","back-oblique","back"};
            for(int i=0;i<angles.Length;i++){
                var look=Quaternion.AngleAxis(angles[i],up)*forward;
                camera.transform.SetPositionAndRotation(pivot-look*4f,Quaternion.LookRotation(look,up));
                if(pose=="raise90" && type=="coat" && i!=1)MapArmpitFaces(views[i]);
                var previous=RenderTexture.active;
                try{
                    camera.Render();RenderTexture.active=target;
                    picture.ReadPixels(new Rect(0,0,width,height),0,0);picture.Apply();
                    File.WriteAllBytes(Path.Combine(folder,pose+"-"+views[i]+"-"+type+".png"),picture.EncodeToPNG());
                }finally{RenderTexture.active=previous;}
            }
        }
        // The diagnostic keeps original renderer vertex and submesh triangle IDs,
        // including coincident surfaces. Downstream can ray-sort any point in the crop.
        void MapArmpitFaces(string view){
            var result=new JArray();var mesh=new Mesh();
            try{
                foreach(var skin in owner.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(s=>s.enabled && s.sharedMesh)){
                    var source=skin.sharedMesh;skin.BakeMesh(mesh);var rest=source.vertices;
                    var joints=skin.bones;var weights=source.boneWeights;
                    var projection=mesh.vertices.Select(v=>{
                        var p=camera.WorldToScreenPoint(BakedToWorld(skin,v));p.y=height-p.y;return p;
                    }).ToArray();
                    var materials=skin.sharedMaterials;
                    for(int j=0;j<source.subMeshCount;j++){
                        var indices=source.GetTriangles(j);var triangles=new JArray();var selected=new HashSet<int>();
                        for(int t=0;t<indices.Length;t+=3){
                            int a=indices[t],b=indices[t+1],c=indices[t+2];
                            var lo=Vector3.Min(projection[a],Vector3.Min(projection[b],projection[c]));
                            var hi=Vector3.Max(projection[a],Vector3.Max(projection[b],projection[c]));
                            float left=view=="front" ? (sign>0?720:100) : 345;
                            float right=view=="front" ? (sign>0?1180:560) : 730;
                            if(lo.x>right || hi.x<left || lo.y>620 || hi.y<220)continue;
                            triangles.Add(new JArray(t/3,a,b,c));selected.Add(a);selected.Add(b);selected.Add(c);
                        }
                        if(selected.Count==0)continue;
                        var points=new JObject();
                        foreach(var k in selected){
                            var p=projection[k];var b=rest[k];var w=weights[k];
                            points[k.ToString()]=new JArray(p.x,p.y,p.z,b.x,b.y,b.z,joints[w.boneIndex0].name,w.weight0);
                        }
                        result.Add(new JObject{{"mesh",skin.name},{"submesh",j},{"material",materials[j].name},
                            {"vertices",points},{"faces",triangles}});
                    }
                }
                File.WriteAllText(Path.Combine(folder,"raise90-"+view+"-surfaces.json"),result.ToString(Newtonsoft.Json.Formatting.None));
            }finally{UObject.Destroy(mesh);}
        }
        public void Capture(string pose){Views(pose,"avatar");WithCoatOnly(owner,()=>Views(pose,"coat"));}
        public Texture2D MotionFrame(){
            const int w=640,h=520;var rt=RenderTexture.GetTemporary(w,h,24,RenderTextureFormat.ARGB32);
            var previous=RenderTexture.active;var next=new Texture2D(w,h,TextureFormat.RGB24,false);
            try{
                var look=Quaternion.AngleAxis(-145*sign,up)*forward;
                camera.transform.SetPositionAndRotation(pivot-look*4f,Quaternion.LookRotation(look,up));
                camera.targetTexture=rt;
                WithCoatOnly(owner,()=>{
                    camera.Render();RenderTexture.active=rt;next.ReadPixels(new Rect(0,0,w,h),0,0);next.Apply();
                });
                return next;
            }finally{RenderTexture.active=previous;camera.targetTexture=target;RenderTexture.ReleaseTemporary(rt);}
        }
        public void Dispose(){camera.targetTexture=null;target.Release();UObject.Destroy(target);UObject.Destroy(picture);UObject.Destroy(root);}
    }
    static float SleeveAngle(AmadeusCompanion c,float sign){
        var arm=ArmBone(c,HumanBodyBones.LeftHand,true)-ArmBone(c,HumanBodyBones.LeftUpperArm,true);
        return Mathf.Atan2(arm.x*sign,-arm.y)*GazeRange.DegreesPerRadian;
    }
    static IEnumerator CheckSleeve(AmadeusCompanion c){
        var clipStage=Environment.GetCommandLineArgs().FirstOrDefault(a=>a.StartsWith("--amadeus-sleeve-clip-"));
        if(clipStage!=null){yield return CheckArmClearance(c,clipStage.Substring("--amadeus-sleeve-clip-".Length));yield break;}
        var hemStage=Environment.GetCommandLineArgs().FirstOrDefault(a=>a.StartsWith("--amadeus-sleeve-hem-"));
        if(hemStage!=null){yield return CheckDiagonal(c,hemStage.EndsWith("-after")?"after":"before",true);yield break;}
        var diagonal=Environment.GetCommandLineArgs().FirstOrDefault(a=>a.StartsWith("--amadeus-sleeve-diagonal-"));
        if(diagonal!=null){yield return CheckDiagonal(c,diagonal.EndsWith("-after")?"after":"before");yield break;}
        yield return new WaitForSecondsRealtime(2.3f);yield return new WaitForEndOfFrame();
        string stage=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-sleeve-candidate")>=0?"candidate":"baseline";
        string folder=Path.Combine(Output,"sleeve-"+stage);Directory.CreateDirectory(folder);
        var poses=new JObject();var report=new JObject{{"stage",stage},{"version",c.Vrm.Vrm.Meta.Version},{"poses",poses}};
        bool ok=c.Wardrobe && c.Wardrobe.WearsKhaki,finished=false;
        if(!ok)report["error"]="Khaki costume was not loaded";
        var shoulder=ArmBone(c,HumanBodyBones.LeftUpperArm);var elbow=ArmBone(c,HumanBodyBones.LeftLowerArm);
        var wrist=ArmBone(c,HumanBodyBones.LeftHand);var start=c.Limbs.Anchor(0);
        float radius=Vector2.Distance(shoulder,elbow)+Vector2.Distance(elbow,wrist);
        int sign=shoulder.x>ArmBone(c,HumanBodyBones.RightUpperArm).x?1:-1;
        using(var camera=new SleeveStudio(c,folder,sign))
        using(var materialMotion=new SleevePoseMetrics(c)){
            try{
                Vector2 previous=start;
                foreach(string pose in new[]{"rest","raise45","raise90","released"}){
                    bool raising=pose.StartsWith("raise");
                    int wanted=pose=="raise45"?45:90;
                    if(raising){
                        float angle=wanted/GazeRange.DegreesPerRadian;
                        var aim=start+shoulder-wrist+new Vector2(sign*Mathf.Sin(angle),-Mathf.Cos(angle))*(radius*1.3f);
                        DetailPhase(previous,aim-previous,true);previous=aim;
                    }else if(pose=="released")DetailPhase(previous,Vector2.zero,false);
                    if(pose!="rest"){yield return new WaitForSecondsRealtime(.83f);yield return new WaitForEndOfFrame();}
                    float actual=SleeveAngle(c,sign);
                    bool pass=!c.Actor.GetBool("isDragging") && (raising?c.Limbs.Active==0 && Mathf.Abs(actual-wanted)<8:c.Limbs.Active<0);
                    var sample=new JObject{{"actualAngle",actual},{"captured",c.Limbs.Active},{"pass",pass}};
                    sample["clothMotion"]=materialMotion.Sample();poses[pose]=sample;
                    camera.Capture(pose);ok&=pass;
                }
                if(stage=="candidate"){
                    string motionDir=Path.Combine(folder,"motion");Directory.CreateDirectory(motionDir);
                    var shots=new List<Texture2D>();var timeline=new JArray();report["motion"]=timeline;
                    try{
                        var hand=c.Limbs.Anchor(0);var aim=hand+shoulder-wrist+Vector2.right*sign*radius*1.3f;
                        float begin=Time.realtimeSinceStartup,release=0;
                        detailTravelEnd=1.10f;DetailPhase(hand,aim-hand,true);
                        foreach(bool returning in new[]{false,true}){
                            if(returning){release=Time.realtimeSinceStartup;DetailPhase(aim,Vector2.zero,false);}
                            var times=returning?new[]{.01f,.05f,.09f,.135f,.185f,.24f,.34f}:
                                new[]{0f,.13f,.26f,.38f,.50f,.61f,.72f,.83f,.96f,1.12f,1.32f};
                            foreach(float at in times){
                                while(Time.realtimeSinceStartup<(returning?release:begin)+at)yield return null;
                                yield return new WaitForEndOfFrame();
                                timeline.Add(new JObject{{"seconds",Time.realtimeSinceStartup-begin},
                                    {"released",returning},{"actualAngle",SleeveAngle(c,sign)}});
                                shots.Add(camera.MotionFrame());
                            }
                        }
                        for(int i=0;i<shots.Count;i++)File.WriteAllBytes(Path.Combine(motionDir,i.ToString("D2")+".png"),shots[i].EncodeToPNG());
                    }finally{detailTravelEnd=.46f;foreach(var shot in shots)UObject.Destroy(shot);}
                }
                finished=true;
            }finally{
                detailDrive=detailHeld=detailPrevious=false;
                report["passed"]=ok && finished;
                File.WriteAllText(Path.Combine(folder,"report.json"),report.ToString());
                File.WriteAllText(Path.Combine(Output,"sleeve-check.json"),report.ToString());Application.Quit();
            }
        }
    }

    static void WithoutHair(AmadeusCompanion c,Action render){
        var hidden=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>()
            .Where(s=>s.enabled && s.name.StartsWith("Hair ·")).ToArray();
        try{foreach(var r in hidden)r.enabled=false;render();}
        finally{foreach(var r in hidden)r.enabled=true;}
    }
    static JArray MatrixElements(Matrix4x4 matrix){
        var a=new JArray();for(int row=0;row<4;row++)for(int col=0;col<4;col++)a.Add(matrix[row,col]);return a;
    }
    static void MapDiagonalShoulder(AmadeusCompanion c,Vector2 shoulder,float span,string filename){
        var result=new JArray();var mesh=new Mesh();
        var region=Rect.MinMaxRect(shoulder.x-span*.65f,shoulder.y-span*.51f,shoulder.x+span*.4f,shoulder.y+span*.4f);
        try{
            foreach(var skin in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(s=>s.enabled && s.name.EndsWith(" [Khaki]"))){
                var source=skin.sharedMesh;var materials=skin.sharedMaterials;skin.BakeMesh(mesh);
                var world=mesh.vertices.Select(v=>BakedToWorld(skin,v)).ToArray();
                var screen=world.Select(v=>c.View.WorldToScreenPoint(v)).ToArray();
                var rest=source.vertices;var w=source.boneWeights;
                var groups=new JArray();var picked=new HashSet<int>();
                for(int j=0;j<source.subMeshCount;j++){
                    var ids=source.GetTriangles(j);var triangles=new JArray();
                    for(int i=0;i<ids.Length;i+=3){
                        int a=ids[i],b=ids[i+1],d=ids[i+2];
                        var lo=Vector3.Min(screen[a],Vector3.Min(screen[b],screen[d]));
                        var hi=Vector3.Max(screen[a],Vector3.Max(screen[b],screen[d]));
                        if(lo.x>region.xMax || hi.x<region.xMin || lo.y>region.yMax || hi.y<region.yMin)continue;
                        triangles.Add(new JArray(i/3,a,b,d));picked.Add(a);picked.Add(b);picked.Add(d);
                    }
                    if(triangles.Count>0)groups.Add(new JObject{{"slot",j},{"material",materials[j].name},{"triangles",triangles}});
                }
                if(picked.Count==0)continue;
                var points=new JObject();var bones=new JArray();
                foreach(int id in picked){var v=screen[id];var b=rest[id];var weight=w[id];
                    points[id.ToString()]=new JArray(v.x,Screen.height-v.y,v.z,b.x,b.y,b.z,
                        weight.boneIndex0,weight.weight0,weight.boneIndex1,weight.weight1,weight.boneIndex2,weight.weight2,weight.boneIndex3,weight.weight3);}
                for(int i=0;i<skin.bones.Length;i++)bones.Add(new JObject{{"name",skin.bones[i].name},
                    {"skinMatrix",MatrixElements(skin.bones[i].localToWorldMatrix*source.bindposes[i])}});
                result.Add(new JObject{{"name",skin.name},{"groups",groups},{"points",points},{"bones",bones}});
            }
            var camera=c.View;
            var report=new JObject{{"screen",new JArray(Screen.width,Screen.height)},{"view",MatrixElements(camera.worldToCameraMatrix)},
                {"projection",MatrixElements(camera.projectionMatrix)},{"skins",result}};
            File.WriteAllText(filename,report.ToString(Newtonsoft.Json.Formatting.None));
        }finally{UObject.Destroy(mesh);}
    }
    sealed class JacketBackMotion : IDisposable{
        sealed class Patch { public SkinnedMeshRenderer skin;public int[] ids;public Vector3[] rest; }
        readonly List<Patch> patches=new List<Patch>();
        readonly Mesh baked=new Mesh();
        readonly Transform chest;
        readonly Vector3 up;
        readonly float armSpan;
        Vector3[] Bake(SkinnedMeshRenderer skin){
            skin.BakeMesh(baked);
            return baked.vertices.Select(p=>chest.InverseTransformPoint(BakedToWorld(skin,p))).ToArray();
        }
        public JacketBackMotion(AmadeusCompanion c,bool right){
            var vrm=c.Vrm.Humanoid;
            chest=vrm.GetBoneTransform(HumanBodyBones.Chest);
            var shoulder=vrm.GetBoneTransform(right?HumanBodyBones.RightUpperArm:HumanBodyBones.LeftUpperArm);
            var other=vrm.GetBoneTransform(!right?HumanBodyBones.RightUpperArm:HumanBodyBones.LeftUpperArm);
            var r=chest.InverseTransformPoint(shoulder.position);
            var l=chest.InverseTransformPoint(other.position);
            var outwards=(r-l).normalized;var middle=(r+l)*.5f;float half=(r-l).magnitude*.5f;
            var lower=vrm.GetBoneTransform(right?HumanBodyBones.RightLowerArm:HumanBodyBones.LeftLowerArm);
            var hand=vrm.GetBoneTransform(right?HumanBodyBones.RightHand:HumanBodyBones.LeftHand);
            armSpan=Vector3.Distance(r,chest.InverseTransformPoint(lower.position))
                +Vector3.Distance(chest.InverseTransformPoint(lower.position),chest.InverseTransformPoint(hand.position));
            up=chest.InverseTransformDirection(c.View.transform.up).normalized;
            var away=chest.InverseTransformDirection(c.View.transform.forward).normalized;
            foreach(var skin in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(s=>s.enabled && s.name.EndsWith(" [Khaki]"))){
                var mesh=skin.sharedMesh;var mats=skin.sharedMaterials;var rest=Bake(skin);
                var cloth=new HashSet<int>();
                for(int i=0;i<mats.Length;i++)if(mats[i] && mats[i].name.StartsWith("Khaki canvas"))
                    foreach(int id in mesh.GetTriangles(i))cloth.Add(id);
                var ids=cloth.Where(i=>{
                    var d=rest[i]-middle;float x=Vector3.Dot(d,outwards)/half;float below=-Vector3.Dot(d,up)/armSpan;
                    return x>.55f && x<1.05f && below>0f && below<.44f && Vector3.Dot(d,away)>.035f*armSpan;
                }).ToArray();
                if(ids.Length>0)patches.Add(new Patch{skin=skin,rest=rest,ids=ids});
            }
        }
        public JObject Sample(){
            var height=new List<float>();
            foreach(var patch in patches){
                var now=Bake(patch.skin);
                foreach(int id in patch.ids)height.Add(Vector3.Dot(now[id]-patch.rest[id],up)/armSpan);
            }
            height.Sort();
            Func<float,float> at=t=>height.Count==0 ? 0f : height[Mathf.RoundToInt(t*(height.Count-1))];
            return new JObject{{"vertices",height.Count},{"medianRiseInArmSpans",at(.5f)},
                {"p75RiseInArmSpans",at(.75f)},{"p90RiseInArmSpans",at(.90f)}};
        }
        public void Dispose(){UObject.Destroy(baked);}
    }
    static IEnumerator CheckDiagonal(AmadeusCompanion c,string stage,bool hem=false){
        string sub=(hem?"shoulder-hem-":"shoulder-diagonal-")+stage,folder=Path.Combine(Output,sub);
        Directory.CreateDirectory(folder);
        var entries=new JObject();var report=new JObject{{"model",c.Vrm.Vrm.Meta.Name},{"stage",stage},{"poses",entries}};
        yield return new WaitForSecondsRealtime(2.5f);
        bool ok=c.Wardrobe!=null && c.Wardrobe.WearsKhaki,complete=false;
        try{
            foreach(bool khaki in hem?new[]{true}:new[]{true,false}){
                typeof(ChibiWardrobe).GetMethod("Wear",Private).Invoke(c.Wardrobe,new object[]{khaki ? 1 : 0,false});
                yield return new WaitForSecondsRealtime(.35f);
                foreach(int arm in new[]{1,0}){
                    yield return new WaitForEndOfFrame();
                    string side=arm==1?"Right":"Left",costume=khaki?"khaki":"lab";
                    string key=costume+"-"+side;
                    Func<string,HumanBodyBones> joint=n=>(HumanBodyBones)Enum.Parse(typeof(HumanBodyBones),side+n);
                    Func<string,Vector2> screen=n=>ArmBone(c,joint(n),true);
                    var upper=c.Vrm.Humanoid.GetBoneTransform(joint("UpperArm"));
                    var lower=c.Vrm.Humanoid.GetBoneTransform(joint("LowerArm"));
                    var neutral=upper.localRotation;var neutralLower=lower.localRotation;
                    var initial=screen("Hand");var shoulder=screen("UpperArm");var elbow=screen("LowerArm");
                    float span=Vector2.Distance(shoulder,elbow)+Vector2.Distance(elbow,initial);
                    float sign=Mathf.Sign(shoulder.x-ArmBone(c,HumanBodyBones.Chest,true).x);
                    var from=c.Limbs.Anchor(arm);var press=from;
                    var poses=new JObject();entries[key]=poses;
                    using(var cloth=new ElbowCloth(c,upper,lower))
                    using(var back=khaki?new JacketBackMotion(c,arm==1):null)
                    using(var panels=hem?new HemMotion(c,arm==1):null){
                        foreach(string step in new[]{"rest","45","90","110","120","hold","release"}){
                            int angle;bool raising=Int32.TryParse(step,out angle);
                            if(raising){
                                float rad=angle/GazeRange.DegreesPerRadian;
                                var aim=press+shoulder-initial+new Vector2(sign*Mathf.Sin(rad),-Mathf.Cos(rad))*span*1.3f;
                                DetailPhase(from,aim-from,true);from=aim;
                            }else if(step=="release")DetailPhase(from,Vector2.zero,false);
                            if(step!="rest")yield return new WaitForSecondsRealtime(step=="hold"?.50f:.80f);
                            yield return new WaitForEndOfFrame();
                            var upperPx=screen("UpperArm");var elbowPx=screen("LowerArm");var hand=screen("Hand");
                            var dir=hand-upperPx;
                            float actual=Mathf.Atan2(sign*dir.x,-dir.y)*GazeRange.DegreesPerRadian;
                            bool held=raising || step=="hold";
                            bool valid=!c.Actor.GetBool("isDragging") && (held ? c.Limbs.Active==arm : c.Limbs.Active<0);
                            if(held)valid &= Mathf.Abs(actual-(raising?angle:120))<12;
                            if(step=="release")valid &= Vector2.Distance(initial,hand)<.05f*span;
                            var entry=new JObject{{"angle",actual},{"active",c.Limbs.Active},{"pass",valid},
                                {"upperArm",XY(upperPx)},{"elbow",XY(elbowPx)},{"wrist",XY(hand)},
                                {"chest",XY(ArmBone(c,HumanBodyBones.Chest,true))},{"armSpan",span},{"viewHeight",Screen.height},
                                {"upperTwist",AxialTwist(neutral,upper.localRotation,lower.localPosition.normalized)},
                                {"lowerTwist",AxialTwist(neutralLower,lower.localRotation,c.Vrm.Humanoid.GetBoneTransform(joint("Hand")).localPosition.normalized)},
                                {"elbowDiameter",cloth.Narrowest()}};
                            if(back!=null)entry["backFabric"]=back.Sample();
                            if(panels!=null)entry["lowerFabric"]=panels.Sample();
                            string prefix=sub+"/"+key+"-"+step;
                            CaptureDesktop(c.View,prefix+".png");
                            if(hem){
                                var cam=c.View.transform;var pos=cam.position;var rot=cam.rotation;
                                try{
                                    cam.RotateAround(c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Hips).position,
                                        c.Actor.transform.up,-sign*32f);
                                    CaptureDesktop(c.View,prefix+"-three-quarter.png");
                                }finally{cam.SetPositionAndRotation(pos,rot);}
                            }else if(step=="rest" || step=="120" || step=="release"){
                                WithoutHair(c,()=>CaptureDesktop(c.View,prefix+"-uncovered.png"));
                                if(khaki){
                                    if(step=="120" && arm==1)MapDiagonalShoulder(c,upperPx,span,Path.Combine(folder,"right-120-fragments.json"));
                                    CaptureCoat(c,prefix+"-coat.png");
                                    entry["jacketBack"]=CaptureBackOfCoat(c,prefix,arm==0);
                                }
                            }
                            poses[step]=entry;ok&=valid;
                        }
                    }
                }
            }
            complete=true;
        }finally{
            detailDrive=detailHeld=detailPrevious=false;report["passed"]=complete && ok;
            File.WriteAllText(Path.Combine(folder,"report.json"),report.ToString());
            File.WriteAllText(Path.Combine(Output,"sleeve-check.json"),report.ToString());Application.Quit();
        }
    }
    sealed class HemMotion : IDisposable{
        sealed class Panel{
            internal SkinnedMeshRenderer skin;internal Vector3[] rest;
            internal List<int>[] ids={new List<int>(),new List<int>(),new List<int>()};
        }
        readonly List<Panel> panels=new List<Panel>();
        readonly Mesh baked=new Mesh();
        readonly Transform pelvis;
        readonly Vector3 up,outwards;
        readonly float armLength;
        Vector3[] Positions(SkinnedMeshRenderer skin){
            skin.BakeMesh(baked);
            return baked.vertices.Select(v=>pelvis.InverseTransformPoint(BakedToWorld(skin,v))).ToArray();
        }
        internal HemMotion(AmadeusCompanion c,bool right){
            var rig=c.Vrm.Humanoid;
            pelvis=rig.GetBoneTransform(HumanBodyBones.Hips);
            var raised=rig.GetBoneTransform(right?HumanBodyBones.RightUpperArm:HumanBodyBones.LeftUpperArm);
            var still=rig.GetBoneTransform(right?HumanBodyBones.LeftUpperArm:HumanBodyBones.RightUpperArm);
            var elbow=rig.GetBoneTransform(right?HumanBodyBones.RightLowerArm:HumanBodyBones.LeftLowerArm);
            var wrist=rig.GetBoneTransform(right?HumanBodyBones.RightHand:HumanBodyBones.LeftHand);
            up=pelvis.InverseTransformDirection(c.Actor.transform.up).normalized;
            outwards=(pelvis.InverseTransformPoint(raised.position)-pelvis.InverseTransformPoint(still.position)).normalized;
            armLength=(pelvis.InverseTransformPoint(elbow.position)-pelvis.InverseTransformPoint(raised.position)).magnitude
                +(pelvis.InverseTransformPoint(wrist.position)-pelvis.InverseTransformPoint(elbow.position)).magnitude;
            foreach(var skin in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(s=>s.enabled && s.name.EndsWith(" [Khaki]"))){
                // Select the exterior torso panels and their cuff-free, striped lower hem in the
                // imported garment's native bind coordinates. A swinging cuff cannot enter this set.
                var mesh=skin.sharedMesh;var rest=mesh.vertices;
                var cloth=new HashSet<int>();var slots=skin.sharedMaterials;
                for(int i=0;i<slots.Length;i++)if(slots[i] && (slots[i].name.StartsWith("Khaki canvas")
                    || slots[i].name.StartsWith("Cotton hem tape") || slots[i].name.StartsWith("Dark arm straps")))
                    foreach(int id in mesh.GetTriangles(i))cloth.Add(id);
                if(cloth.Count==0)continue;
                int armBone=Array.IndexOf(skin.bones,raised);
                // Both wardrobe renderers share the same unscaled T-pose coordinates. The mesh's
                // right sleeve lies along +X in UniVRM's imported coordinate convention.
                float sign=armBone>=0?Mathf.Sign(mesh.bindposes[armBone].inverse.MultiplyPoint3x4(Vector3.zero).x):(right?1f:-1f);
                var panel=new Panel{skin=skin,rest=Positions(skin)};
                foreach(int id in cloth){
                    var p=rest[id];float side=p.x*sign;
                    if(Mathf.Abs(side)<.12f || Mathf.Abs(side)>.31f)continue;
                    // Track front and side fabric exposed in the front/three-quarter views.
                    if(p.z<-.07f)continue;
                    if(side>0f && p.y>.55f && p.y<.71f)panel.ids[0].Add(id);
                    if(p.y>=.410f && p.y<.50f)panel.ids[side>0f?1:2].Add(id);
                }
                if(panel.ids.Any(ids=>ids.Count>0))panels.Add(panel);
            }
        }
        static float Percentile(List<float> values,float p){
            if(values.Count==0)return 0f;
            values.Sort();return values[Mathf.RoundToInt(p*(values.Count-1))];
        }
        internal JObject Sample(){
            var keys=new[]{"sameWaist","sameHem","otherHem"};
            var shifts=keys.Select(k=>new List<Vector3>()).ToArray();
            foreach(var panel in panels){
                var now=Positions(panel.skin);
                for(int n=0;n<keys.Length;n++)foreach(int id in panel.ids[n])
                    shifts[n].Add((now[id]-panel.rest[id])/armLength);
            }
            var result=new JObject();
            for(int i=0;i<keys.Length;i++){
                var values=shifts[i];
                var rise=values.Select(v=>Vector3.Dot(v,up)).ToList();
                var reach=values.Select(v=>Vector3.Dot(v,outwards)).ToList();
                var travel=values.Select(v=>v.magnitude).ToList();
                result[keys[i]]=new JObject{{"vertices",values.Count},{"medianUp",Percentile(rise,.5f)},
                    {"medianOut",Percentile(reach,.5f)},{"medianTravel",Percentile(travel,.5f)},
                    {"p90Travel",Percentile(travel,.9f)}};
            }
            return result;
        }
        public void Dispose(){UObject.Destroy(baked);}
    }
}
