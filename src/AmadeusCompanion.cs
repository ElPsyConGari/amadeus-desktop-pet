using System.Collections;
using System.Linq;
using Kirurobo;
using LLMUnitySamples;
using UniVRM10;
using UnityEngine;
using UnityEngine.EventSystems;

public sealed partial class AmadeusCompanion : MonoBehaviour
{
    public const string ModelName="Amadeus | Makise Kurisu";
    public const string ChibiModelName="Amadeus | Chibi Kurisu";
    const string CasualModelName="Amadeus | Chibi Kurisu | Casual jacket";
    internal static bool IsChibi(string model){return model==ChibiModelName || model==CasualModelName;}
    internal static AmadeusCompanion Current;
    internal Animator Actor;
    internal Vrm10Instance Vrm;
    internal Camera View;
    internal ChibiCheekPinch Pinch;
    internal ChibiFaceEmotes FaceEmotes;
    ChibiExpressionMark expressionMark;
    internal ChibiLimbControl Limbs;
    internal ChibiWardrobe Wardrobe;
    internal ChibiCatEars Ears;
    bool earPressed;
    internal ChibiTurntable Turntable;
    internal ChibiRotationMenu RotationMenu;
    internal ChibiUtilitiesMenu UtilitiesMenu;
    internal ChibiReactions Reactions;
    internal ChibiReactionKind PresentedFace {get;private set;}
    internal float PresentedStrength {get;private set;}
    internal ChibiEdgePeek Edge;
    ChibiRestPose restPose;
    internal bool ReclinedOnEdge {get{return restPose && restPose.ReclinedOnEdge;}}
    internal bool NarrowWindowSeat {get{return restPose && restPose.NarrowWindowSeat;}}
    bool MenuOwnsPointer {get{return (Wardrobe && Wardrobe.OwnsPointer) || (RotationMenu && RotationMenu.OwnsPointer) ||
        (UtilitiesMenu && UtilitiesMenu.OwnsPointer);}}
    internal bool WindowSeatGesture {get{return held || chatOpening || (Edge!=null && Edge.Side!=0) ||
        MenuOwnsPointer || Time.unscaledTime-faceTapAt<.66f || Time.unscaledTime-patReleasedAt<.65f;}}
    internal bool WindowSeatMenu {get{return MenuActions.IsMovementBlocked() || ChatVisible();}}
    internal float SeatFootroom {get{return restPose ? restPose.RoomForFeet : -1f;}}
    internal Vector3 RestOffset {get{return restPose ? restPose.AnimatorOffset : Vector3.zero;}}
    internal Vector3 RestSkinOffset {get{return restPose ? restPose.SkinOffset : Vector3.zero;}}
    internal Vector3 AnimatorPoint(Vector3 p){return restPose ? restPose.AnimatorPoint(p) : p;}
    internal Vector3 FromAnimatorPoint(Vector3 p){return restPose ? restPose.FromAnimatorPoint(p) : p;}
    internal Vector3 AnimatorVector(Vector3 v){return restPose ? restPose.AnimatorVector(v) : v;}
    internal Vector3 SkinPoint(Vector3 p){return restPose ? restPose.SkinPoint(p) : p;}
    internal Vector3 FromSkinPoint(Vector3 p){return restPose ? restPose.FromSkinPoint(p) : p;}
    internal Vector3 SkinVector(Vector3 v){return restPose ? restPose.SkinVector(v) : v;}
    internal Vector3 FromSkinVector(Vector3 v){return restPose ? restPose.FromSkinVector(v) : v;}
    internal static readonly ExpressionKey PinchWinkLeft=ExpressionKey.CreateCustom("pinchwinkleft");
    internal static readonly ExpressionKey PinchWinkRight=ExpressionKey.CreateCustom("pinchwinkright");
    static readonly ExpressionKey ClosedMouth=ExpressionKey.CreateCustom("closedMouth");
    bool hasLeftWink,hasRightWink;
    float leftWinkCorrection,rightWinkCorrection;
    Transform head,neck,hips,feetL,feetR,origin,skinHead;
    Vector3 eyeAnchor,eyeSeparation,cheekLeftAnchor,cheekRightAnchor;
    bool hasCheekAnchors;
    Vector3 mouthAnchor,faceUp;
    bool hasMouthAnchor;
    int pressedFaceTap;
    Light portraitLight;
    ChibiPatBlush patBlush;
    SkinnedMeshRenderer hands;
    int thumbShape=-1;
    Quaternion animated,lastWrite;
    bool modified,held,chatOpening,wasPat,chibi,quietFace;
    bool focusChatVisible;
    float nextFocusChatCheck;
    float yaw,pitch,eyeYaw,eyePitch,headPressedAt,lastTap=-20,smileUntil=-2,patUntil=-2,nextBlink,blinkAt=-2;
    Vector2 start,previous;
    float traveled,smileWeight,blinkWeight,patStrength;
    float boundAt,patReleasedAt=-5f;
    Vector2 lastTapPoint;
    Vector2 pinchAim;
    float pinchFaceWeight,interactionMouth;
    bool hasLipPress;
    float lipPress;
    int faceTapZone;
    float faceTapAt=-10f,biteReach;
    Vector2 faceTapPoint;
    int pressedCheek,lastTapCheek,pokeSide;
    int cheekPokes;
    bool wasCarried;
    float pickupAt=-10f,smileAt=-10f;
    float wokeAt=-10f,peekAt=-10f;
    int peekSide;
    bool pulledCheek;
    float cheekDepth;
    float pokeAt=-10f,pokeAvoidSign,blinkLeftWeight,blinkRightWeight;
    float squeezeLeft,squeezeRight,leftLidTravel,rightLidTravel;
    public static void BlendNativeFace(Vrm10RuntimeExpression expression,ExpressionKey key,float amount,Vrm10Instance model) {
        var c=Current;
        if(c && c.Vrm==model) {
            bool ownsLids=c.quietFace || c.leftLidTravel+c.rightLidTravel>0f;
            if(key.Equals(ExpressionKey.Blink))amount=ownsLids ? c.blinkWeight : Mathf.Max(amount,c.blinkWeight);
            if(key.Equals(ExpressionKey.Happy))amount=c.quietFace ? c.smileWeight : Mathf.Max(amount,c.smileWeight);
            if(ownsLids && key.Equals(ExpressionKey.BlinkLeft))amount=c.blinkLeftWeight;
            if(ownsLids && key.Equals(ExpressionKey.BlinkRight))amount=c.blinkRightWeight;
            if(c.hasLeftWink && key.Equals(PinchWinkLeft))amount=c.leftWinkCorrection;
            if(c.hasRightWink && key.Equals(PinchWinkRight))amount=c.rightWinkCorrection;
            if(c.interactionMouth>0f && key.Equals(ExpressionKey.Aa))amount=Mathf.Max(amount,c.interactionMouth);
            if(c.lipPress>0f && key.Equals(ClosedMouth))amount=Mathf.Max(amount,c.lipPress);
        }
        expression.SetWeight(key,amount);
    }
    public static bool BeginNativeDrag(int button,AvatarAnimatorController owner) {
        bool down=Input.GetMouseButtonDown(button);
        var c=Current;
        return down && !(button==0 && c && owner && owner.animator==c.Actor && c.BlocksBodyDrag(Input.mousePosition));
    }
    // A taskbar sitter is a desktop overlay. Its own seat edge still occludes
    // it, but a background application must not punch a hole through the pet.
    public static int BackgroundOccluderLimit(int configured,Animator actor) {
        var c=Current;
        if(c && c.chibi && actor && c.Actor==actor && (actor.GetBool("isBigScreen") || (actor.GetBool("isTaskbarSit") && actor.GetBool("isWindowSit"))))return 0;
        return configured;
    }
    internal bool BlocksBodyDrag(Vector2 point) {return MenuOwnsPointer || earPressed || AtHead(point) || (Ears!=null && Ears.Hit(point)!=0) || (Limbs!=null && Limbs.BlocksDrag(point));}
    public static bool TryUpdate(Animator a,Camera cam,bool enabled,float headBlend,float eyeBlend) {
        if(!a || !a.isHuman || !cam) return false;
        var c=Current;
        if(!c || c.Actor!=a) {
            var v=a.GetComponentInChildren<Vrm10Instance>();
            if(!v || !v.Vrm || (v.Vrm.Meta.Name!=ModelName && !IsChibi(v.Vrm.Meta.Name))) return false;
            c=a.GetComponent<AmadeusCompanion>();
            if(!c) { c=a.gameObject.AddComponent<AmadeusCompanion>(); c.Bind(a,v,cam); }
            Current=c;
        }
        c.View=cam;c.Track(enabled,headBlend,eyeBlend);return true;
    }
    internal static int ShapeIndex(Mesh mesh,string name) {
        for(int i=0;i<mesh.blendShapeCount;i++)if(mesh.GetBlendShapeName(i)==name)return i;
        return -1;
    }
    void Bind(Animator a,Vrm10Instance v,Camera cam) {
        Current=this;Actor=a;Vrm=v;View=cam;chibi=IsChibi(v.Vrm.Meta.Name);
        head=a.GetBoneTransform(HumanBodyBones.Head);hips=a.GetBoneTransform(HumanBodyBones.Hips);
        neck=a.GetBoneTransform(HumanBodyBones.Neck);
        feetL=a.GetBoneTransform(HumanBodyBones.LeftFoot);feetR=a.GetBoneTransform(HumanBodyBones.RightFoot);
        origin=v.Runtime.LookAt.LookAtOriginTransform;
        if(chibi) {
            Wardrobe=ChibiWardrobe.Attach(this);
            Turntable=new ChibiTurntable(this);
            RotationMenu=gameObject.AddComponent<ChibiRotationMenu>();RotationMenu.Bind(this);
            UtilitiesMenu=gameObject.AddComponent<ChibiUtilitiesMenu>();
            if(Reactions!=null)Reactions.Study.Dispose();
            Reactions=new ChibiReactions(this);
            hands=a.GetComponentsInChildren<SkinnedMeshRenderer>().FirstOrDefault(r=>r.name=="Little hands");
            if(hands && hands.sharedMesh)thumbShape=ShapeIndex(hands.sharedMesh,"Gesture Thumbs Up");
            Edge=new ChibiEdgePeek(this);
            Ears=new ChibiCatEars(this);
            BindEyes(a);
            BindMouth(a);
            var keys=v.Runtime.Expression.ExpressionKeys;
            hasLeftWink=keys.Contains(PinchWinkLeft);
            hasRightWink=keys.Contains(PinchWinkRight);
            hasLipPress=keys.Contains(ClosedMouth);
            if(hasCheekAnchors) {
                Pinch=new ChibiCheekPinch(a,skinHead,cheekLeftAnchor,cheekRightAnchor,origin.up,origin.forward);
                FaceEmotes=new ChibiFaceEmotes(a,skinHead,cheekLeftAnchor,cheekRightAnchor,origin.up,origin.forward,Pinch);
                expressionMark=new ChibiExpressionMark(skinHead,cheekLeftAnchor,cheekRightAnchor,origin.up,origin.forward);
            }
            ChibiLidTransition.Bind(a);
            Limbs=new ChibiLimbControl(this);
            gameObject.AddComponent<ChibiFraming>().Bind(this);
            restPose=gameObject.AddComponent<ChibiRestPose>();restPose.Bind(this);
        }
        var lights=Object.FindObjectsByType<Light>(FindObjectsInactive.Include,FindObjectsSortMode.None);
        var directional=lights.FirstOrDefault(l=>l.type==LightType.Directional && l.GetComponents<Component>().Length==2);
        if(directional) {
            portraitLight=Object.Instantiate(directional);
            portraitLight.transform.SetParent(transform,false);
        }else{
            var lamp=new GameObject("Amadeus portrait light");lamp.transform.SetParent(transform,false);
            portraitLight=lamp.AddComponent<Light>();
        }
        portraitLight.name="Amadeus portrait light";portraitLight.gameObject.SetActive(true);portraitLight.enabled=true;
        portraitLight.color=new Color(1,.99f,.98f);portraitLight.intensity=portraitLight.type==LightType.Directional ? .76f : 1.25f;
        if(chibi){
            gameObject.AddComponent<ChibiLighting>().Bind(a,portraitLight);
            patBlush=gameObject.AddComponent<ChibiPatBlush>();patBlush.Bind(a);
        }
        boundAt=Time.unscaledTime;nextBlink=boundAt+3.5f;quietFace=chibi;
        foreach(var handle in Object.FindObjectsByType<UniWindowMoveHandle>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            if(handle.name=="WindowMoveHandle" && handle.transform.parent && handle.transform.parent.name=="DragMoveCanvas" && !handle.GetComponent<AmadeusDrag>())
                handle.gameObject.AddComponent<AmadeusDrag>();
        Debug.Log("[Amadeus] Kurisu connected, humanoid="+a.isHuman+", model="+v.Vrm.Meta.Name+", version="+v.Vrm.Meta.Version);
        if(AmadeusProbe.WorkCheck) StartCoroutine(AmadeusProbe.CheckWork(this));
        else if(AmadeusProbe.NaturalBlinkCheck) StartCoroutine(AmadeusProbe.CheckNaturalBlink(this));
        else if(AmadeusProbe.PostureCheck) StartCoroutine(AmadeusProbe.CheckRestPostures(this));
        else if(AmadeusProbe.ActivityCheck) StartCoroutine(AmadeusProbe.CheckActivities(this));
        else if(AmadeusProbe.WardrobeCheck) StartCoroutine(AmadeusProbe.CheckWardrobe(this));
        else if(AmadeusProbe.GestureCheck) StartCoroutine(AmadeusProbe.CheckGestures(this));
        else if(AmadeusProbe.PointerCheck) StartCoroutine(AmadeusProbe.CheckPointer(this));
        else if(PetChatProfile.IsProbe) StartCoroutine(AmadeusProbe.Run(this));
    }
    void BindEyes(Animator actor) {
        // The normalized humanoid head may be offset from the rendered skin.
        // Both iris meshes in this model are rigidly weighted to one original bone.
        Transform firstBone=null;Vector3 first=Vector3.zero;
        bool hasLeft=false,hasRight=false;
        foreach(var renderer in actor.GetComponentsInChildren<SkinnedMeshRenderer>()) {
            var mesh=renderer.sharedMesh;
            if(!mesh || mesh.blendShapeCount==0) continue;
            int sub=System.Array.FindIndex(renderer.sharedMaterials,
                m=>m && m.name.IndexOf("Violet irises",System.StringComparison.OrdinalIgnoreCase)>=0);
            if(sub<0 || sub>=mesh.subMeshCount) continue;
            var indices=mesh.GetTriangles(sub).Distinct().ToArray();
            if(indices.Length==0) continue;
            var weights=mesh.boneWeights;
            var bind=mesh.bindposes;
            var bones=renderer.bones;
            if(weights.Length!=mesh.vertexCount) continue;
            int joint=weights[indices[0]].boneIndex0;
            if(joint>=bones.Length || joint>=bind.Length || !bones[joint]) continue;
            var vertices=mesh.vertices;Vector3 center=Vector3.zero;
            foreach(int index in indices) center+=vertices[index];
            center=bind[joint].MultiplyPoint3x4(center/indices.Length);
            int cheek=System.Array.FindIndex(renderer.sharedMaterials,m=>m &&
                m.name.IndexOf("Cheek speck",System.StringComparison.OrdinalIgnoreCase)>=0);
            if(cheek>=0 && cheek<mesh.subMeshCount) {
                var cheekIndices=mesh.GetTriangles(cheek).Distinct().ToArray();
                if(cheekIndices.Length>0 && weights[cheekIndices[0]].boneIndex0==joint) {
                    Vector3 dot=Vector3.zero;
                    foreach(int index in cheekIndices)dot+=vertices[index];
                    dot=bind[joint].MultiplyPoint3x4(dot/cheekIndices.Length);
                    if(mesh.name.StartsWith("Gaze L") || renderer.name.StartsWith("Gaze L")){cheekLeftAnchor=dot;hasLeft=true;}
                    if(mesh.name.StartsWith("Gaze R") || renderer.name.StartsWith("Gaze R")){cheekRightAnchor=dot;hasRight=true;}
                }
            }
            if(!firstBone) { firstBone=bones[joint];first=center;continue; }
            if(firstBone!=bones[joint] || (first-center).sqrMagnitude<.000001f) continue;
            skinHead=firstBone;eyeAnchor=(first+center)*.5f;eyeSeparation=center-first;
            hasCheekAnchors=hasLeft && hasRight;return;
        }
    }
    void BindMouth(Animator actor) {
        if(!skinHead || !hasCheekAnchors)return;
        faceUp=skinHead.InverseTransformDirection(origin.up).normalized;
        var mouth=actor.GetComponentsInChildren<SkinnedMeshRenderer>().FirstOrDefault(r=>r.name.StartsWith("Petite mouth"));
        if(!mouth || !mouth.sharedMesh)return;
        var mesh=mouth.sharedMesh;
        int joint=System.Array.IndexOf(mouth.bones,skinHead);
        if(joint<0 || joint>=mesh.bindposes.Length || mesh.vertexCount==0)return;
        var vertices=mesh.vertices;
        Vector3 center=Vector3.zero;
        foreach(var vertex in vertices)center+=vertex;
        mouthAnchor=mesh.bindposes[joint].MultiplyPoint3x4(center/vertices.Length);
        hasMouthAnchor=true;
    }
    // Distances are measured on the authored model in metres.
    float ChibiScale {get{return skinHead ? skinHead.TransformVector(eyeSeparation).magnitude/.398f :
        neck ? Vector3.Distance(head.position,neck.position)/.078f : Vector3.Distance(head.position,hips.position)/.615f;}}
    Vector3 ChibiHeadCenter {get{return EyesWorld+AnimatorVector(origin.up*.22f-origin.forward*.18f)*ChibiScale;}}
    float ChibiPixelsPerUnit(Vector3 point) {
        Vector2 a=View.WorldToScreenPoint(point);
        return Vector2.Distance(a,View.WorldToScreenPoint(point+View.transform.right*ChibiScale));
    }
    internal Vector3 EyesWorld { get { return skinHead ? SkinPoint(skinHead.TransformPoint(eyeAnchor)) :
        chibi ? AnimatorPoint(head.position+(origin.up*.315f+origin.forward*.36f)*ChibiScale) :
        head.position+(head.position-hips.position)*.146f; } }
    internal Vector2 Eyes { get { return View.WorldToScreenPoint(EyesWorld); } }
    internal float Height {get{return Mathf.Max(12,chibi ? ChibiPixelsPerUnit(ChibiHeadCenter)*2.20f :
        Vector2.Distance(Eyes,View.WorldToScreenPoint(hips.position))*2.53f);}}
    internal bool AtHead(Vector2 cursor) {
        // Native hair contact polls this independently of Track. The tray
        // also owns its closing frame if the delivery ends over the scalp.
        if(MenuOwnsPointer)return false;
        if(chibi) {
            Vector3 center=ChibiHeadCenter;
            Vector3 projection=View.WorldToScreenPoint(center);
            if(projection.z<=0) return false;
            Vector2 middle=projection;
            Vector2 up=(Vector2)View.WorldToScreenPoint(center+AnimatorVector(origin.up)*.53f*ChibiScale)-middle;
            up=up.sqrMagnitude>.01f ? up.normalized : Vector2.up;
            Vector2 side=new Vector2(up.y,-up.x),offset=cursor-middle;
            float pixels=ChibiPixelsPerUnit(center);
            float horizontal=Vector2.Dot(offset,side)/Mathf.Max(3,pixels*.55f);
            float vertical=Vector2.Dot(offset,up)/Mathf.Max(3,pixels*.53f);
            return horizontal*horizontal+vertical*vertical<=1;
        }
        var delta=cursor-Eyes;var height=Height;
        float x=delta.x/Mathf.Max(12,height*.078f),y=delta.y/Mathf.Max(14,height*.102f);
        return x*x+y*y<=1;
    }
    internal GazeTarget Evaluate(Vector2 cursor) {
        var eyes=Eyes;var foot=View.WorldToScreenPoint(AnimatorPoint((feetL.position+feetR.position)*.5f));
        return GazeRange.Evaluate(cursor.x,cursor.y,eyes.x,eyes.y,foot.x,foot.y,Height);
    }
    // Positive side is Kurisu's own left cheek, the Gaze L / blinkLeft mesh.
    Vector3 CheekWorld(int side) {
        Vector3 up=AnimatorVector(origin.up);
        Vector3 point=hasCheekAnchors ? SkinPoint(skinHead.TransformPoint(side>0 ? cheekLeftAnchor : cheekRightAnchor)) :
            EyesWorld+(AnimatorVector(View.transform.right)*(side*.224f)-up*.11f)*ChibiScale;
        return point-up*(.019f*ChibiScale);
    }
    internal Vector2 CheekPoint(int side) {return View.WorldToScreenPoint(CheekWorld(side));}
    internal Vector3 MouthForPose {get{return hasMouthAnchor ? FromAnimatorPoint(FaceTapWorld(2)) :
        neck.position+(origin.forward*.30f+origin.up*.12f)*ChibiScale;}}
    internal Vector3 FaceTapWorld(int zone) {
        if(zone==2)return SkinPoint(skinHead.TransformPoint(mouthAnchor));
        // BindEyes accepts either mesh enumeration order. Orient its signed
        // separation using the authored cheek names, including after head roll.
        float side=Mathf.Sign(Vector3.Dot(eyeSeparation,cheekLeftAnchor-cheekRightAnchor));
        return SkinPoint(skinHead.TransformPoint(eyeAnchor+eyeSeparation*(side*zone*.5f)));
    }
    internal Vector2 FaceTapPoint(int zone) {return View.WorldToScreenPoint(FaceTapWorld(zone));}
    internal int FaceTapAt(Vector2 point) {
        if(!chibi || !skinHead || !hasCheekAnchors || !AtHead(point))return 0;
        Vector2 left=FaceTapPoint(1),right=FaceTapPoint(-1);
        Vector2 across=left-right;
        float span=across.magnitude;
        if(span<4f)return 0;
        across/=span;
        Vector2 up=(Vector2)View.WorldToScreenPoint(EyesWorld+SkinVector(skinHead.TransformVector(faceUp*eyeSeparation.magnitude)))-Eyes;
        // The signed area reverses when the back of the head faces the camera.
        if(across.x*up.y-across.y*up.x<=1f)return 0;
        int side=(point-left).sqrMagnitude<(point-right).sqrMagnitude ? 1 : -1;
        if(HitsFaceEllipse(point-(side>0 ? left : right),across,up,span*.32f,up.magnitude*.255f))return side;
        if(hasMouthAnchor && HitsFaceEllipse(point-FaceTapPoint(2),across,up,span*.17f,up.magnitude*.115f))return 2;
        return 0;
    }
    static bool HitsFaceEllipse(Vector2 delta,Vector2 across,Vector2 up,float width,float height) {
        up.Normalize();
        float det=across.x*up.y-across.y*up.x;
        if(det<=.05f)return false;
        float x=(delta.x*up.y-delta.y*up.x)/(det*Mathf.Max(3f,width));
        float y=(across.x*delta.y-across.y*delta.x)/(det*Mathf.Max(3f,height));
        return x*x+y*y<=1f;
    }
    internal int CheekAt(Vector2 cursor) {
        if(!chibi || !AtHead(cursor)) return 0;
        Vector2 left=CheekPoint(1),right=CheekPoint(-1);
        Vector2 lateral=left-right;
        float span=lateral.magnitude;
        if(span<4f) return 0;
        lateral/=span;
        Vector2 up=(Vector2)View.WorldToScreenPoint(EyesWorld+AnimatorVector(origin.up)*.15f*ChibiScale)-Eyes;
        if(Vector2.Dot(lateral,new Vector2(up.y,-up.x))<=0f) return 0;
        Vector2 vertical=new Vector2(-lateral.y,lateral.x);
        int side=(cursor-left).sqrMagnitude<(cursor-right).sqrMagnitude ? 1 : -1;
        Vector2 delta=cursor-(side>0 ? left : right);
        float x=Vector2.Dot(delta,lateral)/Mathf.Max(3f,span*.255f);
        float y=Vector2.Dot(delta,vertical)/Mathf.Max(3f,Height*.033f);
        return x*x+y*y<=1f ? side : 0;
    }
    void Touch(Vector2 cursor,float now,bool down,bool pressed,bool up) {
        if(chibi && held && (MenuActions.IsMovementBlocked() || ChatVisible())) {
            held=false;pressedCheek=0;pressedFaceTap=0;lastTap=-20;
            if(Pinch!=null)Pinch.Release();
            return;
        }
        if(down) {
            held=AtHead(cursor) && !ChatVisible() && (!chibi || !MenuActions.IsMovementBlocked());
            start=previous=cursor;traveled=0;wasPat=false;headPressedAt=now;
            pressedFaceTap=held ? FaceTapAt(cursor) : 0;
            pressedCheek=held && pressedFaceTap==0 ? CheekAt(cursor) : 0;
            pulledCheek=false;
            if(pressedCheek!=0)cheekDepth=View.WorldToScreenPoint(CheekWorld(pressedCheek)).z;
            if(chibi && held){
                patReleasedAt=-5f;patUntil=-2f;smileUntil=-2f;
                if(pressedCheek==0){cheekPokes=0;pokeSide=0;}
            }
        }
        if(held && pressedFaceTap!=0) {
            // The initial facial feature owns this press until release or
            // cancellation, so an eye-to-cheek drag cannot become another gesture.
            // The character can move under a stationary pointer between press and release.
            float movement=Vector2.Distance(cursor,start);
            bool inRange=now-headPressedAt<.30f && movement<=Mathf.Clamp(Height*.012f,4f,12f) &&
                (movement<=1f || FaceTapAt(cursor)==pressedFaceTap);
            if(up && inRange)TriggerFaceTap(pressedFaceTap);
            if(up || !pressed || !inRange){pressedFaceTap=0;held=false;}
            lastTap=-20f;
            return;
        }
        if(held && pressed) {
            traveled+=Vector2.Distance(previous,cursor);previous=cursor;
            if(pressedCheek!=0) {
                if(now-headPressedAt>=.28f || Vector2.Distance(cursor,start)>=Mathf.Clamp(Height*.009f,3f,8f))pulledCheek=true;
                if(pulledCheek && Pinch!=null) {
                    var from=View.ScreenToWorldPoint(new Vector3(start.x,start.y,cheekDepth));
                    var to=View.ScreenToWorldPoint(new Vector3(cursor.x,cursor.y,cheekDepth));
                    Pinch.Drag(pressedCheek,FromSkinVector(to-from));
                    pokeSide=0;cheekPokes=0;
                    lastTap=-20;
                }
                if(!up)return;
            }
            if(chibi && !AtHead(cursor) && pressedCheek==0) { held=false;lastTap=-20;return; }
            float age=now-headPressedAt;
            float stroke=chibi ? Mathf.Clamp(Height*.018f,3,8) : 5;
            if(pressedCheek==0 && ((chibi && age>=.30f) || (age>.16f && traveled>stroke)) && AtHead(cursor)) {
                if(chibi && !wasPat) {
                    pokeAt=-10f;
                    smileUntil=-2f;
                }
                wasPat=true;lastTap=-20;Pat(now);
            }
        }
        if(held && up) {
            held=false;
            int beganOnCheek=pressedCheek;pressedCheek=0;
            bool teased=Pinch!=null && pulledCheek && now-headPressedAt>=.30f && Pinch.StrengthFor(beganOnCheek)>.18f;
            if(Pinch!=null)Pinch.Release();
            if(teased && Reactions!=null)Reactions.Play(ChibiReactionKind.Flustered,CheekPoint(beganOnCheek).x>=Eyes.x ? 1 : -1);
            if(beganOnCheek!=0 && (pulledCheek || now-headPressedAt>=.28f)) {lastTap=-20;return;}
            if(wasPat) {
                if(chibi) {patReleasedAt=now;patUntil=now+.12f;}
                return;
            }
            if(!AtHead(cursor) || Vector2.Distance(cursor,start)>10 || FaceTapAt(cursor)!=0) return;
            int cheek=CheekAt(cursor);
            if(chibi && (cheek!=beganOnCheek || traveled>10f)) return;
            if(now-lastTap<.40f && (!chibi || (cheek==lastTapCheek && Vector2.Distance(cursor,lastTapPoint)<=12f))) {
                lastTap=-20;pokeAt=-10f;pokeSide=0;cheekPokes=0;smileUntil=-2f;Call();return;
            }
            lastTap=now;lastTapCheek=cheek;lastTapPoint=cursor;
            if(cheek!=0 && now-headPressedAt<.30f) {
                cheekPokes=now-pokeAt<2.8f ? Mathf.Min(3,cheekPokes+1) : 1;
                pokeSide=cheek;pokeAt=now;pokeAvoidSign=cursor.x>=Eyes.x ? -1f : 1f;smileUntil=-2f;
                blinkAt=-10f;nextBlink=Mathf.Max(nextBlink,now+.65f);
            }else{smileAt=now;smileUntil=now+.65f;}
        }
        if(!pressed && !up) {
            held=false;pressedCheek=0;pressedFaceTap=0;
            if(Pinch!=null && Pinch.CapturedSide!=0)Pinch.Release();
        }
    }
    void OnDisable(){
        StopVisit();nextVisit=0;ResetIdleLife();earPressed=false;if(Ears!=null)Ears.Reset();
        peekSide=0;peekAt=wokeAt=-10f;
        PresentedFace=ChibiReactionKind.None;PresentedStrength=0f;pinchFaceWeight=0f;
        cheekPokes=0;pokeSide=0;pokeAt=patUntil=smileUntil=pickupAt=-10f;wasCarried=false;
        if(Edge!=null){Edge.RestorePose();Edge.Cancel();}
        if(Reactions!=null){Reactions.RestorePose();Reactions.Study.Hide();}
        if(hands && thumbShape>=0)hands.SetBlendShapeWeight(thumbShape,0f);
        if(FaceEmotes!=null)FaceEmotes.Set(ChibiReactionKind.None,0);
        if(expressionMark!=null)expressionMark.Hide();
    }
    void OnDestroy() {if(Reactions!=null)Reactions.Study.Dispose();if(FaceEmotes!=null)FaceEmotes.Dispose();if(Pinch!=null)Pinch.Dispose();if(expressionMark!=null)expressionMark.Dispose();}
    internal void TriggerFaceTap(int zone) {
        if(!chibi || (zone!=1 && zone!=-1 && zone!=2))return;
        float now=Time.unscaledTime;
        // Finish the gesture already on screen if another click lands during
        // its closure. A new tap during recovery can start the next reaction.
        if(faceTapZone==zone && now-faceTapAt<(zone==2 ? .30f : .15f))return;
        faceTapZone=zone;faceTapAt=now;faceTapPoint=start;
        lastTap=-20f;pokeAt=-10f;pokeSide=0;smileUntil=-2f;
        blinkAt=-10f;nextBlink=Mathf.Max(nextBlink,now+.85f);
    }
    static float FaceMotion(float time,float rise,float peak,float release,float end) {
        return Mathf.SmoothStep(0,1,Mathf.InverseLerp(rise,peak,time))*
            (1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(release,end,time)));
    }
    static float TapWink(float age,float reopen,float end) {
        const float shut=.065f;
        // A slow frame can span the entire closed pose. Show it once before reopening.
        if(age>reopen && age<.55f && age-Time.unscaledDeltaTime<shut)return 1f;
        return FaceMotion(age,0f,shut,reopen,end);
    }
    static float PinchLid(ref float travel,bool shut,bool oppositeHeld,float dt) {
        float speed=shut ? 11.5f : oppositeHeld ? 15f : 5.4f;
        travel=Mathf.MoveTowards(travel,shut ? 1f : 0f,dt*speed);
        return Mathf.SmoothStep(0f,1f,travel);
    }
    internal void Pat(float now) {
        if(chibi) {patUntil=now+.22f;return;}
        patUntil=now+.48f;smileUntil=now+.80f;
    }
    internal void Gift() {pokeSide=0;cheekPokes=0;smileAt=Time.unscaledTime;smileUntil=smileAt+2.1f;}

