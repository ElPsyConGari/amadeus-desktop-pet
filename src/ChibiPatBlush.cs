using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

public sealed class ChibiPatBlush : MonoBehaviour
{
    struct Slot { public Material material; public string key; public Texture original; }
    readonly List<Slot> slots=new List<Slot>();
    Texture2D atlas;
    internal Texture2D Original { get; private set; }
    internal float Weight { get; private set; }
    internal float ShadowWeight {get {return shadowLevel/12f;}}
    Color32[] neutral;
    Color[] tinted, cheekPatch;
    float[] mask, strokes, shadowMask;
    int x,y,width,height,level,strokeLevel,shadowLevel;
    int cheekX,cheekWidth,cheekHeight,paintedShadow;

    internal void Bind(Animator actor) {
        var materials=actor.GetComponentsInChildren<SkinnedMeshRenderer>()
            .SelectMany(s=>s.sharedMaterials).Where(m=>m && (m.name.StartsWith("Complexion") || m.name.StartsWith("Eyelid skin"))).Distinct().ToArray();
        if(materials.Length==0)return;
        Original=materials[0].mainTexture as Texture2D;
        if(!Original)return;
        // This avatar uses the complexion image for both the lit and shaded
        // skin. UniVRM's MToon10 shader samples the shaded side from _ShadeTex.
        foreach(var material in materials){
            foreach(var key in new[]{"_MainTex","_BaseMap","_ShadeTex","_ShadeTexture","_ShadeMultiplyTexture"}){
                if(!material.HasProperty(key))continue;
                var source=material.GetTexture(key);
                if(source==Original || key=="_ShadeTex")
                    slots.Add(new Slot{material=material,key=key,original=source});
            }
        }
        if(slots.Count==0)return;
        bool mips=Original.mipmapCount>1;
        atlas=new Texture2D(Original.width,Original.height,TextureFormat.RGBA32,mips);
        if(Original.isReadable) {
            atlas.SetPixels32(Original.GetPixels32());atlas.Apply(mips,false);
        } else {
            // UniVRM may release the CPU pixels. This is the same packed VRM complexion PNG.
            using(var source=typeof(ChibiPatBlush).Assembly.GetManifestResourceStream("Kurisu.Complexion.png"))
            using(var read=new BinaryReader(source)) {
                if(!ImageConversion.LoadImage(atlas,read.ReadBytes((int)source.Length))){Destroy(atlas);atlas=null;return;}
            }
        }
        atlas.name="Kurisu expression complexion";atlas.filterMode=Original.filterMode;atlas.wrapMode=Original.wrapMode;
        // The face and eyelid strips share the watercolor complexion UVs from the sculpt.
        x=Mathf.FloorToInt(atlas.width*.20f);y=Mathf.FloorToInt(atlas.height*.075f);
        width=Mathf.CeilToInt(atlas.width*.60f);height=Mathf.CeilToInt(atlas.height*.84f);
        Color32[] sourcePixels=atlas.GetPixels32();
        neutral=new Color32[width*height];tinted=new Color[neutral.Length];mask=new float[neutral.Length];strokes=new float[neutral.Length];shadowMask=new float[neutral.Length];
        cheekX=Mathf.FloorToInt(atlas.width*.292f)-x;
        cheekWidth=Mathf.CeilToInt(atlas.width*.416f);cheekHeight=Mathf.CeilToInt(atlas.height*.255f);
        cheekPatch=new Color[cheekWidth*cheekHeight];
        for(int j=0;j<height;j++)for(int i=0;i<width;i++) {
            neutral[j*width+i]=sourcePixels[(y+j)*atlas.width+x+i];
            float u=(x+i+.5f)/atlas.width,v=(y+j+.5f)/atlas.height;
            // UV height tracks anatomical height on the sculpt. The shadow ends
            // just below the iris, with a shallow arch above the nose.
            float side=Mathf.Abs(u-.5f);
            float edge=.183f+.027f*Mathf.Exp(-side*side/.0035f);
            float rise=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(edge,edge+.085f,v));
            float temple=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.20f,.295f,side));
            float crown=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.74f,.90f,v));
            shadowMask[j*width+i]=rise*temple*crown;
            float dx=(Mathf.Abs(u-.5f)-.103f)/.037f,dy=(v-.202f)/.043f;
            float gaussian=Mathf.Exp(-.5f*(dx*dx+dy*dy));
            mask[j*width+i]=Mathf.Clamp01((gaussian-.014f)/.986f);
            // Three tapered strokes on each blushing cheek, drawn into its UVs
            // so they bend with a cheek pull and disappear behind the side hair.
            float cy=v-.182f, cx=u-(u<.5f ? .392f : .608f);
            for(int stripe=-1;stripe<=1;stripe++){
                float t=Mathf.Clamp(cy/.018f,-1f,1f);
                // The UV grid bends in opposite directions over the two cheeks.
                float tilt=u<.5f ? .0134f : .0028f;
                float lineX=cx-stripe*.014f-tilt*t, lineY=cy-t*.018f;
                float cover=Mathf.Clamp01(1.35f-Mathf.Sqrt(lineX*lineX+lineY*lineY)/.0023f);
                strokes[j*width+i]=Mathf.Max(strokes[j*width+i],cover*(1f-.32f*t*t));
            }
        }
    }
    internal void Step(float touch,float dt,float shy,float shadow) {
        if(!atlas)return;
        Weight=Mathf.MoveTowards(Weight,touch,dt*(touch>Weight ? 1.8f : 1.25f));
        int next=Mathf.RoundToInt(Weight*15f);
        int lines=Mathf.RoundToInt(Mathf.Clamp01(shy)*12f);
        int shade=Mathf.RoundToInt(Mathf.Clamp01(shadow)*12f);
        if(shade!=shadowLevel && ChibiLighting.Current)ChibiLighting.Current.SetEyeShade(shade/12f);
        if(next==level && lines==strokeLevel && shade==shadowLevel)return;
        if(next+lines+shade>0){
            float strength=next/15f;
            bool whole=shade!=paintedShadow;
            int columns=whole ? width : cheekWidth, rows=whole ? height : cheekHeight;
            int left=whole ? 0 : cheekX;
            var buffer=whole ? tinted : cheekPatch;
            for(int row=0;row<rows;row++)for(int col=0;col<columns;col++){
                int i=row*width+left+col;
                float tint=mask[i]*(strength+.52f*lines/12f);
                float ink=strokes[i]*(lines/12f);
                float dusk=shadowMask[i]*(shade/12f);
                Color32 c=neutral[i];
                c.r=(byte)(c.r*(1f-.38f*dusk)+.5f);
                c.g=(byte)(c.g*(1f-.48f*dusk)*(1f-.046f*tint-.19f*ink)+.5f);
                c.b=(byte)(c.b*(1f-.39f*dusk)*(1f-.027f*tint-.12f*ink)+.5f);
                buffer[row*columns+col]=c;
            }
            atlas.SetPixels(x+left,y,columns,rows,buffer,0);atlas.Apply(atlas.mipmapCount>1,false);
            paintedShadow=shade;
        }
        if((level+strokeLevel+shadowLevel==0)!=(next+lines+shade==0))SetExpressionTexture(next+lines+shade!=0);
        level=next;strokeLevel=lines;shadowLevel=shade;
    }
    void SetExpressionTexture(bool active) {
        foreach(var slot in slots)if(slot.material)slot.material.SetTexture(slot.key,active ? atlas : slot.original);
    }
    void OnDisable(){
        if(level+strokeLevel+shadowLevel!=0)SetExpressionTexture(false);
        if(shadowLevel!=0 && ChibiLighting.Current)ChibiLighting.Current.SetEyeShade(0f);
        level=strokeLevel=shadowLevel=0;Weight=0;
    }
    void OnDestroy(){if(atlas)Destroy(atlas);}
}
