using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

internal sealed class ChibiRotationMenu : MonoBehaviour
{
    internal const string EntryId = "amadeus-rotation";
    internal Slider AngleSlider { get; private set; }
    internal Button ResetButton { get; private set; }
    internal Button BackButton { get; private set; }
    internal Slider BrightnessSlider { get; private set; }
    internal Text BrightnessValue { get; private set; }
    internal bool TabOpen { get { return panel && panel.gameObject.activeInHierarchy; } }
    internal bool OwnsPointer { get { return TabOpen || Time.frameCount == closedFrame; } }

    AmadeusCompanion owner;
    ChibiLighting lighting;
    Xamin.CircleSelector selector;
    MenuActions host;
    MenuEntry entry;
    RectTransform panel;
    Canvas canvas;
    Camera uiCamera;
    Text angleText;
    Font font;
    Texture2D orbit, plate, thumb;
    int openedFrame = -1, closedFrame = -1;

    internal void Bind(AmadeusCompanion companion){owner=companion;}
    internal bool BlocksCircle(Xamin.CircleSelector circle){return selector==circle && OwnsPointer;}

    internal void AddSegment(Xamin.CircleSelector circle,List<GameObject> buttons,GameObject template){
        var item=Instantiate(template);
        item.name="Kurisu rotation";
        var button=item.GetComponent<Xamin.Button>();
        button.id=EntryId;button.unlocked=true;button.image=null;
        var graphic=item.GetComponent<Image>();
        if(graphic)graphic.enabled=false;
        var icon=ChibiLighting.Node("Orbit",item.transform,Vector2.zero,Vector2.zero);
        icon.anchorMin=Vector2.zero;icon.anchorMax=Vector2.one;
        if(!orbit)orbit=OrbitIcon();
        var image=icon.gameObject.AddComponent<RawImage>();
        image.texture=orbit;image.raycastTarget=false;
        button.action=new UnityEngine.Events.UnityEvent();
        button.action.AddListener(()=>{if(this && isActiveAndEnabled)Open(circle);});
        // The engine places the first sector half a step clockwise from noon.
        // Swap only the lowest sector and the old rotation slot.
        int bottomSlot=buttons.Count/2;
        buttons.Add(buttons[bottomSlot]);
        buttons[bottomSlot]=item;
    }

    void Open(Xamin.CircleSelector circle){
        if(owner.Turntable==null)return;
        if(!panel || selector!=circle){
            RemovePanel();
            host=FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
                .FirstOrDefault(h=>h.enabled && h.radialMenuObject==circle.gameObject);
            var shell=circle.GetComponentInParent<Canvas>();
            if(!host || !shell)return;
            lighting=owner.GetComponent<ChibiLighting>();
            if(!lighting)return;
            canvas=shell.rootCanvas;selector=circle;
            uiCamera=canvas.renderMode==RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            Build();
            lighting.LevelChanged+=RefreshBrightness;
            entry=new MenuEntry{menu=panel.gameObject,blockMovement=true,blockHandTracking=true,blockReaction=true};
            host.menuEntries.Add(entry);
        }
        float yaw=owner.Turntable.Yaw;
        AngleSlider.SetValueWithoutNotify(yaw);
        angleText.text=Mathf.RoundToInt(yaw)+"°";
        RefreshBrightness();
        Place();
        panel.gameObject.SetActive(true);
        openedFrame=Time.frameCount;
        circle.Close();
    }