    // Choose a face independently of body and gaze. Pinching still owns one
    // eyelid, petting still looks at the viewer, and a sip keeps its own arms.
    void PresentFace(float now,float dt,bool resting,bool carried,float pat,bool acting){
        int side=Edge==null ? 0 : Edge.Side;
        if(side!=peekSide){peekSide=side;peekAt=side==0 ? -10f : now;}
        bool blocked=MenuOwnsPointer || chatOpening || MenuActions.IsMovementBlocked() || (Limbs!=null && Limbs.Active>=0);
        if(carried && !wasCarried && !blocked)pickupAt=now;
        wasCarried=carried;
        bool caught=resting && !blocked && Pinch!=null && Pinch.CapturedSide!=0;
        float pinchTarget=caught ? Mathf.Lerp(.72f,1f,Pinch.Strength) : 0f;
        pinchFaceWeight=Mathf.MoveTowards(pinchFaceWeight,pinchTarget,dt*(caught ? 6f : 5.5f));
        if(blocked || !resting){
            pinchFaceWeight=0f;pokeSide=0;cheekPokes=0;
            if(blocked)pickupAt=-10f;
        }
        bool activityFace=acting && Reactions.ActivityFace!=ChibiReactionKind.None;
        var face=acting ? Reactions.Kind : ChibiReactionKind.None;
        float strength=acting ? Reactions.Strength : 0f;
        if(activityFace){face=Reactions.ActivityFace;strength=Reactions.ActivityFaceStrength;}
        else if(face==ChibiReactionKind.Drink || face==ChibiReactionKind.Type || face==ChibiReactionKind.Wave ||
                face==ChibiReactionKind.Nod || face==ChibiReactionKind.Doze || face==ChibiReactionKind.FoldArms || face==ChibiReactionKind.ThumbsUp){
            face=ChibiReactionKind.None;strength=0f;
        }
        if(!blocked && carried && !Actor.GetBool("isDancing")){
            face=ChibiReactionKind.Surprised;strength=FaceMotion(now-pickupAt,0f,.14f,.57f,1.02f);
        }else if(!blocked && resting && faceTapZone==0 && !acting){
            if(pinchFaceWeight>.001f){
                face=ChibiReactionKind.Huffy;strength=pinchFaceWeight;
            }else if(pat>.005f){
                face=ChibiReactionKind.Unimpressed;strength=.78f*pat;
            }else if(pokeSide!=0 && cheekPokes>=3 && !held && now-pokeAt<1.55f){
                face=ChibiReactionKind.Glower;
                strength=FaceMotion(now-pokeAt,0f,.16f,.92f,1.55f);
            }else if(now-wokeAt<.79f){
                face=ChibiReactionKind.Surprised;strength=.72f*FaceMotion(now-wokeAt,0f,.13f,.39f,.79f);
            }else if(!held && now<smileUntil){
                face=ChibiReactionKind.Smile;
                strength=FaceMotion(now-smileAt,0f,.13f,smileUntil-smileAt-.22f,smileUntil-smileAt);
            }else if(side!=0 && !held && now-peekAt<2.65f){
                face=ChibiReactionKind.Puzzled;strength=.65f*FaceMotion(now-peekAt,.06f,.33f,1.45f,2.65f);
            }
        }
        PresentedFace=strength>.001f ? face : ChibiReactionKind.None;
        PresentedStrength=strength;
        if(FaceEmotes!=null)FaceEmotes.Set(PresentedFace,strength);
        if(expressionMark!=null){
            if(activityFace && Reactions.MaidProtestMark>0f)
                expressionMark.Show(ChibiReactionKind.Tsundere,Reactions.MaidProtestMark,View);
            else expressionMark.Show(activityFace ? ChibiReactionKind.None : PresentedFace,strength,View);
        }
    }
    static bool ChatVisible() {
        return Object.FindObjectsByType<ChatBot>(FindObjectsInactive.Exclude,FindObjectsSortMode.None).Any(b=>b.enabled && b.llmCharacter);
    }
    public void Call() { if(!chatOpening && !ChatVisible()) StartCoroutine(OpenChat()); }
    internal IEnumerator OpenChat() {
        chatOpening=true;
        var owner=Object.FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(m=>m.enabled && m.radialMenuObject && m.radialMenuObject.activeInHierarchy);
        var radial=owner ? owner.radialMenuObject.GetComponent<Xamin.CircleSelector>() : null;
        if(radial) {
            radial.Open();yield return new WaitForSecondsRealtime(.22f);
            var buttons=radial.transform.Find("Buttons");
            var link=buttons ? buttons.GetComponentsInChildren<Xamin.Button>()
                .FirstOrDefault(b=>(b.id+" "+(b.image ? b.image.name : "")).ToLowerInvariant().Contains("chat")) : null;
            if(link) link.ExecuteAction();
            radial.Close();
        }
        chatOpening=false;
    }
    void Track(bool enabled,float headBlend,float eyeBlend) {
        if(!head || !hips || !feetL || !feetR || !origin) return;
        if(portraitLight) {
            float span=Vector3.Distance(head.position,hips.position);
            var shoulder=(head.position+hips.position)*.5f;
            var offset=(-View.transform.forward*1.85f+View.transform.up*.88f-View.transform.right*.67f)*span;
            portraitLight.transform.position=shoulder+offset;
            portraitLight.transform.rotation=Quaternion.LookRotation(-offset,View.transform.up);
        }
        float now=Time.unscaledTime,dt=Mathf.Min(Time.unscaledDeltaTime,.12f);
        if(modified && Mathf.Abs(Quaternion.Dot(head.localRotation,lastWrite))>.99999994f) head.localRotation=animated;
        if(Edge!=null)Edge.RestorePose();
        if(Reactions!=null)Reactions.RestorePose();
        if(chibi) QuietArrival.ApplyBody(Actor);
        animated=head.localRotation;modified=false;
        Vector2 cursor=Input.mousePosition;
        bool down=Input.GetMouseButtonDown(0),pressed=Input.GetMouseButton(0),upButton=Input.GetMouseButtonUp(0);
        if(AmadeusProbe.PointerCheck) AmadeusProbe.PointerInput(this,ref cursor,ref down,ref pressed,ref upButton);
        if(AmadeusProbe.PostureCheck) AmadeusProbe.RestInput(this,ref cursor,ref down,ref pressed,ref upButton);
        if(AmadeusProbe.GestureCheck) AmadeusProbe.GestureInput(this,ref cursor,ref down,ref pressed,ref upButton);
        if(AmadeusProbe.WardrobeCheck) AmadeusProbe.WardrobeInput(ref cursor,ref down,ref pressed,ref upButton);
        if(AmadeusProbe.WorkCheck) AmadeusProbe.WorkInput(this,ref cursor,ref down,ref pressed,ref upButton);
        if(AmadeusProbe.DriveMaidLook){cursor=AmadeusProbe.MaidLookPoint(this);down=pressed=upButton=false;}
        if(MenuOwnsPointer)down=pressed=upButton=false;
        if(down && Reactions!=null && Reactions.Kind==ChibiReactionKind.Doze && !WindowSeatMenu &&
           (AtHead(cursor) || (Limbs!=null && Limbs.HitsAvatar(cursor)))){
            Reactions.Play(ChibiReactionKind.None);wokeAt=now;
        }
        if(Ears!=null){
            if(down && !held && !WindowSeatMenu && (Limbs==null || Limbs.Active<0)){
                int side=Ears.Hit(cursor);
                if(side!=0){earPressed=true;Ears.Tap(side,now);}
            }
            Ears.Step(now);
            if(earPressed){
                if(upButton || !pressed)earPressed=false;
                down=pressed=upButton=false;
            }
        }
        if(Limbs!=null) {
            bool canUseLimb=(!down && Limbs.Active<0) || (!MenuActions.IsMovementBlocked() && !ChatVisible());
            Limbs.Step(cursor,down,pressed,upButton,canUseLimb);
        }
        Touch(cursor,now,down && (Limbs==null || Limbs.Active<0),pressed,upButton);
        if(Pinch!=null)Pinch.Advance(dt);
        if(chibi) ChibiHairMotion.Step(this);
        var state=Actor.GetCurrentAnimatorStateInfo(0);
        bool carried=Actor.GetBool("isDragging");
        bool resting=!carried && !Actor.GetBool("isDancing") &&
            !(chibi ? ChibiRestPose.Sleeping(Actor,state) : state.IsName("Sleep"));
        if(Reactions!=null){
            bool available=resting && !held && (Limbs==null || Limbs.Active<0);
            var workGaze=new GazeTarget();
            bool maid=Wardrobe && Wardrobe.WearsMaid;
            if(chibi)UpdateIdleLife(now,AmadeusProbe.SimulatingPointer ? cursor : DesktopPointer(),resting,state);
            bool attentionFree=available && Wardrobe && (maid || Wardrobe.ActiveProp==3) && !pressed &&
                !MenuOwnsPointer && !chatOpening && !MenuActions.IsMovementBlocked() && View.WorldToScreenPoint(EyesWorld).z>0f;
            if(attentionFree)attentionFree=!HasChatFocus(now);
            if(attentionFree && enabled && Wardrobe.ActiveProp==3)workGaze=Evaluate(cursor);
            bool maidFree=maid && attentionFree && !upButton && !WindowSeatGesture && !ReclinedOnEdge &&
                (Ears==null || Ears.Selected==0) && now-pokeAt>.65f && now>smileUntil && (Pinch==null || Pinch.Strength<.035f);
            Reactions.Step(now,available,cursor,workGaze,maidFree,maid && enabled && AtHead(cursor));
            if(Reactions.Kind!=ChibiReactionKind.TraceFormula && Reactions.Kind!=ChibiReactionKind.SketchNotes)Reactions.Study.Hide();
            if(hands && thumbShape>=0){
                float weight=100f*Reactions.ThumbPose;
                if(!Mathf.Approximately(hands.GetBlendShapeWeight(thumbShape),weight))hands.SetBlendShapeWeight(thumbShape,weight);
            }
        }
        if(Edge!=null)Edge.Step();
        bool acting=Reactions!=null && Reactions.Active;
        float faceAge=now-faceTapAt;
        float eyeTap=Mathf.Abs(faceTapZone)==1 ? TapWink(faceAge,.145f,.32f) : 0f;
        if(!resting || (faceTapZone==2 ? faceAge>=.62f : faceAge>=.32f && eyeTap<=0f) || wasPat && held ||
           (Pinch!=null && Pinch.CapturedSide!=0) || pokeAt>faceTapAt)faceTapZone=0;
        bool biting=faceTapZone==2;
        float biteOpen=biting ? FaceMotion(faceAge,.012f,.115f,.205f,.285f) : 0f;
        float biteWindup=biting ? FaceMotion(faceAge,0,.085f,.115f,.205f) : 0f;
        // The chin tips up to open, then drops toward the fingertip as the
        // mouth snaps shut. The rotation reads in the orthographic portrait.
        biteReach=biting ? FaceMotion(faceAge,.12f,.245f,.305f,.58f) : 0f;
        float entry=chibi ? Mathf.SmoothStep(0,1,Mathf.InverseLerp(.75f,1.35f,now-boundAt)) : 1f;
        float sincePoke=now-pokeAt;
        float poke=chibi && resting && pokeSide!=0 ? Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.08f,sincePoke))*
            (1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.15f,.53f,sincePoke))) : 0f;
        quietFace=chibi && (entry<1f || acting || (resting && (state.IsName("Idle") || held || now-patReleasedAt<1f || poke>0 || faceAge<.67f)));
        Vector2 focus=biting ? faceTapPoint : (held && pressedCheek!=0 ? start : cursor);
        var g=enabled && resting && View.WorldToScreenPoint(EyesWorld).z>0 ? Evaluate(focus) : new GazeTarget();
        float pull=Pinch!=null && resting ? Mathf.Sqrt(Mathf.Clamp01(Pinch.Strength)) : 0f;
        if(resting && Pinch!=null && Pinch.CapturedSide!=0)pull=Mathf.Max(.23f,pull);
        if(Pinch!=null && Pinch.CapturedSide!=0)pinchAim=cursor;
        float cheekSign=pull>0f ? Mathf.Sign(CheekPoint(Pinch.ReactionSide).x-Eyes.x) : 0f;
        float pat=Mathf.SmoothStep(0,1,Mathf.Clamp01((patUntil-now)*3.5f));
        if(chibi) {
            float touch=Mathf.SmoothStep(0,1,Mathf.Clamp01((patUntil-now)/.18f));
            patStrength=Mathf.MoveTowards(patStrength,touch,dt*6f);
            pat=patStrength;
            PresentFace(now,dt,resting,carried,pat,acting);
            quietFace|=PresentedFace!=ChibiReactionKind.None;
            if(patBlush){
                var kind=PresentedFace;
                float strokes=kind==ChibiReactionKind.Shy ? PresentedStrength :
                              kind==ChibiReactionKind.Huffy ? .73f*PresentedStrength :
                              kind==ChibiReactionKind.Flustered ? 1.24f*Reactions.Blush :
                              acting && Reactions.Kind==ChibiReactionKind.MaidFlustered ? Reactions.Blush : 0f;
                bool shaded=kind==ChibiReactionKind.Glower || kind==ChibiReactionKind.SideEye;
                float blush=kind==ChibiReactionKind.Huffy ? .38f*PresentedStrength : acting ? Reactions.Blush : 0f;
                float shade=shaded ? PresentedStrength : 0f;
                if(Ears!=null)blush=Mathf.Max(blush,.32f*Ears.Attention);
                patBlush.Step(resting ? Mathf.Max(pat,blush) : 0f,dt,strokes,shade);
            }
        }
        float attention=chibi ? entry*(1f-pat)*(1f-.94f*poke) : 1f;
        float aside=cheekPokes>=3 ? poke*pokeAvoidSign*1.6f : 0f;
        float step=1-Mathf.Exp(-dt/(chibi ? .26f : .18f)),eyeStep=1-Mathf.Exp(-dt/(chibi ? .065f : .07f));
        float headAmount=chibi ? .52f*headBlend : headBlend;
        float headTarget=Mathf.Lerp(g.Yaw*headAmount*attention+aside*3.2f,-cheekSign*5.6f,pull);
        float pitchTarget=g.Pitch*headAmount*attention;
        if(acting){
            headTarget=Mathf.Lerp(headTarget,Reactions.HeadYaw,Reactions.Strength);
            pitchTarget=Mathf.Lerp(pitchTarget,Reactions.HeadPitch,Reactions.Strength);
        }
        if(Ears!=null && Ears.Attention>0f){
            var viewer=View.orthographic ? -View.transform.forward : (View.transform.position-EyesWorld).normalized;
            var upAxis=View.transform.up;
            float toward=-Mathf.Atan2(Vector3.Dot(Vector3.Cross(origin.forward,viewer),upAxis),Vector3.Dot(origin.forward,viewer))*GazeRange.DegreesPerRadian;
            headTarget=Mathf.Lerp(headTarget,Mathf.Clamp(toward,-18f,18f),Ears.Attention);
            pitchTarget=Mathf.Lerp(pitchTarget,1.3f,Ears.Attention);
        }
        yaw=Mathf.Lerp(yaw,headTarget,step);
        pitch=Mathf.Lerp(pitch,pitchTarget,step);
        float lookX=g.Yaw*eyeBlend*attention+aside*4f,lookY=g.Pitch*eyeBlend*attention;
        if(pull>0f) {
            Vector2 toward=(pinchAim-Eyes)/Mathf.Max(1f,Height);
            lookX=Mathf.Lerp(lookX,Mathf.Clamp(toward.x*148f,-21f,21f),pull);
            lookY=Mathf.Lerp(lookY,Mathf.Clamp(toward.y*80f,-8f,8f),pull);
        }
        if(acting){
            lookX=Mathf.Lerp(lookX,Reactions.EyeYaw,Reactions.Strength);
            lookY=Mathf.Lerp(lookY,Reactions.EyePitch,Reactions.Strength);
        }else if(PresentedFace==ChibiReactionKind.Glower){
            lookX=Mathf.Lerp(lookX,0f,PresentedStrength);
        }else if(poke>0f && cheekPokes<3 && !held){
            // A cheek tap glances toward the touch as one lid closes. Keep
            // the iris inside its painted aperture during the short wink.
            lookX=Mathf.Lerp(lookX,-pokeAvoidSign*4f,poke);
            lookY=Mathf.Lerp(lookY,-.8f,poke);
        }
        eyeYaw=Mathf.Lerp(eyeYaw,lookX,eyeStep);
        eyePitch=Mathf.Lerp(eyePitch,lookY,eyeStep);
        Vector3 face=origin.forward,up=View.transform.up;
        float basePitch=Mathf.Asin(Mathf.Clamp(Vector3.Dot(face,up),-1,1))*GazeRange.DegreesPerRadian;
        if(resting) {
            float lift=chibi ? Mathf.Clamp(-basePitch*.4f,-5f,5f)*entry+pitch-pat*1.3f+biteWindup*3.2f-biteReach*9f :
                Mathf.Clamp(2-basePitch*.78f,-32,32)+pitch+pat*3;
            float roll=chibi ? aside*1.8f-cheekSign*pull*3.2f : pat*4f;
            if(acting)roll=Mathf.Lerp(roll,Reactions.HeadRoll,Reactions.Strength);
            head.rotation=Quaternion.AngleAxis(-yaw,up)*Quaternion.AngleAxis(lift,Vector3.Cross(face,up).normalized)*
                Quaternion.AngleAxis(roll,face)*head.rotation;
            lastWrite=head.localRotation;modified=true;
        }
        var look=Vrm.Runtime.LookAt;
        var direction=origin.forward+View.transform.right*Mathf.Tan(eyeYaw/GazeRange.DegreesPerRadian)+up*Mathf.Tan(eyePitch/GazeRange.DegreesPerRadian);
        float viewerLook=Mathf.Max(pat,Ears==null ? 0f : Ears.Attention);
        if(chibi && resting && viewerLook>0){
            Vector3 viewer=View.orthographic ? -View.transform.forward : (View.transform.position-EyesWorld).normalized;
            direction=Vector3.Lerp(direction.normalized,viewer,viewerLook);
        }
        var angles=look.CalculateYawPitchFromLookAtPosition(origin.position+direction.normalized);
        look.SetYawPitchManually(angles.Item1,angles.Item2);
        if(AmadeusProbe.NaturalBlinkCheck)AmadeusProbe.BlinkClock(now,ref blinkAt,ref nextBlink);
        if(now>=nextBlink) {blinkAt=now;nextBlink=now+Random.Range(3.1f,5.8f);}
        float elapsed=now-blinkAt;
        float t=elapsed/.19f;
        float blink=t>=0 && t<1 ? Mathf.Sin(t*3.14159265f) : 0;
        var expression=Vrm.Runtime.Expression;
        float smile=Mathf.SmoothStep(0,1,Mathf.Clamp01((smileUntil-now)*2.5f));
        if(chibi) {
            float ordinaryBlink=elapsed<0 || elapsed>.27f ? 0 : elapsed<.075f ? Mathf.SmoothStep(0,1,elapsed/.075f) :
                1-Mathf.SmoothStep(0,1,Mathf.Clamp01((elapsed-.095f)/.175f));
            // Lower lids just enough to leave both iris highlights visible during the stare.
            blinkWeight=faceTapZone!=0 ? 0f : Mathf.Max(ordinaryBlink,pat*.29f);
            float cheekBlink=resting ? TapWink(sincePoke,.132f,.30f) : 0f;
            int caught=resting && Pinch!=null ? Pinch.CapturedSide : 0;
            if(caught!=0) {
                // A held wink has one open eye. Let the next ordinary blink happen after release.
                blinkWeight=0f;blinkAt=-10f;nextBlink=Mathf.Max(nextBlink,now+.95f);
            }
            squeezeLeft=PinchLid(ref leftLidTravel,caught>0,caught<0,dt);
            squeezeRight=PinchLid(ref rightLidTravel,caught<0,caught>0,dt);
            // The sculpt lifts the outer lash before the lid reaches its endpoint.
            // The ordinary blink and the short cheek tap both leave this correction at zero.
            leftWinkCorrection=squeezeLeft*(1f+.44f*(1f-squeezeLeft));
            rightWinkCorrection=squeezeRight*(1f+.44f*(1f-squeezeRight));
            if(acting && Reactions.Kind==ChibiReactionKind.Cute){
                // An intentional wink uses the sculpted, thicker single-eye lash.
                leftWinkCorrection=Mathf.Max(leftWinkCorrection,Reactions.LidLeft);
                if(Reactions.LidLeft>.02f){blinkWeight=0f;blinkAt=-10f;nextBlink=Mathf.Max(nextBlink,now+.8f);}
            }
            if(hasLeftWink)expression.SetWeight(PinchWinkLeft,leftWinkCorrection);
            if(hasRightWink)expression.SetWeight(PinchWinkRight,rightWinkCorrection);
            blinkLeftWeight=Mathf.Max(faceTapZone==1 ? eyeTap : pokeSide>0 ? cheekBlink : 0f,squeezeLeft);
            blinkRightWeight=Mathf.Max(faceTapZone==-1 ? eyeTap : pokeSide<0 ? cheekBlink : 0f,squeezeRight);
            if(acting) {
                // Combined blink is additive on these two meshes. Reserve the
                // remaining aperture for the expression's asymmetric lids.
                blinkLeftWeight=Mathf.Max(blinkLeftWeight,Reactions.LidLeft*(1f-blinkWeight));
                blinkRightWeight=Mathf.Max(blinkRightWeight,Reactions.LidRight*(1f-blinkWeight));
            }else if(PresentedFace==ChibiReactionKind.Glower){
                // Finish the tapped eye's wink before lowering both lids into a glare.
                float lid=.26f*PresentedStrength*(1f-blinkWeight)*
                          Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.46f,.64f,sincePoke));
                blinkLeftWeight=Mathf.Max(blinkLeftWeight,lid);blinkRightWeight=Mathf.Max(blinkRightWeight,lid);
            }
            if(quietFace || sincePoke<.65f || squeezeLeft+squeezeRight>.001f) {
                expression.SetWeight(ExpressionKey.BlinkLeft,blinkLeftWeight);
                expression.SetWeight(ExpressionKey.BlinkRight,blinkRightWeight);
            }
            float target=held || faceTapZone!=0 || now-patReleasedAt<.85f ? 0 : smile*.18f;
            if(acting)target=Mathf.Max(target,Reactions.Happy);
            smileWeight=Mathf.MoveTowards(smileWeight,target,dt*2.5f);
        }else{
            blinkWeight=Mathf.Max(blink,pat*.82f);
            smileWeight=smile*.76f;
        }
        expression.SetWeight(ExpressionKey.Blink,blinkWeight);
        expression.SetWeight(ExpressionKey.Happy,smileWeight);
        // Speech shares this shape. Remove only our previous contribution
        // before applying the new frame of the pretend bite or spoken reply.
        float oldMouth=interactionMouth;
        interactionMouth=biteOpen;
        if(acting)interactionMouth=Mathf.Max(interactionMouth,Reactions.Mouth);
        if(oldMouth>0f || interactionMouth>0f) {
            float speech=expression.GetWeight(ExpressionKey.Aa);
            if(Mathf.Abs(speech-oldMouth)<.0001f)speech=0f;
            expression.SetWeight(ExpressionKey.Aa,Mathf.Max(speech,interactionMouth));
        }
        if(hasLipPress && (biting || lipPress>0f)) {
            lipPress=biting ? FaceMotion(faceAge,.245f,.29f,.36f,.51f) : 0f;
            expression.SetWeight(ClosedMouth,lipPress);
        }
    }
}

