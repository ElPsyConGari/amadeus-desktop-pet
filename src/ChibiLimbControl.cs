using System;
using System.Linq;
using UnityEngine;

// A press identifies the visible sleeve, hand, stocking or shoe. Capture persists
// when the pointer leaves its initial mesh; the window drag has a separate owner.
public sealed class ChibiLimbControl
{
    sealed class Chain {
        public Transform shoulder, upper, lower, end, visibleUpper;
        public Quaternion baseU,baseL,baseE,lastU,lastL,lastE,offsetU,offsetL,offsetE;
        public Quaternion baseShoulder,lastShoulder,offsetShoulder;
        public Vector3 baseJoint,baseTip,lastJoint,lastTip,offsetJoint,offsetTip;
        public float upperLength,lowerLength;
        public Quaternion relaxedUpper,relaxedElbow,relaxedWrist;
        public Vector3 elbowAxis;
        public bool hasRelaxedArm;
        public bool written;
        public float released=-10f;

        public void ClearPrevious() {
            if(!written)return;
            // Animator/QuietArrival normally installed a fresh pose before us.
            // A paused Animator can leave last frame's two offsets in place.
            if(shoulder && Mathf.Abs(Quaternion.Dot(shoulder.localRotation,lastShoulder))>.999999f)
                shoulder.localRotation=baseShoulder;
            if(Mathf.Abs(Quaternion.Dot(upper.localRotation,lastU))>.999999f)upper.localRotation=baseU;
            if(Mathf.Abs(Quaternion.Dot(lower.localRotation,lastL))>.999999f)lower.localRotation=baseL;
            if(Mathf.Abs(Quaternion.Dot(end.localRotation,lastE))>.999999f)end.localRotation=baseE;
            if((lower.localPosition-lastJoint).sqrMagnitude<1e-14f)lower.localPosition=baseJoint;
            if((end.localPosition-lastTip).sqrMagnitude<1e-14f)end.localPosition=baseTip;
            written=false;
        }
        public void CaptureBase(){
            if(shoulder)baseShoulder=shoulder.localRotation;
            baseU=upper.localRotation;baseL=lower.localRotation;baseE=end.localRotation;
            baseJoint=lower.localPosition;baseTip=end.localPosition;
        }
        public void Remember(){
            if(shoulder)lastShoulder=shoulder.localRotation;
            lastU=upper.localRotation;lastL=lower.localRotation;lastE=end.localRotation;
            lastJoint=lower.localPosition;lastTip=end.localPosition;written=true;
        }
        public void Return(float now) {
            float t=(now-released)/.27f;
            if(t<0 || t>=1 || !upper || !lower)return;
            float fraction=1-Mathf.SmoothStep(0,1,t);
            CaptureBase();
            if(shoulder)shoulder.localRotation=baseShoulder*Quaternion.Slerp(Quaternion.identity,offsetShoulder,fraction);
            upper.localRotation=baseU*Quaternion.Slerp(Quaternion.identity,offsetU,fraction);
            lower.localRotation=baseL*Quaternion.Slerp(Quaternion.identity,offsetL,fraction);
            end.localRotation=baseE*Quaternion.Slerp(Quaternion.identity,offsetE,fraction);
            lower.localPosition=baseJoint+offsetJoint*fraction;
            end.localPosition=baseTip+offsetTip*fraction;
            Remember();
        }
    }
    sealed class Surface {
        public SkinnedMeshRenderer skin;
        public int[] triangles,limb;
    }

    // Tangent planes retain the flattened chin and the flare of the skirt.
    // They are fitted to the source geometry once and follow its anchor bone.
    sealed class ContactHull {
        readonly Transform anchor;
        static readonly Vector3[] normals=Directions();
        readonly float[] offsets=new float[normals.Length];
        Vector3 origin,right,up,forward;
        public float unitsPerMetre {get;private set;}

        static Vector3[] Directions() {
            var normals=new Vector3[102];
            normals[0]=Vector3.up;normals[1]=Vector3.down;
            normals[2]=Vector3.left;normals[3]=Vector3.right;
            normals[4]=Vector3.forward;normals[5]=Vector3.back;
            for(int i=6;i<normals.Length;i++){
                int j=i-6;
                float y=1f-2f*(j+.5f)/(normals.Length-6),r=Mathf.Sqrt(1f-y*y),angle=j*2.39996323f;
                normals[i]=new Vector3(r*Mathf.Cos(angle),y,r*Mathf.Sin(angle));
            }
            return normals;
        }
        public ContactHull(SkinnedMeshRenderer skin,int bone,Vector3[] points) {
            anchor=skin.bones[bone];
            var toBone=skin.sharedMesh.bindposes[bone];
            for(int i=0;i<points.Length;i++)points[i]=toBone.MultiplyPoint3x4(points[i]);
            for(int i=0;i<normals.Length;i++){
                float edge=-1e20f;
                foreach(var point in points)edge=Mathf.Max(edge,Vector3.Dot(normals[i],point));
                offsets[i]=edge;
            }
        }

