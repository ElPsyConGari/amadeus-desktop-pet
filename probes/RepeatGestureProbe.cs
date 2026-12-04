using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    static void SaveActionPose(AmadeusCompanion c,ChibiReactionKind kind){
        var h=c.Height;
        var center=c.Eyes-Vector2.up*(h*.055f);
        int size=Mathf.Max(350,Mathf.RoundToInt(h*.86f));
        CaptureClothingTray(center,"action-poses/"+kind+".png",size,size);
        if(kind==ChibiReactionKind.Doze){
            var full=AvatarPixels(c);
            CaptureClothingTray(full.center,"action-poses/Doze-full.png",Mathf.CeilToInt(full.width)+16,Mathf.CeilToInt(full.height)+16);
        }
    }

    static IEnumerator CheckActionMenu(AmadeusCompanion c){
        Directory.CreateDirectory(Path.Combine(Output,"action-poses"));
        var result=new JObject{{"passed",false}};
        yield return new WaitForSecondsRealtime(2f);
        var host=UnityEngine.Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(h=>h.enabled && h.radialMenuObject && h.radialMenuObject.activeInHierarchy);
        if(host && c.Wardrobe && c.Reactions!=null){
            var ring=host.radialMenuObject.GetComponent<Xamin.CircleSelector>();
            DetailPhase(new Vector2(-1600,-1600),Vector2.zero,false);
            yield return CheckBorrowedGestures(c,ring,result);
            yield return CheckCharacterGestures(c,ring,result);
            detailDrive=detailHeld=detailPrevious=false;
            result["passed"]=(bool?)result["borrowedGestures"]["passed"]==true && (bool?)result["newGestures"]["passed"]==true;
        }else result["error"]="Missing actor or action menu";
        File.WriteAllText(Path.Combine(Output,"actions-check.json"),result.ToString());
        Application.Quit();
    }

    // Measure the rendered bones in a torso-relative frame, including the
    // companion's ordinary head easing and any underlying idle animation.
    static float GestureHeadPitch(Transform head,Vector3 localFace,Transform chest,Vector3 chestUp){
        float elevation=Vector3.Dot(chest.InverseTransformDirection(head.TransformDirection(localFace)),chestUp);
        return Mathf.Asin(Mathf.Clamp(elevation,-1f,1f))*GazeRange.DegreesPerRadian;
    }

    static IEnumerator CheckBorrowedGestures(AmadeusCompanion c,Xamin.CircleSelector ring,JObject result){
        var actor=c.Actor;
        var chest=actor.GetBoneTransform(HumanBodyBones.Chest);
        var head=actor.GetBoneTransform(HumanBodyBones.Head);
        var shoulder=actor.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var elbow=actor.GetBoneTransform(HumanBodyBones.RightLowerArm);
        var wrist=actor.GetBoneTransform(HumanBodyBones.RightHand);
        var report=new JObject();result["borrowedGestures"]=report;
        if(!chest || !head || !shoulder || !elbow || !wrist){
            report["error"]="Missing gesture joints";report["passed"]=false;yield break;
        }
        float length=Vector3.Distance(shoulder.position,elbow.position)+Vector3.Distance(elbow.position,wrist.position);
        var up=chest.InverseTransformDirection(actor.transform.up);
        var lateral=chest.InverseTransformDirection(actor.transform.right);
        bool passed=true;
        for(int index=10;index<=11;index++){
            var kind=index==10 ? ChibiReactionKind.Wave : ChibiReactionKind.Nod;
            var sample=new JObject();report[kind.ToString()]=sample;
            var restingWrist=chest.InverseTransformDirection(wrist.position-shoulder.position)/length;
            var localFace=head.InverseTransformDirection(actor.transform.forward);
            float restingPitch=GestureHeadPitch(head,localFace,chest,up);
            yield return ClothingDrop(c,ring,index,true,sample,"click");
            bool started=c.Reactions.Kind==kind;
            float start=Time.unscaledTime,rise=0f,low=1e8f,high=-1e8f,pitchTravel=0f;
            int middleFrames=0;bool photographed=false;
            while(started && c.Reactions.Kind==kind && Time.unscaledTime-start<3f){
                yield return new WaitForEndOfFrame();
                var wristVector=chest.InverseTransformDirection(wrist.position-shoulder.position)/length;
                rise=Mathf.Max(rise,Vector3.Dot(wristVector-restingWrist,up));
                if(c.Reactions.Strength>.94f){
                    float x=Vector3.Dot(wristVector,lateral);
                    low=Mathf.Min(low,x);high=Mathf.Max(high,x);middleFrames++;
                }
                pitchTravel=Mathf.Max(pitchTravel,Mathf.Abs(GestureHeadPitch(head,localFace,chest,up)-restingPitch));
                if(ActionsCheck && !photographed && (index==10 ? rise>.43f && middleFrames>2 : pitchTravel>5f)){
                    SaveActionPose(c,kind);photographed=true;
                }
            }
            yield return new WaitForSecondsRealtime(.65f);yield return new WaitForEndOfFrame();
            float wristReturn=(chest.InverseTransformDirection(wrist.position-shoulder.position)/length-restingWrist).magnitude;
            float pitchReturn=Mathf.Abs(GestureHeadPitch(head,localFace,chest,up)-restingPitch);
            float sweep=middleFrames>1 ? high-low : 0f;
            bool cleared=!c.Reactions.Active && c.Wardrobe.ActiveProp<0;
            bool moves=kind==ChibiReactionKind.Wave ? rise>.35f && sweep>.085f && wristReturn<.25f :
                pitchTravel>3.5f && pitchReturn<Mathf.Max(3.5f,pitchTravel*.60f);
            sample["started"]=started;sample["raisedArmLengths"]=rise;sample["sweepArmLengths"]=sweep;
            sample["returnArmLengths"]=wristReturn;sample["pitchDegrees"]=pitchTravel;
            sample["returnPitchDegrees"]=pitchReturn;sample["cleared"]=cleared;
            bool ok=started && moves && cleared && sample["error"]==null && (!ActionsCheck || photographed);
            sample["pass"]=ok;passed &=ok;
        }
        report["passed"]=passed;
    }

    // Measure the tip from the actual posed hand, independent of the solver's wrist target.
    static JObject MeasureRaisedThumb(AmadeusCompanion c,SkinnedMeshRenderer skin,int shape,float span){
        var mesh=skin.sharedMesh;
        var delta=new Vector3[mesh.vertexCount];
        mesh.GetBlendShapeFrameVertices(shape,mesh.GetBlendShapeFrameCount(shape)-1,delta,null,null);
        var tip=Enumerable.Range(0,delta.Length).Where(i=>delta[i].sqrMagnitude>1e-8f)
            .OrderByDescending(i=>delta[i].sqrMagnitude).Take(20).ToArray();
        var baked=new Mesh();
        var right=c.Actor.GetBoneTransform(HumanBodyBones.RightHand).position;
        var left=c.Actor.GetBoneTransform(HumanBodyBones.LeftHand).position;
        float weight=skin.GetBlendShapeWeight(shape);
        try{
            skin.BakeMesh(baked);var posed=baked.vertices;
            skin.SetBlendShapeWeight(shape,0f);
            skin.BakeMesh(baked);var basePose=baked.vertices;
            var tipPos=Vector3.zero;var oldTip=Vector3.zero;
            foreach(int i in tip){tipPos+=BakedToWorld(skin,posed[i]);oldTip+=BakedToWorld(skin,basePose[i]);}
            if(tip.Length==0)return new JObject{{"pass",false},{"vertices",0}};
            tipPos/=tip.Length;oldTip/=tip.Length;
            float palmTop=-1e9f,otherShift=0f;
            for(int i=0;i<posed.Length;i++){
                Vector3 point=BakedToWorld(skin,posed[i]);
                if((point-left).sqrMagnitude<(point-right).sqrMagnitude){
                    otherShift=Mathf.Max(otherShift,(point-BakedToWorld(skin,basePose[i])).magnitude/span);
                }else if(delta[i].magnitude<.022f){
                    palmTop=Mathf.Max(palmTop,Vector3.Dot(point-right,c.View.transform.up)/span);
                }
            }
            float tipHeight=Vector3.Dot(tipPos-right,c.View.transform.up)/span;
            float rise=Vector3.Dot(tipPos-oldTip,c.View.transform.up)/span;
            return new JObject{{"weight",weight},{"vertices",tip.Length},{"tipRise",rise},{"abovePalm",tipHeight-palmTop},
                {"otherHandShift",otherShift},{"pass",tip.Length>0 && weight>75f && rise>.018f && tipHeight>palmTop && otherShift<.003f}};
        }finally{skin.SetBlendShapeWeight(shape,weight);UnityEngine.Object.Destroy(baked);}
    }

    static IEnumerator CheckCharacterGestures(AmadeusCompanion c,Xamin.CircleSelector ring,JObject result){
        var r=c.Reactions;var animator=c.Actor;
        var chest=animator.GetBoneTransform(HumanBodyBones.Chest);
        var head=animator.GetBoneTransform(HumanBodyBones.Head);
        var ls=animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);var rs=animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
        var re=animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        var lh=animator.GetBoneTransform(HumanBodyBones.LeftHand);var rh=animator.GetBoneTransform(HumanBodyBones.RightHand);
        var handSkin=animator.GetComponentsInChildren<SkinnedMeshRenderer>().First(s=>s.name.StartsWith("Little hands"));
        int thumbShape=AmadeusCompanion.ShapeIndex(handSkin.sharedMesh,"Gesture Thumbs Up");
        var leftLid=new PinchLidSample(c,"Gaze L",AmadeusCompanion.PinchWinkLeft);
        var rightLid=new PinchLidSample(c,"Gaze R",AmadeusCompanion.PinchWinkRight);
        var report=new JObject();result["newGestures"]=report;bool all=true;
        var kinds=new[]{ChibiReactionKind.Doze,ChibiReactionKind.FoldArms,ChibiReactionKind.ThumbsUp};
        try{
            for(int index=0;index<kinds.Length;index++){
                var kind=kinds[index];var row=new JObject();report[kind.ToString()]=row;
                var up=chest.InverseTransformDirection(animator.transform.up);
                var localFace=head.InverseTransformDirection(animator.transform.forward);
                float basePitch=GestureHeadPitch(head,localFace,chest,up);
                float span=Vector3.Distance(ls.position,rs.position);
                var restRight=chest.InverseTransformDirection(rh.position-rs.position)/span;
                var restLeft=chest.InverseTransformDirection(lh.position-ls.position)/span;
                yield return ClothingDrop(c,ring,19+index,true,row,"click");
                bool started=r.Kind==kind,photographed=false;float time=Time.unscaledTime;
                float headTravel=0f,lids=0f,cross=-2f,rise=0f,vertical=-1f,liftBoth=0f,forward=0f;
                int crossFrames=0;JObject thumb=null;
                while(started && r.Kind==kind && Time.unscaledTime-time<9f){
                    yield return new WaitForEndOfFrame();
                    if(r.Kind!=kind)break;
                    var rightNow=chest.InverseTransformDirection(rh.position-rs.position)/span;
                    var leftNow=chest.InverseTransformDirection(lh.position-ls.position)/span;
                    float rightLift=Vector3.Dot(rightNow-restRight,up),leftLift=Vector3.Dot(leftNow-restLeft,up);
                    headTravel=Mathf.Max(headTravel,Mathf.Abs(GestureHeadPitch(head,localFace,chest,up)-basePitch));
                    bool peak=false;
                    if(kind==ChibiReactionKind.Doze){
                        if(Mathf.Min(r.LidLeft,r.LidRight)>.88f && lids<.96f)
                            lids=Mathf.Max(lids,Mathf.Min(leftLid.Read(false),rightLid.Read(false)));
                        peak=lids>.90f && headTravel>4f;
                    }else if(kind==ChibiReactionKind.FoldArms){
                        var across=(ls.position-rs.position).normalized;var mid=(ls.position+rs.position)*.5f;
                        float overlap=Mathf.Min(Vector3.Dot(rh.position-mid,across),Vector3.Dot(mid-lh.position,across))/span;
                        cross=Mathf.Max(cross,overlap);liftBoth=Mathf.Max(liftBoth,Mathf.Min(rightLift,leftLift));
                        float depth=Vector3.Dot((rh.position+lh.position)*.5f-mid,animator.transform.forward)/span;
                        if(overlap>.025f){crossFrames++;forward=Mathf.Max(forward,depth);}
                        peak=crossFrames>=2 && rightLift>.10f && leftLift>.10f && depth>.06f;
                    }else{
                        float upright=Vector3.Dot((rh.position-re.position).normalized,animator.transform.up);
                        vertical=Mathf.Max(vertical,upright);rise=Mathf.Max(rise,rightLift);
                        if(thumb==null && thumbShape>=0 && rightLift>.12f && upright>.35f && handSkin.GetBlendShapeWeight(thumbShape)>85f)
                            thumb=MeasureRaisedThumb(c,handSkin,thumbShape,span);
                        peak=thumb!=null && r.Strength>.94f;
                    }
                    if(peak && !photographed){SaveActionPose(c,kind);photographed=true;}
                }
                yield return new WaitForSecondsRealtime(.75f);yield return new WaitForEndOfFrame();
                var returnR=chest.InverseTransformDirection(rh.position-rs.position)/span-restRight;
                var returnL=chest.InverseTransformDirection(lh.position-ls.position)/span-restLeft;
                float wristReturn=Mathf.Max(returnR.magnitude,returnL.magnitude);
                bool settled=!r.Active && c.Wardrobe.ActiveProp<0 && wristReturn<.35f &&
                    (thumbShape<0 || handSkin.GetBlendShapeWeight(thumbShape)<.1f);
                bool motion=kind==ChibiReactionKind.Doze ? lids>.90f && headTravel>4f :
                    kind==ChibiReactionKind.FoldArms ? crossFrames>=2 && liftBoth>.10f && forward>.06f :
                    rise>.12f && vertical>.35f && (bool?)thumb?["pass"]==true;
                row["headTravel"]=headTravel;row["closedLids"]=lids;row["crossedFrames"]=crossFrames;row["crossedBy"]=cross;
                row["bothLift"]=liftBoth;row["inFrontOfChest"]=forward;row["rightLift"]=rise;row["rightForearmUp"]=vertical;
                row["thumb"]=thumb;row["wristReturn"]=wristReturn;row["settled"]=settled;row["started"]=started;
                bool pass=started && motion && settled && photographed && row["error"]==null;
                row["pass"]=pass;all &=pass;
            }
            var wake=new JObject();report["wakeOnTouch"]=wake;
            yield return ClothingDrop(c,ring,19,true,wake,"click");
            yield return new WaitForSecondsRealtime(1.65f);
            bool asleep=r.Kind==ChibiReactionKind.Doze && Mathf.Min(r.LidLeft,r.LidRight)>.70f;
            var brow=c.Eyes+Vector2.up*c.Height*.10f;
            DetailPhase(brow,Vector2.zero,true);yield return null;yield return new WaitForEndOfFrame();
            DetailPhase(brow,Vector2.zero,false);yield return new WaitForSecondsRealtime(.48f);
            bool woke=r.Kind!=ChibiReactionKind.Doze && r.LidLeft<.20f && r.LidRight<.20f;
            wake["wasAsleep"]=asleep;wake["pass"]=asleep && woke;all &=asleep && woke;
        }finally{leftLid.Dispose();rightLid.Dispose();}
        report["passed"]=all;
    }
}
