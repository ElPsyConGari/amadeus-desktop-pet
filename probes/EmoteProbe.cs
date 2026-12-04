using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    internal static bool DriveMaidLook;
    static bool nearMaidFace;
    internal static Vector2 MaidLookPoint(AmadeusCompanion c){
        return nearMaidFace ? c.Eyes+Vector2.left*Mathf.Min(26f,c.Height*.07f) : new Vector2(-2000f,-2000f);
    }
    static float EmoteWeight(SkinnedMeshRenderer[] skins,string part,ChibiReactionKind kind)
    {
        var skin=skins.FirstOrDefault(r=>r.name.StartsWith(part));
        if(!skin)return -1f;
        for(int i=0;i<skin.sharedMesh.blendShapeCount;i++)
            if(skin.sharedMesh.GetBlendShapeName(i)=="Expression "+kind)return skin.GetBlendShapeWeight(i);
        return -1f;
    }

    static bool CheckMaidAttention(JObject row){
        var visits=new ChibiReactions.MaidAttention();
        visits.OutfitChanged(0f,false); // Restoring a saved outfit does not count as dressing up.
        var none=ChibiReactionKind.None;
        bool noInitial=visits.TryStart(.1f,true,false)==none;
        bool waits=visits.TryStart(1f,true,true)==none && visits.TryStart(2.9f,true,true)==none;
        bool yields=visits.TryStart(3.25f,false,true)==none && visits.TryStart(4f,true,true)==none;
        bool responds=visits.TryStart(6.3f,true,true)==ChibiReactionKind.Shy;
        bool once=visits.TryStart(35f,true,true)==none;
        visits.TryStart(35.1f,true,false);
        bool second=visits.TryStart(36f,true,true)==none && visits.TryStart(38.3f,true,true)==ChibiReactionKind.Shy;
        visits.TryStart(39f,true,false);
        bool cooldown=visits.TryStart(40f,true,true)==none && visits.TryStart(43f,true,true)==none;
        visits.OutfitChanged(44f,true);
        bool deferred=visits.TryStart(44f,false,true)==none && visits.TryStart(44.1f,true,true)==ChibiReactionKind.MaidFlustered;
        visits.OutfitChanged(45f,true);
        bool expired=visits.TryStart(45.5f,false,false)==none && visits.TryStart(47f,true,false)==none;
        row["restoredQuiet"]=noInitial;row["waitsForAttention"]=waits;row["busyResetsDwell"]=yields;
        row["noticed"]=responds;row["onePerVisit"]=once;row["newVisit"]=second;row["cooldown"]=cooldown;
        row["waitsForDropRelease"]=deferred;row["busyDropExpires"]=expired;
        return noInitial && waits && yields && responds && once && second && cooldown && deferred && expired;
    }

    static bool ExpressionMarkVisible(AmadeusCompanion c){
        var mark=c.Actor.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r=>r.name=="Kurisu expression mark");
        return mark && mark.enabled && mark.gameObject.activeInHierarchy;
    }
    static float LipStroke(SkinnedMeshRenderer[] skins,ChibiReactionKind kind){
        var mouth=skins.First(s=>s.name.StartsWith("Petite mouth"));
        var mesh=mouth.sharedMesh;
        int shape=0;
        while(shape<mesh.blendShapeCount && mesh.GetBlendShapeName(shape)!="Expression "+kind)shape++;
        if(shape==mesh.blendShapeCount)return 0;
        var delta=new Vector3[mesh.vertexCount];
        mesh.GetBlendShapeFrameVertices(shape,0,delta,null,null);
        float extent=0f;
        foreach(var vertex in delta)extent=Mathf.Max(extent,vertex.magnitude);
        return extent*mouth.GetBlendShapeWeight(shape)*.01f;
    }
    static bool OtherShapesClear(SkinnedMeshRenderer[] skins,ChibiReactionKind kind){
        foreach(var skin in skins){
            var mesh=skin.sharedMesh;
            if(!mesh)continue;
            for(int i=0;i<mesh.blendShapeCount;i++){
                string name=mesh.GetBlendShapeName(i);
                if(name.StartsWith("Expression ") && name!="Expression "+kind && skin.GetBlendShapeWeight(i)>.2f)return false;
            }
        }
        return true;
    }
    static void CaptureExpression(AmadeusCompanion c,ChibiReactionKind kind){
        // The framing follows the eyes; it includes the head-side punctuation, the
        // chin, and the hand raised for Think/Puzzled. Use the real composited frame.
        float h=c.Height;
        var center=c.Eyes+Vector2.up*(.085f*h);
        CaptureClothingTray(center,"reference-expression-"+kind+".png",
            Mathf.RoundToInt(h*.77f),Mathf.RoundToInt(h*.73f));
    }
    static readonly ChibiReactionKind[] ExtraFaces={
        ChibiReactionKind.Huffy,ChibiReactionKind.Glower,ChibiReactionKind.SideEye,ChibiReactionKind.Unimpressed};
    static IEnumerator CheckExtraFaces(AmadeusCompanion c,Xamin.CircleSelector ring,JObject report){
        var r=c.Reactions;var blush=c.GetComponent<ChibiPatBlush>();
        var skins=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>();
        var complexion=skins.SelectMany(s=>s.sharedMaterials).First(m=>m && m.name.StartsWith("Complexion"));
        var others=new JObject();report["extraOutfits"]=others;
        bool all=true;
        foreach(int outfit in new[]{0,1,12}){
            yield return ClothingDrop(c,ring,outfit,true,new JObject(),"drag");
            string name=c.Wardrobe.WearsMaid?"maid":c.Wardrobe.WearsKhaki?"khaki":"lab";
            var rows=new JObject();
            if(outfit!=0)others[name]=rows;
            for(int i=0;i<ExtraFaces.Length;i++){
                var kind=ExtraFaces[i];var row=new JObject();
                yield return ClothingDrop(c,ring,15+i,true,row,"click");
                yield return new WaitForSecondsRealtime(.95f);
                yield return new WaitForEndOfFrame();
                float until=Time.unscaledTime+.30f;
                while(TrackingField(c,"blinkWeight")>.15f && Time.unscaledTime<until)yield return new WaitForEndOfFrame();
                bool exclusive=OtherShapesClear(skins,kind), mark=ExpressionMarkVisible(c);
                float lip=EmoteWeight(skins,"Petite mouth",kind),stroke=LipStroke(skins,kind);
                float brow=EmoteWeight(skins,"Gaze ",kind),yaw=TrackingField(c,"eyeYaw");
                float shadow=blush.ShadowWeight;
                bool shaded=kind==ChibiReactionKind.Glower || kind==ChibiReactionKind.SideEye;
                var atlas=complexion.mainTexture as Texture2D;
                bool tinted=atlas && atlas!=blush.Original;
                float contrast=shaded && tinted && atlas.isReadable ?
                    atlas.GetPixelBilinear(.50f,.11f).r-atlas.GetPixelBilinear(.43f,.38f).r : 0f;
                bool selected=r.Kind==kind && row["error"]==null &&
                    name==(outfit==0?"lab":outfit==1?"khaki":"maid");
                bool pass=selected && exclusive && brow>80f && lip>80f && stroke>.0001f &&
                    mark==(kind==ChibiReactionKind.Huffy) && (shaded ? shadow>.8f && tinted && contrast>.06f : shadow<.02f);
                if(kind==ChibiReactionKind.Glower)pass &=Mathf.Abs(yaw)<3f;
                if(kind==ChibiReactionKind.SideEye)pass &=yaw>6f;
                if(kind==ChibiReactionKind.Huffy){
                    float cheeks=EmoteWeight(skins,"Face ·",kind);
                    row["cheekWeight"]=cheeks;pass &=cheeks>80f;
                }
                if(outfit!=0){rows[kind.ToString()]=pass;all &=pass;continue;}
                row["actual"]=r.Kind.ToString();row["outfit"]=name;row["selection"]=selected;
                row["lipWeight"]=lip;row["activeLipDisplacement"]=stroke;row["brow"]=brow;
                row["exclusive"]=exclusive;row["mark"]=mark;row["shadow"]=shadow;row["tintedMaterial"]=tinted;
                row["skinRedContrast"]=contrast;row["eyeYaw"]=yaw;
                CaptureExpression(c,kind);
                bool faded=false;float deadline=Time.unscaledTime+4.4f;
                while(r.Active && Time.unscaledTime<deadline){
                    if(r.Strength>.05f && r.Strength<.85f)faded=true;
                    yield return new WaitForEndOfFrame();
                }
                yield return new WaitForEndOfFrame();
                bool restored=!r.Active && OtherShapesClear(skins,ChibiReactionKind.None) &&
                    !ExpressionMarkVisible(c) && blush.ShadowWeight<.005f && complexion.mainTexture==blush.Original;
                pass &=faded && restored;row["faded"]=faded;row["restored"]=restored;row["pass"]=pass;
                ((JObject)report["expressions"])[kind.ToString()]=row;all &=pass;
            }
        }
        report["extraPassed"]=all;
    }
    static IEnumerator CheckMaidChange(AmadeusCompanion c,JObject row,SkinnedMeshRenderer[] skins,
                                       ChibiPatBlush blush,Material skin){
        Directory.CreateDirectory(Path.Combine(Output,"maid"));
        var r=c.Reactions;
        const ChibiReactionKind face=ChibiReactionKind.Tsundere;
        bool glared=false,turned=false,peeked=false,silent=true,clearOnTurn=true,clearOnPeek=true;
        float glareMarkWidth=0f;
        float maxTint=0f,turnEye=0f,peekEye=0f,peekHead=0f;
        var actor=c.Actor;
        var hips=actor.GetBoneTransform(HumanBodyBones.Hips);var neck=actor.GetBoneTransform(HumanBodyBones.Neck);
        var left=actor.GetBoneTransform(HumanBodyBones.LeftHand);var right=actor.GetBoneTransform(HumanBodyBones.RightHand);
        float shoulderWidth=Vector3.Distance(actor.GetBoneTransform(HumanBodyBones.LeftUpperArm).position,
                                             actor.GetBoneTransform(HumanBodyBones.RightUpperArm).position);
        float handSpreadAtWaist=10f,waistDistance=10f;
        float until=Time.unscaledTime+3.95f;
        while(Time.unscaledTime<until){
            yield return new WaitForEndOfFrame();
            silent &= !GameObject.Find("Kurisu aside");
            if(r.Kind!=ChibiReactionKind.MaidFlustered)continue;
            bool marked=ExpressionMarkVisible(c);
            if(turned)clearOnTurn &= !marked;
            if(peeked)clearOnPeek &= !marked;
            maxTint=Mathf.Max(maxTint,blush.Weight);
            float head=TrackingField(c,"yaw"),eyes=TrackingField(c,"eyeYaw");
            if(c.PresentedFace!=face || TrackingField(c,"blinkWeight")>.3f)continue;
            string frame=null;
            if(!glared && marked && Mathf.Abs(head)<3.5f && Mathf.Abs(eyes)<4.5f && r.LidLeft>.12f &&
               EmoteWeight(skins,"Gaze ",face)>78f && LipStroke(skins,face)>.0001f){
                var mark=GameObject.Find("Kurisu expression mark");
                var corners=mark.GetComponent<MeshFilter>().sharedMesh.vertices;
                var a=(Vector2)c.View.WorldToScreenPoint(mark.transform.TransformPoint(corners[0]));
                var b=(Vector2)c.View.WorldToScreenPoint(mark.transform.TransformPoint(corners[1]));
                float width=Vector2.Distance(a,b)/Mathf.Max(1f,Vector2.Distance(c.CheekPoint(1),c.CheekPoint(-1)));
                if(width>=.25f){glareMarkWidth=width;glared=true;frame="glare";}
            }else if(glared && !turned && Mathf.Abs(head)>7f && Mathf.Abs(eyes)>10f &&
                     eyes*head>0f && blush.Weight>.32f && skin.mainTexture!=blush.Original){
                turned=true;clearOnTurn &= !marked;turnEye=eyes;frame="away";
                var waist=Vector3.Lerp(hips.position,neck.position,.28f);
                handSpreadAtWaist=Vector3.Distance(left.position,right.position)/shoulderWidth;
                waistDistance=Mathf.Max(Vector3.Distance(waist,left.position),Vector3.Distance(waist,right.position))/shoulderWidth;
            }else if(turned && !peeked && Mathf.Abs(eyes)>3.3f && Mathf.Abs(head)>3f && eyes*turnEye<0f && eyes*head<0f){
                peeked=true;clearOnPeek &= !marked;peekEye=eyes;peekHead=head;frame="peek";
            }
            if(frame!=null){
                float h=c.Height;
                CaptureClothingTray(c.Eyes-Vector2.up*(.12f*h),"maid/dress-change-"+frame+".png",
                                   Mathf.RoundToInt(h*.81f),Mathf.RoundToInt(h*1.22f));
            }
        }
        bool restored=!r.Active && blush.Weight<.015f && skin.mainTexture==blush.Original && OtherShapesClear(skins,ChibiReactionKind.None);
        row["glared"]=glared;row["turned"]=turned;row["peeked"]=peeked;row["turnEyeYaw"]=turnEye;
        row["peekEyeYaw"]=peekEye;row["peekHeadYaw"]=peekHead;row["maxCheekTint"]=maxTint;
        row["silent"]=silent;row["glareMarkInCheekSpans"]=glareMarkWidth;
        row["clearOnTurn"]=clearOnTurn;row["clearOnPeek"]=clearOnPeek;row["restored"]=restored;
        row["handSpreadInShoulders"]=handSpreadAtWaist;row["handsToWaistInShoulders"]=waistDistance;
        row["passed"]=glared && turned && peeked && silent && clearOnTurn && clearOnPeek && maxTint>.12f && maxTint<=.55f &&
                      handSpreadAtWaist<1.22f && waistDistance<1.05f && restored;
    }
    static IEnumerator CheckShy(AmadeusCompanion c,Xamin.CircleSelector ring,JObject report){
        var r=c.Reactions;
        var blush=c.GetComponent<ChibiPatBlush>();
        var skins=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>();
        var skin=skins.SelectMany(s=>s.sharedMaterials).First(m=>m && m.name.StartsWith("Complexion"));
        var shy=new JObject();report["Shy"]=shy;
        var visits=new JObject();shy["maidAttention"]=visits;
        bool all=CheckMaidAttention(visits);
        nearMaidFace=false;
        foreach(int outfit in new[]{0,1,12}){
            string key=outfit==0?"lab":outfit==1?"khaki":"maid";
            var row=new JObject();shy[key]=row;
            yield return ClothingDrop(c,ring,outfit,true,new JObject(),"drag");
            row["outfit"]=c.Wardrobe.WearsMaid?"maid":c.Wardrobe.WearsKhaki?"khaki":"lab";
            if(outfit==12){
                var change=new JObject();shy["dressChange"]=change;
                yield return CheckMaidChange(c,change,skins,blush,skin);
                row["dressChangeReaction"]=(bool)change["passed"];
                yield return ClothingDrop(c,ring,outfit,true,new JObject(),"drag");
                yield return new WaitForSecondsRealtime(.45f);
                change["sameOutfitQuiet"]=!r.Active;
                all &=(bool)change["passed"] && (bool)change["sameOutfitQuiet"];
            }else all &=r.Kind!=ChibiReactionKind.Shy && r.Kind!=ChibiReactionKind.MaidFlustered;

            yield return ClothingDrop(c,ring,13,true,row,"click");
            yield return new WaitForSecondsRealtime(.95f);yield return new WaitForEndOfFrame();
            bool started=r.Kind==ChibiReactionKind.Shy;
            float lip=EmoteWeight(skins,"Petite mouth",r.Kind),brow=EmoteWeight(skins,"Gaze ",r.Kind);
            float tint=blush.Weight;bool tinted=skin.mainTexture!=blush.Original;
            yield return new WaitForSecondsRealtime(3.30f);yield return new WaitForEndOfFrame();
            bool restored=!r.Active && blush.Weight<.015f && skin.mainTexture==blush.Original && OtherShapesClear(skins,ChibiReactionKind.None);
            bool pass=started && (string)row["outfit"]==key && !GameObject.Find("Kurisu aside") && restored &&
                      lip>80 && brow>80 && tinted && tint>.01f && tint<=.55f;
            row["started"]=started;row["silent"]=!GameObject.Find("Kurisu aside");row["lip"]=lip;row["brow"]=brow;
            row["cheekTint"]=tint;row["tintedMaterial"]=tinted;row["restored"]=restored;row["pass"]=pass;all &=pass;
        }
        nearMaidFace=true;
        float deadline=Time.unscaledTime+26f;
        while(!r.Active && Time.unscaledTime<deadline)yield return new WaitForEndOfFrame();
        yield return new WaitForSecondsRealtime(.95f);yield return new WaitForEndOfFrame();
        bool noticed=r.Kind==ChibiReactionKind.Shy && blush.Weight>.01f && blush.Weight<=.55f;
        nearMaidFace=false;
        yield return new WaitForSecondsRealtime(3.30f);yield return new WaitForEndOfFrame();
        bool neutral=!r.Active && blush.Weight<.015f && skin.mainTexture==blush.Original;
        visits["pointerReaction"]=noticed;visits["skinRestored"]=neutral;
        shy["passed"]=all && noticed && neutral;
    }
    static IEnumerator CheckEmotes(AmadeusCompanion c){
        yield return new WaitForSecondsRealtime(2f);
        var report=new JObject();
        var host=UnityEngine.Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(h=>h.enabled && h.radialMenuObject && h.radialMenuObject.activeInHierarchy);
        bool ok=c.Wardrobe && host && c.Reactions!=null;
        if(ok){
            DriveMaidLook=true;nearMaidFace=false;
            var ring=host.radialMenuObject.GetComponent<Xamin.CircleSelector>();
            var r=c.Reactions;var blush=c.GetComponent<ChibiPatBlush>();
            yield return ClothingDrop(c,ring,12,true,new JObject(),"drag");
            yield return new WaitForSecondsRealtime(3.9f);
            var skins=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>();
            var kinds=new[]{ChibiReactionKind.None,ChibiReactionKind.Smile,ChibiReactionKind.Tsundere,ChibiReactionKind.Shy,
                ChibiReactionKind.Surprised,ChibiReactionKind.Puzzled,ChibiReactionKind.Cute,ChibiReactionKind.Think};
            var ids=new[]{5,6,7,13,8,14,9,4};var faces=new JObject();report["expressions"]=faces;
            for(int i=0;i<kinds.Length;i++){
                var kind=kinds[i];var sample=new JObject();faces[kind.ToString()]=sample;
                yield return ClothingDrop(c,ring,ids[i],true,sample,"click");
                yield return new WaitForSecondsRealtime(1.0f);yield return new WaitForEndOfFrame();
                float until=Time.unscaledTime+.28f;
                while(kind!=ChibiReactionKind.Cute && TrackingField(c,"blinkWeight")>.15f && Time.unscaledTime<until)
                    yield return new WaitForEndOfFrame();
                float lip=EmoteWeight(skins,"Petite mouth",kind),stroke=LipStroke(skins,kind);
                bool mark=ExpressionMarkVisible(c);
                bool exclusive=OtherShapesClear(skins,kind);
                bool sculpted=kind==ChibiReactionKind.None || kind==ChibiReactionKind.Think || lip>80 && stroke>.0001f;
                bool pass=r.Kind==kind && exclusive && sculpted && sample["error"]==null &&
                    mark==(kind==ChibiReactionKind.Tsundere || kind==ChibiReactionKind.Surprised || kind==ChibiReactionKind.Puzzled);
                if(kind==ChibiReactionKind.Shy)pass &=blush.Weight>.01f && blush.Weight<=.55f;
                if(kind==ChibiReactionKind.Cute)pass &=r.LidLeft>.9f && r.LidRight<.1f;
                if(kind==ChibiReactionKind.Think)pass &=Mathf.Abs(r.EyeYaw)>5f;
                sample["actual"]=r.Kind.ToString();sample["lipWeight"]=lip;sample["activeLipDisplacement"]=stroke;
                sample["mark"]=mark;sample["exclusive"]=exclusive;sample["blush"]=blush.Weight;sample["pass"]=pass;
                CaptureExpression(c,kind);ok &=pass;
            }
            yield return CheckExtraFaces(c,ring,report);ok &=(bool)report["extraPassed"];
            var active=new JObject();
            yield return ClothingDrop(c,ring,7,true,active,"click");
            yield return new WaitForSecondsRealtime(.6f);
            bool wasActive=r.Kind==ChibiReactionKind.Tsundere;
            var reset=new JObject();
            yield return ClothingDrop(c,ring,5,true,reset,"click");
            yield return new WaitForEndOfFrame();
            bool cleared=wasActive && reset["error"]==null && !r.Active && OtherShapesClear(skins,ChibiReactionKind.None) && !ExpressionMarkVisible(c);
            report["neutralClears"]=cleared;ok &=cleared;
            yield return CheckBorrowedGestures(c,ring,report);
            ok &= (bool?)report["borrowedGestures"]["passed"]==true;
            yield return CheckShy(c,ring,report);
            ok &= (bool?)report["Shy"]["passed"]==true;
            DriveMaidLook=false;nearMaidFace=false;
        }else report["error"]="actor or native ring missing";
        report["passed"]=ok;
        File.WriteAllText(Path.Combine(Output,"emotes-check.json"),report.ToString());
        Application.Quit();
    }
}