        public void CaptureFrame(AmadeusCompanion owner){
            // The head, shirt and skirt do not move during an arm IK solve.
            // Cache their animator-to-skin frame once across all trial poses.
            var inverse=anchor.worldToLocalMatrix;
            origin=inverse.MultiplyPoint3x4(owner.FromSkinPoint(owner.AnimatorPoint(Vector3.zero)));
            right=inverse.MultiplyVector(owner.FromSkinVector(owner.AnimatorVector(Vector3.right)));
            up=inverse.MultiplyVector(owner.FromSkinVector(owner.AnimatorVector(Vector3.up)));
            forward=inverse.MultiplyVector(owner.FromSkinVector(owner.AnimatorVector(Vector3.forward)));
            unitsPerMetre=right.magnitude;
        }
        public Vector3 ToLocal(Vector3 p){
            return origin+right*p.x+up*p.y+forward*p.z;
        }

        public float OverlapDepth(Vector3 center,float radius){
            float least=1e20f;
            for(int i=0;i<normals.Length;i++){
                float depth=offsets[i]+radius-Vector3.Dot(normals[i],center);
                if(depth<=0f)return 0f;
                least=Mathf.Min(least,depth);
            }
            return least;
        }

        public Vector3 SkinSeparation(Vector3 center,float radius){
            // The VRM head uses the avatar's uniform scale. TransformVector
            // carries both its current facing and that scale back to skin space.
            var local=anchor.InverseTransformPoint(center);
            float localRadius=(anchor.InverseTransformPoint(center+Vector3.up*radius)-local).magnitude;
            float smallest=1e20f;
            int nearest=0;
            for(int i=0;i<normals.Length;i++){
                float overlap=offsets[i]+localRadius-Vector3.Dot(normals[i],local);
                if(overlap<=0f)return Vector3.zero;
                if(overlap<smallest){smallest=overlap;nearest=i;}
            }
            return anchor.TransformVector(normals[nearest]*smallest);
        }
    }

    readonly AmadeusCompanion owner;
    readonly Chain[] chains=new Chain[4];
    readonly Surface[] surfaces;
    readonly Transform hips,neck;
    readonly ContactHull faceContact,shirtContact,skirtContact;
    int active=-1,lastFrame=-1,lastPick=-1;
    Vector2 lastPoint,press,wristOffset,filtered;
    float grabDepth;
    bool moved,scalpPressed;
    public int Active {get{return active;}}
    internal bool ArmReturning {get{
        float elapsed=Time.unscaledTime-Mathf.Max(chains[0].released,chains[1].released);
        return elapsed>=0f && elapsed<.27f;
    }}

    internal Vector3 SkinSphereSeparation(Vector3 skinWorld,float worldRadius){
        return faceContact==null ? Vector3.zero : faceContact.SkinSeparation(skinWorld,worldRadius);
    }

    internal Vector3 SkinGarmentSeparation(Vector3 skinWorld,float worldRadius){
        Vector3 shirt=shirtContact==null ? Vector3.zero : shirtContact.SkinSeparation(skinWorld,worldRadius);
        if(skirtContact==null || !owner.Wardrobe || !owner.Wardrobe.WearsMaid)return shirt;
        Vector3 skirt=skirtContact.SkinSeparation(skinWorld,worldRadius);
        return skirt.sqrMagnitude>shirt.sqrMagnitude ? skirt : shirt;
    }

