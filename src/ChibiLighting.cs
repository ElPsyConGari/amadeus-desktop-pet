using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

public sealed class ChibiLighting : MonoBehaviour
{
    public const int DefaultLevel = 5;
    public static ChibiLighting Current;
    public int Level { get; private set; }
    public float PortraitIntensity { get { return portrait ? portrait.intensity : 0f; } }
    internal event Action LevelChanged;
    struct Tone {
        public Material material;
        public string property;
        public Color original;
        public float pale;
        public Color eyeTint;
    }
    readonly List<Tone> tones = new List<Tone>();
    readonly List<Tone> eyeTones = new List<Tone>();
    float eyeShade, deepGain=1f, paleGain=1f;
    Texture2D sun;
    Light portrait;
    float baseIntensity;

    static string SettingsFile {get { return Path.Combine(PetChatProfile.DirectoryPath,"kurisu-lighting.json"); }}
    public static int ReadLevel() {
        try {
            if(File.Exists(SettingsFile)) {
                var settings=JObject.Parse(File.ReadAllText(SettingsFile));
                if(settings["level"]!=null && settings["level"].Type==Newtonsoft.Json.Linq.JTokenType.Integer)
                    return Mathf.Clamp((int)settings["level"],0,8);
            }
        } catch(Exception e) { Debug.LogWarning("[Amadeus] Cannot read brightness: "+e.Message); }
        return DefaultLevel;
    }
    void SaveLevel() {
        try {
            Directory.CreateDirectory(PetChatProfile.DirectoryPath);
            File.WriteAllText(SettingsFile,new JObject{{"level",Level}}.ToString());
        } catch(Exception e) { Debug.LogWarning("[Amadeus] Cannot save brightness: "+e.Message); }
    }

