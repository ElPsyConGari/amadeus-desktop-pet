using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    static Color32[] ReadHandRegion(Camera cam,Rect rect){
        var previous=RenderTexture.active;var target=cam.targetTexture;
        var rt=RenderTexture.GetTemporary(Screen.width,Screen.height,24,RenderTextureFormat.ARGB32);
        var texture=new Texture2D((int)rect.width,(int)rect.height,TextureFormat.RGBA32,false);
        try{
            cam.targetTexture=rt;cam.Render();RenderTexture.active=rt;
            texture.ReadPixels(rect,0,0);texture.Apply();return texture.GetPixels32();
        }finally{
            cam.targetTexture=target;RenderTexture.active=previous;RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.Destroy(texture);
        }
    }

    static JObject VisiblePalm(Camera cam,SkinnedMeshRenderer hands,List<Vector3> samples,float span){
        var screen=samples.Select(v=>cam.WorldToScreenPoint(cam.transform.position+cam.transform.rotation*(v*span))).ToArray();
        Vector3 lo=screen[0],hi=lo;
        foreach(var p in screen){lo=Vector3.Min(lo,p);hi=Vector3.Max(hi,p);}
        int x=Mathf.Clamp(Mathf.FloorToInt(lo.x)-1,0,Screen.width-1);
        int y=Mathf.Clamp(Mathf.FloorToInt(lo.y)-1,0,Screen.height-1);
        int w=Mathf.Clamp(Mathf.CeilToInt(hi.x)+2,x+1,Screen.width)-x;
        int h=Mathf.Clamp(Mathf.CeilToInt(hi.y)+2,y+1,Screen.height)-y;
        var rect=new Rect(x,y,w,h);var before=ReadHandRegion(cam,rect);
        var shadow=UnityEngine.Object.Instantiate(hands);
        shadow.transform.SetParent(hands.transform.parent,false);
        shadow.transform.localPosition=hands.transform.localPosition;
        shadow.transform.localRotation=hands.transform.localRotation;
        shadow.transform.localScale=hands.transform.localScale;
        Color32[] hidden;
        try{
            // Preserve cast shadows, so the only colour removed is the hand itself.
            shadow.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            hands.enabled=false;
            hidden=ReadHandRegion(cam,rect);
        }finally{hands.enabled=true;shadow.enabled=false;UnityEngine.Object.Destroy(shadow.gameObject);}
        int skin=0;
        for(int k=0;k<before.Length;k++){
            var a=before[k];var b=hidden[k];
            int change=Math.Max(Math.Abs(a.r-b.r),Math.Max(Math.Abs(a.g-b.g),Math.Abs(a.b-b.b)));
            if(a.a>180 && a.r>100 && a.g>75 && a.b>70 && a.r>=a.g && a.r>=a.b &&
                    (change>9||Math.Abs(a.a-b.a)>9))skin++;
        }
        return new JObject{{"visibleSkinPixels",skin},{"cropPixels",w*h},{"fraction",skin/(float)(w*h)}};
    }

    static void WriteCloud(BinaryWriter file,string name,Vector3[] points,int[] faces){
        var label=Encoding.UTF8.GetBytes(name);file.Write(label.Length);file.Write(label);
        file.Write(points.Length);
        foreach(var p in points){file.Write(p.x);file.Write(p.y);file.Write(p.z);}
        file.Write(faces.Length);foreach(int index in faces)file.Write(index);
    }

    // Export evaluated, world-space geometry after VRM retargeting, facing the
    // same way as the player's camera. Lengths are in units of one arm span.
    static void SaveClearanceFrame(AmadeusCompanion c,string folder,string name,int index,JObject report){
        bool left=index==0;
        var humanoid=c.Vrm.Humanoid;
        var upper=humanoid.GetBoneTransform(left?HumanBodyBones.LeftUpperArm:HumanBodyBones.RightUpperArm);
        var elbow=humanoid.GetBoneTransform(left?HumanBodyBones.LeftLowerArm:HumanBodyBones.RightLowerArm);
        var wrist=humanoid.GetBoneTransform(left?HumanBodyBones.LeftHand:HumanBodyBones.RightHand);
        float span=Vector3.Distance(upper.position,elbow.position)+Vector3.Distance(elbow.position,wrist.position);
        var cam=c.View;
        Func<Vector3,Vector3> intoView=p=>Quaternion.Inverse(cam.transform.rotation)*(p-cam.transform.position)/span;
        var meshes=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r=>r.enabled && r.gameObject.activeInHierarchy).ToArray();
        string file=Path.Combine(Output,folder,name+".geometry.gz");
        JObject visibility=null;
        var baked=new Mesh();
        try{
            using(var stream=new GZipStream(File.Create(file),CompressionMode.Compress))
            using(var writer=new BinaryWriter(stream)){
                foreach(var r in meshes){
                    bool face=r.name.StartsWith("Face ·"),hand=r.name.StartsWith("Little hands");
                    bool sleeves=r.name.StartsWith("Coat sleeves"),shirt=r.name.StartsWith("Shirt |");
                    bool skirt=r.name.StartsWith("White coat")&&r.name.EndsWith(" [Maid]");
                    if(!face&&!hand&&!sleeves&&!shirt&&!skirt)continue;
                    r.BakeMesh(baked);
                    var points=baked.vertices.Select(p=>intoView(BakedToWorld(r,p))).ToArray();
                    var source=r.sharedMesh;
                    if(face){WriteCloud(writer,"face",points,source.GetTriangles(0));continue;}
                    if(hand||sleeves){
                        // Use the imported anatomical bones to select the requested side.
                        // In particular the khaki sleeve mesh also contains jacket-body vertices.
                        var weights=source.boneWeights;var rest=source.vertices;
                        var valid=new HashSet<int>();
                        for(int j=0;j<r.bones.Length;j++){
                            var b=r.bones[j];
                            if(b && (b==elbow||b==wrist||b.IsChildOf(wrist)||b==upper))valid.Add(j);
                        }
                        var samples=new List<Vector3>();
                        for(int j=0;j<points.Length;j++){
                            var w=weights[j];
                            float own=(valid.Contains(w.boneIndex0)?w.weight0:0)
                                  +(valid.Contains(w.boneIndex1)?w.weight1:0)
                                  +(valid.Contains(w.boneIndex2)?w.weight2:0)
                                  +(valid.Contains(w.boneIndex3)?w.weight3:0);
                            if(own>.75f && (hand||Mathf.Abs(rest[j].x)>.32f))samples.Add(points[j]);
                        }
                        WriteCloud(writer,hand?"hand":"sleeve",samples.ToArray(),new int[0]);
                        if(hand && samples.Count>0 && (name.EndsWith("-jaw")||name.EndsWith("-chin")))
                            visibility=VisiblePalm(cam,r,samples,span);
                        continue;
                    }
                    // Panels that jointly cover a full revolution form one shell.
                    var ids=new List<int>();
                    for(int k=0;k<source.subMeshCount;k++){
                        string mat=r.sharedMaterials[k].name;
                        if(skirt?mat.StartsWith("Wool crepe"):(mat.StartsWith("Bodice serge")||
                            mat.StartsWith("Cotton lawn")||mat.StartsWith("Shirt dove white")))ids.AddRange(source.GetTriangles(k));
                    }
                    if(ids.Count>0)WriteCloud(writer,skirt?"skirt":"torso",points,ids.ToArray());
                }
                WriteCloud(writer,"joints",new[]{intoView(upper.position),intoView(elbow.position),intoView(wrist.position)},new int[0]);
            }
        }finally{UnityEngine.Object.Destroy(baked);}
        Vector3 p=cam.WorldToScreenPoint(wrist.position),q=cam.WorldToScreenPoint(upper.position);
        report[name]=new JObject{{"active",c.Limbs.Active},{"reaction",c.Reactions.Kind.ToString()},
            {"armSpan",span},{"orthographic",cam.orthographic},{"wristPixels",XY(p)},{"shoulderPixels",XY(q)}};
        if(visibility!=null)report[name]["visibility"]=visibility;
        CaptureDesktop(cam,folder+"/"+name+".png");
    }

    static IEnumerator CheckArmClearance(AmadeusCompanion c,string stage){
        string folder="arm-clip/"+stage;Directory.CreateDirectory(Path.Combine(Output,folder));
        bool rangeOnly=stage=="range-after";
        yield return new WaitForSecondsRealtime(2.4f);
        var poses=new JObject();
        var wear=typeof(ChibiWardrobe).GetMethod("Wear",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
        bool ok=true;
        foreach(bool maid in new[]{false,true}){
            string outfit=maid?"maid":"khaki";
            wear.Invoke(c.Wardrobe,new object[]{maid?12:1,false});
            yield return new WaitForSecondsRealtime(.7f);yield return new WaitForEndOfFrame();
            ok &= maid?c.Wardrobe.WearsMaid:c.Wardrobe.WearsKhaki;
            if(!rangeOnly){
                SaveClearanceFrame(c,folder,outfit+"-idle",1,poses);
                c.Reactions.Play(ChibiReactionKind.Think);
                yield return new WaitForSecondsRealtime(.82f);yield return new WaitForEndOfFrame();
                SaveClearanceFrame(c,folder,outfit+"-think",1,poses);
                ok &= c.Reactions.Kind==ChibiReactionKind.Think;
                yield return new WaitForSecondsRealtime(3.6f);
            }
            foreach(int side in new[]{1,0}){
                bool left=side==0;
                string prefix=outfit+(left?"-left-":"-right-");
                var hand=left?HumanBodyBones.LeftHand:HumanBodyBones.RightHand;
                var shoulder=left?HumanBodyBones.LeftUpperArm:HumanBodyBones.RightUpperArm;
                var elbow=left?HumanBodyBones.LeftLowerArm:HumanBodyBones.RightLowerArm;
                var goals=rangeOnly?new[]{"raise45","raise90"}:new[]{"jaw","chin","chest","waist","raise45","raise90","raised"};
                foreach(string goal in goals){
                    Vector2 u=ArmBone(c,shoulder),e=ArmBone(c,elbow),w=ArmBone(c,hand);
                    Vector2 neck=ArmBone(c,HumanBodyBones.Neck),hips=ArmBone(c,HumanBodyBones.Hips);
                    float reach=Vector2.Distance(u,e)+Vector2.Distance(e,w),sign=Mathf.Sign(u.x-neck.x);
                    Vector2 mouth=c.View.WorldToScreenPoint(c.AnimatorPoint(c.MouthForPose));
                    Vector2 target=goal=="raised"?u+new Vector2(sign*.96f,.46f)*reach:
                        goal=="chest"?Vector2.Lerp(neck,hips,.32f):goal=="waist"?Vector2.Lerp(neck,hips,.83f):
                        mouth+new Vector2(goal=="jaw"?sign*.29f:0,-.14f)*reach;
                    if(goal=="raise45"||goal=="raise90"){
                        float angle=(goal=="raise45"?45f:90f)/GazeRange.DegreesPerRadian;
                        target=u+new Vector2(sign*Mathf.Sin(angle),-Mathf.Cos(angle))*(1.3f*reach);
                    }
                    Vector2 anchor=c.Limbs.Anchor(side),delta=target-w;
                    DetailPhase(anchor,delta,true);
                    yield return new WaitForSecondsRealtime(.78f);yield return new WaitForEndOfFrame();
                    SaveClearanceFrame(c,folder,prefix+goal,side,poses);
                    poses[prefix+goal]["targetPixels"]=XY(target);
                    poses[prefix+goal]["armReachPixels"]=reach;
                    Vector2 poseDirection=ArmBone(c,hand,true)-ArmBone(c,shoulder,true);
                    poses[prefix+goal]["actualAngle"]=Mathf.Atan2(sign*poseDirection.x,-poseDirection.y)*GazeRange.DegreesPerRadian;
                    ok &= c.Limbs.Active==side;
                    DetailPhase(anchor+delta,Vector2.zero,false);
                    yield return new WaitForSecondsRealtime(.75f);yield return new WaitForEndOfFrame();
                    if(goal=="raised"){
                        SaveClearanceFrame(c,folder,prefix+"released",side,poses);ok &= c.Limbs.Active<0;
                    }
                }
            }
            if(rangeOnly)continue;
            var animator=c.Actor;
            float until=Time.realtimeSinceStartup+.65f;
            do {
                animator.SetBool("isSitting",true);
                animator.SetBool("isWindowSit",false);
                animator.SetBool("isTaskbarSit",false);
                animator.CrossFadeInFixedTime(Animator.StringToHash("Base Layer.Sitting"),0,0,3.6f,0);
                yield return null;
            } while(Time.realtimeSinceStartup<until);
            yield return new WaitForEndOfFrame();
            ok &= animator.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Sitting");
            SaveClearanceFrame(c,folder,outfit+"-right-seated",1,poses);
            SaveClearanceFrame(c,folder,outfit+"-left-seated",0,poses);
            animator.SetBool("isSitting",false);
            animator.CrossFadeInFixedTime("Base Layer.Idle",.12f,0);
            yield return new WaitForSecondsRealtime(.55f);
        }
        detailDrive=detailHeld=detailPrevious=false;
        var report=new JObject{{"version",c.Vrm.Vrm.Meta.Version},{"stage",stage},{"poses",poses},{"passed",ok}};
        File.WriteAllText(Path.Combine(Output,folder,"capture.json"),report.ToString());
        File.WriteAllText(Path.Combine(Output,"sleeve-check.json"),report.ToString());
        Application.Quit();
    }
}
