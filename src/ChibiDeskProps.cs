using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

// The props use the same atlas as the cursor icons. All mesh dimensions are in
// the authored chibi's metres; both the targets and props scale with the avatar.
internal sealed class ChibiDeskProps
{
    readonly AmadeusCompanion owner;
    const float FullTurn=6.2831853f;
    readonly Transform shoulderL,shoulderR,elbowR,wristR,hips,chest,skinWrist;
    readonly Transform lThigh,rThigh,lKnee,rKnee,skinLThigh,skinRThigh,skinLKnee,skinRKnee;
    readonly GameObject[] objects=new GameObject[2];
    readonly Mesh[] meshes=new Mesh[2];
    Transform screenHinge;
    Mesh screenMesh;
    GameObject chair;
    Transform lowerFrame;
    Mesh seatMesh,legMesh;
    Texture2D atlas;
    Material surface;
    internal int Active {get;private set;}
    float started, pausedAt=-1f;
    internal float Age {get{return Active<0 ? 0f : (pausedAt>=0f ? pausedAt : Time.unscaledTime)-started;}}
    internal void PauseNotebook(bool pause){
        if(Active!=3)return;
        if(pause && pausedAt<0f)pausedAt=Time.unscaledTime;
        else if(!pause && pausedAt>=0f){started+=Time.unscaledTime-pausedAt;pausedAt=-1f;}
    }
    internal void CloseNotebookForPerch(){
        if(Active!=3)return;
        PauseNotebook(false);
        if(Age<6.65f)started=Time.unscaledTime-6.65f;
    }

