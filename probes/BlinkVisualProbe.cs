using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

public static partial class AmadeusProbe
{
    sealed class EyePicture : IDisposable {
        readonly AmadeusCompanion owner;
        readonly SkinnedMeshRenderer eye;
        readonly Material[] original,tagged;
        readonly int[] indices,corrections;
        readonly int blink;
        readonly Dictionary<string,Texture2D> pictures=new Dictionary<string,Texture2D>();
        public float Blink {get{return blink<0 ? -1f : eye.GetBlendShapeWeight(blink);}}
        public float Squeeze {get{float value=-1;foreach(int i in corrections)value=Mathf.Max(value,eye.GetBlendShapeWeight(i));return value;}}
        public EyePicture(AmadeusCompanion c,SkinnedMeshRenderer skin) {
            owner=c;eye=skin;original=eye.sharedMaterials;tagged=(Material[])original.Clone();
            var mesh=skin.sharedMesh;
            var visible=new List<int>();
            for(int i=0;i<tagged.Length;i++) {
                string name=original[i].name;
                Color color;
                if(name.StartsWith("Warm porcelain sclera"))color=Color.green;
                else if(name.StartsWith("Violet irises"))color=Color.magenta;
                else if(name.StartsWith("Espresso eyeliner"))color=Color.blue;
                else continue;
                visible.AddRange(mesh.GetTriangles(i));
                var m=tagged[i]=new Material(original[i]);
                foreach(string k in new[]{"_Color","_BaseColor","_ShadeColor","_ShadeMultiplyColor"})
                    if(m.HasProperty(k))m.SetColor(k,color);
                foreach(string k in new[]{"_MainTex","_BaseMap","_ShadeTexture","_ShadeMultiplyTexture"})
                    if(m.HasProperty(k))m.SetTexture(k,Texture2D.whiteTexture);
            }
            indices=visible.Distinct().ToArray();
            blink=-1;
            var correct=new List<int>();
            for(int i=0;i<mesh.blendShapeCount;i++)if(mesh.GetBlendShapeName(i)=="Blink"){blink=i;break;}
            var expression=c.Vrm.Vrm.Expression;
            var clip=expression.CustomClips.FirstOrDefault(v=>v && expression.CreateKey(v).Equals(AmadeusCompanion.PinchWinkLeft));
            if(clip && clip.MorphTargetBindings!=null)foreach(var binding in clip.MorphTargetBindings)
                if(binding.Index>=0 && binding.Index<mesh.blendShapeCount && !string.IsNullOrEmpty(binding.RelativePath) &&
                    c.Vrm.transform.Find(binding.RelativePath)==skin.transform)correct.Add(binding.Index);
            corrections=correct.ToArray();
        }
        Rect Region() {
            var mesh=new Mesh();eye.BakeMesh(mesh);var v=mesh.vertices;UnityEngine.Object.Destroy(mesh);
            Vector2 lo=new Vector2(Screen.width,Screen.height),hi=Vector2.zero;
            foreach(int i in indices) {
                Vector2 p=owner.View.WorldToScreenPoint(BakedToWorld(eye,v[i]));
                lo=Vector2.Min(lo,p);hi=Vector2.Max(hi,p);
            }
            return Rect.MinMaxRect(Mathf.Max(0,Mathf.Floor(lo.x)-5),Mathf.Max(0,Mathf.Floor(lo.y)-5),
                Mathf.Min(Screen.width,Mathf.Ceil(hi.x)+5),Mathf.Min(Screen.height,Mathf.Ceil(hi.y)+5));
        }
        sealed class Frozen : IDisposable {
            readonly GameObject root;
            readonly List<Mesh> copies=new List<Mesh>();
            readonly Camera cam;
            readonly RenderTexture target;
            public MeshRenderer eye;
            public Frozen(AmadeusCompanion c,SkinnedMeshRenderer focus) {
                root=new GameObject("QA eyelid snapshot");
                const int layer=29;
                Vector3 offset=Vector3.right*64f;
                foreach(var skin in c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>()) {
                    if(!skin.enabled || !skin.sharedMesh)continue;
                    var part=new GameObject(skin.name);part.layer=layer;part.transform.SetParent(root.transform,false);
                    part.transform.SetPositionAndRotation(skin.transform.position+offset,skin.transform.rotation);
                    var copy=new Mesh();skin.BakeMesh(copy);copies.Add(copy);
                    part.AddComponent<MeshFilter>().sharedMesh=copy;
                    var renderer=part.AddComponent<MeshRenderer>();renderer.sharedMaterials=skin.sharedMaterials;
                    if(skin==focus)eye=renderer;
                }
                var go=new GameObject("QA frozen portrait camera");go.transform.SetParent(root.transform,false);
                cam=go.AddComponent<Camera>();cam.enabled=false;
                cam.transform.SetPositionAndRotation(c.View.transform.position+offset,c.View.transform.rotation);
                cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=Color.clear;
                target=RenderTexture.GetTemporary(Screen.width,Screen.height,24,RenderTextureFormat.ARGB32);
                cam.targetTexture=target;cam.projectionMatrix=c.View.projectionMatrix;
            }
            public Texture2D Render(Rect region) {
                cam.Render();
                return Read(region);
            }
            public Texture2D WithoutFacialSkin(Rect region) {
                var face=root.GetComponentsInChildren<MeshRenderer>().Single(r=>r.name.StartsWith("Face ·"));
                face.enabled=false;
                try{return Render(region);}finally{face.enabled=true;}
            }
            // Only touch the baked test mesh. Give the same camera, lights and
            // cheek pose a continuous face surface under the closed lash.
            public Texture2D BareFaceUnderLash(Rect region, Material[] materials) {
                eye.sharedMaterials=materials;
                Mesh mesh=eye.GetComponent<MeshFilter>().sharedMesh;
                for(int i=0;i<materials.Length;i++){
                    string name=materials[i].name;
                    if(name.StartsWith("Eyelid skin") || name.StartsWith("Warm porcelain sclera") || name.StartsWith("Violet irises"))
                        mesh.SetTriangles(new List<int>(),i);
                }
                return Render(region);
            }
            public Texture2D Read(Rect region){
                var prev=RenderTexture.active;
                try {
                    RenderTexture.active=target;var result=new Texture2D((int)region.width,(int)region.height,TextureFormat.RGBA32,false);
                    result.ReadPixels(region,0,0);result.Apply();return result;
                } finally {RenderTexture.active=prev;}
            }
            public void Dispose(){root.SetActive(false);cam.targetTexture=null;RenderTexture.ReleaseTemporary(target);foreach(var m in copies)UnityEngine.Object.Destroy(m);UnityEngine.Object.Destroy(root);}
        }
        public JObject PatCoverage(string phase) {
            var region=Region();
            using(var frozen=new Frozen(owner,eye)){
                pictures[phase]=frozen.Render(region);
                var shader=Shader.Find("Unlit/Color");
                var mask=(Material[])original.Clone();
                Material skinID=new Material(shader){color=Color.red};
                var face=frozen.eye.transform.parent.GetComponentsInChildren<MeshRenderer>().Single(r=>r.name.StartsWith("Face ·"));
                face.sharedMaterial=skinID;
                for(int i=0;i<mask.Length;i++){
                    if(tagged[i]==original[i])continue;
                    bool iris=original[i].name.StartsWith("Violet irises");
                    bool sclera=original[i].name.StartsWith("Warm porcelain sclera");
                    mask[i]=new Material(shader){color=iris?Color.magenta:sclera?Color.green:Color.blue};
                }
                frozen.eye.sharedMaterials=mask;
                var full=frozen.Render(region);var bare=frozen.WithoutFacialSkin(region);
                try{
                    var shown=full.GetPixels32();var expected=bare.GetPixels32();
                    int hidden=0,paint=0;
                    for(int i=0;i<shown.Length;i++){
                        if(!EyePaint(expected[i]))continue;
                        paint++;
                        var p=shown[i];
                        if(p.r>200 && p.b<30 && p.g<30)hidden++;
                    }
                    return new JObject{{"paintPx",paint},{"coveredByFacePx",hidden},{"blinkWeight",Blink}};
                }finally{
                    UnityEngine.Object.Destroy(full);UnityEngine.Object.Destroy(bare);UnityEngine.Object.Destroy(skinID);
                    for(int i=0;i<mask.Length;i++)if(mask[i]!=original[i])UnityEngine.Object.Destroy(mask[i]);
                }
            }
        }
        static bool EyePaint(Color32 p){
            return p.a>100 && (p.g>p.r+60 && p.g>p.b+60 || p.b>p.g+60 && (p.r>p.g+60 || p.b>p.r+60));
        }
        public JObject Take(string phase,bool baseline=false) {
            var saved=corrections.Select(eye.GetBlendShapeWeight).ToArray();
            try {
                if(baseline)foreach(int i in corrections)eye.SetBlendShapeWeight(i,0);
                var rect=Region();
                if(!baseline) {
                    var previous=RenderTexture.active;
                    try {
                        RenderTexture.active=null;
                        var game=new Texture2D((int)rect.width,(int)rect.height,TextureFormat.RGBA32,false);
                        game.ReadPixels(rect,0,0);game.Apply();pictures[phase+"-game"]=game;
                    } finally {RenderTexture.active=previous;}
                }
                Texture2D mask,bare=null;
                using(var snapshot=new Frozen(owner,eye)){
                    pictures[phase]=snapshot.Render(rect);
                    if(phase=="pinch" || baseline){
                        var center=owner.Eyes+Vector2.up*(owner.Height*.065f);
                        int size=Mathf.Min(Mathf.Min(Screen.width,Screen.height),Mathf.RoundToInt(owner.Height*.65f));
                        var portrait=new Rect(Mathf.Clamp(Mathf.Round(center.x-size*.5f),0,Screen.width-size),
                            Mathf.Clamp(Mathf.Round(center.y-size*.5f),0,Screen.height-size),size,size);
                        pictures[phase+"-portrait"]=snapshot.Read(portrait);
                    }
                    snapshot.eye.sharedMaterials=tagged;
                    mask=snapshot.Render(rect);pictures[phase+"-mask"]=mask;
                    if(phase=="tap" || phase=="pinch"){
                        bare=snapshot.BareFaceUnderLash(rect,original);
                        pictures[phase+"-bare"]=bare;
                    }
                }
                var pixels=mask.GetPixels32();int w=mask.width,h=mask.height,iris=0,sclera=0;
                int[] min=new int[w],max=new int[w],ink=new int[w];for(int x=0;x<w;x++)min[x]=h;
                for(int i=0;i<pixels.Length;i++){
                    var p=pixels[i];if(p.a<100)continue;
                    if(p.r>p.g+60 && p.b>p.g+60)iris++;
                    if(p.g>p.r+60 && p.g>p.b+60)sclera++;
                    if(p.b<=p.r+60 || p.b<=p.g+60)continue;
                    int x=i%w,y=i/w;ink[x]++;min[x]=Mathf.Min(min[x],y);max[x]=Mathf.Max(max[x],y);
                }
                int left=Array.FindIndex(ink,t=>t>0),right=Array.FindLastIndex(ink,t=>t>0);
                var stats=new JObject{{"blink",Blink},{"corrective",Squeeze},{"irisPx",iris},{"scleraPx",sclera},{"inkPx",ink.Sum()},
                    {"screenCrop",new JArray(rect.x,rect.y,rect.width,rect.height)}};
                if(bare!=null){
                    var actual=pictures[phase].GetPixels32();var expected=bare.GetPixels32();
                    int changed=0,maxDifference=0;
                    for(int i=0;i<actual.Length;i++){
                        var a=actual[i];var b=expected[i];if(a.a==0 && b.a==0)continue;
                        int delta=Math.Max(Math.Abs(a.r-b.r),Math.Max(Math.Abs(a.g-b.g),Math.Abs(a.b-b.b)));
                        if(delta>2)changed++;
                        maxDifference=Math.Max(maxDifference,delta);
                    }
                    stats["differentSkinPixels"]=changed;stats["maxSkinDifference"]=maxDifference;
                }
                if(right-left>=6) {
                    var span=Enumerable.Range(left,right-left+1).Where(x=>ink[x]>0).ToArray();
                    Func<int,float> u=x=>(x-left)/(float)(right-left);
                    Func<float,float,float> height=(a,b)=>{float sum=0;int n=0;foreach(int x in span)if(u(x)>=a && u(x)<=b){sum+=ink[x];n++;}return sum/Mathf.Max(1,n);};
                    Func<float,float> line=t=>{float sum=0;int n=0;foreach(int x in span)if(Mathf.Abs(u(x)-t)<.075f){sum+=(min[x]+max[x])*.5f;n++;}return sum/Mathf.Max(1,n);};
                    stats["widthPx"]=right-left+1;stats["innerThickness"]=height(.12f,.28f);
                    stats["middleOuterThickness"]=height(.38f,.83f);stats["outerThickness"]=height(.64f,.82f);
                    stats["archPx"]=line(.5f)-.5f*(line(.18f)+line(.82f));
                }
                return stats;
            } finally {for(int i=0;i<corrections.Length;i++)eye.SetBlendShapeWeight(corrections[i],saved[i]);}
        }
        public void Dispose() {
            string folder=Path.Combine(Output,"wink-visual");Directory.CreateDirectory(folder);
            foreach(var p in pictures){File.WriteAllBytes(Path.Combine(folder,p.Key+".png"),p.Value.EncodeToPNG());UnityEngine.Object.Destroy(p.Value);}
            for(int i=0;i<tagged.Length;i++)if(tagged[i]!=original[i])UnityEngine.Object.Destroy(tagged[i]);
        }
    }
    static EyePicture winkEye;
    static JObject winkStates=new JObject();
    static void WinkFrame(AmadeusCompanion c,string phase) {
        if(winkStates[phase]!=null)return;
        if(winkEye==null) {
            var sk=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>().FirstOrDefault(r=>r.name.StartsWith("Gaze L"));
            if(!sk)return;
            winkEye=new EyePicture(c,sk);
        }
        float blink=winkEye.Blink,correction=winkEye.Squeeze;
        if((phase=="open" || phase=="reopen") && blink>2f || phase=="tap" && (blink<99f || correction>2f) ||
            phase=="pinch" && (blink<99f || correction<99f) || phase=="half" && (blink<16f || blink>78f))return;
        winkStates[phase]=winkEye.Take(phase);
        if(phase=="pinch")winkStates["baseSamePose"]=winkEye.Take("base-same-pose",true);
    }
    static void FinishBlinkAppearance(JObject report) {
        var states=winkStates;report["winkAppearance"]=states;
        report["winkVisualPass"]=false;
        report["closedSkinPass"]=false;
        try {
            if(states["tap"]!=null && states["pinch"]!=null)
                report["closedSkinPass"]=(int)states["tap"]["differentSkinPixels"]==0 && (int)states["pinch"]["differentSkinPixels"]==0;
            if(new[]{"open","tap","pinch","baseSamePose","half","reopen"}.Any(k=>states[k]==null))return;
            var o=states["open"];var t=states["tap"];var k=states["pinch"];var b=states["baseSamePose"];var h=states["half"];var r=states["reopen"];
            float ratio=((float?)k["middleOuterThickness"]??0)/Mathf.Max(.01f,(float?)b["middleOuterThickness"]??0);
            states["middleOuterRatio"]=ratio;
            report["winkVisualPass"]=(float)o["blink"]<4f && (float)t["blink"]>=99f && (float)t["corrective"]<1f &&
                (float)k["blink"]>=99f && (float)k["corrective"]>=99f && (int)k["irisPx"]<=2 && (int)k["scleraPx"]<=2 &&
                (int)o["irisPx"]>20 && (int)o["scleraPx"]>3 && (float)h["blink"]>=12f && (float)h["blink"]<=80f &&
                (int)h["irisPx"]>.025f*(int)o["irisPx"] && (float)r["blink"]<4f && (float)r["corrective"]<1f && (int)r["irisPx"]>.58f*(int)o["irisPx"] &&
                ratio>=1.48f && ratio<=2.05f && ((float?)k["archPx"]??0f)>((float?)b["archPx"]??0f)+.5f;
        } finally {if(winkEye!=null){winkEye.Dispose();winkEye=null;}}
    }
}
