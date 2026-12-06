using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UniVRM10;
using UnityEngine;

public static partial class AmadeusProbe
{
    static bool SocialChatOpen(AmadeusCompanion c){
        return (bool)typeof(AmadeusCompanion).GetField("chatOpening",Private).GetValue(c) ||
            UnityEngine.Object.FindObjectsByType<LLMUnitySamples.ChatBot>(FindObjectsSortMode.None).Any(b=>b.enabled && b.llmCharacter);
    }
    static bool HasSocialFace(AmadeusCompanion c,ChibiReactionKind kind){
        return c.PresentedFace==kind && c.PresentedStrength>.15f;
    }
    static void SocialPhoto(AmadeusCompanion c,string file){
        float h=c.Height;
        var center=c.Eyes+Vector2.up*(h*.08f);
        CaptureClothingTray(center,"social-"+file+".png",Mathf.RoundToInt(h*.76f),Mathf.RoundToInt(h*.71f));
    }
    static IEnumerator SocialClick(Vector2 p){
        // detailPrevious is set by the ordinary LateUpdate input consumer.
        // Release directly after the press frame, at any render rate.
        DetailPhase(p,Vector2.zero,true);
        while(!detailPrevious)yield return new WaitForEndOfFrame();
        DetailPhase(p,Vector2.zero,false);
        while(detailPrevious)yield return new WaitForEndOfFrame();
    }
    static float InnerBrowFrown(AmadeusCompanion c,SkinnedMeshRenderer brow){
        var mesh=brow.sharedMesh;int shape=0;
        while(shape<mesh.blendShapeCount && mesh.GetBlendShapeName(shape)!="Expression Flustered")shape++;
        int material=System.Array.FindIndex(brow.sharedMaterials,m=>m && m.name.StartsWith("Brows"));
        if(shape>=mesh.blendShapeCount || material<0)return 0f;
        // Measure the change of brow slope on the skinned vertices at this exact
        // head angle. Positive means the inner end lowered more than the outer end.
        Mesh baked=new Mesh();float weight=brow.GetBlendShapeWeight(shape);
        try{
            brow.BakeMesh(baked);var current=baked.vertices;
            brow.SetBlendShapeWeight(shape,0f);brow.BakeMesh(baked);var flat=baked.vertices;
            var ids=mesh.GetTriangles(material).Distinct().OrderBy(i=>
                Mathf.Abs(c.View.WorldToScreenPoint(BakedToWorld(brow,current[i])).x-c.Eyes.x)).ToArray();
            int count=Mathf.Max(1,ids.Length/4);float difference=0f;
            for(int j=0;j<count;j++){
                int inner=ids[j],outer=ids[ids.Length-1-j];
                difference+=c.View.WorldToScreenPoint(BakedToWorld(brow,current[outer])).y-c.View.WorldToScreenPoint(BakedToWorld(brow,flat[outer])).y;
                difference-=c.View.WorldToScreenPoint(BakedToWorld(brow,current[inner])).y-c.View.WorldToScreenPoint(BakedToWorld(brow,flat[inner])).y;
            }
            return difference/count;
        }finally{brow.SetBlendShapeWeight(shape,weight);UnityEngine.Object.Destroy(baked);}
    }
    static float CheekStrokeContrast(Texture2D atlas,float u){
        // Sample the middle slanted stroke where its center crosses the cheek,
        // beside the unpainted gap on the same scanline and under the same blush.
        float gap=(atlas.GetPixelBilinear(u-.006f,.182f).g+atlas.GetPixelBilinear(u+.006f,.182f).g)*.5f;
        return gap-atlas.GetPixelBilinear(u,.182f).g;
    }

