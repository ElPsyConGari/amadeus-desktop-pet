using System;
using System.Collections.Generic;
using UnityEngine;
using UniVRM10;

// A rotating body can rest on a heel, a cuff, a cheek or the back of the head.
// Keep actual mesh support points and pose them with the current skin matrices.
internal sealed class ChibiRestContacts
{
    readonly List<Surface> surfaces = new List<Surface>();
    readonly List<SoftSurface> hair = new List<SoftSurface>();
    readonly List<SoftSurface> coat = new List<SoftSurface>();
    readonly List<SoftSurface> shorts = new List<SoftSurface>();
    readonly List<SoftSurface> seatedSoftParts = new List<SoftSurface>();
    readonly List<Vector3> headFloor = new List<Vector3>(), bodyFloor = new List<Vector3>();
    readonly Transform head;
    readonly LegContact[] legs={new LegContact(),new LegContact()};
    float bearingY, reclining,seatY,hipY,flankY;
    Vector3 seatPoint,hipPoint,flankPoint;
    public float SoleRow {get;private set;}

    sealed class LegContact {
        public Transform thigh,knee,foot;
        public readonly List<Vector3> contour=new List<Vector3>();
        public bool applied;
        public Quaternion before,after;
        public bool kneeApplied;
        public Quaternion kneeBefore,kneeAfter;
    }

    struct Sample {
        public Vector3 point;
        public BoneWeight weight;
        public int leg;
        public bool seat,hip,flank;
    }

    sealed class Surface {
        public SkinnedMeshRenderer renderer;
        public Transform[] bones;
        public Matrix4x4[] bind, current;
        public Sample[] samples;
        public bool isHead,isShoe,looseSkirt,anatomy;
        // World xyz and inverse clip w from the most recent GetBounds call.
        public Vector4[] projected;
    }

    static Vector3[] Directions(int count) {
        var result = new List<Vector3> {Vector3.up, Vector3.down, Vector3.right, Vector3.left,
                                        Vector3.forward, Vector3.back};
        // Evenly spaced directions also cover the diagonals in a reclining pose.
        const float goldenAngle = 2.39996323f;
        for(int i=0; i<count; i++) {
            float y=1f-2f*(i+.5f)/count, r=Mathf.Sqrt(1f-y*y), a=goldenAngle*i;
            result.Add(new Vector3(Mathf.Cos(a)*r,y,Mathf.Sin(a)*r));
        }
        return result.ToArray();
    }

