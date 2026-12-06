using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using UniVRM10;
using UnityEngine;

// The seat animation is authored for adult proportions. Fit the rendered
// chibi and its visible seat to the desktop in final screen coordinates.
[DefaultExecutionOrder(31990)]
internal sealed class ChibiRestPose : MonoBehaviour
{
    AmadeusCompanion owner;
    Transform skinHips, skinHead, hairFloor;
    bool separateRig;
    ChibiRestContacts contacts;
    ChibiSeatCushion cushion;
    RestArm[] arms;

    // The native clips can put the adult avatar's fist inside the chibi's wider
    // jaw. Work on the rendered skeleton after VRM retargeting and before the
    // desk support is measured, so a resting hand can still bear on the ledge.
    sealed class RestArm {
        readonly ChibiReactions.Arm arm;
        readonly Transform otherShoulder;
        readonly Vector3 palmCenter;
        readonly float palmRadius;

        public RestArm(AmadeusCompanion c,bool left,SkinnedMeshRenderer palms) {
            var rig=c.Vrm.Humanoid;
            arm=new ChibiReactions.Arm(rig.GetBoneTransform(left?HumanBodyBones.LeftUpperArm:HumanBodyBones.RightUpperArm),
                rig.GetBoneTransform(left?HumanBodyBones.LeftLowerArm:HumanBodyBones.RightLowerArm),
                rig.GetBoneTransform(left?HumanBodyBones.LeftHand:HumanBodyBones.RightHand));
            otherShoulder=rig.GetBoneTransform(left?HumanBodyBones.RightUpperArm:HumanBodyBones.LeftUpperArm);
            var mesh=palms.sharedMesh;
            int joint=Array.IndexOf(palms.bones,arm.hand);
            if(joint<0)return;
            var weights=mesh.boneWeights;var vertices=mesh.vertices;var bind=mesh.bindposes[joint];
            var bounds=new Bounds();bool first=true;
            for(int i=0;i<vertices.Length;i++)if(weights[i].boneIndex0==joint){
                var p=bind.MultiplyPoint3x4(vertices[i]);
                if(first){bounds=new Bounds(p,Vector3.zero);first=false;}else bounds.Encapsulate(p);
            }
            palmCenter=bounds.center;
            for(int i=0;i<vertices.Length;i++)if(weights[i].boneIndex0==joint)
                palmRadius=Mathf.Max(palmRadius,Vector3.Distance(palmCenter,bind.MultiplyPoint3x4(vertices[i])));
        }

        public void Restore(){arm.Restore();}

        static Vector3 Larger(Vector3 a,Vector3 b){return a.sqrMagnitude>b.sqrMagnitude?a:b;}