    internal ChibiDeskProps(AmadeusCompanion companion) {
        owner=companion;Active=-1;
        var actor=owner.Actor;
        shoulderL=actor.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        shoulderR=actor.GetBoneTransform(HumanBodyBones.RightUpperArm);
        elbowR=actor.GetBoneTransform(HumanBodyBones.RightLowerArm);
        wristR=actor.GetBoneTransform(HumanBodyBones.RightHand);
        hips=actor.GetBoneTransform(HumanBodyBones.Hips);
        chest=actor.GetBoneTransform(HumanBodyBones.UpperChest) ?? actor.GetBoneTransform(HumanBodyBones.Chest);
        skinWrist=owner.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.RightHand);
        lThigh=actor.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        rThigh=actor.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        lKnee=actor.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        rKnee=actor.GetBoneTransform(HumanBodyBones.RightLowerLeg);
        var human=owner.Vrm.Humanoid;
        skinLThigh=human.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        skinRThigh=human.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        skinLKnee=human.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
        skinRKnee=human.GetBoneTransform(HumanBodyBones.RightLowerLeg);
    }
    internal Texture2D Atlas {
        get{
            if(!atlas){
                using(var input=typeof(ChibiDeskProps).Assembly.GetManifestResourceStream("Kurisu.DeskProps.png"))
                using(var data=new MemoryStream()){
                    input.CopyTo(data);atlas=new Texture2D(2,2,TextureFormat.RGBA32,true);
                    atlas.LoadImage(data.ToArray());atlas.wrapMode=TextureWrapMode.Clamp;
                    atlas.filterMode=FilterMode.Trilinear;atlas.anisoLevel=4;
                }
            }
            return atlas;
        }
    }
    internal static Rect IconUV(int slot){return new Rect(slot*192f/1024f,.75f,192f/1024f,.25f);}
    float Scale {get{return (Vector3.Distance(shoulderR.position,elbowR.position)+
                                Vector3.Distance(elbowR.position,wristR.position))/.525f;}}
    Quaternion Torso {
        get{
            var up=(chest.position-hips.position).normalized;
            var left=shoulderL.position-shoulderR.position;
            return Quaternion.LookRotation(Vector3.Cross(left,up),up);
        }
    }
    // Both palm targets and the notebook bottom use the same plane through the
    // two thighs. Sample the normalized rig for IK and the rendered VRM rig for
    // placement after UniVRM retargets the pose.
    Vector3 LapPoint(Transform joint,Transform skinJoint,bool rendered,bool haveSkin){
        if(!rendered)return joint.position;
        return haveSkin ? owner.SkinPoint(skinJoint.position) : owner.AnimatorPoint(joint.position);
    }
    Quaternion RenderRotation(Quaternion actorRotation){
        return Quaternion.LookRotation(owner.AnimatorVector(actorRotation*Vector3.forward),
            owner.AnimatorVector(actorRotation*Vector3.up));
    }
    void Lap(bool rendered,out Vector3 center,out Quaternion rotation){
        bool skin=rendered && skinLThigh && skinLKnee && skinRThigh && skinRKnee;
        var a=LapPoint(lThigh,skinLThigh,rendered,skin);var b=LapPoint(rThigh,skinRThigh,rendered,skin);
        var c=LapPoint(lKnee,skinLKnee,rendered,skin);var d=LapPoint(rKnee,skinRKnee,rendered,skin);
        var left=Vector3.Lerp(a-b,c-d,.61f).normalized;
        var along=(c+d-a-b)*.5f;
        var forward=along-left*Vector3.Dot(along,left);
        var up=Vector3.Cross(left,forward).normalized;
        var seatRotation=owner.Reactions.SeatRotation;
        if(rendered)seatRotation=RenderRotation(seatRotation);
        var normal=seatRotation*Vector3.up;
        if(Vector3.Dot(up,normal)<0f)up=-up;
        // On the first descent frames the thighs are still vertical. The
        // notebook opens only after the thighs carry its weight.
        if(forward.sqrMagnitude<1e-8f || Vector3.Dot(up,normal)<.40f){
            up=normal;forward=seatRotation*Vector3.forward;
        }
        rotation=Quaternion.LookRotation(-forward,up)*Quaternion.Euler(0,-8f,0);
        center=Vector3.Lerp((a+b)*.5f,(c+d)*.5f,.63f)+up*(.082f*Scale);
    }
    internal Vector3 KeyboardPoint(float side){
        Vector3 center;Quaternion rotation;Lap(false,out center,out rotation);
        // Front and back in the mesh are defined from the user's point of view:
        // hinge toward the knees, home row on the torso side of it.
        return center+rotation*(new Vector3(.157f*Mathf.Clamp(side,-1,1),.034f,.027f)*Scale);
    }
    static readonly Vector3 WristToCan=new Vector3(.057f,.022f,-.044f);
    static Quaternion Tip(float sip){return Quaternion.Euler(38f*sip,0,-23f*sip);}
    internal Vector3 DrinkGrip(float sip){
        var frame=Torso;var scale=Scale;
        var rest=shoulderR.position+frame*(new Vector3(.043f,-.300f,-.188f)*scale);
        // Place the opening at her lips, maintaining a fixed offset between
        // palm and can. The arm solver may still stop short of its reach limit.
        var lip=owner.MouthForPose;
        var raised=lip+frame*((new Vector3(-.010f,0,-.013f)-WristToCan-Tip(1f)*new Vector3(0,.125f,.040f))*scale);
        return Vector3.Lerp(rest,raised,Mathf.Clamp01(sip));
    }
    internal void Start(int index){
        if(index!=2 && index!=3)return;
        // Handing over the same notebook keeps her in the seat she already occupies.
        if(index==3 && Active==3)return;
        Stop();
        if(!shoulderL || !shoulderR || !elbowR || !wristR || !hips || !chest)return;
        if(index==3 && (!lThigh || !rThigh || !lKnee || !rKnee))return;
        int i=index-2;
        if(!objects[i]){
            if(!surface){
                var shader=Shader.Find("Unlit/Texture");
                if(!shader || !shader.isSupported)shader=Shader.Find("Sprites/Default");
                if(!shader || !shader.isSupported)return;
                surface=new Material(shader){name="Kurisu desk equipment",mainTexture=Atlas};
            }
            var mesh=i==0?Can():Notebook(false);meshes[i]=mesh;
            var obj=objects[i]=new GameObject(i==0?"Kurisu Dr Pepper":"Kurisu notebook");
            var skin=owner.Actor.GetComponentInChildren<SkinnedMeshRenderer>();
            obj.layer=skin ? skin.gameObject.layer : owner.Actor.gameObject.layer;
            AddSurface(obj,mesh);
            if(i==1){
                var lid=new GameObject("Notebook hinge and display");lid.layer=obj.layer;
                screenHinge=lid.transform;screenHinge.SetParent(obj.transform,false);
                screenHinge.localPosition=new Vector3(0,.024f,-.158f);
                screenMesh=Notebook(true);AddSurface(lid,screenMesh);
                chair=new GameObject("Kurisu study chair");chair.layer=obj.layer;
                seatMesh=ChairSeat();AddSurface(chair,seatMesh);
                var frame=new GameObject("Chair legs");frame.layer=obj.layer;lowerFrame=frame.transform;
                lowerFrame.SetParent(chair.transform,false);legMesh=ChairLegs();AddSurface(frame,legMesh);
                chair.SetActive(false);
            }
        }
        Active=index;started=Time.unscaledTime;objects[i].SetActive(true);Place();
    }
    internal void Step(){
        if(Active<0)return;
        if(Age>(Active==2 ? 4.8f : 8f)){Stop();return;}
        Place();
    }
    void AddSurface(GameObject piece,Mesh mesh){
        piece.AddComponent<MeshFilter>().sharedMesh=mesh;
        var render=piece.AddComponent<MeshRenderer>();render.sharedMaterial=surface;
        render.shadowCastingMode=ShadowCastingMode.Off;render.receiveShadows=false;
    }
    void Place(){
        var t=objects[Active-2].transform;
        float remaining=(Active==2 ? 4.8f : 8f)-Age;
        float appear=Mathf.SmoothStep(.18f,1f,Mathf.Clamp01(Mathf.Min(Age/.16f,remaining/.20f)));
        t.localScale=Vector3.one*(Scale*appear);
        if(Active==2){
            var wrist=skinWrist ? owner.SkinPoint(skinWrist.position) : owner.AnimatorPoint(wristR.position);
            var frame=RenderRotation(Torso);
            float sip=owner.Reactions!=null ? owner.Reactions.Sip : 0f;
            t.SetPositionAndRotation(wrist+frame*(WristToCan*Scale),frame*Tip(sip));
            // UniVRM's retargeted hand can differ slightly from the normalized
            // wrist that was solved. Let the can roll in the palm at lip contact.
            if(sip>.72f){
                var opening=t.TransformPoint(new Vector3(0,.121f,.029f));
                var error=owner.FaceTapWorld(2)-opening;
                float limit=.034f*Scale;
                float reach=Mathf.Min(1f,limit/Mathf.Max(.00001f,error.magnitude));
                t.position+=error*(reach*Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.72f,1f,sip)));
            }
        }else{
            var pose=owner.Reactions;
            if(pose==null || pose.Kind!=ChibiReactionKind.Type){
                t.gameObject.SetActive(false);chair.SetActive(false);return;
            }
            float age=Age;
            bool seeChair=!pose.AlreadySeated;
            if(chair.activeSelf!=seeChair)chair.SetActive(seeChair);
            if(seeChair)PlaceChair(age,pose);
            bool onLap=age>1.02f && age<7.19f;
            if(t.gameObject.activeSelf!=onLap)t.gameObject.SetActive(onLap);
            if(!onLap)return;
            Vector3 center;Quaternion rotation;Lap(true,out center,out rotation);
            float settle=Phase(age,1.02f,1.27f)*(1f-Phase(age,6.98f,7.19f));
            t.localScale=Vector3.one*(Scale*settle);
            t.SetPositionAndRotation(center,rotation);
            float opened=Phase(age,1.12f,1.56f)*(1f-Phase(age,6.65f,7.03f));
            screenHinge.localRotation=Quaternion.Euler(103f*(1f-opened),0,0);
        }
    }
    static float Phase(float age,float start,float end){
        return Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(start,end,age));
    }
    void PlaceChair(float age,ChibiReactions pose){
        var rot=RenderRotation(pose.SeatRotation);
        var up=rot*Vector3.up;
        var seat=owner.AnimatorPoint(pose.SeatPivot)-up*(.070f*Scale);
        float toFloor=Mathf.Max(.07f*Scale,Vector3.Dot(seat-owner.AnimatorPoint(pose.SeatFloor),up));
        float show=Phase(age,0f,.29f)*(1f-Phase(age,7.63f,8f));
        var t=chair.transform;
        t.SetPositionAndRotation(seat-up*(toFloor*(1f-show)),rot);
        t.localScale=Vector3.one*(Scale*show);
        lowerFrame.localPosition=Vector3.down*.042f;
        lowerFrame.localScale=new Vector3(1f,toFloor/Scale-.042f,1f);
    }
    internal void Stop(){
        if(Active>=0 && objects[Active-2])objects[Active-2].SetActive(false);
        if(chair)chair.SetActive(false);
        Active=-1;pausedAt=-1f;
    }
    internal void Dispose(){
        Stop();
        foreach(var obj in objects)if(obj)UnityEngine.Object.Destroy(obj);
        foreach(var mesh in meshes)if(mesh)UnityEngine.Object.Destroy(mesh);
        if(screenMesh)UnityEngine.Object.Destroy(screenMesh);
        if(chair)UnityEngine.Object.Destroy(chair);
        if(seatMesh)UnityEngine.Object.Destroy(seatMesh);
        if(legMesh)UnityEngine.Object.Destroy(legMesh);
        if(surface)UnityEngine.Object.Destroy(surface);
        if(atlas)UnityEngine.Object.Destroy(atlas);
    }

    sealed class Geometry {
        readonly List<Vector3> vertices=new List<Vector3>();
        readonly List<Vector2> texcoords=new List<Vector2>();
        readonly List<int> indices=new List<int>();
        internal static Rect Swatch(int i) {
            if(i>=32)return new Rect(992f/1024f,1f-(16f+32f*(i-32))/768f,0,0);
            return new Rect((i*32f+16)/1024f,1f-225f/768f,0,0);
        }
        internal void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 outward,Rect uv){
            int i=vertices.Count;vertices.Add(a);vertices.Add(b);vertices.Add(c);vertices.Add(d);
            texcoords.Add(new Vector2(uv.xMin,uv.yMin));texcoords.Add(new Vector2(uv.xMax,uv.yMin));
            texcoords.Add(new Vector2(uv.xMax,uv.yMax));texcoords.Add(new Vector2(uv.xMin,uv.yMax));
            if(Vector3.Dot(Vector3.Cross(b-a,c-a),outward)>=0){
                indices.Add(i);indices.Add(i+1);indices.Add(i+2);indices.Add(i);indices.Add(i+2);indices.Add(i+3);
            } else {
                indices.Add(i);indices.Add(i+2);indices.Add(i+1);indices.Add(i);indices.Add(i+3);indices.Add(i+2);
            }
        }
        internal Mesh Finish(string name){
            var mesh=new Mesh{name=name};mesh.SetVertices(vertices);mesh.uv=texcoords.ToArray();mesh.SetTriangles(indices,0);
            mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
        }
    }
    // A compact lab chair. Local y=0 is the load-bearing seat, and +z
    // runs from the backrest toward the knees.
    static Mesh ChairSeat(){
        var g=new Geometry();
        Cushion(g,new Vector3(0,-.003f,.002f),Quaternion.identity,.322f,.183f,.043f,.053f);
        for(int side=-1;side<=1;side+=2){
            var low=new Vector3(side*.256f,-.030f,-.106f);
            var bend=low+new Vector3(side*.015f,.066f,-.124f);
            var high=bend+new Vector3(0,.239f,-.038f);
            Rail(g,low,bend,.013f,7,true);Rail(g,bend,high,.013f,7,true);
        }
        Cushion(g,new Vector3(0,.265f,-.245f),Quaternion.Euler(79f,0,0),.303f,.103f,.044f,.038f);
        return g.Finish("Semigloss upholstered seat and low backrest");
    }
    static Mesh ChairLegs(){
        var g=new Geometry();
        // The y coordinate alone is normalized. This frame stretches to the
        // measured floor while retaining the chair's width and tube diameter.
        for(int x=-1;x<=1;x+=2)for(int z=-1;z<=1;z+=2){
            var shoulder=new Vector3(x*.247f,0,z*.116f);
            var end=new Vector3(x*.277f,-.91f,z*.144f);
            Rail(g,shoulder,end,.014f,7,true);
            Rail(g,end,end+Vector3.down*.09f,.018f,8,false);
        }
        return g.Finish("Four powder-coated chair legs with rubber feet");
    }
    static void Rail(Geometry g,Vector3 a,Vector3 b,float rad,int paint,bool metal){
        var axis=(b-a).normalized;
        var ex=Vector3.Cross(axis,Vector3.forward).normalized;
        if(ex.sqrMagnitude<.1f)ex=Vector3.right;
        var ez=Vector3.Cross(axis,ex).normalized;
        const int n=10;
        for(int i=0;i<n;i++){
            float t=i*FullTurn/n,s=(i+1)*FullTurn/n;
            var d=(ex*Mathf.Cos(t)+ez*Mathf.Sin(t))*rad;
            var e=(ex*Mathf.Cos(s)+ez*Mathf.Sin(s))*rad;
            int tint=metal ? ((i==1 || i==2)?6 : (i>=5 && i<=7)?4:paint) : paint;
            g.Face(a+d,a+e,b+e,b+d,d+e,Geometry.Swatch(tint));
            g.Face(a,a+e,a+d,a,-axis,Geometry.Swatch(paint));
            g.Face(b,b+d,b+e,b,axis,Geometry.Swatch(paint));
        }
    }
    static void Cushion(Geometry g,Vector3 center,Quaternion frame,float width,float depth,float thickness,float radius){
        const int cornerSteps=5;
        int count=4*(cornerSteps+1);
        var rings=new Vector3[4,count];
        float[] offsets={.012f,0f,0f,.008f};
        float[] heights={0f,-.010f,-thickness+.008f,-thickness};
        for(int level=0;level<4;level++)for(int corner=0;corner<4;corner++){
            int sx=(corner==0 || corner==3)?1:-1,sz=corner<2?1:-1;
            for(int j=0;j<=cornerSteps;j++){
                float angle=(corner+j/(float)cornerSteps)*FullTurn*.25f;
                float x=sx*(width-radius)+Mathf.Cos(angle)*(radius-offsets[level]);
                float z=sz*(depth-radius)+Mathf.Sin(angle)*(radius-offsets[level]);
                rings[level,corner*(cornerSteps+1)+j]=center+frame*new Vector3(x,heights[level],z);
            }
        }
        var up=frame*Vector3.up;var bottom=center-up*thickness;
        for(int i=0;i<count;i++){
            int j=(i+1)%count;
            g.Face(center,rings[0,i],rings[0,j],center,up,Geometry.Swatch(33));
            g.Face(bottom,rings[3,j],rings[3,i],bottom,-up,Geometry.Swatch(32));
            for(int k=0;k<3;k++){
                var normal=(rings[1,i]+rings[1,j])*.5f-center;
                normal-=up*Vector3.Dot(normal,up);
                int shade=k==0?34:k==1?33:32;
                g.Face(rings[k,i],rings[k,j],rings[k+1,j],rings[k+1,i],normal,Geometry.Swatch(shade));
            }
        }
    }
    // One solid of revolution, including the rolled rims and recessed lid.
    static Mesh Can(){
        var g=new Geometry();
        float[] y={-.127f,-.125f,-.119f,-.106f,-.099f,.094f,.103f,.113f,.121f,.126f,.123f,.119f,.118f};
        float[] r={0,.060f,.068f,.069f,.078f,.078f,.073f,.067f,.069f,.068f,.063f,.060f,0};
        int[] swatch={3,2,3,0,-1,1,1,3,2,2,3,2};
        const int n=40;
        for(int band=0;band<y.Length-1;band++)for(int i=0;i<n;i++){
            float t=i*FullTurn/n, u=(i+1)*FullTurn/n;
            var av=new Vector3(-Mathf.Sin(t),0,Mathf.Cos(t));var bv=new Vector3(-Mathf.Sin(u),0,Mathf.Cos(u));
            var bottom=Vector3.up*y[band];var top=Vector3.up*y[band+1];
            var uv=swatch[band]<0 ? new Rect((float)i/n,261f/768f,1f/n,249f/768f) : Geometry.Swatch(swatch[band]);
            var normal=(av+bv)*(y[band+1]-y[band])+Vector3.up*(r[band]-r[band+1])*2f;
            g.Face(bottom+av*r[band],bottom+bv*r[band],top+bv*r[band+1],top+av*r[band+1],normal,uv);
        }
        Oval(g,new Vector3(0,.121f,.029f),.029f,.016f,0,4);
        Oval(g,new Vector3(0,.123f,-.013f),.022f,.033f,.56f,3);
        return g.Finish("Dr Pepper | rolled rim, pull tab and printed body");
    }
    static void Oval(Geometry g,Vector3 center,float rx,float rz,float inner,int color){
        const int n=24;
        for(int i=0;i<n;i++){
            float t=FullTurn*i/n,u=FullTurn*(i+1)/n;
            var a=new Vector3(rx*Mathf.Cos(t),0,rz*Mathf.Sin(t));var b=new Vector3(rx*Mathf.Cos(u),0,rz*Mathf.Sin(u));
            g.Face(center+a,center+b,center+b*inner,center+a*inner,Vector3.up,Geometry.Swatch(color));
        }
    }
    static Mesh Notebook(bool lid){
        var g=new Geometry();
        float w=.295f,back=-.158f,front=.156f,h=.024f;
        // A chamfered front palm rest, a continuous hinge and a slightly reclined screen.
        var a=new Vector3(-w,0,back);var b=new Vector3(w,0,back);var c=new Vector3(w-.012f,0,front);var d=new Vector3(-w+.012f,0,front);
        if(!lid){
            var rise=Vector3.up*h;
            g.Face(a,b,c,d,Vector3.down,Geometry.Swatch(4));
            g.Face(a,a+rise,b+rise,b,Vector3.back,Geometry.Swatch(7));
            g.Face(d,c,c+rise,d+rise,Vector3.forward,Geometry.Swatch(7));
            g.Face(b,b+rise,c+rise,c,Vector3.right,Geometry.Swatch(7));
            g.Face(a,d,d+rise,a+rise,Vector3.left,Geometry.Swatch(7));
            g.Face(d+rise,c+rise,b+rise,a+rise,Vector3.up,new Rect(.501f,.002f,.498f,.329f));
            return g.Finish("Notebook | keybed and palm rest");
        }
        var bottomL=Vector3.left*w;var bottomR=Vector3.right*w;
        var lidUp=new Vector3(0,.247f,-.069f);
        var topL=bottomL+lidUp+Vector3.right*.007f;var topR=bottomR+lidUp-Vector3.right*.007f;
        var thickness=new Vector3(0,.002f,-.014f);
        g.Face(bottomL,bottomR,topR,topL,Vector3.forward,Geometry.Swatch(5));
        g.Face(bottomL+thickness,bottomR+thickness,topR+thickness,topL+thickness,Vector3.back,
            new Rect(417f/1024f,514f/768f,605f/1024f,59f/768f));
        g.Face(topL,topR,topR+thickness,topL+thickness,Vector3.up,Geometry.Swatch(6));
        g.Face(bottomL,topL,topL+thickness,bottomL+thickness,Vector3.left,Geometry.Swatch(8));
        g.Face(bottomR,topR,topR+thickness,bottomR+thickness,Vector3.right,Geometry.Swatch(8));
        var mx=Vector3.right*.017f;var offset=Vector3.forward*.001f;
        g.Face(bottomR-mx+lidUp*.075f+offset,bottomL+mx+lidUp*.075f+offset,
            topL+mx-lidUp*.055f+offset,topR-mx-lidUp*.055f+offset,Vector3.forward,new Rect(.001f,.002f,.498f,.329f));
        var center=(bottomL+bottomR)*.5f+lidUp*.52f+thickness+Vector3.back*.0015f;
        var vx=Vector3.right*.036f;var vy=lidUp.normalized*.036f;
        g.Face(center-vx,center+vy,center+vx,center-vy,Vector3.back,Geometry.Swatch(9));
        center+=Vector3.back*.001f;
        g.Face(center-vx*.56f,center+vy*.56f,center+vx*.56f,center-vy*.56f,Vector3.back,Geometry.Swatch(8));
        var led=bottomR+thickness+new Vector3(-.032f,.013f,-.002f);
        g.Face(led,led+Vector3.right*.014f,led+Vector3.right*.014f+Vector3.up*.005f,led+Vector3.up*.005f,Vector3.back,Geometry.Swatch(10));
        return g.Finish("Notebook | hinged display and aluminium shell");
    }
}