    void Build(){
        if(!plate)plate=ChibiLighting.Plate(64,64,10);
        if(!font)font=Resources.FindObjectsOfTypeAll<Font>().FirstOrDefault(f=>f &&
            f.HasCharacter('旋') && f.HasCharacter('转') && f.HasCharacter('回') && f.HasCharacter('正'));
        bool chineseLabels=font;
        panel=ChibiLighting.Node("Kurisu appearance",canvas.transform,Vector2.zero,new Vector2(224,152));
        Surface(panel,new Color32(36,34,46,253),true);
        BackButton=ButtonAt("Back",new Vector2(-88,49),new Vector2(32,29),()=>Close(true));
        foreach(int sign in new[]{-1,1}){
            var mark=ChibiLighting.Node("Chevron",BackButton.transform,new Vector2(0,sign*2.8f),new Vector2(10,2.4f));
            mark.localRotation=Quaternion.Euler(0,0,sign*38);
            mark.gameObject.AddComponent<Image>().raycastTarget=false;
        }
        if(chineseLabels)Label("Rotate",panel,new Vector2(-43,49),new Vector2(46,28),"旋转",15);
        else {
            var title=ChibiLighting.Node("Orbit",panel,new Vector2(-41,49),new Vector2(27,27)).gameObject.AddComponent<RawImage>();
            title.texture=orbit;title.raycastTarget=false;
        }
        angleText=Label("Angle",panel,new Vector2(7,49),new Vector2(54,28),"0°",16);
        ResetButton=ButtonAt("Face front",new Vector2(76,49),new Vector2(51,29),()=>AngleSlider.value=0);
        Label("Reset label",ResetButton.transform,Vector2.zero,new Vector2(48,28),chineseLabels?"回正":"0°",14);

        var sliderRect=ChibiLighting.Node("Rotation angle",panel,new Vector2(0,9),new Vector2(204,44));
        var hit=sliderRect.gameObject.AddComponent<Image>();
        hit.color=Color.clear;
        AngleSlider=sliderRect.gameObject.AddComponent<Slider>();
        AngleSlider.minValue=-180;AngleSlider.maxValue=180;
        AngleSlider.direction=Slider.Direction.LeftToRight;
        var rail=ChibiLighting.Node("Track",sliderRect,Vector2.zero,new Vector2(176,4));
        Surface(rail,new Color32(136,125,145,255),false);
        for(int tick=-2;tick<=2;tick++){
            var notch=ChibiLighting.Node("Quarter turn",sliderRect,new Vector2(tick*44,0),new Vector2(2,tick==0 ? 12:8));
            Surface(notch,new Color32(180,166,179,255),false);
        }
        var travel=ChibiLighting.Node("Handle travel",sliderRect,Vector2.zero,new Vector2(176,18));
        var handle=ChibiLighting.Node("Angle handle",travel,Vector2.zero,new Vector2(18,0));
        AngleSlider.handleRect=handle;
        AngleSlider.targetGraphic=Surface(handle,new Color32(255,210,191,255),false);
        AngleSlider.onValueChanged.AddListener(value=>{
            owner.Turntable.SetYaw(value);
            angleText.text=Mathf.RoundToInt(value)+"°";
        });
        Surface(ChibiLighting.Node("Divider",panel,new Vector2(0,-18),new Vector2(190,1)),new Color32(88,78,96,255),false);
        lighting.SunIcon(ChibiLighting.Node("Sun",panel,new Vector2(-86,-47),new Vector2(25,25)),new Color32(255,217,157,255));
        BrightnessValue=Label("Brightness",panel,new Vector2(80,-47),new Vector2(51,30),"",15);
        var row=ChibiLighting.Node("Brightness slider",panel,new Vector2(-10,-47),new Vector2(138,36));
        row.gameObject.AddComponent<Image>().color=Color.clear;
        BrightnessSlider=row.gameObject.AddComponent<Slider>();
        BrightnessSlider.maxValue=8;BrightnessSlider.wholeNumbers=true;
        var track=ChibiLighting.Node("Brightness track",row,Vector2.zero,new Vector2(118,8));
        Surface(track,new Color32(95,89,107,255),false);
        var fill=ChibiLighting.Node("Lit track",track,Vector2.zero,Vector2.zero);
        fill.pivot=new Vector2(0,.5f);
        Surface(fill,new Color32(132,159,246,255),false);BrightnessSlider.fillRect=fill;
        for(int i=0;i<=8;i++){
            var tick=ChibiLighting.Node("Level tick",row,new Vector2((i-4)*14.75f,0),new Vector2(2,2));
            Surface(tick,new Color32(216,215,229,255),false);
        }
        var slide=ChibiLighting.Node("Brightness travel",row,Vector2.zero,new Vector2(118,18));
        var knob=ChibiLighting.Node("Brightness thumb",slide,Vector2.zero,new Vector2(18,0));
        var image=knob.gameObject.AddComponent<RawImage>();
        thumb=ChibiLighting.Plate(32,32,16);image.texture=thumb;image.raycastTarget=false;
        BrightnessSlider.handleRect=knob;BrightnessSlider.targetGraphic=image;
        BrightnessSlider.onValueChanged.AddListener(value=>lighting.SetLevel(Mathf.RoundToInt(value),true));
    }
    void RefreshBrightness(){
        BrightnessValue.text=(50+15*lighting.Level)+"%";
        BrightnessSlider.SetValueWithoutNotify(lighting.Level);
    }