// Run after UniVRM has combined ordinary blink, winks and smile into the actual
// eye mesh. At closure only the unbroken face remains under the eyelash.
[DefaultExecutionOrder(32000)]
public sealed class ChibiLidTransition : MonoBehaviour
{
    SkinnedMeshRenderer eye;
    int blink,happy,wink,blinkTransition,happyTransition,winkTransition,paintGuard;
    int[] blinkStops,happyStops;

    internal static void Bind(Animator actor) {
        foreach(var skin in actor.GetComponentsInChildren<SkinnedMeshRenderer>()) {
            var mesh=skin.sharedMesh;
            if(!mesh || skin.GetComponent<ChibiLidTransition>())continue;
            int transition=AmadeusCompanion.ShapeIndex(mesh,"LidBlinkTransition");
            if(transition<0)continue;
            var controller=skin.gameObject.AddComponent<ChibiLidTransition>();
            controller.eye=skin;
            controller.blink=AmadeusCompanion.ShapeIndex(mesh,"Blink");
            controller.happy=AmadeusCompanion.ShapeIndex(mesh,"Happy");
            controller.wink=AmadeusCompanion.ShapeIndex(mesh,"PinchWink");
            controller.blinkTransition=transition;
            controller.happyTransition=AmadeusCompanion.ShapeIndex(mesh,"LidHappyTransition");
            controller.winkTransition=AmadeusCompanion.ShapeIndex(mesh,"LidWinkTransition");
            controller.paintGuard=AmadeusCompanion.ShapeIndex(mesh,"LidPaintGuard");
            if(AmadeusCompanion.ShapeIndex(mesh,"ApertureBlink1")>=0){
                controller.blinkStops=Enumerable.Range(1,5).Select(i=>AmadeusCompanion.ShapeIndex(mesh,"ApertureBlink"+i)).ToArray();
                controller.happyStops=Enumerable.Range(1,5).Select(i=>AmadeusCompanion.ShapeIndex(mesh,"ApertureHappy"+i)).ToArray();
                // Painted lashes lie on the skin. Their slight mesh offset is
                // used for depth sorting and would cast a spurious second line.
                skin.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }
    }
    void LateUpdate() {
        float closing=eye.GetBlendShapeWeight(blink),smiling=eye.GetBlendShapeWeight(happy);
        float progress=Mathf.Clamp01((closing+smiling)*.01f);
        if(blinkStops!=null){
            // The intermediate targets fold covered paint to the edge of the
            // remaining opening. Their deltas are relative to the ordinary
            // Blink/Happy interpolation, so an open or shut eye needs none.
            float total=closing+smiling;
            float blinkShare=total>0 ? closing/total : 0;
            for(int i=0;i<blinkStops.Length;i++){
                float center=(i+1)*.16f,left=center-.16f,right=i==4?1f:center+.16f;
                float weight=100f*Mathf.Clamp01(progress<=center ? (progress-left)/(center-left) : (right-progress)/(right-center));
                eye.SetBlendShapeWeight(blinkStops[i],weight*blinkShare);
                eye.SetBlendShapeWeight(happyStops[i],weight*(1f-blinkShare));
            }
            return;
        }
        float cover=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.86f,.96f,progress));
        eye.SetBlendShapeWeight(blinkTransition,closing*cover);
        eye.SetBlendShapeWeight(happyTransition,smiling*cover);
        eye.SetBlendShapeWeight(winkTransition,eye.GetBlendShapeWeight(wink)*cover);
        float tuck=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.84f,.895f,progress));
        float finish=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.92f,.96f,progress));
        eye.SetBlendShapeWeight(paintGuard,100f*tuck*finish);
    }
}

public sealed class AmadeusDrag : MonoBehaviour,IInitializePotentialDragHandler,IBeginDragHandler,IEndDragHandler
{
    ChibiEdgePeek grabbed;
    public void OnBeginDrag(PointerEventData e) {
        var c=AmadeusCompanion.Current;
        if(c && e.button==PointerEventData.InputButton.Left && e.pointerDrag==gameObject && !c.BlocksBodyDrag(e.pressPosition)){
            grabbed=c.Edge;if(grabbed!=null)grabbed.BeginBodyDrag();
        }
    }
    public void OnEndDrag(PointerEventData e){
        if(grabbed!=null){grabbed.EndBodyDrag();grabbed=null;}
    }
    void OnDisable(){if(grabbed!=null){grabbed.Cancel();grabbed=null;}}
    public void OnInitializePotentialDrag(PointerEventData e) {
        var c=AmadeusCompanion.Current;
        if(c && e.button==PointerEventData.InputButton.Left && e.pointerDrag==gameObject && c.BlocksBodyDrag(e.pressPosition))
            e.pointerDrag=null;
    }
}