        public void Fit(ChibiLimbControl contact,bool sitting) {
            if(palmRadius<=0f || !arm.elbow || !arm.shoulder || !arm.hand)return;
            var wrist=arm.hand;var elbow=arm.elbow;
            var original=wrist.position;
            var guide=elbow.position-arm.shoulder.position;
            float span=guide.magnitude+Vector3.Distance(elbow.position,original);
            float radius=wrist.TransformVector(Vector3.right*palmRadius).magnitude;
            var goal=original;
            for(int i=0;i<4;i++){
                var palm=wrist.TransformPoint(palmCenter);
                var midSleeve=Vector3.Lerp(elbow.position,wrist.position,.7f);
                var push=contact.SkinSphereSeparation(palm,radius);
                push=Larger(push,contact.SkinSphereSeparation(wrist.position,span*.107f));
                push=Larger(push,contact.SkinSphereSeparation(midSleeve,span*.12f));
                Vector3 elbowPush=Vector3.zero;
                if(sitting){
                    push=Larger(push,contact.SkinGarmentSeparation(palm,radius));
                    push=Larger(push,contact.SkinGarmentSeparation(wrist.position,span*.15f));
                    push=Larger(push,contact.SkinGarmentSeparation(midSleeve,span*.155f));
                    elbowPush=contact.SkinGarmentSeparation(elbow.position,span*.17f);
                    var upperSleeve=Vector3.Lerp(arm.shoulder.position,elbow.position,.7f);
                    elbowPush=Larger(elbowPush,contact.SkinGarmentSeparation(upperSleeve,span*.17f));
                    // A folded elbow can open while the wrist stays on the lap.
                    // A hanging, nearly straight arm needs to swing as a whole.
                    float straight=Mathf.Clamp01(Vector3.Dot((elbow.position-arm.shoulder.position).normalized,
                        (wrist.position-elbow.position).normalized));
                    if(otherShoulder && straight>.5f){
                        var outward=(arm.shoulder.position-otherShoulder.position).normalized;
                        var opening=elbowPush+outward*(elbowPush.magnitude*.6f);
                        push=Larger(push,opening*(1.65f*straight));
                    }
                    guide+=elbowPush*2f;
                }
                if(Mathf.Max(push.sqrMagnitude,elbowPush.sqrMagnitude)<span*span*.000004f)break;
                goal+=push*1.04f;
                arm.Restore();
                arm.Reach(goal,guide,1f);
            }
        }
    }
    Vector3 authoredHips, raisedHips, renderedShift, pivot;
    Quaternion authoredRotation,restRotation,roll=Quaternion.identity;
    bool raised;
    IntPtr hwnd,taskbar;
    AvatarWindowHandler nativeSeat;
    static readonly FieldInfo snapped=typeof(AvatarWindowHandler).GetField("snappedHWND",BindingFlags.Instance|BindingFlags.NonPublic);
    static readonly FieldInfo seatActor=typeof(AvatarWindowHandler).GetField("animator",BindingFlags.Instance|BindingFlags.NonPublic);
    bool fabricOnEdge;
    internal bool ReclinedOnEdge {get;private set;}
    internal bool NarrowWindowSeat {get;private set;}
    IntPtr measuredWindow;
    float nextWindowMeasure;
    float perchSupport;
    internal float RoomForFeet {get;private set;}=-1f;