    RawImage Surface(RectTransform rect,Color color,bool interactive){
        var image=rect.gameObject.AddComponent<RawImage>();
        image.texture=plate;image.color=color;image.raycastTarget=interactive;
        return image;
    }
    Text Label(string name,Transform parent,Vector2 pos,Vector2 size,string value,int pixels){
        var text=ChibiLighting.Node(name,parent,pos,size).gameObject.AddComponent<Text>();
        text.font=font ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.text=value;text.fontSize=pixels;text.alignment=TextAnchor.MiddleCenter;
        text.color=Color.white;text.raycastTarget=false;
        return text;
    }
    Button ButtonAt(string name,Vector2 pos,Vector2 size,UnityEngine.Events.UnityAction action){
        var rect=ChibiLighting.Node(name,panel,pos,size);
        var image=Surface(rect,new Color32(79,71,87,255),true);
        var button=rect.gameObject.AddComponent<Button>();
        button.targetGraphic=image;button.onClick.AddListener(action);
        return button;
    }
    void Place(){
        var root=(RectTransform)canvas.transform;
        var ring=RectTransformUtility.WorldToScreenPoint(uiCamera,selector.transform.position);
        var size=panel.sizeDelta;
        float scale=Mathf.Min(Mathf.Clamp(Screen.height/1080f,.85f,1.4f),Mathf.Min(Screen.width/(size.x+12f),Screen.height/(size.y+12f)));
        Vector2 half=panel.sizeDelta*(.5f*scale),pos=ring;
        // Sit beside the circle on its roomier side, so the face stays visible.
        float side=ring.x<Screen.width*.5f ? 1 : -1;
        pos.x+=side*(half.x+54*scale);
        pos.x=Mathf.Clamp(pos.x,half.x+5*scale,Screen.width-half.x-5*scale);
        pos.y=Mathf.Clamp(pos.y,half.y+5*scale,Screen.height-half.y-5*scale);
        Vector2 a,b;
        if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(root,pos,uiCamera,out a) ||
           !RectTransformUtility.ScreenPointToLocalPointInRectangle(root,pos+Vector2.right*100,uiCamera,out b))return;
        panel.localScale=Vector3.one*(Vector2.Distance(a,b)*scale/100f);panel.localPosition=a;
    }
    void Close(bool returnToRing){
        if(!TabOpen)return;
        panel.gameObject.SetActive(false);closedFrame=Time.frameCount;
        if(returnToRing && selector && selector.isActiveAndEnabled)selector.Open();
    }
    void LateUpdate(){
        if(!TabOpen || openedFrame==Time.frameCount)return;
        if(!host || !host.isActiveAndEnabled){Close(false);return;}
        if(Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1)){Close(true);return;}
        if(Input.GetMouseButtonDown(0) && !RectTransformUtility.RectangleContainsScreenPoint(panel,Input.mousePosition,uiCamera))Close(false);
    }
    void RemovePanel(){
        Close(false);
        if(lighting)lighting.LevelChanged-=RefreshBrightness;
        lighting=null;
        if(host && entry!=null)host.menuEntries.Remove(entry);
        if(panel)Destroy(panel.gameObject);
        if(thumb)Destroy(thumb);
        entry=null;panel=null;
    }
    void OnDisable(){Close(false);}
    void OnDestroy(){
        RemovePanel();
        if(orbit)Destroy(orbit);
        if(plate)Destroy(plate);
    }

    static Texture2D OrbitIcon(){
        const int n=64;
        // A head above a horizontal orbit, with an arrow showing the turn.
        var path=new List<Vector2>();
        for(int i=0;i<=44;i++){
            float angle=(117f+i*(289f/44f))/GazeRange.DegreesPerRadian;
            path.Add(new Vector2(32+26*Mathf.Cos(angle),24+11*Mathf.Sin(angle)));
        }
        var end=path[path.Count-1];
        var arrowA=end+new Vector2(1,-9);var arrowB=end+new Vector2(9,-1);
        var pixels=new Color32[n*n];
        for(int y=0;y<n;y++)for(int x=0;x<n;x++){
            var p=new Vector2(x+.5f,y+.5f);
            float edge=Mathf.Abs(Vector2.Distance(p,new Vector2(32,41))-7.5f)-2f;
            float shoulders=Mathf.Abs(Vector2.Distance(p,new Vector2(32,18))-12.5f)-2f;
            if(p.y>=24)edge=Mathf.Min(edge,shoulders);
            for(int i=1;i<path.Count;i++)edge=Mathf.Min(edge,DistanceToLine(p,path[i-1],path[i])-2f);
            edge=Mathf.Min(edge,Mathf.Min(DistanceToLine(p,end,arrowA),DistanceToLine(p,end,arrowB))-2f);
            pixels[y*n+x]=new Color32(255,248,245,(byte)(255*Mathf.Clamp01(.5f-edge)));
        }
        var tex=new Texture2D(n,n,TextureFormat.RGBA32,false);
        tex.SetPixels32(pixels);tex.Apply();return tex;
    }
    static float DistanceToLine(Vector2 p,Vector2 a,Vector2 b){
        var span=b-a;
        return Vector2.Distance(p,a+span*Mathf.Clamp01(Vector2.Dot(p-a,span)/span.sqrMagnitude));
    }
}