    public ChibiLimbControl(AmadeusCompanion c) {
        owner=c;
        hips=c.Actor.GetBoneTransform(HumanBodyBones.Hips);
        neck=c.Actor.GetBoneTransform(HumanBodyBones.Neck);
        if(!neck)neck=c.Actor.GetBoneTransform(HumanBodyBones.UpperChest);
        if(!neck)neck=c.Actor.GetBoneTransform(HumanBodyBones.Chest);
        if(!neck)neck=c.Actor.GetBoneTransform(HumanBodyBones.Head);
        for(int i=0;i<4;i++){
            string side=(i%2==0)?"Left":"Right",part=(i<2)?"Arm":"Leg";
            Func<string,HumanBodyBones> id=name=>(HumanBodyBones)Enum.Parse(typeof(HumanBodyBones),side+name);
            chains[i]=new Chain{shoulder=i<2?c.Actor.GetBoneTransform(id("Shoulder")):null,
                upper=c.Actor.GetBoneTransform(id("Upper"+part)),lower=c.Actor.GetBoneTransform(id("Lower"+part)),
                end=c.Actor.GetBoneTransform(id(i<2?"Hand":"Foot")),visibleUpper=c.Vrm.Humanoid.GetBoneTransform(id("Upper"+part))};
        }
        var stance=c.Actor.GetComponent<QuietArrival>();
        if(stance)stance.VisitRelaxedPose((bone,pos,rot)=>{
            for(int i=0;i<2;i++){
                var arm=chains[i];
                if(bone==arm.upper)arm.relaxedUpper=rot;
                if(bone==arm.lower)arm.relaxedElbow=rot;
                if(bone==arm.end){arm.relaxedWrist=rot;arm.hasRelaxedArm=true;}
            }
        });
        surfaces=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>(true)
            .Where(r=>r.sharedMesh).Select(BuildSurface).ToArray();
        var face=surfaces.FirstOrDefault(s=>s.skin.sharedMesh.name.StartsWith("Face ·",StringComparison.Ordinal));
        if(face!=null){
            var mesh=face.skin.sharedMesh;
            faceContact=new ContactHull(face.skin,mesh.boneWeights[0].boneIndex0,mesh.vertices);
        }
        shirtContact=GarmentHull("Shirt |","Shirt dove white",HumanBodyBones.UpperChest);
        skirtContact=GarmentHull("White coat | gathered skirt","Wool crepe",HumanBodyBones.Hips);
    }
    ContactHull GarmentHull(string meshName,string fabric,HumanBodyBones joint){
        var anchor=owner.Vrm.Humanoid.GetBoneTransform(joint);
        if(!anchor)return null;
        foreach(var surface in surfaces){
            var skin=surface.skin;
            if(!skin.name.StartsWith(meshName,StringComparison.Ordinal))continue;
            int bone=Array.IndexOf(skin.bones,anchor);
            if(bone<0)continue;
            var mesh=skin.sharedMesh;
            var materials=skin.sharedMaterials;
            var ids=Enumerable.Range(0,mesh.subMeshCount)
                .Where(i=>i<materials.Length && materials[i] && materials[i].name.StartsWith(fabric,StringComparison.Ordinal))
                .SelectMany(i=>mesh.GetTriangles(i)).Distinct().ToArray();
            if(ids.Length>0){
                var points=mesh.vertices;
                return new ContactHull(skin,bone,ids.Select(i=>points[i]).ToArray());
            }
        }
        return null;
    }
    Surface BuildSurface(SkinnedMeshRenderer r) {
        var mesh=r.sharedMesh;
        var result=new Surface{skin=r,triangles=Enumerable.Range(0,mesh.subMeshCount).SelectMany(i=>mesh.GetTriangles(i)).ToArray()};
        string name=mesh.name;
        if(!(name.StartsWith("Coat sleeves") || name.StartsWith("Little hands") || name.StartsWith("Charcoal tights") || name.StartsWith("Round-toe shoes")))return result;
        var bones=r.bones;var which=new int[bones.Length];
        for(int i=0;i<bones.Length;i++) {
            which[i]=-1;
            for(Transform p=bones[i];p && which[i]<0;p=p.parent)
                for(int k=0;k<4;k++)if(p==chains[k].visibleUpper || p==chains[k].upper){which[i]=k;break;}
        }
        result.limb=mesh.boneWeights.Select(w=>which[w.boneIndex0]).ToArray();
        return result;
    }
    static float Segment(Vector2 p,Vector2 a,Vector2 b) {
        Vector2 ab=b-a;
        return Vector2.Distance(p,a+ab*Mathf.Clamp01(Vector2.Dot(p-a,ab)/Mathf.Max(1f,ab.sqrMagnitude)));
    }
    bool NearChain(Vector2 p) {
        float width=Mathf.Clamp(owner.Height*.072f,7f,130f);
        foreach(var chain in chains) {
            if(!chain.upper || !chain.lower || !chain.end)continue;
            var a=owner.View.WorldToScreenPoint(owner.AnimatorPoint(chain.upper.position));
            var b=owner.View.WorldToScreenPoint(owner.AnimatorPoint(chain.lower.position));
            var e=owner.View.WorldToScreenPoint(owner.AnimatorPoint(chain.end.position));
            if(e.z>0 && Mathf.Min(Segment(p,a,b),Segment(p,b,e))<width)return true;
        }
        return false;
    }
    static float TriangleHit(Vector3 origin,Vector3 direction,Vector3 a,Vector3 b,Vector3 c) {
        var ab=b-a;var ac=c-a;var h=Vector3.Cross(direction,ac);float det=Vector3.Dot(ab,h);
        if(Mathf.Abs(det)<1e-10f)return -1f;
        float inv=1f/det;var d=origin-a;float u=Vector3.Dot(d,h)*inv;
        if(u<0f || u>1f)return -1f;
        var q=Vector3.Cross(d,ab);float v=Vector3.Dot(direction,q)*inv;
        return v<0f || u+v>1f ? -1f : Vector3.Dot(ac,q)*inv;
    }
    static void Cast(Surface s,Mesh baked,Ray world,ref float nearest,ref int picked) {
        if(!s.skin || !s.skin.enabled || !s.skin.gameObject.activeInHierarchy)return;
        var pose=s.skin.transform;var inv=Quaternion.Inverse(pose.rotation);
        var local=new Ray(inv*(world.origin-pose.position),inv*world.direction);
        // In this player BakeMesh already includes the uniform avatar size.
        s.skin.BakeMesh(baked);
        if(!baked.bounds.IntersectRay(local))return;
        var vertices=baked.vertices;var tri=s.triangles;
        for(int i=0;i<tri.Length;i+=3) {
            int a=tri[i],b=tri[i+1],c=tri[i+2];
            float t=TriangleHit(local.origin,local.direction,vertices[a],vertices[b],vertices[c]);
            if(t<0 || t>=nearest)continue;
            nearest=t;picked=s.limb==null ? -1 : s.limb[a];
        }
    }
    public int Pick(Vector2 p) {
        if(lastFrame==Time.frameCount && (lastPoint-p).sqrMagnitude<.01f)return lastPick;
        lastPoint=p;lastFrame=Time.frameCount;lastPick=-1;
        if(p.x<0 || p.y<0 || p.x>=Screen.width || p.y>=Screen.height || !NearChain(p))return -1;
        Vector3 a=owner.View.ScreenToWorldPoint(new Vector3(p.x,p.y,0f));
        Vector3 b=owner.View.ScreenToWorldPoint(new Vector3(p.x,p.y,1f));
        // BakeMesh reads the current skin, which can already have been
        // retargeted since the last visible render. Cast in its own space.
        var ray=new Ray(owner.FromSkinPoint(a),owner.FromSkinVector((b-a).normalized));var baked=new Mesh();float depth=1e8f;
        try {
            foreach(var s in surfaces)if(s.limb!=null)Cast(s,baked,ray,ref depth,ref lastPick);
            if(lastPick>=0)foreach(var s in surfaces)if(s.limb==null)Cast(s,baked,ray,ref depth,ref lastPick);
        } finally {UnityEngine.Object.Destroy(baked);}
        return lastPick;
    }
    public bool BlocksDrag(Vector2 p){return active>=0 || Pick(p)>=0;}