    public ChibiRestContacts(Animator actor,ChibiMaidSkirt maidSkirt=null) {
        var skins=actor.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var vrm=actor.GetComponentInChildren<Vrm10Instance>();
        if(vrm){
            legs[0].thigh=vrm.Humanoid.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            legs[1].thigh=vrm.Humanoid.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            legs[0].knee=vrm.Humanoid.GetBoneTransform(HumanBodyBones.LeftLowerLeg);legs[1].knee=vrm.Humanoid.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            legs[0].foot=vrm.Humanoid.GetBoneTransform(HumanBodyBones.LeftFoot);legs[1].foot=vrm.Humanoid.GetBoneTransform(HumanBodyBones.RightFoot);
        }
        Transform skull=null;
        foreach(var skin in skins) {
            if(!skin.sharedMesh || !skin.sharedMesh.name.StartsWith("Face ·",StringComparison.Ordinal))continue;
            var weights=skin.sharedMesh.boneWeights;
            if(weights.Length>0)skull=skin.bones[weights[0].boneIndex0];
            break;
        }
        head=skull;
        var bodyDirections=Directions(74);
        var headDirections=Directions(258);
        foreach(var skin in skins) {
            var mesh=maidSkirt!=null && skin==maidSkirt.Skin ? maidSkirt.Source : skin.sharedMesh;
            if(!mesh)continue;
            string name=mesh.name;
            if(name.StartsWith("Hair ·",StringComparison.Ordinal)){
                var lockMesh=new SoftSurface(skin,false);
                if(lockMesh.Count>0)hair.Add(lockMesh);
            }
            if(name.StartsWith("Maid headpiece",StringComparison.Ordinal))
                hair.Add(new SoftSurface(skin,false,headwear:true));
            if(name.StartsWith("White coat") || name.StartsWith("Coat sleeves") ||
                name.StartsWith("Lapel |") || name.StartsWith("Maid trim |",StringComparison.Ordinal)){
                var panel=new SoftSurface(skin,true,model:mesh);
                if(panel.Count>0)coat.Add(panel);
            }
            if(name.StartsWith("Shirt |")){
                int sub=ShortsSubmesh(skin);
                if(sub>=0)shorts.Add(new SoftSurface(skin,true,new HashSet<int>(mesh.GetTriangles(sub))));
            }
            bool crown=name.StartsWith("Hair · chestnut crown",StringComparison.Ordinal);
            bool head=name.StartsWith("Face ·",StringComparison.Ordinal) || name.StartsWith("Ear ",StringComparison.Ordinal);
            bool body=name.StartsWith("Charcoal tights",StringComparison.Ordinal) || name.StartsWith("Round-toe shoes",StringComparison.Ordinal)
                || name.StartsWith("White coat",StringComparison.Ordinal) || name.StartsWith("Coat sleeves",StringComparison.Ordinal)
                || name.StartsWith("Little hands",StringComparison.Ordinal) || name.StartsWith("Shirt |",StringComparison.Ordinal);
            if(!head && !body && !crown)continue;
            var points=mesh.vertices;
            var weights=mesh.boneWeights;
            var bones=skin.bones;
            var bind=mesh.bindposes;
            if(weights.Length!=points.Length || bind.Length!=bones.Length)continue;
            int socket=Array.IndexOf(bones,legs[0].thigh);
            float socketY=socket<0?1e20f:bind[socket].inverse.MultiplyPoint3x4(Vector3.zero).y;
            if(name.StartsWith("Charcoal tights") && socket>=0){
                var thigh=new HashSet<int>();
                for(int i=0;i<points.Length;i++)if(points[i].y>socketY-.17f)thigh.Add(i);
                seatedSoftParts.Add(new SoftSurface(skin,true,thigh));
            }else if(name.StartsWith("Little hands"))seatedSoftParts.Add(new SoftSurface(skin,true));
            var groups=new Dictionary<int,List<int>>();
            for(int i=0;i<points.Length;i++){
                var w=weights[i];
                // The scalp can support a reclining head. Loose spring-driven
                // hair tips cannot support the weight of the whole character.
                if(crown && (!skull || bones[w.boneIndex0]!=skull || w.weight0<.999f))continue;
                // Separate mixed and rigid skin near knees and elbows. A point
                // inside the standing silhouette may become an extremum there.
                int second=w.weight1>.001f ? w.boneIndex1+1 : 0;
                int group=(w.boneIndex0*(bones.Length+1)+second)*5+Mathf.RoundToInt(4*w.weight0);
                List<int> members;
                if(!groups.TryGetValue(group,out members)){members=new List<int>();groups.Add(group,members);}
                members.Add(i);
            }
            var selected=new HashSet<int>();
            foreach(var group in groups.Values){
                if(group.Count<=16){foreach(int i in group)selected.Add(i);continue;}
                foreach(var direction in head||crown ? headDirections : bodyDirections){
                    int extreme=group[0];float best=Vector3.Dot(points[extreme],direction);
                    foreach(int i in group){
                        float value=Vector3.Dot(points[i],direction);
                        if(value>best){best=value;extreme=i;}
                    }
                    selected.Add(extreme);
                }
            }
            var seat=name.StartsWith("Shirt |") ? SeatVertices(skin,points,vrm) : null;
            if(seat!=null)selected.UnionWith(seat);
            // The fitted lab shirt gives every outfit the same ribcage and
            // pelvis. Its bind surface is available even when the coat is hidden.
            bool anatomy=name.StartsWith("Shirt |") && name.IndexOf(" [",StringComparison.Ordinal)<0;
            HashSet<int> flank=null;
            if(anatomy){
                int sub=Array.FindIndex(skin.sharedMaterials,m=>m && m.name.StartsWith("Shirt dove white"));
                if(sub>=0){flank=new HashSet<int>(mesh.GetTriangles(sub));selected.UnionWith(flank);}
            }
            if(selected.Count==0)continue;
            var samples=new Sample[selected.Count];int at=0;
            bool shoe=name.StartsWith("Round-toe shoes",StringComparison.Ordinal);
            bool legSurface=shoe || name.StartsWith("Charcoal tights",StringComparison.Ordinal);
            foreach(int index in selected){
                var w=weights[index];int leg=-1;
                if(legSurface)for(int i=0;i<legs.Length;i++)
                    if(legs[i].thigh && bones[w.boneIndex0].IsChildOf(legs[i].thigh))leg=i;
                bool rear=seat!=null && seat.Contains(index);
                samples[at++]=new Sample{point=points[index],weight=w,leg=leg,seat=rear,
                    hip=anatomy && rear && points[index].y>=socketY-.003f,flank=flank!=null && flank.Contains(index)};
            }
            surfaces.Add(new Surface{renderer=skin,bones=bones,bind=bind,current=new Matrix4x4[bones.Length],
                samples=samples,isHead=head || crown,isShoe=shoe,anatomy=anatomy,
                looseSkirt=maidSkirt!=null && skin==maidSkirt.Skin,projected=new Vector4[samples.Length]});
        }
    }

