using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    // Track the same fabric vertices from hanging to lifted and back. Excluding body
    // rotation and scale lets the return measurement survive breathing and sway.
    sealed class SleevePoseMetrics : IDisposable
    {
        sealed class Patch
        {
            internal SkinnedMeshRenderer skin;
            internal Vector3[] rest;
            internal int[] ids,side;
            internal KeyValuePair<int,int>[] edges;
        }
        readonly List<Patch> patches=new List<Patch>();
        readonly Mesh baked=new Mesh();
        readonly Transform chest;
        readonly Vector3 up;
        readonly float span;

        Vector3[] Points(SkinnedMeshRenderer skin)
        {
            skin.BakeMesh(baked);
            return baked.vertices.Select(v=>chest.InverseTransformPoint(BakedToWorld(skin,v))).ToArray();
        }

        internal SleevePoseMetrics(AmadeusCompanion c)
        {
            var humanoid=c.Vrm.Humanoid;
            chest=humanoid.GetBoneTransform(HumanBodyBones.Chest);
            Vector3 l=chest.InverseTransformPoint(humanoid.GetBoneTransform(HumanBodyBones.LeftUpperArm).position);
            Vector3 r=chest.InverseTransformPoint(humanoid.GetBoneTransform(HumanBodyBones.RightUpperArm).position);
            var across=(l-r).normalized;span=Vector3.Distance(l,r);
            up=chest.InverseTransformDirection(c.Actor.transform.up).normalized;
            var middle=(l+r)*.5f;
            foreach(var skin in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().Where(s=>s.enabled && s.name.EndsWith(" [Khaki]"))){
                var mats=skin.sharedMaterials;
                var selected=new List<int>();
                for(int k=0;k<mats.Length;k++)
                    if(mats[k] && mats[k].name.StartsWith("Khaki canvas"))selected.AddRange(skin.sharedMesh.GetTriangles(k));
                if(selected.Count==0)continue;
                var rest=Points(skin);
                var lateral=rest.Select(v=>Vector3.Dot(v-middle,across)/span).ToArray();
                var drop=rest.Select(v=>Vector3.Dot(middle-v,up)/span).ToArray();
                var ids=new HashSet<int>(selected.Where(i=>lateral[i]>.25f && lateral[i]<.86f && drop[i]>.07f && drop[i]<.74f));
                if(ids.Count==0)continue;
                var edges=new HashSet<KeyValuePair<int,int>>();
                for(int i=0;i<selected.Count;i+=3)for(int j=0;j<3;j++){
                    int a=selected[i+j],b=selected[i+(j+1)%3];
                    if(!ids.Contains(a) || !ids.Contains(b) || Vector3.Distance(rest[a],rest[b])<span*.004f)continue;
                    edges.Add(new KeyValuePair<int,int>(Math.Min(a,b),Math.Max(a,b)));
                }
                patches.Add(new Patch{skin=skin,rest=rest,ids=ids.ToArray(),
                    side=ids.Where(i=>lateral[i]<.48f && drop[i]>.27f).ToArray(),edges=edges.ToArray()});
            }
        }

        static float Percentile(List<float> samples,float p)
        {
            if(samples.Count==0)return 0f;
            samples.Sort();return samples[Mathf.RoundToInt((samples.Count-1)*p)];
        }

        internal JObject Sample()
        {
            var delta=new List<float>();var rise=new List<float>();var stretch=new List<float>();
            foreach(var patch in patches){
                var now=Points(patch.skin);
                foreach(int i in patch.ids)delta.Add(Vector3.Distance(now[i],patch.rest[i])*100f/span);
                foreach(int i in patch.side)rise.Add(Vector3.Dot(now[i]-patch.rest[i],up)*100f/span);
                foreach(var edge in patch.edges){
                    int a=edge.Key,b=edge.Value;
                    stretch.Add(Vector3.Distance(now[a],now[b])/Vector3.Distance(patch.rest[a],patch.rest[b]));
                }
            }
            return new JObject{{"leftUnderarmVertexCount",delta.Count},{"sideVertexCount",rise.Count},{"trackedEdges",stretch.Count},
                {"p95DisplacementShoulderPercent",Percentile(delta,.95f)},{"p95SideRiseShoulderPercent",Percentile(rise,.95f)},
                {"p95EdgeStretch",Percentile(stretch,.95f)},{"p99EdgeStretch",Percentile(stretch,.99f)}};
        }
        public void Dispose(){UnityEngine.Object.Destroy(baked);}
    }
}