    internal bool HitsAvatar(Vector2 point) {
        if(!new Rect(0,0,Screen.width,Screen.height).Contains(point))return false;
        var ray=owner.View.ScreenPointToRay(point);
        ray=new Ray(owner.FromSkinPoint(ray.origin),owner.FromSkinVector(ray.direction));
        var baked=new Mesh();
        float nearest=1e30f;
        int unused=-1;
        try {
            foreach(var surface in surfaces) {
                Cast(surface,baked,ray,ref nearest,ref unused);
                if(nearest<1e30f)return true;
            }
            return false;
        } finally {UnityEngine.Object.Destroy(baked);}
    }

    // Sample a visible point on the requested chain, including a partially framed sleeve.
    internal Vector2 Anchor(int index) {
        if(index>=0 && index<chains.Length) {
            var c=chains[index];var cam=owner.View;
            if(c.upper && c.lower && c.end) {
                var a=cam.WorldToScreenPoint(owner.AnimatorPoint(c.upper.position));
                var b=cam.WorldToScreenPoint(owner.AnimatorPoint(c.lower.position));
                var e=cam.WorldToScreenPoint(owner.AnimatorPoint(c.end.position));
                foreach(float t in new[]{1f,.86f,.66f,.50f,.38f,.25f,.12f}) {
                    Vector2 p=t>=.5f ? Vector3.Lerp(b,e,t*2f-1f) : Vector3.Lerp(a,b,t*2f);
                    if(Pick(p)==index)return p;
                }
            }
        }
        return new Vector2(-10000f,-10000f);
    }
    public static bool OwnsNativeHands(Animator a) {
        var c=AmadeusCompanion.Current;
        return c && c.Actor==a && c.Limbs!=null;
    }
    internal bool StartsHairTouch(Vector2 point) {
        return active<0 && owner.AtHead(point) && owner.FaceTapAt(point)==0 && owner.CheekAt(point)==0 && Pick(point)<0;
    }
    // The close-up handler otherwise creates a hair collider and sets HairStroke
    // for every held click anywhere in the window, even on a wrist or a menu.
    public static bool NativeHairHeld(int button,Animator actor) {
        bool held=Input.GetMouseButton(button);
        var c=AmadeusCompanion.Current;
        if(!c || c.Actor!=actor || c.Limbs==null || button!=0)return held;
        var limbs=c.Limbs;Vector2 p=Input.mousePosition;
        if(!held)limbs.scalpPressed=false;
        else if(Input.GetMouseButtonDown(button))limbs.scalpPressed=!MenuActions.IsMovementBlocked() && limbs.StartsHairTouch(p);
        return held && limbs.scalpPressed && limbs.active<0 && c.AtHead(p);
    }
    public static void NativeHairAnimation(Animator actor,int parameter,bool value) {
        // The companion owns Kurisu's head-pat expression and pose. Her real
        // scalp press still reaches native spring contact via NativeHairHeld.
        actor.SetBool(parameter,value && !OwnsNativeHands(actor));
    }
    void Begin(int index,Vector2 p) {
        active=index;var c=chains[index];moved=false;press=filtered=p;c.released=-10f;
        c.elbowAxis=Vector3.zero;
        if(index<2 && !c.hasRelaxedArm){
            c.relaxedUpper=c.upper.localRotation;c.relaxedElbow=c.lower.localRotation;c.relaxedWrist=c.end.localRotation;
        }
        c.upperLength=c.lower.localPosition.magnitude;c.lowerLength=c.end.localPosition.magnitude;
        var end=owner.View.WorldToScreenPoint(owner.AnimatorPoint(c.end.position));grabDepth=end.z;wristOffset=(Vector2)end-p;
    }
    void Release(float now) {
        if(active<0)return;
        if(moved)chains[active].released=now;
        active=-1;moved=false;
    }
    public void Step(Vector2 cursor,bool down,bool held,bool up,bool allowed) {
        foreach(var chain in chains)chain.ClearPrevious();
        float now=Time.unscaledTime;
        bool free=allowed && !owner.Actor.GetBool("isDragging") && !owner.Actor.GetBool("isDancing");
        if(active>=0 && (up || !held || !free))Release(now);
        if(down && free && active<0) {
            int hit=Pick(cursor);if(hit>=0)Begin(hit,cursor);
        }
        if(active>=0 && held) {
            float threshold=Mathf.Clamp(owner.Height*.005f,2.5f,7f);
            if((cursor-press).sqrMagnitude>threshold*threshold)moved=true;
            if(moved) {
                filtered=Vector2.Lerp(filtered,cursor,1-Mathf.Exp(-28f*Time.unscaledDeltaTime));
                var screen=filtered+wristOffset;
                Aim(chains[active],owner.FromAnimatorPoint(owner.View.ScreenToWorldPoint(new Vector3(screen.x,screen.y,grabDepth))));
            }
        }
        for(int i=0;i<4;i++)if(i!=active)chains[i].Return(now);
    }
    void Aim(Chain chain,Vector3 goal) {
        var u=chain.upper;var l=chain.lower;var e=chain.end;
        chain.CaptureBase();
        // The native humanoid animator also translates leg joints during idle.
        // Keep the grasped segments at their initial length until release.
        l.localPosition=chain.baseJoint.normalized*chain.upperLength;
        e.localPosition=chain.baseTip.normalized*chain.lowerLength;
        Vector3 root=u.position,first=l.position-root,second=e.position-l.position;
        float a=first.magnitude,b=second.magnitude;if(Mathf.Min(a,b)<.00001f)return;
        bool arm=active<2;
        // Build an anatomical frame from the chest. The bend direction follows
        // the character even in a seated, tilted or side-facing pose.
        Vector3 up=neck && hips ? (neck.position-hips.position).normalized : owner.Actor.transform.up;
        Vector3 left=chains[0].upper.position-chains[1].upper.position;
        left=(left-up*Vector3.Dot(left,up)).normalized;
        Vector3 forward=Vector3.Cross(up,left).normalized;
        Vector3 outward=active%2==0?left:-left;
        float span=a+b;
        Vector3 restReach=first+second;
        float travel=Vector3.Distance(goal,e.position)/span;
        float engage=Mathf.SmoothStep(0,1,travel/.24f);
        if(arm && chain.shoulder){
            // Share an elevated reach between the clavicle and humerus. Keep
            // the target fixed while the outer end of the shoulder rises.
            var direction=(goal-root).normalized;
            float requested=Mathf.Acos(Mathf.Clamp(Vector3.Dot(direction,-up),-1f,1f))*GazeRange.DegreesPerRadian;
            float existing=Mathf.Acos(Mathf.Clamp(Vector3.Dot(first.normalized,-up),-1f,1f))*GazeRange.DegreesPerRadian;
            float lift=Mathf.Clamp((requested-Mathf.Max(34f,existing))*.27f,0f,25f)*engage;
            // Adduction to the chin happens in front of the chest. Elevating
            // the collarbone as on an outward raise drives the sleeve into the jaw.
            lift*=Mathf.SmoothStep(.15f,1f,Mathf.Clamp01(Vector3.Dot(direction,outward)*1.8f+.12f));
            float aboveShoulder=Mathf.Clamp01(Vector3.Dot(direction,up)/.40f);
            lift*=Mathf.Lerp(1f,.46f,Mathf.SmoothStep(0f,1f,aboveShoulder));
            // The scapula and clavicle also come forward when reaching across
            // the body. That gives the sleeve room without moving the wrist
            // sideways from the pointer just to clear the middle of the shirt.
            float across=Mathf.Clamp01(-Vector3.Dot(goal-root,outward)/(span*.32f));
            float protract=23f*Mathf.SmoothStep(0f,1f,across)*engage;
            chain.shoulder.rotation=Quaternion.AngleAxis(protract,Vector3.Cross(outward,forward))*
                Quaternion.AngleAxis(lift,Vector3.Cross(outward,up))*chain.shoulder.rotation;
            root=u.position;
        }
        Vector3 target=(goal-root)/span;
        if(target.sqrMagnitude>2.25f)target=target.normalized*1.5f;
        float side=Vector3.Dot(target,outward),height=Vector3.Dot(target,up),depth=Vector3.Dot(target,forward);
        if(arm) {
            side=Mathf.Clamp(side,-.46f,1f);
            height=Mathf.Clamp(height,-1f,.57f);
            // As the wrist passes in front of the shirt, give the forearm room
            // to bend in depth even though the mouse moves on a flat screen.
            depth=Mathf.Clamp(depth+Mathf.Min(travel,.9f)*.24f+Mathf.Max(0,-side)*.46f,-.18f,.9f);
        } else {
            height=Mathf.Clamp(height,-1f,-.27f);
            side=Mathf.Clamp(side,-.10f,.10f-height*.68f);
            depth=Mathf.Clamp(depth+Mathf.Max(0,height+.90f)*.70f,-.20f,.85f);
        }
        Vector3 reach=(outward*side+up*height+forward*depth)*span;
        if(reach.sqrMagnitude<1e-10f || (!arm && restReach.sqrMagnitude<1e-10f))return;
        Vector3 axis=reach.normalized;
        // The cosine rule limits actual elbow/knee flexion independently of
        // upper/lower bone lengths. A small extension margin avoids locked joints.
        float minReach=Mathf.Sqrt(a*a+b*b+2*a*b*Mathf.Cos((arm?106f:92f)/GazeRange.DegreesPerRadian));
        float length=Mathf.Clamp(reach.magnitude,minReach,span*.998f);
        if(arm){
            if(faceContact!=null)faceContact.CaptureFrame(owner);
            if(shirtContact!=null)shirtContact.CaptureFrame(owner);
            if(skirtContact!=null && owner.Wardrobe && owner.Wardrobe.WearsMaid)skirtContact.CaptureFrame(owner);
            Vector3 flexToward=forward-outward*.24f;
            PoseArm(chain,axis,length,flexToward,a,b);
            if(ArmIntrusion(chain,span)>0f)
                ClearArmReach(chain,axis*length,goal,forward,up,outward,flexToward,a,b);
        }else{
            Vector3 restAxis=restReach.normalized,neutralPole=forward+outward*.12f;
            Vector3 pole=neutralPole-restAxis*Vector3.Dot(neutralPole,restAxis);
            if(pole.sqrMagnitude<.01f)pole=outward-restAxis*Vector3.Dot(outward,restAxis);
            // Transport the knee bend plane with the reach to avoid a flip
            // when the target passes the forward guide.
            Vector3 restBend=first-restAxis*Vector3.Dot(first,restAxis);
            if(restBend.magnitude>a*.26f && Vector3.Dot(restBend,pole)>0)pole=restBend;
            Vector3 bend=Quaternion.FromToRotation(restAxis,axis)*pole.normalized;
            float along=(a*a-b*b+length*length)/(2f*length);
            Vector3 joint=root+axis*along+bend.normalized*Mathf.Sqrt(Mathf.Max(0,a*a-along*along));
            Quaternion restEnd=e.rotation;
            u.rotation=Quaternion.FromToRotation(first,joint-root)*u.rotation;
            l.rotation=Quaternion.FromToRotation(e.position-l.position,root+axis*length-l.position)*l.rotation;
            float endAngle=2*Mathf.Acos(Mathf.Clamp01(Mathf.Abs(Quaternion.Dot(e.rotation,restEnd))))*GazeRange.DegreesPerRadian;
            float easing=Mathf.Min(.72f,32f/Mathf.Max(1f,endAngle));
            e.rotation=Quaternion.Slerp(e.rotation,restEnd,easing);
        }
        u.localRotation=Quaternion.Slerp(chain.baseU,u.localRotation,engage);
        l.localRotation=Quaternion.Slerp(chain.baseL,l.localRotation,engage);
        e.localRotation=Quaternion.Slerp(chain.baseE,e.localRotation,engage);
        if(chain.shoulder)chain.offsetShoulder=Quaternion.Inverse(chain.baseShoulder)*chain.shoulder.localRotation;
        chain.offsetU=Quaternion.Inverse(chain.baseU)*u.localRotation;chain.offsetL=Quaternion.Inverse(chain.baseL)*l.localRotation;
        chain.offsetE=Quaternion.Inverse(chain.baseE)*e.localRotation;
        chain.offsetJoint=l.localPosition-chain.baseJoint;chain.offsetTip=e.localPosition-chain.baseTip;
        chain.Remember();
    }