    // The rear of the fitted shorts is the visible pelvic surface. Identify
    // its back in bind space, independently of the pet's facing or animation.
    static int ShortsSubmesh(SkinnedMeshRenderer skin){
        return Array.FindIndex(skin.sharedMaterials,m=>m && (m.name.StartsWith("Tailored charcoal") || m.name.StartsWith("Casual shorts")));
    }
    static HashSet<int> SeatVertices(SkinnedMeshRenderer skin,Vector3[] vertices,Vrm10Instance vrm){
        if(!vrm)return null;
        int sub=ShortsSubmesh(skin);
        if(sub<0)return null;
        var bones=skin.bones;var bind=skin.sharedMesh.bindposes;
        int left=Array.IndexOf(bones,vrm.Humanoid.GetBoneTransform(HumanBodyBones.LeftUpperLeg));
        int right=Array.IndexOf(bones,vrm.Humanoid.GetBoneTransform(HumanBodyBones.RightUpperLeg));
        int spine=Array.IndexOf(bones,vrm.Humanoid.GetBoneTransform(HumanBodyBones.Chest));
        if(spine<0)spine=Array.IndexOf(bones,vrm.Humanoid.GetBoneTransform(HumanBodyBones.Spine));
        if(left<0 || right<0 || spine<0)return null;
        Vector3 l=bind[left].inverse.MultiplyPoint3x4(Vector3.zero),r=bind[right].inverse.MultiplyPoint3x4(Vector3.zero);
        Vector3 up=bind[spine].inverse.MultiplyPoint3x4(Vector3.zero)-(l+r)*.5f;
        Vector3 back=Vector3.Cross(l-r,up).normalized;
        var ids=new HashSet<int>(skin.sharedMesh.GetTriangles(sub));
        float min=1e10f,max=-1e10f;
        foreach(int i in ids){float depth=Vector3.Dot(vertices[i],back);min=Mathf.Min(min,depth);max=Mathf.Max(max,depth);}
        float cutoff=Mathf.Lerp(min,max,.66f);
        ids.RemoveWhere(i=>Vector3.Dot(vertices[i],back)<cutoff);
        return ids;
    }
    public bool TrySeat(out Vector3 point){point=seatPoint;return seatY<1e19f;}
    public bool TryBodyLedge(bool onSide,out Vector3 point){
        point=onSide?flankPoint:hipPoint;return (onSide?flankY:hipY)<1e19f;
    }

    // Bend soft material locally against the contact plane. Keep the authored
    // mesh and active shape keys so dragging away restores the free silhouette.
    sealed class SoftSurface {
        readonly SkinnedMeshRenderer skin;
        readonly Mesh original;
        Mesh bent;
        readonly Transform[] bones;
        readonly Matrix4x4[] bind;
        readonly Vector3[] rest,deformed;
        readonly BoneWeight[] weights;
        readonly int[] free,used;
        readonly Bounds[] jointBounds;
        readonly Vector4[] floorPlane,sidePlane;
        readonly Vector3[][] shapeDeltas;
        readonly float[] shapeWeights;
        readonly bool cloth;
        public int Count { get { return free.Length; } }

