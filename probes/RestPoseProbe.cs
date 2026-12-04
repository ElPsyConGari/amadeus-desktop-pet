using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Kirurobo;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    public static readonly bool PostureCheck=Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-posture-check")>=0;
    struct RestRect {public int left,top,right,bottom;}
    struct RestMonitor {public int size;public RestRect monitor,work;public uint flags;}
    struct RestPixel {public int x,y;}
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out RestRect r);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out RestRect r);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd,ref RestPixel p);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr hwnd,ref RestMonitor m);
    static IntPtr restWindow;
    static bool restClick,restDown,restHeld;
    static int restZone,restInputHit;
    static Vector2 restPoint,restDrift;
    public static void RestInput(AmadeusCompanion c,ref Vector2 p,ref bool down,ref bool held,ref bool up){
        if(!restClick)return;
        p=restPoint;down=restHeld && !restDown;up=!restHeld && restDown;held=restHeld;restDown=restHeld;
        if(down && restZone>0){restInputHit=c.FaceTapAt(p);restDrift=c.FaceTapPoint(restZone)-p;}
    }
    static IEnumerator SeatedLimbClicks(AmadeusCompanion c,JObject record){
        var results=new JArray();record["limbClicks"]=results;
        // Use the displayed hand/shoe surfaces, independent of the interaction hit regions.
        // When a hand is behind the coat the other side may still be exposed.
        foreach(string skin in new[]{"Little hands","Round-toe shoes"}){
            var attempts=new JArray();bool accepted=false;
            foreach(int side in new[]{0,1}){
                yield return new WaitForEndOfFrame();
                var halves=MeshHalves(c,skin);if(halves.Count!=2)continue;
                restPoint=PairPixel(halves,side);restZone=0;restDown=false;restHeld=restClick=true;
                yield return new WaitForSecondsRealtime(.08f);
                int grabbed=c.Limbs.Active;
                bool matched=skin=="Little hands" ? grabbed==0 || grabbed==1 : grabbed==2 || grabbed==3;
                restHeld=false;yield return null;yield return new WaitForEndOfFrame();
                bool released=c.Limbs.Active<0;restClick=restDown=false;
                attempts.Add(new JObject{{"side",side},{"renderedPoint",XY(restPoint)},{"grabbed",grabbed},{"released",released}});
                if(matched && released){accepted=true;break;}
                yield return new WaitForSecondsRealtime(.22f);
            }
            results.Add(new JObject{{"surface",skin},{"attempts",attempts},{"pass",accepted}});
        }
        record["limbClickPass"]=results.All(it=>(bool)it["pass"]);
    }
    static IEnumerator SeatedFaceClick(AmadeusCompanion c,JObject record){
        var outcomes=new JArray();record["faceClicks"]=outcomes;
        foreach(int zone in new[]{1,2}){
            yield return new WaitForEndOfFrame();restPoint=FaceMeshPoint(c,zone);restInputHit=-9;restZone=zone;
            float old=TrackingField(c,"faceTapAt");
            restDown=false;restHeld=true;restClick=true;
            yield return new WaitForSecondsRealtime(.075f);
            restHeld=false;yield return null;yield return new WaitForEndOfFrame();
            float peak=0,until=Time.realtimeSinceStartup+.6f;
            do{
                yield return null;yield return new WaitForEndOfFrame();
                peak=Mathf.Max(peak,zone==1 ? c.Vrm.Runtime.Expression.GetWeight(UniVRM10.ExpressionKey.BlinkLeft) : ActualShape(c,"Speak")/100f);
            }while(Time.realtimeSinceStartup<until);
            bool fired=TrackingField(c,"faceTapAt")>old;
            outcomes.Add(new JObject{{"zone",zone},{"point",XY(restPoint)},{"inputHit",restInputHit},{"anchorErrorPx",XY(restDrift)},
                {"fired",fired},{"peak",peak},{"pass",fired && restInputHit==zone && peak>.85f}});
            restClick=restDown=false;
        }
        record["faceClickPass"]=outcomes.All(it=>(bool)it["pass"]);
    }
    static IntPtr RestTarget(string kind){
        var prefix="--amadeus-posture-"+kind+"=";
        var arg=Environment.GetCommandLineArgs().FirstOrDefault(a=>a.StartsWith(prefix,StringComparison.Ordinal));
        return arg==null ? IntPtr.Zero : new IntPtr(Convert.ToInt64(arg.Substring(prefix.Length),System.Globalization.CultureInfo.InvariantCulture));
    }
    static void MoveRestWindow(UniWindowController window,int belowEdge){
        int bottom,height,edge;RestBounds(out bottom,out height,out edge);
        window.windowPosition+=new Vector2(0,bottom-edge-belowEdge);
    }
    static void RestBounds(out int clientBottom,out int clientHeight,out int taskbarTop){
        RestRect r;GetClientRect(restWindow,out r);RestPixel p=new RestPixel();ClientToScreen(restWindow,ref p);
        clientBottom=p.y+r.bottom;clientHeight=r.bottom;
        var m=new RestMonitor{size=Marshal.SizeOf(typeof(RestMonitor))};
        GetMonitorInfoW(MonitorFromWindow(restWindow,2),ref m);taskbarTop=m.work.bottom;
    }
    static readonly HumanBodyBones[] RestBones={HumanBodyBones.Hips,HumanBodyBones.Chest,HumanBodyBones.Head,
        HumanBodyBones.LeftUpperLeg,HumanBodyBones.LeftLowerLeg,HumanBodyBones.LeftFoot,HumanBodyBones.RightUpperLeg,
        HumanBodyBones.RightLowerLeg,HumanBodyBones.RightFoot,HumanBodyBones.LeftHand,HumanBodyBones.RightHand};
    static JArray RestXYZ(Vector3 p){return new JArray(p.x,p.y,p.z);}
    sealed class ContactProfile {
        internal readonly float[] bottom=Enumerable.Repeat(1e7f,Screen.width).ToArray();
        internal readonly JArray padSources=new JArray();
        internal float low=1e7f,high=-1e7f;
        internal void Segment(Vector2 a,Vector2 b){
            if(b.x<a.x){var temp=a;a=b;b=temp;}
            low=Mathf.Min(low,Mathf.Min(a.y,b.y));high=Mathf.Max(high,Mathf.Max(a.y,b.y));
            float dx=b.x-a.x;
            if(dx<.00001f)return;
            int start=Mathf.Max(0,Mathf.CeilToInt(a.x-.5f)),last=Mathf.Min(bottom.Length-1,Mathf.FloorToInt(b.x-.5f));
            float slope=(b.y-a.y)/dx;
            for(int i=start;i<=last;i++)bottom[i]=Mathf.Min(bottom[i],a.y+(i+.5f-a.x)*slope);
        }
        internal void Mesh(Vector2[] pts,IList<int> tri,bool[] allowed=null){
            for(int n=0;n<tri.Count;n+=3){
                int a=tri[n],b=tri[n+1],c=tri[n+2];
                if(allowed!=null && !(allowed[a] && allowed[b] && allowed[c]))continue;
                Segment(pts[a],pts[b]);Segment(pts[b],pts[c]);Segment(pts[c],pts[a]);
            }
        }
        internal JObject Read(float row,float desktopScale){
            var values=bottom.Where(v=>v<1e6f).OrderBy(v=>v).ToArray();
            if(values.Length==0)return new JObject{{"columns",0}};
            int count=Mathf.Clamp(Mathf.RoundToInt(values.Length*.018f),3,12);
            return new JObject{{"columns",values.Length},{"minimumPx",(values[0]-row)*desktopScale},
                {"broadPx",(values[Mathf.Min(values.Length,count)-1]-row)*desktopScale},
                {"columnsWithin3px",values.Count(v=>Mathf.Abs((v-row)*desktopScale)<3.1f)}};
        }
    }
    static string ContactPath(Transform item){
        string path=item.name;while(item.parent){item=item.parent;path=item.name+"/"+path;}return path;
    }
    static Vector2[] ProjectBox(Camera view,Bounds bounds){
        var corners=new Vector2[8];for(int k=0;k<8;k++)
            corners[k]=view.WorldToScreenPoint(bounds.center+Vector3.Scale(bounds.extents,
                new Vector3((k&1)==0?-1:1,(k&2)==0?-1:1,(k&4)==0?-1:1)));
        return corners;
    }
    static Rect ContactRect(Vector2[] points){
        var lo=new Vector2(1e7f,1e7f);var hi=-lo;
        foreach(var p in points){lo=Vector2.Min(lo,p);hi=Vector2.Max(hi,p);}
        return Rect.MinMaxRect(lo.x,lo.y,hi.x,hi.y);
    }
    static JArray OtherSeatObjects(AmadeusCompanion c,Vector2 lo,Vector2 hi){
        var found=new JArray();float pad=80f;
        foreach(var render in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)){
            if(!render.enabled || (render is SkinnedMeshRenderer && render.transform.IsChildOf(c.Actor.transform)))continue;
            var xy=ProjectBox(c.View,render.bounds);
            var box=ContactRect(xy);float l=box.xMin,r=box.xMax,b=box.yMin,t=box.yMax;
            if(r<lo.x-pad || l>hi.x+pad || t<lo.y-pad*3 || b>lo.y+.6f*(hi.y-lo.y))continue;
            found.Add(new JObject{{"path",ContactPath(render.transform)},{"type",render.GetType().Name},
                {"materials",new JArray(render.sharedMaterials.Select(m=>m?m.name:"").ToArray())},{"bounds",new JArray(l,b,r,t)}});
        }
        return found;
    }
    static void CushionProfile(AmadeusCompanion owner,ContactProfile profile){
        var detector=UnityEngine.Object.FindObjectsByType<AvatarTaskbarController>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .FirstOrDefault(d=>d.isActiveAndEnabled && (d.avatarAnimator==owner.Actor ||
                (Animator)typeof(AvatarTaskbarController).GetField("animator",Private).GetValue(d)==owner.Actor));
        var pad=detector && detector.attachTarget?detector.attachTarget:GameObject.Find("BarObject/Macaroon");
        if(!pad)return;
        foreach(var draw in pad.GetComponentsInChildren<Renderer>(true)){
            var filter=draw.GetComponent<MeshFilter>();var skinned=draw as SkinnedMeshRenderer;
            var source=filter?filter.sharedMesh:(skinned?skinned.sharedMesh:null);
            bool visible=draw.enabled && draw.gameObject.activeInHierarchy;
            var record=new JObject{{"target",ContactPath(pad.transform)},{"path",ContactPath(draw.transform)},
                {"renderer",draw.GetType().Name},{"visible",visible},{"mesh",source?source.name:""},
                {"materials",new JArray(draw.sharedMaterials.Select(m=>m?m.name:"").ToArray())}};
            profile.padSources.Add(record);
            if(!visible)continue;
            Mesh baked=null;var surface=source;
            try{
                if(skinned){baked=new Mesh();skinned.BakeMesh(baked);surface=baked;}
                if(!surface)throw new InvalidOperationException("No mesh");
                // The shipped macaron strips its CPU copy. Use projected bounds to locate the
                // color search; the independent framebuffer measurement supplies its actual edge.
                if(!skinned && surface.name=="macaron")throw new InvalidOperationException("GPU-only native macaron");
                var pts=surface.vertices.Select(v=>(Vector2)owner.View.WorldToScreenPoint(skinned?BakedToWorld(skinned,v):draw.transform.TransformPoint(v))).ToArray();
                if(pts.Length==0)throw new InvalidOperationException("No CPU vertices");
                var box=ContactRect(pts);record["screenBounds"]=new JArray(box.xMin,box.yMin,box.xMax,box.yMax);
                for(int i=0;i<surface.subMeshCount;i++)profile.Mesh(pts,surface.GetTriangles(i));
            }catch(Exception e){
                var xy=ProjectBox(owner.View,draw.bounds);record["boundsOnly"]=e.Message;
                var box=ContactRect(xy);record["screenBounds"]=new JArray(box.xMin,box.yMin,box.xMax,box.yMax);
                for(int a=0;a<8;a++)for(int k=1;k<=4;k*=2)profile.Segment(xy[a],xy[a^k]);
            }finally{if(baked)UnityEngine.Object.Destroy(baked);}
        }
    }
    static JObject RestPicture(Vector2 lo, Vector2 hi,string file,bool cushion,IntPtr seatWindow,float row,float scale,ContactProfile pad,Rect face,Rect headpiece,ContactProfile seatPatch) {
        int first=Array.FindIndex(pad.bottom,v=>v<1e6f),last=Array.FindLastIndex(pad.bottom,v=>v<1e6f);
        float xmin=first<0?lo.x:Mathf.Min(lo.x,first),xmax=last<0?hi.x:Mathf.Max(hi.x,last+1);
        int x=Mathf.Clamp(Mathf.FloorToInt(xmin)-16,0,Screen.width-1);
        int y=Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(lo.y,Mathf.Min(row,pad.low)))-16,0,Screen.height-1);
        int w=Mathf.Clamp(Mathf.CeilToInt(xmax)-x+16,1,Screen.width-x),h=Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(hi.y,pad.high))-y+16,1,Screen.height-y);
        var old=RenderTexture.active;
        var image=new Texture2D(w,h,TextureFormat.RGBA32,false);
        try {
            RenderTexture.active=null;
            image.ReadPixels(new Rect(x,y,w,h),0,0);image.Apply();
            File.WriteAllBytes(file,image.EncodeToPNG());
            // Opaque character colors exclude the cyan/lavender native cushion and the contact shadow.
            var pixels=image.GetPixels32();var opaqueRows=new int[h];var visibleCols=new ContactProfile();var padCols=new ContactProfile();int low=h,high=-1,padOnFace=0,facePixels=0;
            var seatInk=new HashSet<int>();
            for(int yy=0;yy<h;yy++)for(int xx=0;xx<w;xx++){
                var p=pixels[yy*w+xx];int r=p.r,g=p.g,b=p.b;
                if(p.a<=220)continue;
                opaqueRows[yy]++;
                float seatGap=(y+yy+.5f-row)*scale;
                if(seatGap>=0f && seatGap<=2f && Math.Abs((seatPatch.bottom[x+xx]-row)*scale)<=4f &&
                    Math.Max(r,Math.Max(g,b))>18)seatInk.Add(x+xx);
                if(p.a>=240 && Math.Max(r,Math.Max(g,b))>42){
                    visibleCols.bottom[x+xx]=Mathf.Min(visibleCols.bottom[x+xx],y+yy+.5f);
                    bool inFace=x+xx+.5f>=face.xMin && x+xx+.5f<face.xMax && y+yy+.5f>=face.yMin && y+yy+.5f<face.yMax;
                    if(inFace)facePixels++;
                    if(pad.bottom[x+xx]<1e6f && y+yy+.5f>=pad.bottom[x+xx]-2f && y+yy+.5f<=pad.high+2f &&
                        r>145 && g>r+2 && b>r+20 && b>g+13){
                        padCols.bottom[x+xx]=Mathf.Min(padCols.bottom[x+xx],y+yy+.5f);
                        if(inFace)padOnFace++;
                    }
                }
                if(Math.Max(r,Math.Max(g,b))<=40)continue;
                // The dark indigo tips extend beyond the chestnut crown. Limit
                // their palette to the projected bounds of the equipped headpiece.
                bool earVelvet=r<110 && Math.Abs(r-g)<14 && b>g+12 && b<g+65 &&
                    headpiece.Contains(new Vector2(x+xx+.5f,y+yy+.5f));
                if(!(earVelvet || (r>g*1.35f && b<g*1.20f) || (r<125 && Math.Abs(r-g)<14 && Math.Abs(b-g)<20) ||
                    (r>180 && Math.Abs(r-g)<7 && Math.Abs(b-g)<22) || (r>180 && r-g>6 && g-b>-7 && g-b<26)))continue;
                low=Math.Min(low,yy);high=Math.Max(high,yy);
            }
            int start=Math.Max(0,Mathf.CeilToInt(lo.y)-y+6),stop=Math.Min(h-1,Mathf.FloorToInt(hi.y)-y-6);
            int gap=0,largestGap=0,expectedWindowRows=0;
            // A support cushion can hide feet. Measure holes inside the actually exposed silhouette.
            if(cushion)start=Math.Max(start,low+6);
            // A pet sitting on an actual application can pass behind that chosen window's own
            // depth mask. Only excuse a transparent row contained in that real HWND rectangle.
            // A taskbar seat has no such exemption, even when another application overlaps it.
            RestRect seat=new RestRect(),client=new RestRect();RestPixel origin=new RestPixel();
            bool checkSeat=seatWindow!=IntPtr.Zero && GetWindowRect(seatWindow,out seat) &&
                GetClientRect(restWindow,out client) && ClientToScreen(restWindow,ref origin) &&
                origin.x+lo.x*client.right/Screen.width>=seat.left && origin.x+hi.x*client.right/Screen.width<=seat.right;
            for(int yy=start;yy<=stop;yy++){
                float desktopY=origin.y+client.bottom*(1f-(y+yy+.5f)/Screen.height);
                bool covered=checkSeat && desktopY>=seat.top && desktopY<seat.bottom;
                if(opaqueRows[yy]<3 && covered)expectedWindowRows++;
                gap=opaqueRows[yy]<3 && !covered ? gap+1:0;largestGap=Math.Max(gap,largestGap);
            }
            float upperError=high<0 ? h : high+y-hi.y,lowerError=high<0 ? h : low+y-lo.y;
            bool pass=high>=0 && Math.Abs(upperError)<=8 && (cushion ? lowerError>=-8 && lowerError<.23f*h : Math.Abs(lowerError)<=8) && largestGap<5;
            return new JObject{{"crop",new JArray(x,y,w,h)},{"inkBottom",low+y},{"inkTop",high+y},
                {"visibleContact",visibleCols.Read(row,scale)},{"seatInkColumns",seatInk.Count},{"cushionInk",padCols.Read(row,scale)},
                {"cushionFaceCoverage",padOnFace/(float)Mathf.Max(1,facePixels)},{"facePixels",facePixels},
                {"topErrorPx",upperError},{"bottomErrorPx",lowerError},{"largestInteriorBlankPx",largestGap},
                {"nativeSeatOccludedRows",expectedWindowRows},{"pass",pass}};
        } finally {RenderTexture.active=old;UnityEngine.Object.Destroy(image);}
    }
    static readonly Dictionary<SkinnedMeshRenderer,Vector3[]> restShirtVertices=new Dictionary<SkinnedMeshRenderer,Vector3[]>();
    static JObject RestSample(AmadeusCompanion c,string folder,string name,string state,float phase) {
        var actor=c.Actor;
        var r=new JObject{{"state",state},{"phase",phase},{"stateMatched",actor.GetCurrentAnimatorStateInfo(0).IsName("Base Layer."+state)}};
        r["isWindowSit"]=actor.GetBool("isWindowSit");r["isTaskbarSit"]=actor.GetBool("isTaskbarSit");
        var clips=new JArray();
        foreach(var clip in actor.GetCurrentAnimatorClipInfo(0))if(clip.clip)clips.Add(new JObject{
            {"name",clip.clip.name},{"weight",ClipWeight==null ? 1f : (float)ClipWeight.GetValue(clip)}});
        r["clips"]=clips;
        var raw=new JObject();
        foreach(var b in RestBones){var t=c.Vrm.Humanoid.GetBoneTransform(b);if(t)raw[b.ToString()]=RestXYZ(t.position);}
        r["bones"]=raw;r["up"]=RestXYZ(c.View.transform.up);r["forward"]=RestXYZ(c.View.transform.forward);
        var screenLo=new Vector2(1e6f,1e6f);var screenHi=-screenLo;
        var parts=actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(v=>v.enabled && v.sharedMesh).ToArray();
        r["visibleKhakiParts"]=parts.Count(v=>v.name.EndsWith(" [Khaki]",StringComparison.Ordinal));
        r["visibleMaidParts"]=parts.Count(v=>v.name.EndsWith(" [Maid]",StringComparison.Ordinal));
        int clientBottom,clientHeight,bar;RestBounds(out clientBottom,out clientHeight,out bar);
        r["clientBottom"]=clientBottom;r["clientHeight"]=clientHeight;r["workBottom"]=bar;
        var monitor=new RestMonitor{size=Marshal.SizeOf(typeof(RestMonitor))};
        GetMonitorInfoW(MonitorFromWindow(restWindow,2),ref monitor);
        r["displayBottom"]=monitor.monitor.bottom;
        var floors=new JObject();var gaps=new JObject();var mesh=new Mesh();
        var bodyProfile=new ContactProfile();var headProfile=new ContactProfile();var shoeProfile=new ContactProfile();var padProfile=new ContactProfile();var seatProfile=new ContactProfile();
        var headpieceBounds=new Rect();
        var hipProfile=new ContactProfile();var flankProfile=new ContactProfile();
        var skull=c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.Head);
        try {
            using(var stream=new BinaryWriter(File.Create(Path.Combine(folder,name+".mesh")))){
                stream.Write(parts.Length);
                foreach(var skin in parts) {
                    skin.BakeMesh(mesh);var vv=mesh.vertices;
                    byte[] encoded=Encoding.UTF8.GetBytes(skin.name);stream.Write(encoded.Length);stream.Write(encoded);
                    stream.Write(vv.Length);float bottom=1e6f,screenBottom=1e6f;
                    var projected=new Vector2[vv.Length];int vertexIndex=0;
                    foreach(var v in vv){
                        var p=BakedToWorld(skin,v);stream.Write(p.x);stream.Write(p.y);stream.Write(p.z);
                        bottom=Mathf.Min(bottom,p.y);
                        Vector2 sp=c.View.WorldToScreenPoint(p);projected[vertexIndex++]=sp;
                        screenLo=Vector2.Min(screenLo,sp);screenHi=Vector2.Max(screenHi,sp);screenBottom=Mathf.Min(screenBottom,sp.y);
                    }
                    var indices=new List<int>();for(int sub=0;sub<mesh.subMeshCount;sub++)indices.AddRange(mesh.GetTriangles(sub));
                    if(skin.name.StartsWith("Maid headpiece",StringComparison.Ordinal))
                        headpieceBounds=ContactRect(projected);
                    stream.Write(indices.Count);foreach(int i in indices)stream.Write(i);
                    if(skin.name.StartsWith("Shirt |")){
                        // The tailored shorts' UVs wrap each leg from the inseam. This
                        // rear arc runs over the seated underside on both costume meshes.
                        var materials=skin.sharedMaterials;var rear=skin.sharedMesh.uv.Select(uv=>uv.x>=.58f && uv.x<=.94f).ToArray();
                        Vector3[] original;if(!restShirtVertices.TryGetValue(skin,out original))original=skin.sharedMesh.vertices;
                        int joint=Array.IndexOf(skin.bones,c.Vrm.Humanoid.GetBoneTransform(HumanBodyBones.LeftUpperLeg));
                        float hipLine=joint>=0?skin.sharedMesh.bindposes[joint].inverse.MultiplyPoint3x4(Vector3.zero).y:1e20f;
                        var jointRear=original.Select((p,i)=>rear[i] && p.y>=hipLine-.003f).ToArray();
                        for(int sub=0;sub<materials.Length;sub++){
                            var mat=materials[sub];
                            if(mat && mat.name.StartsWith("Shirt dove white"))flankProfile.Mesh(projected,mesh.GetTriangles(sub));
                            if(mat && (mat.name.StartsWith("Tailored charcoal") || mat.name.StartsWith("Casual shorts"))){
                                seatProfile.Mesh(projected,mesh.GetTriangles(sub),rear);
                                hipProfile.Mesh(projected,mesh.GetTriangles(sub),jointRear);
                            }
                        }
                    }
                    if(skin.name.StartsWith("Hair · chestnut crown")){
                        int bone=Array.IndexOf(skin.bones,skull);
                        var rigid=skin.sharedMesh.boneWeights.Select(b=>b.boneIndex0==bone && b.weight0>.995f).ToArray();
                        headProfile.Mesh(projected,indices,rigid);
                    }else if(skin.name.StartsWith("Face ·") || skin.name.StartsWith("Ear "))headProfile.Mesh(projected,indices);
                    else if(skin.name.StartsWith("Round-toe shoes"))shoeProfile.Mesh(projected,indices);
                    else if(skin.name.StartsWith("White coat") || skin.name.StartsWith("Shirt |") || skin.name.StartsWith("Charcoal tights") ||
                        skin.name.StartsWith("Coat sleeves") || skin.name.StartsWith("Little hands"))bodyProfile.Mesh(projected,indices);
                    floors[skin.name]=bottom;gaps[skin.name]=bar-clientBottom+screenBottom*clientHeight/(float)Screen.height;
                }
            }
        } finally {UnityEngine.Object.Destroy(mesh);}
        r["worldMinimumY"]=floors;r["taskbarClearanceByMesh"]=gaps;r["pixelBounds"]=new JArray(screenLo.x,screenLo.y,screenHi.x,screenHi.y);
        r["lowestTaskbarClearance"]=bar-clientBottom+screenLo.y*clientHeight/(float)Screen.height;
        IntPtr seatWindow=name.StartsWith("app-snapped-",StringComparison.Ordinal)?RestTarget("app"):IntPtr.Zero;
        RestRect other;int edge=seatWindow!=IntPtr.Zero && GetWindowRect(seatWindow,out other)?other.top:bar;
        float scale=clientHeight/(float)Screen.height,row=(clientBottom-edge)/scale;
        CushionProfile(c,padProfile);
        if(state=="Sitting")r["nearbySceneObjects"]=OtherSeatObjects(c,screenLo,screenHi);
        var support=new JObject{{"physicalEdge",edge},{"screenFloorRow",row},{"desktopScale",scale},{"padRenderers",padProfile.padSources},
            {"body",bodyProfile.Read(row,scale)},{"head",headProfile.Read(row,scale)},{"shoe",shoeProfile.Read(row,scale)},{"pad",padProfile.Read(row,scale)},
            {"pelvisSurface",seatProfile.Read(row,scale)},{"hip",hipProfile.Read(row,scale)},{"flank",flankProfile.Read(row,scale)}};
        r["contact"]=support;
        var face=new Rect();
        if(padProfile.high>padProfile.low){
            var left=FaceMeshPoint(c,1);var right=FaceMeshPoint(c,-1);var mouth=FaceMeshPoint(c,2);
            float spread=Vector2.Distance(left,right);
            face=Rect.MinMaxRect(Mathf.Min(left.x,right.x)-spread*.10f,mouth.y-spread*.12f,
                Mathf.Max(left.x,right.x)+spread*.10f,Mathf.Max(left.y,right.y)+spread*.18f);
        }
        r["framebuffer"]=RestPicture(screenLo,screenHi,Path.Combine(folder,name+".png"),padProfile.high>padProfile.low,seatWindow,row,scale,padProfile,face,headpieceBounds,seatProfile);
        bool sittingOnBar=(state=="Sitting" && !name.StartsWith("floating-")) || name.StartsWith("WindowSit-") ||
            (name.StartsWith("bar-") && clips.All(it=>!((string)it["name"]).EndsWith("_WINDOW_LAY") && (string)it["name"]!="PET_SIT_06"));
        bool required=name.StartsWith("bar-",StringComparison.Ordinal) || name.StartsWith("deep-",StringComparison.Ordinal) ||
            name.StartsWith("Sleeping-",StringComparison.Ordinal) || sittingOnBar;
        support["required"]=required;
        support["directSeat"]=sittingOnBar;
        float ink=(float?)r["framebuffer"]["visibleContact"]["broadPx"]??1e6f;
        float body=(float?)support["body"]["broadPx"]??1e6f,head=(float?)support["head"]["broadPx"]??1e6f;
        float cushion=(float?)r["framebuffer"]["cushionInk"]["broadPx"]??1e6f;
        bool usesPad=state=="Sitting" && (int)support["pad"]["columns"]>0;
        // In the authored seated clip the contact garment overlaps the upper half of the thick cushion.
        float seatedHeight=(body-cushion)/Mathf.Max(1f,(padProfile.high-padProfile.low)*scale);
        float faceCover=(float)r["framebuffer"]["cushionFaceCoverage"];
        bool onPad=usesPad && cushion>=-2f && cushion<=4f && seatedHeight>=.38f && seatedHeight<=.68f &&
            (int)r["framebuffer"]["facePixels"]>0 && faceCover<.015f;
        support["expectsCushion"]=usesPad;
        if(usesPad)support["seatedHeightFraction"]=seatedHeight;
        support["onCushion"]=onPad;
        bool properLay=!name.StartsWith("deep-window-lay-",StringComparison.Ordinal) || clips.Any(it=>((string)it["name"]).EndsWith("_WINDOW_LAY",StringComparison.Ordinal));
        support["expectedClip"]=properLay;
        var pelvis=support["pelvisSurface"];int seatPixels=(int)r["framebuffer"]["seatInkColumns"];
        support["seatPass"]=(int)pelvis["columns"]>6 && ((float?)pelvis["minimumPx"]??999)>=-2f &&
            ((float?)pelvis["broadPx"]??999)<=2.5f && (int?)pelvis["columnsWithin3px"]>=4 && seatPixels>=4 && !usesPad;
        support["pass"]=sittingOnBar ? (bool)support["seatPass"] : !required || (ink>=-2f && ink<=4f &&
            (usesPad ? onPad : body>=-2f && body<=5f) && properLay && (state!="Sleeping" || head>=-2f && head<=5f));
        if(name=="Sleeping-0"){
            var hits=new JObject();
            foreach(int zone in new[]{1,-1,2}){var at=FaceMeshPoint(c,zone);hits[zone.ToString()]=c.FaceTapAt(at);}
            var shoes=MeshHalves(c,"Round-toe shoes");
            if(shoes.Count==2)hits["shoeHits"]=new JArray(c.Limbs.Pick(PairPixel(shoes,0)),c.Limbs.Pick(PairPixel(shoes,1)));
            r["projectedInput"]=hits;
        }
        if(name=="Sitting-0" || name=="native-edge-seat")
            File.WriteAllText(Path.Combine(folder,name+"-objects.json"),new JObject{{"scene",r["nearbySceneObjects"]},{"pad",padProfile.padSources}}.ToString());
        return r;
    }
    static IEnumerator NativeSnap(AmadeusCompanion c,UniWindowController win,string folder,string name,JObject report,JObject samples,Func<IEnumerator> whileDocked=null){
        var actor=c.Actor;var type=typeof(AvatarWindowHandler);
        var h=UnityEngine.Object.FindObjectsByType<AvatarWindowHandler>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .FirstOrDefault(v=>v.isActiveAndEnabled && (Animator)type.GetField("animator",Private).GetValue(v)==actor);
        var sample=new JObject();report[name+"Snap"]=sample;
        IntPtr target=RestTarget(name);RestRect rect;
        if(!h || target==IntPtr.Zero || !GetWindowRect(target,out rect)){sample["error"]="missing fixture window or active handler";yield break;}
        IntPtr appWindow=RestTarget("app");ShowWindowAsync(appWindow,name=="app" ? 4 : 0);
        yield return new WaitForSecondsRealtime(.35f);
        type.GetField("unityHWND",Private).SetValue(h,restWindow);
        var release=type.GetMethod("ClearSnapAndHide",Private);release.Invoke(h,new object[]{false});
        var origin=win.windowPosition;
        actor.SetBool("isSitting",false);actor.SetBool("IsSleeping",false);
        // The native controller has a Drag -> WindowSit transition, but no direct
        // Idle -> WindowSit edge. Emulate a held grab before native TrySnap runs.
        actor.SetBool("isDragging",true);
        actor.CrossFadeInFixedTime("Base Layer.Drag",0f,0);
        yield return new WaitForSecondsRealtime(.45f);
        sample["priorDrag"]=actor.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Drag");
        var compute=type.GetMethod("ComputeZoneDesktop",Private);
        var qry=new object[]{0f,0f};
        if(!(bool)compute.Invoke(h,qry)){sample["error"]="native probe unavailable";yield break;}
        var delta=new Vector2((rect.left+rect.right)*.5f-(float)qry[0],(float)qry[1]-rect.top);
        win.windowPosition+=delta;
        yield return new WaitForSecondsRealtime(.12f);
        type.GetMethod("UpdateCachedWindows",Private).Invoke(h,null);
        var cache=(IList)type.GetField("cachedWindows",Private).GetValue(h);
        var entry=type.GetNestedType("WindowEntry",BindingFlags.NonPublic);var handle=entry.GetField("hwnd");
        sample["enumerated"]=cache.Cast<object>().Any(it=>(IntPtr)handle.GetValue(it)==target);
        // A private desktop has no Explorer enumeration chain. Supply the real
        // external HWND and its measured bounds if the native list omits it.
        if(!(bool)sample["enumerated"]){
            var it=Activator.CreateInstance(entry);handle.SetValue(it,target);
            var rf=entry.GetField("rect");var boxed=Activator.CreateInstance(rf.FieldType);
            foreach(var p in new[]{new{n="Left",v=rect.left},new{n="Top",v=rect.top},new{n="Right",v=rect.right},new{n="Bottom",v=rect.bottom}})
                rf.FieldType.GetField(p.n).SetValue(boxed,p.v);
            rf.SetValue(it,boxed);entry.GetField("isTaskbar").SetValue(it,name=="bar");cache.Insert(0,it);
        }
        type.GetField("_unsnapCooldownUntil",Private).SetValue(h,-1f);
        type.GetField("_guardZoneActive",Private).SetValue(h,false);type.GetField("_recentUnsnap",Private).SetValue(h,false);
        var seek=type.GetMethod("TrySnap",Private);
        compute.Invoke(h,qry);sample["probeAtRelease"]=new JArray((float)qry[0],(float)qry[1]);sample["edge"]=rect.top;
        actor.SetBool("isDragging",false);actor.SetBool("isSitting",false);seek.Invoke(h,null);
        sample["matchedTarget"]=(IntPtr)type.GetField("snappedHWND",Private).GetValue(h)==target;
        sample["requested"]=actor.GetBool("isWindowSit");sample["taskbarBranch"]=actor.GetBool("isTaskbarSit");
        if((bool)sample["matchedTarget"] && whileDocked!=null){
            actor.SetFloat("WindowSitIndex",0);
            yield return new WaitForSecondsRealtime(.8f);
            yield return whileDocked();
        }else if((bool)sample["matchedTarget"]){
            foreach(int index in (name=="bar" ? Enumerable.Range(0,13).ToArray() : new[]{0,5})){
                float end=Time.realtimeSinceStartup+.85f;
                do {actor.SetFloat("WindowSitIndex",index);yield return null;} while(Time.realtimeSinceStartup<end);
                yield return new WaitForEndOfFrame();
                string key=name+"-snapped-"+index;
                samples[key]=RestSample(c,folder,key,"WindowSit",-1);
                if(name=="bar" && index==2){
                    var wheel=UnityEngine.Object.FindObjectsByType<AvatarScaleController>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
                        .FirstOrDefault(v=>v.isActiveAndEnabled);
                    var slider=wheel ? typeof(AvatarScaleController).GetField("avatarSizeSlider",Private).GetValue(wheel) as UnityEngine.UI.Slider : null;
                    if(slider){
                        float originalSize=slider.value;
                        slider.value=slider.minValue;yield return new WaitForSecondsRealtime(.65f);yield return new WaitForEndOfFrame();
                        samples["bar-small"]=RestSample(c,folder,"bar-small","WindowSit",-1);
                        samples["bar-small"]["modelScale"]=actor.transform.lossyScale.y;
                        slider.value=originalSize;yield return new WaitForSecondsRealtime(.65f);
                    }
                }
                if(name=="bar" && (index==0 || index==10 || index==12)){
                    samples[key]["appShown"]=IsWindowVisible(appWindow);
                    ShowWindowAsync(appWindow,4);
                    yield return new WaitForSecondsRealtime(1.05f);yield return new WaitForEndOfFrame();
                    string overlay="bar-overlap-"+index;
                    samples[overlay]=RestSample(c,folder,overlay,"WindowSit",-1);
                    samples[overlay]["appShown"]=IsWindowVisible(appWindow);
                    ShowWindowAsync(appWindow,0);yield return new WaitForSecondsRealtime(.55f);
                }
                if(index==0){
                    if(name=="bar") {yield return SeatedLimbClicks(c,sample);yield return SeatedFaceClick(c,sample);}
                    Vector2 first=win.windowPosition;float motion=0;int frames=0;
                    float until=Time.realtimeSinceStartup+2f;
                    do{
                        yield return new WaitForEndOfFrame();
                        motion=Mathf.Max(motion,Vector2.Distance(first,win.windowPosition));frames++;yield return null;
                    }while(Time.realtimeSinceStartup<until);
                    sample["settledTravelPx"]=motion;sample["settledFrames"]=frames;
                    sample["stableTarget"]=(IntPtr)type.GetField("snappedHWND",Private).GetValue(h)==target;
                }
            }
        }
        release.Invoke(h,new object[]{false});win.windowPosition=origin;yield return new WaitForSecondsRealtime(.6f);
        sample["released"]=(IntPtr)type.GetField("snappedHWND",Private).GetValue(h)==IntPtr.Zero && !actor.GetBool("isWindowSit");
        sample["returnWindowDeltaPx"]=Vector2.Distance(win.windowPosition,origin);
    }
    public static IEnumerator CheckRestPostures(AmadeusCompanion c) {
        string outfit=c.Wardrobe && c.Wardrobe.WearsMaid ? "maid" : c.Wardrobe && c.Wardrobe.WearsKhaki ? "khaki" : "lab";
        string suffix=outfit=="lab" ? "" : "-"+outfit;
        string folder=Path.Combine(Output,"rest-posture"+suffix);Directory.CreateDirectory(folder);
        string reportFile=Path.Combine(Output,"posture"+suffix+"-check.json");
        var actor=c.Actor;var samples=new JObject();
        restShirtVertices.Clear();
        foreach(var skin in actor.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if(skin.sharedMesh && skin.name.StartsWith("Shirt |"))restShirtVertices[skin]=skin.sharedMesh.vertices;
        var report=new JObject{{"version",c.Vrm.Vrm.Meta.Version},{"outfit",outfit},{"samples",samples},{"modelScale",actor.transform.lossyScale.y}};
        yield return new WaitForSecondsRealtime(2.4f);
        var win=UniWindowController.current;
        var big=UnityEngine.Object.FindObjectsByType<AvatarBigScreenHandler>(FindObjectsInactive.Include,FindObjectsSortMode.None).First(h=>h.avatarAnimator==actor);
        if(!BindProbeWindow(win,big,report)){File.WriteAllText(reportFile,report.ToString());Application.Quit();yield break;}
        restWindow=new IntPtr((long)report["unityWindow"]);
        int bottom,height,bar;RestBounds(out bottom,out height,out bar);
        var start=win.windowPosition;report["beforeWindow"]=XY(start);
        MoveRestWindow(win,0);
        yield return new WaitForSecondsRealtime(.4f);
        // The native detector measures the scene's snap zone, which can differ
        // from the lower edge of the Windows client on a customised avatar.
        var detector=UnityEngine.Object.FindObjectsByType<AvatarTaskbarController>(FindObjectsInactive.Include,FindObjectsSortMode.None)
            .FirstOrDefault(b=>b.isActiveAndEnabled && (b.avatarAnimator==actor || (Animator)typeof(AvatarTaskbarController).GetField("animator",Private).GetValue(b)==actor));
        var native=new JObject();report["nativeTaskbarEntry"]=native;
        if(detector){
            var type=typeof(AvatarTaskbarController);type.GetField("unityHWND",Private).SetValue(detector,restWindow);
            native["offset"]=XY(detector.snapZoneOffset);native["size"]=XY(detector.snapZoneSize);
            native["drivesActor"]=(Animator)type.GetField("animator",Private).GetValue(detector)==actor;
            MoveRestWindow(win,Mathf.RoundToInt(2-detector.snapZoneOffset.y-.5f*detector.snapZoneSize.y));
            yield return new WaitForSecondsRealtime(.85f);
            native["sittingFlag"]=actor.GetBool("isSitting");
            native["state"]=actor.GetCurrentAnimatorStateInfo(0).IsName("Base Layer.Sitting");
            if((bool)native["state"])samples["native-edge-seat"]=RestSample(c,folder,"native-edge-seat","Sitting",-1);
        }
        string[] states={"Idle","Sitting","WindowSit","Sleeping","Sitting","WindowSit","Sleeping","Sleeping","Sitting","Sitting","Idle"};
        string[] labels={"standing","Sitting","WindowSit","Sleeping","deep-seat","deep-window-lay","deep-sleep","floating-sleep","near-seat","floating-seat","standing-return"};
        float[][] phases={new[]{0f},new[]{.18f,.64f},new[]{.32f},new[]{.04f,.19f,.37f,.56f,.77f,.94f},
            new[]{.18f,.64f},new[]{.22f,.59f},new[]{.04f,.37f,.77f},new[]{.04f},new[]{.36f},new[]{.36f},new[]{0f}};
        for(int i=0;i<states.Length;i++){
            string state=states[i];
            int displacement=i>=4 && i<=6 ? Mathf.RoundToInt(height*.42f) : i==7 || i==9 ? -Mathf.RoundToInt(height*.30f) : i==8 ? -16 : 0;
            MoveRestWindow(win,displacement);yield return null;
            for(int s=0;s<phases[i].Length;s++){
                float p=phases[i][s];int hash=Animator.StringToHash("Base Layer."+state);
                float until=Time.realtimeSinceStartup+.65f;
                do{
                    actor.SetFloat("WindowSitIndex",i==5 ? (s==0?10f:12f) : 0f);
                    actor.SetBool("isSitting",state=="Sitting");actor.SetBool("isWindowSit",state=="WindowSit");actor.SetBool("isTaskbarSit",i==5);actor.SetBool("IsSleeping",state=="Sleeping");
                    actor.CrossFadeInFixedTime(hash,0f,0,p*(state=="Sleeping"?35f:19.96f),0f);yield return null;
                }while(Time.realtimeSinceStartup<until);
                yield return new WaitForEndOfFrame();
                string key=i==0 || i==states.Length-1 ? labels[i] : labels[i]+"-"+s;
                samples[key]=RestSample(c,folder,key,state,p);
            }
        }
        yield return NativeSnap(c,win,folder,"bar",report,samples);
        yield return NativeSnap(c,win,folder,"app",report,samples);
        win.windowPosition=start;
        report["clipsReached"]=samples.Properties().All(pair=>(bool)pair.Value["stateMatched"]);
        report["boundaryPass"]=samples.Properties().Where(pair=>!pair.Name.StartsWith("standing")).All(pair=>{
            var pose=pair.Value;
            float ledge=(bool)pose["contact"]["directSeat"] ? (float)pose["displayBottom"]-(float)pose["workBottom"] : 0f;
            return (float)pose["lowestTaskbarClearance"]>=-ledge-1.5f && (float)pose["pixelBounds"][1]>=-1.5f;
        });
        report["supportPass"]=samples.Properties().All(pair=>(bool)pair.Value["contact"]["pass"]);
        report["framebufferPass"]=samples.Properties().All(pair=>(bool)pair.Value["framebuffer"]["pass"]);
        int maidCount=actor.GetComponentsInChildren<SkinnedMeshRenderer>(true).Count(r=>r.name.EndsWith(" [Maid]",StringComparison.Ordinal));
        report["outfitPass"]=samples.Properties().All(pair=>(int)pair.Value["visibleKhakiParts"]==(outfit=="khaki"?6:0) &&
            (int)pair.Value["visibleMaidParts"]==(outfit=="maid"?maidCount:0));
        report["overlapFixturesPass"]=new[]{0,10,12}.All(i=>(bool?)samples["bar-snapped-"+i]?["appShown"]==false &&
            (bool?)samples["bar-overlap-"+i]?["appShown"]==true);
        report["passed"]=(bool)report["clipsReached"] && (bool)report["boundaryPass"] && (bool)report["supportPass"] &&
            (bool)report["framebufferPass"] && (bool)report["overlapFixturesPass"] && (bool)report["outfitPass"] &&
            new[]{"barSnap","appSnap"}.All(k=>((bool?)report[k]["matchedTarget"]??false) && ((bool?)report[k]["stableTarget"]??false) &&
                ((bool?)report[k]["released"]??false) && ((float?)report[k]["settledTravelPx"]??99999)<5f && ((float?)report[k]["returnWindowDeltaPx"]??99999)<5f) &&
            ((bool?)report["barSnap"]["faceClickPass"]??false) && ((bool?)report["barSnap"]["limbClickPass"]??false);
        File.WriteAllText(reportFile,report.ToString());
        Debug.Log("[Amadeus] rest postures sampled: "+samples.Count);
        Application.Quit();
    }
}