    float ArmIntrusion(Chain arm,float span){
        Vector3 shoulder=arm.upper.position,elbow=arm.lower.position,wrist=arm.end.position;
        Vector3 direction=arm.end.TransformDirection(Quaternion.Inverse(arm.relaxedWrist)*arm.end.localPosition.normalized);
        Vector3 palm=wrist+direction*(span*.090f);
        bool puff=owner.Wardrobe && owner.Wardrobe.WearsMaid;
        float depth=Mathf.Max(ArmIntrusion(faceContact,shoulder,elbow,wrist,palm,span,true,puff),
                              ArmIntrusion(shirtContact,shoulder,elbow,wrist,palm,span,false,puff));
        if(puff)depth=Mathf.Max(depth,ArmIntrusion(skirtContact,shoulder,elbow,wrist,palm,span,false,puff));
        return depth;
    }
    static float ArmIntrusion(ContactHull hull,Vector3 shoulder,Vector3 elbow,Vector3 wrist,Vector3 palm,
                              float span,bool head,bool puff){
        if(hull==null)return 0f;
        // Radii follow the authored palm, sleeve and cuff sections. The upper
        // arm needs its own test even when the whole hand is clear of the jaw.
        shoulder=hull.ToLocal(shoulder);elbow=hull.ToLocal(elbow);
        wrist=hull.ToLocal(wrist);palm=hull.ToLocal(palm);
        float unit=hull.unitsPerMetre*span;
        float depth=Mathf.Max(hull.OverlapDepth(palm,unit*.105f),hull.OverlapDepth(wrist,unit*.144f));
        depth=Mathf.Max(depth,hull.OverlapDepth(Vector3.Lerp(wrist,elbow,.33f),unit*.15f));
        depth=Mathf.Max(depth,hull.OverlapDepth(Vector3.Lerp(wrist,elbow,.68f),unit*.15f));
        depth=Mathf.Max(depth,hull.OverlapDepth(elbow,unit*.153f));
        depth=Mathf.Max(depth,hull.OverlapDepth(Vector3.Lerp(shoulder,elbow,.72f),unit*.158f));
        depth=Mathf.Max(depth,hull.OverlapDepth(Vector3.Lerp(shoulder,elbow,.50f),unit*(puff ? .216f : .17f)));
        if(head)depth=Mathf.Max(depth,hull.OverlapDepth(Vector3.Lerp(shoulder,elbow,.40f),unit*.17f));
        return depth/unit;
    }