    public void Bind(Animator actor,Light light) {
        Current=this;
        portrait=light;
        baseIntensity=light.intensity;
        var seen=new HashSet<Material>();
        foreach(var renderer in actor.GetComponentsInChildren<SkinnedMeshRenderer>(true)) {
            foreach(var material in renderer.sharedMaterials) {
                if(!material || !seen.Add(material) || !material.shader ||
                   material.shader.name.IndexOf("MToon",StringComparison.OrdinalIgnoreCase)<0)continue;
                string lit=ColorProperty(material,"_Color","_BaseColor");
                if(lit==null)continue;
                var original=material.GetColor(lit);
                // The chestnut hair uses a dark painted texture with a white multiplier.
                float luminance=.2126f*original.r+.7152f*original.g+.0722f*original.b;
                float pale=material.name.StartsWith("Hair",StringComparison.OrdinalIgnoreCase) ? 0f
                    : Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.5f,.87f,luminance));
                Color eyeTint=material.name.StartsWith("Warm porcelain sclera") ? new Color(.59f,.48f,.57f,1f) :
                              material.name.StartsWith("Violet irises") ? new Color(.92f,.85f,.93f,1f) : Color.white;
                tones.Add(new Tone{material=material,property=lit,original=original,pale=pale,eyeTint=eyeTint});
                string shade=ColorProperty(material,"_ShadeColor","_ShadeColorFactor");
                if(shade!=null)tones.Add(new Tone{material=material,property=shade,original=material.GetColor(shade),pale=pale,eyeTint=eyeTint});
            }
        }
        eyeTones.AddRange(tones.Where(t=>t.eyeTint.r<1f));
        SetLevel(ReadLevel(),false);
        Debug.Log("[Amadeus] Chibi brightness "+(50+15*Level)+"%, material channels="+tones.Count);
    }
    static string ColorProperty(Material m,string main,string alternate) {
        return m.HasProperty(main) ? main : m.HasProperty(alternate) ? alternate : null;
    }
    void ApplyTone(Tone tone){
        if(!tone.material)return;
        var color=tone.original*Mathf.Lerp(deepGain,paleGain,tone.pale);
        color.r*=Mathf.Lerp(1f,tone.eyeTint.r,eyeShade);
        color.g*=Mathf.Lerp(1f,tone.eyeTint.g,eyeShade);
        color.b*=Mathf.Lerp(1f,tone.eyeTint.b,eyeShade);
        color.a=tone.original.a;
        tone.material.SetColor(tone.property,color);
    }
    internal void SetEyeShade(float amount){
        eyeShade=amount;
        foreach(var tone in eyeTones)ApplyTone(tone);
    }
    public void SetLevel(int value,bool save) {
        Level=Mathf.Clamp(value,0,8);
        float low=Mathf.Clamp01((float)Level/DefaultLevel);
        float high=Mathf.Clamp01((Level-DefaultLevel)/(8f-DefaultLevel));
        float shoulder=high*(2f-high);
        if(portrait)portrait.intensity=baseIntensity*(Mathf.Lerp(.4f,1f,low)+.12f*shoulder);
        deepGain=Mathf.Lerp(.80f,1.25f,low)+.09f*shoulder;
        // Above neutral, the real lamp raises MToon's diffuse highlights. Retain some
        // headroom in pale fabric and skin so neighboring folds stay distinguishable.
        paleGain=Mathf.Lerp(.80f,1.13f,low)-.075f*shoulder;
        foreach(var tone in tones)ApplyTone(tone);
        LevelChanged?.Invoke();
        if(save)SaveLevel();
    }

    public static int AddSegment(Xamin.CircleSelector circle,List<GameObject> visible) {
        var c=AmadeusCompanion.Current;
        if(!c || !c.isActiveAndEnabled || !c.RotationMenu || visible.Count==0 || visible.Count>10)return visible.Count;
        var template=visible.FirstOrDefault(v=>v.GetComponent<Xamin.Button>());
        if(!template)return visible.Count;
        if(c.UtilitiesMenu)c.UtilitiesMenu.AddSegment(circle,visible,template);
        if(c.Wardrobe)c.Wardrobe.AddSegment(circle,visible,template);
        c.RotationMenu.AddSegment(circle,visible,template);
        return visible.Count;
    }
    public static bool BlocksCircle(Xamin.CircleSelector circle) {
        var c=AmadeusCompanion.Current;
        return c && ((c.Wardrobe && c.Wardrobe.BlocksCircle(circle)) ||
            (c.RotationMenu && c.RotationMenu.BlocksCircle(circle)) ||
            (c.UtilitiesMenu && c.UtilitiesMenu.BlocksCircle(circle)));
    }
    internal static RectTransform Node(string name,Transform parent,Vector2 pos,Vector2 size) {
        var rect=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
        rect.SetParent(parent,false);
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);
        rect.sizeDelta=size;rect.anchoredPosition=pos;
        return rect;
    }
    internal void SunIcon(RectTransform target,Color tint) {
        if(!sun)sun=Sun();
        var graphic=target.gameObject.AddComponent<RawImage>();
        graphic.texture=sun;graphic.color=tint;graphic.raycastTarget=false;
    }
    internal static Texture2D Plate(int w,int h,int radius) {
        var tex=new Texture2D(w,h,TextureFormat.RGBA32,false);var pixels=new Color32[w*h];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++) {
            float dx=Mathf.Max(0,radius-Mathf.Min(x+.5f,w-x-.5f));
            float dy=Mathf.Max(0,radius-Mathf.Min(y+.5f,h-y-.5f));
            pixels[y*w+x]=new Color32(255,255,255,(byte)(255*Mathf.Clamp01(radius+.5f-Mathf.Sqrt(dx*dx+dy*dy))));
        }
        tex.SetPixels32(pixels);tex.Apply();return tex;
    }
    static Texture2D Sun() {
        const int n=42;
        var pixels=new Color32[n*n];
        for(int y=0;y<n;y++)for(int x=0;x<n;x++) {
            float xx=x-20.5f,yy=y-20.5f,r=Mathf.Sqrt(xx*xx+yy*yy);
            float ray=Mathf.Abs(Mathf.Sin(Mathf.Atan2(yy,xx)*4f))*r*.25f;
            float a=Mathf.Max(Mathf.Clamp01(9.6f-r),Mathf.Clamp01(1.8f-ray)*Mathf.Clamp01(r-12f)*Mathf.Clamp01(19f-r));
            pixels[y*n+x]=new Color32(255,255,255,(byte)(a*255));
        }
        var t=new Texture2D(n,n,TextureFormat.RGBA32,false);t.SetPixels32(pixels);t.Apply();
        return t;
    }
    void OnDestroy() {
        if(Current==this)Current=null;
        if(sun)Destroy(sun);
        foreach(var tone in tones)if(tone.material)tone.material.SetColor(tone.property,tone.original);
    }
}