    static IEnumerator CheckSocial(AmadeusCompanion c){
        var report=new JObject();
        var far=new Vector2(-1600,-1600);
        DetailPhase(far,Vector2.zero,false);
        yield return new WaitForSecondsRealtime(2f);
        var blush=c.GetComponent<ChibiPatBlush>();
        var skins=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>();
        bool ok=c.Pinch!=null && blush;
        if(!ok){report["error"]="Missing cheek or complexion";}else{
            // Merely scrubbing the same three hit regions cannot start a press.
            bool quiet=true;
            foreach(var p in new[]{c.CheekPoint(1),c.Eyes+Vector2.up*(c.Height*.10f),c.CheekPoint(-1)}){
                DetailPhase(p,Vector2.zero,false);
                yield return new WaitForSecondsRealtime(.30f);
                quiet &= c.PresentedFace==ChibiReactionKind.None && c.Pinch.CapturedSide==0 && !PatOccurred(c);
            }
            report["hoverQuiet"]=quiet;ok &=quiet;
            var neutralReply=FaceWarmth(c);
            var shortPoint=c.CheekPoint(1);
            var nudge=(shortPoint-c.CheekPoint(-1)).normalized*c.Height*.026f;
            DetailPhase(shortPoint,Vector2.zero,true);
            while(!detailPrevious)yield return new WaitForEndOfFrame();
            float acceptedAt=TrackingField(c,"headPressedAt");
            DetailPhase(shortPoint+nudge,Vector2.zero,true);
            do{yield return new WaitForEndOfFrame();}
            while(c.Pinch.CapturedSide!=1 && Time.unscaledTime-acceptedAt<.13f);
            bool caught=c.Pinch.CapturedSide==1;
            float shortGrip=c.Pinch.StrengthFor(1);
            DetailPhase(shortPoint+nudge,Vector2.zero,false);
            while(detailPrevious)yield return new WaitForEndOfFrame();
            float shortHeld=Time.unscaledTime-acceptedAt;
            bool reacted=false;float shortEnd=Time.unscaledTime+1.1f;
            while(Time.unscaledTime<shortEnd){yield return new WaitForEndOfFrame();reacted|=c.Reactions.Kind==ChibiReactionKind.Flustered;}
            bool shortQuiet=caught && shortHeld<.28f && !reacted && !GameObject.Find("Kurisu aside");
            report["shortPinch"]=new JObject{{"captured",caught},{"duration",shortHeld},{"pull",shortGrip},{"silent",shortQuiet}};
            ok &=shortQuiet;
            foreach(int side in new[]{1,-1}){
                var p=c.CheekPoint(side);
                var motion=(p-c.CheekPoint(-side)).normalized*c.Height*.042f;
                DetailPhase(p,motion,true);yield return new WaitForSecondsRealtime(.76f);yield return new WaitForEndOfFrame();
                float lid=c.Vrm.Runtime.Expression.GetWeight(side==1?ExpressionKey.BlinkLeft:ExpressionKey.BlinkRight);
                float otherLid=c.Vrm.Runtime.Expression.GetWeight(side==1?ExpressionKey.BlinkRight:ExpressionKey.BlinkLeft);
                float pull=c.Pinch.StrengthFor(side);
                float huffy=EmoteWeight(skins,"Petite mouth",ChibiReactionKind.Huffy);
                bool held=c.Pinch.CapturedSide==side && pull>.28f && lid>.95f && otherLid<.18f &&
                    HasSocialFace(c,ChibiReactionKind.Huffy) && huffy>15f && !GameObject.Find("Kurisu aside");
                if(side==1)SocialPhoto(c,"pinch");
                DetailPhase(p+motion,Vector2.zero,false);
                bool spring=false,reply=false,noMark=true,lookedAway=false,noBubble=true,localBlush=false,peek=false;
                float photoYaw=0f,speechPeak=0f,leftBrow=0f,rightBrow=0f,lip=0f,leftInk=0f,rightInk=0f,peekEye=0f,peekHead=0f;
                float deadline=Time.unscaledTime+3.45f;
                while(Time.unscaledTime<deadline){
                    yield return new WaitForEndOfFrame();
                    noBubble &= !GameObject.Find("Kurisu aside");
                    float remaining=c.Pinch.StrengthFor(side);
                    if(c.Pinch.CapturedSide==0 && remaining>.025f && remaining<pull*.92f)spring=true;
                    if(c.Reactions.Kind==ChibiReactionKind.Flustered && c.Reactions.Strength>.60f){
                        bool flustered=HasSocialFace(c,ChibiReactionKind.Flustered) &&
                            EmoteWeight(skins,"Petite mouth",ChibiReactionKind.Flustered)>40f &&
                            EmoteWeight(skins,"Gaze ",ChibiReactionKind.Flustered)>40f;
                        reply |=flustered;noMark &=!ExpressionMarkVisible(c);
                        speechPeak=Mathf.Max(speechPeak,c.Reactions.Mouth);
                        if(flustered && !lookedAway){
                            float eye=TrackingField(c,"eyeYaw");
                            if(blush.Weight>.38f && eye*Mathf.Sign(motion.x)<-8f){
                                lookedAway=true;photoYaw=eye;
                                leftBrow=InnerBrowFrown(c,skins.First(s=>s.name.StartsWith("Gaze L")));
                                rightBrow=InnerBrowFrown(c,skins.First(s=>s.name.StartsWith("Gaze R")));
                                lip=LipStroke(skins,ChibiReactionKind.Flustered);
                                var tint=FaceWarmth(c);
                                var complexion=skins.SelectMany(s=>s.sharedMaterials).First(m=>m && m.name.StartsWith("Complexion"));
                                var atlas=complexion.mainTexture as Texture2D;
                                if(atlas && atlas.isReadable){
                                    leftInk=CheekStrokeContrast(atlas,.392f);rightInk=CheekStrokeContrast(atlas,.608f);
                                }
                                localBlush=tint.Count==3 && neutralReply.Count==3 && blush.Weight>.10f && blush.Weight<.68f &&
                                    leftInk>.012f && rightInk>.012f && Mathf.Abs((float)tint[2]-(float)neutralReply[2])<.012f;
                                if(side==1)SocialPhoto(c,"reply");
                            }
                        }
                        if(flustered && lookedAway && !peek){
                            float eye=TrackingField(c,"eyeYaw"),headYaw=TrackingField(c,"yaw");
                            if(eye*Mathf.Sign(motion.x)>6f && headYaw*Mathf.Sign(motion.x)<-3f){
                                peek=true;peekEye=eye;peekHead=headYaw;if(side==1)SocialPhoto(c,"peek");
                            }
                        }
                    }
                }
                bool reset=c.Pinch.CapturedSide==0 && c.Pinch.StrengthFor(side)<.01f && !c.Reactions.Active;
                bool pass=held && spring && reply && noMark && lookedAway && peek && reset && noBubble && speechPeak<.01f && localBlush && leftBrow>.35f && rightBrow>.35f && lip>.0001f;
                report[side==1?"pinchLeft":"pinchRight"]=new JObject{{"held",held},{"grip",pull},{"lid",lid},{"freeLid",otherLid},
                    {"huffyMouth",huffy},{"elastic",spring},{"replyFlustered",reply},{"noAngerMark",noMark},
                    {"leftFrownPx",leftBrow},{"rightFrownPx",rightBrow},{"activeLipDisplacement",lip},
                    {"cheekStrokes",new JArray(leftInk,rightInk)},{"localBlush",localBlush},
                    {"lookedAway",lookedAway},{"noBubble",noBubble},{"speechPeak",speechPeak},{"replyEyeYaw",photoYaw},
                    {"peek",peek},{"peekEyeYaw",peekEye},{"peekHeadYaw",peekHead},
                    {"settled",reset},{"pass",pass}};ok &=pass;
            }
            var neutralComplexion=FaceWarmth(c);
            var forehead=c.Eyes+Vector2.up*(c.Height*.115f);
            DetailPhase(forehead,Vector2.right*c.Height*.029f,true);
            yield return new WaitForSecondsRealtime(.91f);yield return new WaitForEndOfFrame();
            float patTint=blush.Weight,patLip=EmoteWeight(skins,"Petite mouth",ChibiReactionKind.Unimpressed);
            var touchedComplexion=FaceWarmth(c);
            bool subtle=touchedComplexion.Count==3 && neutralComplexion.Count==3 &&
                Enumerable.Range(0,2).All(i=>(float)touchedComplexion[i]-(float)neutralComplexion[i]>=2.9f/255f &&
                                             (float)touchedComplexion[i]-(float)neutralComplexion[i]<=16f/255f) &&
                Mathf.Abs((float)touchedComplexion[2]-(float)neutralComplexion[2])<.012f;
            bool patted=PatOccurred(c) && HasSocialFace(c,ChibiReactionKind.Unimpressed) && patLip>15f &&
                subtle && c.Pinch.CapturedSide==0 && !ExpressionMarkVisible(c);
            SocialPhoto(c,"headpat");
            DetailPhase(forehead,Vector2.zero,false);
            yield return new WaitForSecondsRealtime(1.25f);
            bool patOff=c.PresentedFace==ChibiReactionKind.None && blush.Weight<.015f;
            report["headpat"]=new JObject{{"active",patted},{"tint",patTint},{"subtleLocalColor",subtle},{"unimpressedMouth",patLip},{"settled",patOff}};ok &=patted && patOff;

            var corners=new JArray();report["stationaryHairPress"]=corners;
            foreach(int angle in new[]{0,-28,28,-45,45}){
                c.Turntable.SetYaw(angle);
                yield return new WaitForSecondsRealtime(.45f);
                Vector2 target=c.Eyes+new Vector2(Mathf.Sign(angle)*.045f,angle==0?.16f:.085f)*c.Height;
                DetailPhase(target,Vector2.zero,true);
                yield return new WaitForSecondsRealtime(.85f);
                yield return new WaitForEndOfFrame();
                while(Time.unscaledTime-TrackingField(c,"blinkAt")<.32f)yield return new WaitForEndOfFrame();
                var row=new JObject{{"angle",angle},{"pat",PatOccurred(c) && HasSocialFace(c,ChibiReactionKind.Unimpressed)}};
                foreach(string eye in new[]{"Gaze L","Gaze R"}){
                    using(var sample=new EyePicture(c,skins.First(r=>r.name.StartsWith(eye)))){
                        var coverage=sample.PatCoverage("hold-"+angle+"-"+eye);
                        row[eye]=coverage;
                        ok &= (int)coverage["paintPx"]>40 && (int)coverage["coveredByFacePx"]<=1;
                    }
                }
                corners.Add(row);ok &=(bool)row["pat"];
                DetailPhase(target,Vector2.zero,false);yield return new WaitForSecondsRealtime(1.1f);
                row["released"]=c.PresentedFace==ChibiReactionKind.None && blush.Weight<.015f;
                ok &=(bool)row["released"];
            }
            c.Turntable.SetYaw(0);
            yield return new WaitForSecondsRealtime(.5f);

            float last=-10f;var pokes=new JArray();report["pokes"]=pokes;
            var complexionMaterial=skins.SelectMany(s=>s.sharedMaterials).First(m=>m && m.name.StartsWith("Complexion"));
            var leftEye=new PinchLidSample(c,"Gaze L",AmadeusCompanion.PinchWinkLeft);
            var rightEye=new PinchLidSample(c,"Gaze R",AmadeusCompanion.PinchWinkRight);
            try{
                for(int i=0;i<3;i++){
                    int side=i==1 ? 1 : -1;
                    var cheek=c.CheekPoint(side);
                    float toward=Mathf.Sign(cheek.x-c.Eyes.x),before=TrackingField(c,"pokeAt");
                    yield return SocialClick(cheek);
                    float stamp=TrackingField(c,"pokeAt"),interval=stamp-last;last=stamp;
                    var chosen=side==1 ? leftEye : rightEye;var free=side==1 ? rightEye : leftEye;
                    float end=stamp+.62f;bool wink=false,reopened=false,neutral=true,glance=false,captured=false;
                    var kind=ChibiReactionKind.None;
                    float shade=0f,strength=0f;
                    for(bool first=true;first || Time.unscaledTime<end;first=false){
                        if(!first)yield return new WaitForEndOfFrame();
                        float age=Time.unscaledTime-stamp;
                        if(c.PresentedFace!=ChibiReactionKind.None)kind=c.PresentedFace;
                        shade=Mathf.Max(shade,blush.ShadowWeight);
                        strength=Mathf.Max(strength,c.PresentedStrength);
                        if(i==2){
                            if(!captured && HasSocialFace(c,ChibiReactionKind.Glower) && c.PresentedStrength>.60f &&
                               EmoteWeight(skins,"Petite mouth",ChibiReactionKind.Glower)>40f && shade>.1f){
                                SocialPhoto(c,"repeat");captured=true;
                            }
                            continue;
                        }
                        neutral &=complexionMaterial.mainTexture==blush.Original && blush.ShadowWeight<.01f &&
                            EmoteWeight(skins,"Gaze ",ChibiReactionKind.SideEye)<.1f;
                        float weight=c.Vrm.Runtime.Expression.GetWeight(side==1 ? ExpressionKey.BlinkLeft : ExpressionKey.BlinkRight);
                        if(!wink && weight>.95f && chosen.Read(false)>.95f && OpenLid(free.Read(false))){
                            wink=true;if(i==0)SocialPhoto(c,"poke");
                        }
                        if(age>=.10f && age<.30f){
                            float yaw=toward*TrackingField(c,"eyeYaw");
                            glance |=yaw>1f && yaw<7f && Mathf.Abs(TrackingField(c,"eyePitch"))<3.5f;
                        }
                        if(wink && !reopened && age>.36f && OpenLid(chosen.Read(false)) && OpenLid(free.Read(false))){
                            reopened=true;if(i==0)SocialPhoto(c,"poke-open");
                        }
                    }
                    bool light=wink && reopened && neutral && glance && kind==ChibiReactionKind.None;
                    bool pass=stamp>before && (i==2 ? captured : light) && !SocialChatOpen(c) &&
                        (i==0 || interval>.40f && interval<1.5f);
                    pokes.Add(new JObject{{"face",kind.ToString()},{"side",side},{"wink",wink},{"reopened",reopened},
                        {"normalSkin",neutral},{"gentleGaze",glance},{"maxShadow",shade},{"interval",interval},
                        {"strength",strength},{"pass",pass}});
                    ok &=pass;
                }
            }finally{leftEye.Dispose();rightEye.Dispose();}
            DetailPhase(far,Vector2.zero,false);yield return new WaitForSecondsRealtime(4f);
            bool isolated=true;
            foreach(int zone in new[]{1,-1,2}){
                float old=TrackingField(c,"faceTapAt");
                var p=FaceMeshPoint(c,zone);yield return SocialClick(p);
                bool fired=TrackingField(c,"faceTapAt")>old;
                float end=Time.unscaledTime+.70f;
                bool selectedSocial=false;
                do{yield return new WaitForEndOfFrame();selectedSocial |=c.PresentedFace!=ChibiReactionKind.None;}while(Time.unscaledTime<end);
                isolated &=fired && !selectedSocial && !SocialChatOpen(c) && c.Pinch.CapturedSide==0;
            }
            report["eyeAndMouthDistinct"]=isolated;ok &=isolated;
            // A real double-click at the end preserves the usual chat shortcut.
            var point=c.CheekPoint(1);
            yield return SocialClick(point);yield return new WaitForSecondsRealtime(.08f);
            yield return SocialClick(c.CheekPoint(1));
            bool chat=SocialChatOpen(c);report["doubleClickChat"]=chat;ok &=chat;
        }
        detailDrive=detailHeld=detailPrevious=false;report["passed"]=ok;
        File.WriteAllText(Path.Combine(Output,"social-check.json"),report.ToString());
        Application.Quit();
    }
}