        public SoftSurface(SkinnedMeshRenderer renderer,bool cloth,HashSet<int> region=null,Mesh model=null,bool headwear=false){
            this.cloth=cloth;
            skin=renderer;original=model ? model : skin.sharedMesh;
            rest=original.vertices;deformed=(Vector3[])rest.Clone();weights=original.boneWeights;
            bones=skin.bones;bind=original.bindposes;
            var flexible=Array.ConvertAll(bones,b=>b && b.name.StartsWith("hair",StringComparison.OrdinalIgnoreCase));
            var indices=new List<int>();var populated=new bool[bones.Length];
            jointBounds=new Bounds[bones.Length];
            for(int i=0;i<weights.Length;i++){
                var w=weights[i];
                if(region!=null && !region.Contains(i))continue;
                if(!cloth && !headwear && !(flexible[w.boneIndex0] || w.weight1>0 && flexible[w.boneIndex1] ||
                    w.weight2>0 && flexible[w.boneIndex2] || w.weight3>0 && flexible[w.boneIndex3]))continue;
                indices.Add(i);
                Grow(w.boneIndex0,rest[i],populated);
                if(w.weight1>0)Grow(w.boneIndex1,rest[i],populated);
                if(w.weight2>0)Grow(w.boneIndex2,rest[i],populated);
                if(w.weight3>0)Grow(w.boneIndex3,rest[i],populated);
            }
            free=indices.ToArray();var joints=new List<int>();
            for(int i=0;i<populated.Length;i++)if(populated[i])joints.Add(i);
            used=joints.ToArray();floorPlane=new Vector4[bones.Length];sidePlane=new Vector4[bones.Length];
            shapeDeltas=new Vector3[cloth ? original.blendShapeCount : 0][];shapeWeights=new float[shapeDeltas.Length];
            for(int s=0;s<shapeDeltas.Length;s++){
                shapeDeltas[s]=new Vector3[rest.Length];original.GetBlendShapeFrameVertices(s,0,shapeDeltas[s],null,null);
            }
        }
        void Grow(int index,Vector3 point,bool[] populated) {
            if(populated[index])jointBounds[index].Encapsulate(point);
            else {jointBounds[index]=new Bounds(point,Vector3.zero);populated[index]=true;}
        }
        static Vector4 PlaneInMesh(Matrix4x4 m,Vector3 n,float offset){
            return new Vector4(m.m00*n.x+m.m10*n.y+m.m20*n.z,m.m01*n.x+m.m11*n.y+m.m21*n.z,
                               m.m02*n.x+m.m12*n.y+m.m22*n.z,m.m03*n.x+m.m13*n.y+m.m23*n.z+offset);
        }
        static float Distance(Vector4 plane,Vector3 p){return plane.x*p.x+plane.y*p.y+plane.z*p.z+plane.w;}
        static Vector4 Blend(Vector4[] planes,BoneWeight w){
            var result=planes[w.boneIndex0]*w.weight0;
            if(w.weight1>0)result+=planes[w.boneIndex1]*w.weight1;
            if(w.weight2>0)result+=planes[w.boneIndex2]*w.weight2;
            if(w.weight3>0)result+=planes[w.boneIndex3]*w.weight3;
            return result;
        }
        public void Fit(Vector3 normal,float floorOffset,Vector3 right,float sideOffset,float band){
            if(!skin || !skin.enabled || !skin.gameObject.activeInHierarchy){Clear();return;}
            bool nearby=false;
            foreach(int j in used){
                Matrix4x4 m=bones[j].localToWorldMatrix*bind[j];
                var n=floorPlane[j]=PlaneInMesh(m,normal,floorOffset);
                sidePlane[j]=PlaneInMesh(m,right,sideOffset);
                var box=jointBounds[j];var e=box.extents;
                float lower=Distance(n,box.center)-Mathf.Abs(n.x)*e.x-Mathf.Abs(n.y)*e.y-Mathf.Abs(n.z)*e.z;
                if(lower<band)nearby=true;
            }
            for(int s=0;s<shapeWeights.Length;s++){
                shapeWeights[s]=skin.GetBlendShapeWeight(s)*.01f;
                if(shapeWeights[s]>.001f)nearby=true;
            }
            if(!nearby){Clear();return;}
            bool touches=false;
            foreach(int i in free){
                var p=rest[i];
                for(int s=0;s<shapeWeights.Length;s++)if(shapeWeights[s]>.001f)p+=shapeDeltas[s][i]*shapeWeights[s];
                var w=weights[i];var plane=Blend(floorPlane,w);float h=Distance(plane,p);
                deformed[i]=rest[i];
                if(h>=band)continue;
                // Hair tapers toward the edge. The cloth makes full contact
                // past the rounded fold, including the short seam under the hip.
                float fold=Mathf.Max(0f,h+band);
                float lift=(cloth ? fold*fold/(4f*band) : band/(2f-h/band))-h;
                var n=new Vector3(plane.x,plane.y,plane.z);float n2=n.sqrMagnitude;
                if(n2<1e-10f)continue;
                var side=Blend(sidePlane,w);var t=new Vector3(side.x,side.y,side.z);
                t-=n*(Vector3.Dot(t,n)/n2);
                float slide=Mathf.Clamp(Distance(side,p)/(band*9f),-1f,1f)*lift*.58f;
                deformed[i]+=n*(lift/n2)+t*(slide/Mathf.Max(1e-8f,t.sqrMagnitude));
                touches=true;
            }
            if(!touches){Clear();return;}
            if(!bent){bent=UnityEngine.Object.Instantiate(original);bent.name=original.name;}
            bent.vertices=deformed;
            if(skin.sharedMesh!=bent)skin.sharedMesh=bent;
        }
        public void Clear(){if(skin && bent && skin.sharedMesh==bent)skin.sharedMesh=original;}
        public void Release(){Clear();if(bent)UnityEngine.Object.Destroy(bent);}
    }