    // Body-local directions, ordered from a forward reach to an open elbow at
    // the side. Also cover a raised wrist when the current pose crowds the jaw.
    static readonly Vector3[] clearDirections={
        new Vector3(.65f,-.38f,1f),new Vector3(1f,-.25f,.68f),new Vector3(.70f,-.77f,.60f),
        new Vector3(1f,0f,.2f),new Vector3(.7f,-1f,.2f),new Vector3(1f,.35f,.42f)
    };
    // Small detours in the plane of the chest, in arm spans. Check both
    // sides of the pointer and just below the chin before a larger retreat.
    static readonly Vector2[] nearTarget={
        new Vector2(0f,-.10f),new Vector2(.12f,-.04f),new Vector2(-.10f,-.08f),
        new Vector2(.19f,-.10f),new Vector2(0f,-.22f),new Vector2(.24f,.02f)
    };

    float PlaceArm(Chain arm,Vector3 reach,Vector3 flexToward,float a,float b,bool easeSwivel=false){
        float minReach=Mathf.Sqrt(a*a+b*b+2f*a*b*Mathf.Cos(106f/GazeRange.DegreesPerRadian));
        var axis=reach.normalized;
        PoseArm(arm,axis,Mathf.Clamp(reach.magnitude,minReach,(a+b)*.998f),flexToward,a,b);
        float least=ArmIntrusion(arm,a+b);
        if(least<=0f)return 0f;
        // The bent elbow can swivel around a stationary wrist target. This
        // keeps a hand on the requested chest point without pinning the elbow
        // against the shirt; shoulder twist still has the usual axial limit.
        var neutral=arm.upper.rotation;
        var best=neutral;
        var reference=arm.upper.parent.rotation*arm.relaxedUpper;
        var inverse=Quaternion.Inverse(reference);
        for(int sign=-1;sign<=1;sign+=2){
            var turned=inverse*(Quaternion.AngleAxis(sign*34f,axis)*neutral);
            arm.upper.rotation=reference*LimitShoulderTwist(turned,arm.lower.localPosition.normalized,inverse*axis);
            float depth=ArmIntrusion(arm,a+b);
            if(depth<least){least=depth;best=arm.upper.rotation;}
            if(least<=0f)break;
        }
        if(easeSwivel && least<=0f){
            var blocked=neutral;
            for(int i=0;i<5;i++){
                var middle=Quaternion.Slerp(blocked,best,.5f);
                arm.upper.rotation=middle;
                if(ArmIntrusion(arm,a+b)>0f)blocked=middle;else best=middle;
            }
        }
        arm.upper.rotation=best;
        return least;
    }