    struct Point { public int x,y; }
    struct Box { public int left,top,right,bottom; }
    struct MonitorInfo { public int size;public Box bounds,work;public uint flags; }
    delegate bool WindowVisitor(IntPtr window,IntPtr unused);
    [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
    [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr desktop,WindowVisitor visit,IntPtr state);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr window,StringBuilder text,int size);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out Box box);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Box box);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent,IntPtr after,string cls,string name);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window,ref Point point);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    internal void Bind(AmadeusCompanion companion) {
        owner=companion;
        skinHips=companion.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Hips);
        skinHead=companion.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Head);
        separateRig=skinHips!=companion.Actor.GetBoneTransform(HumanBodyBones.Hips);
        var palms=Array.Find(companion.Actor.GetComponentsInChildren<SkinnedMeshRenderer>(true),r=>
            r.sharedMesh && r.sharedMesh.name.StartsWith("Little hands",StringComparison.Ordinal));
        if(palms)arms=new[]{new RestArm(companion,true,palms),new RestArm(companion,false,palms)};
    }
    // The mouse sees the previous rendered frame. The animator may have
    // rewritten the original skin by the time a click is processed.
    bool SkinStillRaised {get{return raised && skinHips && (skinHips.localPosition-raisedHips).sqrMagnitude<1e-10f;}}
    bool SkinStillTurned {get{return raised && skinHips && Mathf.Abs(Quaternion.Dot(skinHips.localRotation,restRotation))>.9999999f;}}
    internal Vector3 SkinOffset {get{return SkinStillRaised ? Vector3.zero : renderedShift;}}
    internal Vector3 AnimatorOffset {get{return separateRig ? renderedShift : SkinOffset;}}
    internal Vector3 SkinVector(Vector3 v){return raised && !SkinStillTurned ? roll*v : v;}
    internal Vector3 FromSkinVector(Vector3 v){return raised && !SkinStillTurned ? Quaternion.Inverse(roll)*v : v;}
    internal Vector3 SkinPoint(Vector3 point){
        if(!raised)return point;
        Vector3 currentPivot=SkinStillRaised ? pivot+renderedShift : pivot;
        return pivot+renderedShift+SkinVector(point-currentPivot);
    }
    internal Vector3 FromSkinPoint(Vector3 point){
        if(!raised)return point;
        Vector3 currentPivot=SkinStillRaised ? pivot+renderedShift : pivot;
        return currentPivot+FromSkinVector(point-pivot-renderedShift);
    }
    internal Vector3 AnimatorPoint(Vector3 point){
        return !raised ? point : separateRig ? pivot+renderedShift+roll*(point-pivot) : SkinPoint(point);
    }
    internal Vector3 FromAnimatorPoint(Vector3 point){
        return !raised ? point : separateRig ? pivot+Quaternion.Inverse(roll)*(point-pivot-renderedShift) : FromSkinPoint(point);
    }
    internal Vector3 AnimatorVector(Vector3 v){return separateRig ? roll*v : SkinVector(v);}
    void OnDisable(){Restore();LeaveSeatEdge();ParkHairFloor();}
    void OnDestroy(){
        if(contacts!=null)contacts.Dispose();
        if(cushion!=null)cushion.Restore();
    }

    static bool InPose(AnimatorStateInfo state) {
        return state.IsName("Base Layer.Sitting") || state.IsName("Base Layer.WindowSit") || state.IsName("Base Layer.Sleeping");
    }
    internal static bool Sleeping(Animator a,AnimatorStateInfo state) {
        if(state.IsName("Base Layer.Sleeping") || state.IsName("Sleep"))return true;
        return a.IsInTransition(0) && a.GetNextAnimatorStateInfo(0).IsName("Base Layer.Sleeping");
    }
    IntPtr AttachedWindow(Animator actor){
        if(!actor.GetBool("isWindowSit"))return IntPtr.Zero;
        if(!nativeSeat && seatActor!=null){
            foreach(var item in UnityEngine.Object.FindObjectsByType<AvatarWindowHandler>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))
                if(item.isActiveAndEnabled && (Animator)seatActor.GetValue(item)==actor){nativeSeat=item;break;}
        }
        return nativeSeat && snapped!=null ? (IntPtr)snapped.GetValue(nativeSeat) : IntPtr.Zero;
    }
    bool UprightSeat(AnimatorStateInfo state,Camera camera){
        if(state.IsName("Base Layer.Sitting"))return owner.Actor.GetBool("isSitting");
        // WindowSit also contains two side-lying motions, one named PET_SIT_06.
        return owner.Actor.GetBool("isWindowSit") && state.IsName("Base Layer.WindowSit") && skinHead &&
            Vector3.Dot((skinHead.position-skinHips.position).normalized,camera.transform.up)>.68f;
    }
    void MeasurePerch(IntPtr attached,Animator actor,AnimatorStateInfo state,Camera camera){
        // Use the native snap target, including after a window is resized.
        // A small width hysteresis keeps the shoulders still during a resize.
        int seat=Mathf.RoundToInt(actor.GetFloat(Animator.StringToHash("WindowSitIndex")));
        if(attached==IntPtr.Zero || actor.GetBool("isTaskbarSit") || !UprightSeat(state,camera) ||
           seat==5 || seat==10 || seat==12){
            NarrowWindowSeat=false;measuredWindow=IntPtr.Zero;return;
        }
        if(attached==measuredWindow && Time.unscaledTime<nextWindowMeasure)return;
        bool retaining=attached==measuredWindow && NarrowWindowSeat;
        measuredWindow=attached;nextWindowMeasure=Time.unscaledTime+.12f;NarrowWindowSeat=false;
        if(!IsWindowVisible(attached) || IsIconic(attached))return;
        IntPtr old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try{
            Box app;
            if(!GetWindowRect(attached,out app) || app.right<=app.left || app.bottom<=app.top)return;
            var point=new Point{x=app.left+(app.right-app.left)/2,y=app.top};
            var info=new MonitorInfo{size=Marshal.SizeOf(typeof(MonitorInfo))};
            if(!GetMonitorInfoW(MonitorFromPoint(point,2),ref info))return;
            float dpi=GetDpiForWindow(hwnd);
            float scale=dpi>0 ? dpi/96f : 1f;
            float limit=Mathf.Min(560f*scale,(info.work.right-info.work.left)*.45f);
            NarrowWindowSeat=app.right-app.left<=limit+(retaining ? 48f*scale : 0f);
        }finally{if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);}
    }
    bool NeedsSupport() {
        var a=owner.Actor;
        return !a.GetBool("isBigScreen") && !a.GetBool("isDragging") && !a.GetBool("isDancing") &&
            ((a.GetBool("isWindowSit") && a.GetBool("isTaskbarSit")) || a.GetBool("isSitting") || InPose(a.GetCurrentAnimatorStateInfo(0)) ||
             (a.IsInTransition(0) && InPose(a.GetNextAnimatorStateInfo(0))));
    }
    // Win32 desktop pixels and Unity framebuffer pixels can have different
    // origins and DPI. Resolve the monitor under the body, including negative
    // monitor coordinates and a taskbar on a secondary screen.
    static bool BottomTray(IntPtr window,Box monitor,out Box bar){
        bar=new Box();
        return window!=IntPtr.Zero && GetWindowRect(window,out bar) && bar.right>monitor.left && bar.left<monitor.right &&
            bar.bottom>=monitor.bottom-2 && bar.top>monitor.top && bar.top<monitor.bottom &&
            bar.right-bar.left>(bar.bottom-bar.top)*2;
    }
    int SeatEdge(MonitorInfo info){
        Box bar;
        if(BottomTray(taskbar,info.bounds,out bar))return bar.top;
        taskbar=FindWindowExW(IntPtr.Zero,IntPtr.Zero,"Shell_TrayWnd",null);
        if(BottomTray(taskbar,info.bounds,out bar))return bar.top;
        for(IntPtr h=IntPtr.Zero;(h=FindWindowExW(IntPtr.Zero,h,"Shell_SecondaryTrayWnd",null))!=IntPtr.Zero;){
            if(BottomTray(h,info.bounds,out bar)){taskbar=h;return bar.top;}
        }
        taskbar=IntPtr.Zero;return info.work.bottom;
    }
    bool FloorRow(Vector2 center,bool sitting,IntPtr app,out float row,out float pixel,out float trayHeight,out float? appRow) {
        row=trayHeight=0f;pixel=1f;appRow=null;
        if(hwnd==IntPtr.Zero){
            var title=new StringBuilder(64);
            uint own=GetCurrentProcessId();
            EnumDesktopWindows(GetThreadDesktop(GetCurrentThreadId()),delegate(IntPtr window,IntPtr unused){
                uint pid;GetWindowThreadProcessId(window,out pid);
                if(pid!=own || GetClassName(window,title,title.Capacity)==0 || title.ToString()!="UnityWndClass")return true;
                hwnd=window;return false;
            },IntPtr.Zero);
            if(hwnd==IntPtr.Zero)return false;
        }
        IntPtr old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            Box client;var origin=new Point();
            if(!GetClientRect(hwnd,out client) || !ClientToScreen(hwnd,ref origin)){hwnd=IntPtr.Zero;return false;}
            int w=client.right-client.left,h=client.bottom-client.top;
            if(w<=0 || h<=0 || Screen.width<2 || Screen.height<2)return false;
            var point=new Point{x=origin.x+Mathf.RoundToInt(center.x*w/Screen.width),
                y=origin.y+h-Mathf.RoundToInt(center.y*h/Screen.height)};
            var info=new MonitorInfo{size=Marshal.SizeOf(typeof(MonitorInfo))};
            if(!GetMonitorInfoW(MonitorFromPoint(point,2),ref info))return false;
            pixel=Screen.height/(float)h;
            int edge=sitting ? SeatEdge(info) : info.work.bottom;
            row=(origin.y+h-edge)*pixel;
            Box appBox;
            if(app!=IntPtr.Zero && IsWindowVisible(app) && !IsIconic(app) && GetWindowRect(app,out appBox))
                appRow=(origin.y+h-appBox.top)*pixel;
            trayHeight=Mathf.Max(0f,(info.bounds.bottom-edge)*pixel);
            return true;
        }finally{if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);}
    }
    // A seat can fall outside the transparent client after a drag or resize.
    // Move only the necessary strip and leave window size, focus and z-order intact.
    float MoveClientY(int pixels,float scale){
        if(pixels==0 || hwnd==IntPtr.Zero)return 0f;
        IntPtr old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try{
            Box box;
            const uint keepSizeOrderAndFocus=0x0001|0x0004|0x0010|0x0200;
            if(!GetWindowRect(hwnd,out box) || !SetWindowPos(hwnd,IntPtr.Zero,box.left,box.top+pixels,0,0,keepSizeOrderAndFocus))return 0f;
            return pixels*scale;
        }finally{if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);}
    }
    void LeaveSeatEdge(){
        if(cushion!=null)cushion.SetDirectSeat(false);
        ReclinedOnEdge=false;
        NarrowWindowSeat=false;measuredWindow=IntPtr.Zero;perchSupport=0f;
        RoomForFeet=-1f;
        ClearSeatCloth();
    }
    void ClearSeatCloth(){
        if(fabricOnEdge && contacts!=null)contacts.ClearCoatFloor();
        fabricOnEdge=false;
    }
    void Restore(){
        if(arms!=null)foreach(var arm in arms)arm.Restore();
        if(cushion!=null)cushion.Restore();
        if(contacts!=null)contacts.RestoreLegs();
        if(SkinStillTurned)skinHips.localRotation=authoredRotation;
        if(SkinStillRaised)skinHips.localPosition=authoredHips;
        raised=false;renderedShift=Vector3.zero;roll=Quaternion.identity;
    }
    void ParkHairFloor(){
        if(hairFloor)hairFloor.SetPositionAndRotation(Vector3.down*1000f,Quaternion.identity);
        if(contacts!=null)contacts.ClearHairFloor();
    }
    void HairPlane(Camera camera,Vector3 screen,float row) {
        if(!hairFloor){
            var vrm=owner.Vrm;
            var node=new GameObject("Kurisu resting hair floor");
            hairFloor=node.transform;hairFloor.SetParent(vrm.transform,false);
            var plane=node.AddComponent<VRM10SpringBoneCollider>();
            plane.ColliderType=VRM10SpringBoneColliderTypes.Plane;plane.Normal=Vector3.up;
            var group=node.AddComponent<VRM10SpringBoneColliderGroup>();
            group.Name="Kurisu resting hair";group.Colliders.Add(plane);
            vrm.SpringBone.ColliderGroups.Add(group);
            foreach(var spring in vrm.SpringBone.Springs)
                if(spring.Name=="hairSideL" || spring.Name=="hairSideR" || spring.Name=="hairBackL" || spring.Name=="hairBackR")
                    spring.ColliderGroups.Add(group);
            vrm.Runtime.SpringBone.ReconstructSpringBone();
        }
        screen.y=row;
        var ray=camera.ScreenPointToRay(screen);
        var normal=Vector3.Cross(ray.direction,camera.transform.right).normalized;
        var point=camera.ScreenToWorldPoint(screen);
        if(raised){
            var inverse=Quaternion.Inverse(roll);
            point=pivot+inverse*(point-pivot-renderedShift);
            normal=inverse*normal;
        }
        hairFloor.rotation=Quaternion.FromToRotation(Vector3.up,normal);
        hairFloor.position=point;
    }
    // UniVRM retargets the original bones at order 11000. Update the final
    // skin before Unity snapshots those matrices for the GPU skinning pass.
    void LateUpdate() {
        if(!owner || !skinHips || !owner.View)return;
        var camera=owner.View;
        Restore();
        if(!NeedsSupport()){LeaveSeatEdge();ParkHairFloor();return;}
        // Fit only borrowed rest clips. Drag return, authored gestures and
        // the narrow-window chin rest each own their hand targets.
        if(arms!=null && owner.Limbs!=null && owner.Limbs.Active<0 && !owner.Limbs.ArmReturning &&
           (owner.Reactions==null || (!owner.Reactions.Active && owner.Reactions.PerchBlend<.001f)) &&
           (!owner.Wardrobe || owner.Wardrobe.ActiveProp<0)){
            bool upright=UprightSeat(owner.Actor.GetCurrentAnimatorStateInfo(0),camera);
            foreach(var arm in arms)arm.Fit(owner.Limbs,upright);
        }
        if(contacts==null)contacts=new ChibiRestContacts(owner.Actor,owner.Wardrobe ? owner.Wardrobe.MaidSkirt : null);
        Rect bounds;Vector3 lowest;
        if(!contacts.GetBounds(camera,out bounds,out lowest)){LeaveSeatEdge();ParkHairFloor();return;}
        var actor=owner.Actor;
        var current=actor.GetCurrentAnimatorStateInfo(0);
        IntPtr attached=AttachedWindow(actor);
        bool onApp=attached!=IntPtr.Zero && !actor.GetBool("isTaskbarSit");
        bool sitting=!onApp && UprightSeat(current,camera);
        float row,pixel,trayHeight;float? appRow;
        if(!FloorRow(bounds.center,sitting,onApp ? attached : IntPtr.Zero,out row,out pixel,out trayHeight,out appRow)){LeaveSeatEdge();ParkHairFloor();return;}
        MeasurePerch(attached,actor,current,camera);
        perchSupport=onApp && appRow.HasValue ?
            Mathf.MoveTowards(perchSupport,NarrowWindowSeat ? 1f : 0f,Mathf.Min(.12f,Time.unscaledDeltaTime)*3f) : 0f;
        float floor=Mathf.Max(0f,row);
        var p=camera.WorldToScreenPoint(lowest);
        bool sleeping=Sleeping(actor,current);
        if(cushion==null)cushion=new ChibiSeatCushion(actor);
        Vector3 pad=Vector3.zero;
        bool seatedOnPad=!onApp && !sleeping && cushion.TryBottom(camera,out pad);
        var support=seatedOnPad ? camera.WorldToScreenPoint(pad) : p;
        // Only magnetise to a work-area edge inside this client (one desktop pixel
        // of rounding is possible). An airborne sleeper must remain where placed.
        bool snappedToBar=attached!=IntPtr.Zero && actor.GetBool("isTaskbarSit");
        bool nearEdge=row >= (sitting ? -Mathf.Min(36f*pixel,bounds.height*.14f) : -pixel) &&
            support.y-row<=bounds.height*.46f;
        bool onEdge=!onApp && row<Screen.height && (nearEdge || (snappedToBar && (sitting || row>=-pixel)));
        int seatIndex=Mathf.RoundToInt(actor.GetFloat(Animator.StringToHash("WindowSitIndex")));
        bool sideLedge=seatIndex==5;
        Vector3 bearing=Vector3.zero;
        bool marked=(onEdge || (onApp && appRow.HasValue)) && !sleeping && (seatIndex==0 || sideLedge) &&
            actor.GetBool("isWindowSit") && current.IsName("Base Layer.WindowSit") && contacts.TryBodyLedge(sideLedge,out bearing);
        bool titleBody=marked && onApp;
        Vector3 pelvis=Vector3.zero;
        bool directSeat=onEdge && sitting && !sleeping && !(marked && sideLedge) && contacts.TrySeat(out pelvis);
        bool windowPerch=perchSupport>.001f && !sleeping && contacts.TrySeat(out pelvis);
        if(directSeat && marked)pelvis=bearing;
        RoomForFeet=-1f;
        ReclinedOnEdge=(marked && sideLedge) || (onEdge && !sitting && actor.GetBool("isWindowSit") && current.IsName("Base Layer.WindowSit"));
        bool sleepingInSkirt=onEdge && sleeping && owner.Wardrobe && owner.Wardrobe.WearsMaid;
        cushion.SetDirectSeat(directSeat && current.IsName("Base Layer.Sitting"));
        if(directSeat){
            // If the client ends above the physical bar a bone shift alone
            // would clip every pixel in the gap. Extend the client to the edge.
            bool typingAtBar=actor.GetBool("isTaskbarSit") && actor.GetBool("isWindowSit") &&
                owner.Reactions!=null && owner.Reactions.Kind==ChibiReactionKind.Type;
            float spaceForFeet=snappedToBar || typingAtBar
                ? Mathf.Clamp(camera.WorldToScreenPoint(pelvis).y-contacts.SoleRow+2f*pixel,0f,trayHeight) : 0f;
            if(row<spaceForFeet)row+=MoveClientY(Mathf.CeilToInt((spaceForFeet-row)/pixel),pixel);
            floor=Mathf.Max(0f,row);
        }else if(!ReclinedOnEdge && !sleepingInSkirt && !titleBody)ClearSeatCloth();
        float limit=floor+2f*pixel;
        // In free space the native macaron and its rider form one animated
        // assembly. Lift the pair only if the shell crosses the client floor.
        // Pinning a moving shell downward while lifting the body creates two
        // competing anchors on alternate frames.
        bool freePad=seatedOnPad && !onEdge && !onApp;
        if(onEdge || support.y<limit || (!freePad && p.y<limit) || windowPerch || titleBody){
            pivot=skinHips.position;authoredHips=skinHips.localPosition;authoredRotation=skinHips.localRotation;
            float bodyRow=limit;
            if(titleBody || (marked && sideLedge)){
                lowest=titleBody && windowPerch && !sideLedge ?
                    Vector3.Lerp(bearing,pelvis,Mathf.SmoothStep(0f,1f,perchSupport)) : bearing;
                p=camera.WorldToScreenPoint(lowest);
                bodyRow=(titleBody ? appRow.Value : floor)+.10f*pixel;
            }else if(directSeat){
                lowest=pelvis;p=camera.WorldToScreenPoint(pelvis);
                bodyRow=floor+.10f*pixel;
                float excess=bounds.yMax+bodyRow-p.y+2f*pixel-Screen.height;
                if(excess>0f){
                    int room=Mathf.Min(Mathf.CeilToInt(excess/pixel),Mathf.FloorToInt(floor/pixel));
                    float change=MoveClientY(-room,pixel);floor+=change;bodyRow+=change;
                }
            }else if(windowPerch){
                // The native HWND anchor is calibrated for a taller avatar.
                // Seat the rendered pelvis on the real top edge; let both
                // shins hang in front instead of treating that edge as floor.
                float minimumShift=Mathf.Max(0f,limit-p.y);
                lowest=pelvis;p=camera.WorldToScreenPoint(pelvis);
                bodyRow=Mathf.Lerp(p.y+minimumShift,appRow.Value+.1f*pixel,Mathf.SmoothStep(0f,1f,perchSupport));
            }else if(freePad){
                lowest=pad;p=support;bodyRow=Mathf.Max(p.y,limit);
                var lift=camera.ScreenToWorldPoint(new Vector3(p.x,bodyRow,p.z))-pad;
                cushion.Follow(lift,skinHips);
            }else if(seatedOnPad){
                // BarObject animates on a separate hierarchy. Solve its base
                // and the avatar seat independently to avoid a feedback loop.
                var padShift=camera.ScreenToWorldPoint(new Vector3(support.x,limit,support.z))-pad;
                var seatSurface=camera.WorldToScreenPoint(cushion.SeatTop+padShift);
                bodyRow=seatSurface.y;
                float excess=bounds.yMax+bodyRow-p.y+5f*pixel-Screen.height;
                if(onEdge && excess>0f){
                    int room=Mathf.Min(Mathf.CeilToInt(excess/pixel),Mathf.FloorToInt(floor/pixel));
                    float change=MoveClientY(-room,pixel);
                    floor+=change;limit+=change;
                    padShift=camera.ScreenToWorldPoint(new Vector3(support.x,limit,support.z))-pad;
                    bodyRow=camera.WorldToScreenPoint(cushion.SeatTop+padShift).y;
                }
                cushion.Follow(padShift,skinHips);
            }
            if(onEdge && sleeping){
                float angle=contacts.RestingRoll(camera,pivot);
                if(Mathf.Abs(angle)>.02f){
                    roll=Quaternion.AngleAxis(angle,camera.transform.forward);
                    skinHips.rotation=roll*skinHips.rotation;
                    contacts.GetBounds(camera,out bounds,out lowest);
                }
                if(contacts.SettleLegs(camera))contacts.GetBounds(camera,out bounds,out lowest);
                p=camera.WorldToScreenPoint(lowest);
            }
            renderedShift=camera.ScreenToWorldPoint(new Vector3(p.x,bodyRow,p.z))-lowest;
            skinHips.position+=renderedShift;
            raisedHips=skinHips.localPosition;restRotation=skinHips.localRotation;raised=true;
            if(directSeat){
                float lastVisible=Mathf.Max(0f,floor-trayHeight)+1.5f*pixel;
                RoomForFeet=Vector3.Distance(camera.ScreenToWorldPoint(new Vector3(p.x,bodyRow,p.z)),
                    camera.ScreenToWorldPoint(new Vector3(p.x,Mathf.Min(bodyRow,lastVisible),p.z)));
                contacts.FitHangingFeet(camera,renderedShift,lastVisible);
            }
            if(directSeat || ReclinedOnEdge || sleepingInSkirt || titleBody){
                if(owner.Wardrobe)owner.Wardrobe.UpdateHem();
                float edge=titleBody ? appRow.Value : floor;
                contacts.SetCoatFloor(camera,skinHips.position,edge,Mathf.Clamp(bounds.height*.014f,2.5f,12f),pixel,
                    marked && !sideLedge && (!titleBody || perchSupport<.5f));
                if((directSeat || titleBody && !sideLedge) && owner.Wardrobe && owner.Wardrobe.WearsMaid && owner.Wardrobe.MaidSkirt!=null)
                    owner.Wardrobe.MaidSkirt.SeatFloor(camera,skinHips.position,edge);
                fabricOnEdge=true;
            }
        }
        // Give the soft hair a one-way floor close to the desktop. It is
        // deliberately absent from the points that can raise the character.
        // Spring jobs run on the original animation before the render-only
        // lift. Place their floor in that same, uncorrected coordinate system.
        if(onEdge || titleBody || p.y<limit+bounds.height*.60f){
            float edge=titleBody ? appRow.Value : floor;
            HairPlane(camera,p,edge);
            contacts.SetHairFloor(camera,edge+.80f*pixel);
        }
        else ParkHairFloor();
    }
}