    void FitFloor(List<SoftSurface> parts,Camera view,Vector3 center,float row,float bendPixels){
        var right=view.transform.right;
        Vector3 at=view.WorldToScreenPoint(center);at.y=row;
        Vector3 start=view.ScreenToWorldPoint(at);
        var ray=view.ScreenPointToRay(at);var normal=Vector3.Cross(ray.direction,right).normalized;
        at.y+=bendPixels;
        float band=Mathf.Max(.0001f,Vector3.Dot(normal,view.ScreenToWorldPoint(at)-start));
        float offset=-Vector3.Dot(normal,start),side=-Vector3.Dot(right,center);
        foreach(var part in parts)part.Fit(normal,offset,right,side,band);
    }
    public void SetHairFloor(Camera view,float row){
        if(!head || !view || view.pixelRect.height<1){ClearHairFloor();return;}
        FitFloor(hair,view,head.position,row,4f);
    }
    public void SetCoatFloor(Camera view,Vector3 center,float row,float bendPixels,float pixel,bool foldedHip=false){
        FitFloor(coat,view,center,row,bendPixels);
        FitFloor(shorts,view,center,row,.5f*pixel);
        if(foldedHip)FitFloor(seatedSoftParts,view,center,row,.5f*pixel);
        else foreach(var part in seatedSoftParts)part.Clear();
    }
    public void ClearHairFloor(){foreach(var h in hair)h.Clear();}
    public void ClearCoatFloor(){foreach(var panel in coat)panel.Clear();foreach(var seat in shorts)seat.Clear();foreach(var part in seatedSoftParts)part.Clear();}
    public void Dispose(){RestoreLegs();foreach(var h in hair)h.Release();foreach(var panel in coat)panel.Release();foreach(var seat in shorts)seat.Release();foreach(var part in seatedSoftParts)part.Release();}