    void ClearArmReach(Chain arm,Vector3 reach,Vector3 goal,Vector3 forward,Vector3 up,Vector3 outward,Vector3 flexToward,float a,float b){
        float span=a+b,extension=span*.998f;
        if(PlaceArm(arm,reach,flexToward,a,b,true)<=0f)return;
        // Keep the screen-plane part of the reach while bringing the hand
        // around the jaw. At full extension it can slide down its underside.
        Vector3 planar=reach-forward*Vector3.Dot(reach,forward);
        Vector3 inFront=planar+forward*Mathf.Sqrt(Mathf.Max(0f,extension*extension-planar.sqrMagnitude));
        Vector3 safe=inFront;
        float intrusion=PlaceArm(arm,safe,flexToward,a,b);
        Vector2 pointer=owner.View.WorldToScreenPoint(owner.AnimatorPoint(goal));
        if(intrusion>0f){
            reach=inFront;
            float nearest=1e20f;
            foreach(var offset in nearTarget){
                var projected=planar+(outward*offset.x+up*offset.y)*span;
                if(projected.sqrMagnitude>=extension*extension)continue;
                var trial=projected+forward*Mathf.Sqrt(extension*extension-projected.sqrMagnitude);
                if(PlaceArm(arm,trial,flexToward,a,b)>0f)continue;
                Vector2 wrist=owner.View.WorldToScreenPoint(owner.AnimatorPoint(arm.end.position));
                float error=(wrist-pointer).sqrMagnitude;
                if(error<nearest){nearest=error;safe=trial;intrusion=0f;}
            }
            // Foreshorten along the user's projected direction first. Dragging
            // high out to the side should keep its upward angle on the screen.
            for(int i=1;i<=3 && intrusion>0f;i++){
                Vector3 projected=planar*(1f-i*.19f);
                safe=projected+forward*Mathf.Sqrt(extension*extension-projected.sqrMagnitude);
                intrusion=PlaceArm(arm,safe,flexToward,a,b);
            }
        }
        if(intrusion>0f){
            float side=Vector3.Dot(planar,outward)/span;
            // Keep the elbow on this side of the rib cage while the hand
            // travels towards the midline. A lower elbow frees the upper sleeve.
            safe=(forward+outward*Mathf.Max(.32f,side)-up*.54f).normalized*extension;
            float least=PlaceArm(arm,safe,flexToward,a,b);
            if(least>0f){
                float nearest=1e20f;
                foreach(var direction in clearDirections){
                    Vector3 trial=(outward*direction.x+up*direction.y+forward*direction.z).normalized*extension;
                    float depth=PlaceArm(arm,trial,flexToward,a,b);
                    Vector2 wrist=owner.View.WorldToScreenPoint(owner.AnimatorPoint(arm.end.position));
                    float error=(wrist-pointer).sqrMagnitude;
                    if(depth<least || (Mathf.Abs(depth-least)<.0001f && error<nearest)){
                        least=depth;nearest=error;safe=trial;
                    }
                }
                // A contact around the socket itself can be unavoidable in a
                // compressed pose. Keep the best attainable clearance there.
                if(least>0f){PlaceArm(arm,safe,flexToward,a,b);return;}
            }
        }
        // Keep a known clear pose at the outside end of the interval. The
        // final solve shares the ordinary elbow hinge and shoulder twist limit.
        for(int i=0;i<7;i++){
            Vector3 trial=(reach+safe)*.5f;
            if(PlaceArm(arm,trial,flexToward,a,b)>0f)reach=trial;
            else safe=trial;
        }
        PlaceArm(arm,safe,flexToward,a,b,true);
    }