    public bool GetBounds(Camera camera,out Rect bounds,out Vector3 lowest) {
        bounds=new Rect();lowest=Vector3.zero;
        if(!camera || surfaces.Count==0)return false;
        Vector2 minimum=new Vector2(1e20f,1e20f), maximum=-minimum;
        float supportLow=1e20f;
        bearingY=seatY=hipY=flankY=SoleRow=1e20f;
        Matrix4x4 projection=camera.projectionMatrix*camera.worldToCameraMatrix;
        Rect viewport=camera.pixelRect;
        foreach(var s in surfaces){
            if(!s.renderer)continue;
            bool visible=s.renderer.enabled && s.renderer.gameObject.activeInHierarchy;
            if(!visible && !s.anatomy)continue;
            for(int i=0;i<s.bones.Length;i++)if(s.bones[i])s.current[i]=s.bones[i].localToWorldMatrix*s.bind[i];
            for(int i=0;i<s.samples.Length;i++){
                var v=s.samples[i];
                var w=v.weight;var p=v.point;
                Vector3 world=s.current[w.boneIndex0].MultiplyPoint3x4(p)*w.weight0;
                if(w.weight1>0)world+=s.current[w.boneIndex1].MultiplyPoint3x4(p)*w.weight1;
                if(w.weight2>0)world+=s.current[w.boneIndex2].MultiplyPoint3x4(p)*w.weight2;
                if(w.weight3>0)world+=s.current[w.boneIndex3].MultiplyPoint3x4(p)*w.weight3;
                float clipW=projection.m30*world.x+projection.m31*world.y+projection.m32*world.z+projection.m33;
                s.projected[i]=new Vector4(world.x,world.y,world.z,clipW>.00001f?1f/clipW:0f);
                if(clipW<=.00001f)continue;
                Vector2 ndc=new Vector2((projection.m00*world.x+projection.m01*world.y+projection.m02*world.z+projection.m03)/clipW,
                                        (projection.m10*world.x+projection.m11*world.y+projection.m12*world.z+projection.m13)/clipW);
                if(v.hip && ndc.y<hipY){hipY=ndc.y;hipPoint=world;}
                if(v.flank && ndc.y<flankY){flankY=ndc.y;flankPoint=world;}
                if(!visible)continue;
                // A bell-shaped hem expands the painted silhouette. Only the
                // leg, trunk or head inside it can carry the reclining body.
                if(!s.looseSkirt && ndc.y<supportLow){supportLow=ndc.y;lowest=world;}
                if(v.seat && ndc.y<seatY){seatY=ndc.y;seatPoint=world;}
                if(s.isShoe)SoleRow=Mathf.Min(SoleRow,ndc.y);
                if(!s.isShoe && !s.looseSkirt && v.leg<0)bearingY=Mathf.Min(bearingY,ndc.y);
                minimum=Vector2.Min(minimum,ndc);maximum=Vector2.Max(maximum,ndc);
            }
        }
        if(minimum.y>maximum.y)return false;
        SoleRow=viewport.y+(SoleRow+1f)*.5f*viewport.height;
        bounds=Rect.MinMaxRect(viewport.x+(minimum.x+1f)*.5f*viewport.width,viewport.y+(minimum.y+1f)*.5f*viewport.height,
                               viewport.x+(maximum.x+1f)*.5f*viewport.width,viewport.y+(maximum.y+1f)*.5f*viewport.height);
        return true;
    }