    // Bend the elbow in its own anatomical plane. Then aim that hinged chain
    // with the shoulder; rotating two independent segments to a pole lets the
    // elbow bend sideways as the wrist crosses the shoulder.
    static void PoseArm(Chain c,Vector3 axis,float length,Vector3 flexToward,float a,float b){
        var upperReference=c.upper.parent.rotation*c.relaxedUpper;
        var toReference=Quaternion.Inverse(upperReference);
        Vector3 humerus=c.lower.localPosition.normalized;
        Vector3 forearm=c.relaxedElbow*c.end.localPosition.normalized;
        if(c.elbowAxis.sqrMagnitude<.5f){
            Vector3 tangent=toReference*flexToward;
            var hinge=Vector3.Cross(forearm,tangent);
            if(hinge.sqrMagnitude<.01f)hinge=Vector3.Cross(forearm,humerus);
            if(hinge.sqrMagnitude<.000001f)hinge=Vector3.Cross(forearm,
                Mathf.Abs(forearm.y)>.75f ? Vector3.right : Vector3.up);
            c.elbowAxis=hinge.normalized;
        }
        // The sculpt has a small carrying angle at rest. Solve the cosine
        // rule about the calibrated hinge without straightening it sideways.
        float cosine=(length*length-a*a-b*b)/(2f*a*b);
        float x=Vector3.Dot(humerus,forearm);
        float y=Vector3.Dot(humerus,Vector3.Cross(c.elbowAxis,forearm));
        float plane=Mathf.Sqrt(x*x+y*y);
        float flex=Mathf.Atan2(y,x)+Mathf.Acos(Mathf.Clamp(cosine/Mathf.Max(.001f,plane),-1f,1f));
        float degrees=Mathf.Max(0f,flex*GazeRange.DegreesPerRadian);
        var curl=Quaternion.AngleAxis(degrees,c.elbowAxis);
        var folded=humerus*a+(curl*forearm)*b;
        var target=toReference*axis;
        var swing=Quaternion.FromToRotation(folded,target);
        c.upper.rotation=upperReference*LimitShoulderTwist(swing,humerus,target);
        c.lower.localRotation=curl*c.relaxedElbow;
        // A soft extension opposite the elbow bend keeps the mitten attached
        // to its cuff without an independent axial roll of the wrist.
        var wristAxis=Quaternion.Inverse(c.relaxedElbow)*c.elbowAxis;
        c.end.localRotation=Quaternion.AngleAxis(-Mathf.Min(22f,degrees*.23f),wristAxis)*c.relaxedWrist;
    }

    // Rotating the solved arm about its shoulder-to-hand line leaves the
    // hand target and elbow hinge intact. Use that freedom to ease excess
    // axial rotation before it winds up the shoulder and sleeve.
    static Quaternion LimitShoulderTwist(Quaternion swing,Vector3 humerus,Vector3 reach){
        var vector=new Vector3(swing.x,swing.y,swing.z);
        float axial=Vector3.Dot(vector,humerus);
        float twist=2f*Mathf.Atan2(axial,swing.w)*GazeRange.DegreesPerRadian;
        if(Mathf.Abs(twist)<=38f)return swing;
        // Solve the projected quaternion half-angle after an additional roll
        // about reach. The nearer of the two quaternion signs is equivalent.
        float wanted=Mathf.Sign(twist)*.3443276f; // tan(38 degrees / 2)
        float slope=Vector3.Dot(swing.w*reach+Vector3.Cross(reach,vector),humerus);
        float sine=wanted*swing.w-axial;
        float cosine=slope+wanted*Vector3.Dot(reach,vector);
        if(cosine<0f){sine=-sine;cosine=-cosine;}
        float correction=2f*Mathf.Atan2(sine,cosine)*GazeRange.DegreesPerRadian;
        return Quaternion.AngleAxis(Mathf.Clamp(correction,-36f,36f),reach)*swing;
    }
}