    // For a roll about the viewing axis each vertex retains its camera depth.
    // Its projected height is thus exactly a*sin(angle)+b*cos(angle)+c,
    // even when the solid head and the soles are at different depths.
    static float RolledBottom(List<Vector3> points,float sin,float cos) {
        float low=1e20f;
        foreach(var p in points)low=Mathf.Min(low,p.x*sin+p.y*cos+p.z);
        return low;
    }
    float FloorDifference(float degrees) {
        float radians=degrees/GazeRange.DegreesPerRadian;
        float sin=Mathf.Sin(radians),cos=Mathf.Cos(radians);
        return RolledBottom(bodyFloor,sin,cos)-RolledBottom(headFloor,sin,cos);
    }
    struct ScreenRoll {
        readonly Vector3 pivot,right,up,yRow;
        readonly float projectRight,projectUp,offset;
        public ScreenRoll(Camera camera,Vector3 center) {
            pivot=center;right=camera.transform.right;up=camera.transform.up;
            var matrix=camera.projectionMatrix*camera.worldToCameraMatrix;
            yRow=new Vector3(matrix.m10,matrix.m11,matrix.m12);offset=matrix.m13;
            projectRight=Vector3.Dot(yRow,right);projectUp=Vector3.Dot(yRow,up);
        }
        public Vector3 Height(Vector4 v) {
            var world=new Vector3(v.x,v.y,v.z);var d=world-pivot;
            float x=Vector3.Dot(d,right),y=Vector3.Dot(d,up);
            float a=(x*projectUp-y*projectRight)*v.w,b=(x*projectRight+y*projectUp)*v.w;
            return new Vector3(a,b,(Vector3.Dot(yRow,world)+offset)*v.w-b);
        }
    }
    // Call after GetBounds and before changing the hip transform. Positive
    // rotation is about camera.forward, applied to the existing animated pose.
    public float RestingRoll(Camera camera,Vector3 pivot) {
        reclining=0f;
        if(!head || !camera)return 0f;
        Vector3 axis=camera.WorldToScreenPoint(pivot)-camera.WorldToScreenPoint(head.position);
        float across=Mathf.Abs(axis.x);
        if(across<1f)return 0f;
        float horizontal=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.58f,.85f,Mathf.Abs(axis.y)/across));
        if(horizontal<=0f)return 0f;
        reclining=horizontal;
        var rotation=new ScreenRoll(camera,pivot);
        headFloor.Clear();bodyFloor.Clear();
        foreach(var s in surfaces){
            if(s.isShoe || s.looseSkirt || !s.renderer || !s.renderer.enabled || !s.renderer.gameObject.activeInHierarchy)continue;
            var group=s.isHead?headFloor:bodyFloor;
            for(int i=0;i<s.samples.Length;i++){
                var v=s.projected[i];
                // A stocking follows its thigh during the final leg correction.
                // Only a part fixed to the trunk can establish its support line.
                if(v.w<=0 || s.samples[i].leg>=0)continue;
                group.Add(rotation.Height(v));
            }
        }
        if(headFloor.Count==0 || bodyFloor.Count==0)return 0f;
        float gap=FloorDifference(0f),epsilon=.5f/Mathf.Max(1f,camera.pixelRect.height);
        if(Mathf.Abs(gap)<epsilon)return 0f;
        float limit=(gap>0f?-1f:1f)*Mathf.Sign(axis.x)*32f;
        float far=FloorDifference(limit);
        if((far>0f)==(gap>0f))return Mathf.Abs(far)<Mathf.Abs(gap)?limit*horizontal:0f;
        float lo=0f,hi=limit;
        for(int i=0;i<10;i++){
            float mid=(lo+hi)*.5f,remaining=FloorDifference(mid);
            if(Mathf.Abs(remaining)<epsilon)return mid*horizontal;
            if((remaining>0f)==(gap>0f))lo=mid;else hi=mid;
        }
        return (lo+hi)*.5f*horizontal;
    }

    // After the head and trunk have settled, fold each leg only as far as its
    // own stocking or shoe requires. The animated knee and ankle stay intact.
    // GetBounds must reflect the latest whole-body roll before this call.
    public bool SettleLegs(Camera camera) {
        if(reclining<=0 || !camera || bearingY>1e19f)return false;
        float tolerance=.5f/Mathf.Max(1f,camera.pixelRect.height);
        bool changed=false;
        for(int k=0;k<legs.Length;k++){
            var leg=legs[k];if(!leg.thigh)continue;
            var rotate=new ScreenRoll(camera,leg.thigh.position);
            leg.contour.Clear();
            foreach(var s in surfaces){
                if(!s.renderer || !s.renderer.enabled || !s.renderer.gameObject.activeInHierarchy)continue;
                for(int i=0;i<s.samples.Length;i++)
                    if(s.samples[i].leg==k && s.projected[i].w>0f)leg.contour.Add(rotate.Height(s.projected[i]));
            }
            float start=RolledBottom(leg.contour,0f,1f);
            if(start>=bearingY-tolerance)continue;
            float limit=26f*reclining,rad=limit/GazeRange.DegreesPerRadian;
            float plus=RolledBottom(leg.contour,Mathf.Sin(rad),Mathf.Cos(rad));
            float minus=RolledBottom(leg.contour,-Mathf.Sin(rad),Mathf.Cos(rad));
            if(Mathf.Max(plus,minus)<=start+tolerance)continue;
            float far=plus>minus?limit:-limit;
            if(Mathf.Max(plus,minus)>bearingY){
                float near=0f;
                for(int i=0;i<10;i++){
                    float mid=(near+far)*.5f,a=mid/GazeRange.DegreesPerRadian;
                    if(RolledBottom(leg.contour,Mathf.Sin(a),Mathf.Cos(a))>=bearingY)far=mid;else near=mid;
                }
            }
            leg.before=leg.thigh.localRotation;
            leg.thigh.rotation=Quaternion.AngleAxis(far,camera.transform.forward)*leg.thigh.rotation;
            leg.after=leg.thigh.localRotation;leg.applied=true;changed=true;
        }
        return changed;
    }
    // Feet may hang over the front of the taskbar. If the real display ends
    // sooner, open the knee toward the thigh just enough to keep its shoe
    // visible. The hip and the seated contact patch remain in place.
    public void FitHangingFeet(Camera camera,Vector3 shift,float lastVisible){
        var screen=camera.WorldToScreenPoint(seatPoint+shift);
        if(camera.orthographic && SoleRow+screen.y-camera.WorldToScreenPoint(seatPoint).y>=lastVisible)return;
        screen.y=lastVisible;
        var plane=camera.ScreenToWorldPoint(screen);
        var normal=Vector3.Cross(camera.ScreenPointToRay(screen).direction,camera.transform.right).normalized;
        for(int k=0;k<legs.Length;k++){
            var leg=legs[k];if(!leg.thigh || !leg.knee || !leg.foot)continue;
            var pivot=leg.knee.position;
            Vector3 thigh=(pivot-leg.thigh.position).normalized,shin=(leg.foot.position-pivot).normalized;
            var axis=Vector3.Cross(shin,thigh);
            if(axis.sqrMagnitude<.0001f)continue;
            axis=axis.normalized;
            float limit=Mathf.Min(85f,Mathf.Acos(Mathf.Clamp(Vector3.Dot(shin,thigh),-1f,1f))*GazeRange.DegreesPerRadian-8f);
            if(limit<=0f)continue;
            leg.contour.Clear();
            float center=Vector3.Dot(normal,pivot-plane);
            foreach(var s in surfaces){
                if(!s.isShoe || !s.renderer.enabled || !s.renderer.gameObject.activeInHierarchy)continue;
                for(int i=0;i<s.samples.Length;i++){
                    if(s.samples[i].leg!=k || s.projected[i].w<=0f)continue;
                    var v=s.projected[i];var r=new Vector3(v.x,v.y,v.z)+shift-pivot;
                    Vector3 axial=axis*Vector3.Dot(axis,r);
                    leg.contour.Add(new Vector3(Vector3.Dot(normal,Vector3.Cross(axis,r)),
                        Vector3.Dot(normal,r-axial),center+Vector3.Dot(normal,axial)));
                }
            }
            if(RolledBottom(leg.contour,0f,1f)>=0f)continue;
            float lo=0f,hi=limit;
            for(int j=0;j<10;j++){
                float mid=(lo+hi)*.5f,radians=mid/GazeRange.DegreesPerRadian;
                if(RolledBottom(leg.contour,Mathf.Sin(radians),Mathf.Cos(radians))>=0f)hi=mid;else lo=mid;
            }
            leg.kneeBefore=leg.knee.localRotation;
            leg.knee.rotation=Quaternion.AngleAxis(hi,axis)*leg.knee.rotation;
            leg.kneeAfter=leg.knee.localRotation;leg.kneeApplied=true;
        }
    }
    public void RestoreLegs() {
        foreach(var leg in legs){
            if(leg.kneeApplied && leg.knee && Mathf.Abs(Quaternion.Dot(leg.knee.localRotation,leg.kneeAfter))>.9999999f)
                leg.knee.localRotation=leg.kneeBefore;
            leg.kneeApplied=false;
            if(leg.applied && leg.thigh && Mathf.Abs(Quaternion.Dot(leg.thigh.localRotation,leg.after))>.9999999f)
                leg.thigh.localRotation=leg.before;
            leg.applied=false;
        }
    }
}
