using UnityEngine;
using UnityEngine.UI;
using LLMUnitySamples;
using System.IO;

// Keep the engine's own input, submit handlers and chat bubbles together inside the visible desktop window.
public sealed class PetChatLayout : MonoBehaviour
{
    readonly DanceViewport desktop=new DanceViewport();
    readonly Vector3[] corners=new Vector3[4];
    RectTransform panel,slot;
    InputField input;
    Button send,gift;
    Text sendText;
    bool canSend,warmed;
    int compositionFrame=-10;
    Canvas canvas;
    Vector3 originalScale;
    Camera UICamera {get{return canvas.renderMode==RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera ? canvas.worldCamera : Camera.main;}}

    public static void Attach(ChatBot bot)
    {
        Transform t=bot.transform;
        while(t && t.name!="ChatMenuPanel")t=t.parent;
        var p=t as RectTransform;if(!p)return;
        var layout=bot.gameObject.AddComponent<PetChatLayout>();
        if(!bot.font)bot.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        layout.panel=p;layout.canvas=p.GetComponentInParent<Canvas>().rootCanvas;layout.originalScale=p.localScale;
        var input=new GameObject("Chat input area",typeof(RectTransform));
        var r=(RectTransform)input.transform;r.SetParent(p,false);
        r.anchorMin=r.anchorMax=new Vector2(.5f,0);r.pivot=new Vector2(.5f,.5f);
        r.sizeDelta=new Vector2(p.rect.width-36,60);r.anchoredPosition=new Vector2(0,46);
        layout.slot=r;bot.inputContainer=r;
        if(bot.scrollRect) {
            var scroll=(RectTransform)bot.scrollRect.transform;
            scroll.anchorMin=Vector2.zero;scroll.anchorMax=Vector2.one;
            scroll.offsetMin=new Vector2(16,102);scroll.offsetMax=new Vector2(-16,-53);
        }
        var title=p.Find("TitleText") as RectTransform;
        if(title){
            title.anchorMin=title.anchorMax=title.pivot=new Vector2(0,1);title.anchoredPosition=new Vector2(18,-6);title.sizeDelta=new Vector2(p.rect.width-70,45);
            var tmp=title.GetComponent<TMPro.TMP_Text>();if(tmp)tmp.enabled=false;
            var previous=title.GetComponent<Text>();if(previous)previous.enabled=false;
            Label(title,"Amadeus",bot.font,25,new Color32(252,245,231,255),TextAnchor.MiddleLeft).text="Amadeus  /  牧濑红莉栖";
        }
        layout.BuildGift(p);
    }
    void BuildGift(RectTransform parent)
    {
        var path=Path.Combine(PetChatProfile.DirectoryPath,"DrPepper.png");
        if(!File.Exists(path))return;
        var tex=new Texture2D(2,2,TextureFormat.RGBA32,false);
        if(!tex.LoadImage(File.ReadAllBytes(path)))return;
        var rect=(RectTransform)new GameObject("Dr Pepper",typeof(RectTransform),typeof(RawImage),typeof(Button)).transform;
        rect.SetParent(parent,false);rect.anchorMin=rect.anchorMax=rect.pivot=Vector2.one;
        rect.anchoredPosition=new Vector2(-62,-5);rect.sizeDelta=new Vector2(43,43);
        var icon=rect.GetComponent<RawImage>();icon.texture=tex;
        gift=rect.GetComponent<Button>();gift.targetGraphic=icon;gift.interactable=false;
        gift.onClick.AddListener(GiveSoda);
    }
    void GiveSoda()
    {
        if(!canSend || !input || !string.IsNullOrWhiteSpace(input.text) || Composing)return;
        if(AmadeusCompanion.Current)AmadeusCompanion.Current.Gift();
        input.text="给你带了一罐冰镇 Dr Pepper。";Submit();
    }
    public static void SetReady(ChatBot bot,bool ready)
    {
        var layout=bot.GetComponent<PetChatLayout>();
        if(layout){layout.canSend=ready;layout.warmed|=ready;layout.RefreshButton();}
    }
    public static bool CanSubmit(ChatBot bot,string text)
    {
        var layout=bot.GetComponent<PetChatLayout>();
        if(string.IsNullOrWhiteSpace(text) || (layout && (!layout.canSend || layout.Composing)))return false;
        PetChatProfile.BeforeSend(bot.llmCharacter);
        return true;
    }
    public static bool UsesInlineCaret(InputField field)
    {
        return field && field.textComponent && field.textComponent.transform.parent==field.transform;
    }
    bool Composing {get{return !string.IsNullOrEmpty(Input.compositionString) || Time.frameCount-compositionFrame<=1;}}
    void RefreshButton()
    {
        if(!send)return;
        send.interactable=canSend && !string.IsNullOrWhiteSpace(input.text) && !Composing;
        if(gift)gift.interactable=canSend && string.IsNullOrWhiteSpace(input.text) && !Composing;
        sendText.text=canSend ? "发送" : warmed ? "回复中" : "加载中";
    }
    static void Fill(RectTransform rect,float left,float bottom,float right,float top)
    {
        rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;
        rect.offsetMin=new Vector2(left,bottom);rect.offsetMax=new Vector2(-right,-top);
    }
    static Text Label(Transform parent,string name,Font font,int size,Color color,TextAnchor align)
    {
        var rect=(RectTransform)new GameObject(name,typeof(RectTransform),typeof(Text)).transform;
        rect.SetParent(parent,false);Fill(rect,0,0,0,0);
        var label=rect.GetComponent<Text>();label.font=font;label.fontSize=size;
        label.alignment=align;label.color=color;label.raycastTarget=false;label.supportRichText=false;
        label.horizontalOverflow=HorizontalWrapMode.Wrap;label.verticalOverflow=VerticalWrapMode.Truncate;
        return label;
    }
    void Mount(InputField field)
    {
        input=field;
        var originalFont=field.textComponent.font;
        var root=slot.gameObject.AddComponent<Canvas>();root.overrideSorting=true;root.sortingOrder=Mathf.Max(5,canvas.sortingOrder+4);
        slot.gameObject.AddComponent<GraphicRaycaster>();
        var edit=(RectTransform)field.transform;edit.SetParent(slot,false);
        edit.localScale=Vector3.one;edit.localRotation=Quaternion.identity;
        Fill(edit,0,0,94,0);
        // InputBubble created the text as a parent and its backdrop on a separate canvas.
        for(int i=0;i<slot.childCount;i++)if(slot.GetChild(i)!=edit)slot.GetChild(i).gameObject.SetActive(false);
        var editCanvas=field.GetComponent<Canvas>();
        if(editCanvas)Destroy(editCanvas);
        var background=edit.gameObject.AddComponent<Image>();
        background.color=new Color32(247,243,237,255);field.targetGraphic=background;
        field.transition=Selectable.Transition.None;
        var value=Label(edit,"Message",originalFont,24,new Color32(24,45,54,255),TextAnchor.MiddleLeft);
        Fill(value.rectTransform,13,3,12,3);
        var hint=Label(edit,"Placeholder",originalFont,22,new Color32(69,96,106,255),TextAnchor.MiddleLeft);
        Fill(hint.rectTransform,13,3,12,3);hint.text="输入消息…";
        field.textComponent=value;field.placeholder=hint;field.lineType=InputField.LineType.SingleLine;
        field.interactable=true;field.customCaretColor=true;field.caretColor=new Color32(5,96,101,255);
        field.selectionColor=new Color32(73,188,185,110);

        var target=(RectTransform)new GameObject("Send",typeof(RectTransform),typeof(Image),typeof(Button)).transform;
        target.SetParent(slot,false);target.anchorMin=new Vector2(1,0);target.anchorMax=Vector2.one;
        target.offsetMin=new Vector2(-84,0);target.offsetMax=Vector2.zero;
        send=target.GetComponent<Button>();var fill=target.GetComponent<Image>();fill.color=Color.white;
        send.targetGraphic=fill;var colors=send.colors;
        colors.normalColor=new Color32(124,53,51,255);colors.highlightedColor=new Color32(148,64,57,255);
        colors.selectedColor=colors.highlightedColor;colors.pressedColor=new Color32(89,38,38,255);
        colors.disabledColor=new Color32(77,92,100,255);send.colors=colors;
        sendText=Label(target,"Label",originalFont,23,Color.white,TextAnchor.MiddleCenter);
        send.onClick.AddListener(Submit);field.onValueChanged.AddListener(_=>RefreshButton());
        field.ForceLabelUpdate();RefreshButton();
    }
    void Submit()
    {
        if(!canSend || Composing || string.IsNullOrWhiteSpace(input.text))return;
        input.onSubmit.Invoke(input.text);
        input.Select();input.ActivateInputField();
    }
    Vector2 ScreenPoint(Vector3 p){return RectTransformUtility.WorldToScreenPoint(UICamera,p);}
    Rect Pixels(RectTransform t)
    {
        t.GetWorldCorners(corners);var first=ScreenPoint(corners[0]);float l=first.x,r=l,b=first.y,h=b;
        for(int i=1;i<4;i++){var p=ScreenPoint(corners[i]);l=Mathf.Min(l,p.x);r=Mathf.Max(r,p.x);b=Mathf.Min(b,p.y);h=Mathf.Max(h,p.y);}
        return new Rect(l,b,r-l,h-b);
    }
    void Shift(RectTransform target,Vector2 delta)
    {
        if(delta.sqrMagnitude<.16f)return;
        var parent=target.parent;var o=ScreenPoint(parent.position);
        var x=ScreenPoint(parent.TransformPoint(Vector3.right))-o;var y=ScreenPoint(parent.TransformPoint(Vector3.up))-o;
        float det=x.x*y.y-x.y*y.x;
        if(Mathf.Abs(det)>.00001f)target.anchoredPosition+=new Vector2((delta.x*y.y-delta.y*y.x)/det,(x.x*delta.y-x.y*delta.x)/det);
    }
    void LateUpdate()
    {
        if(!panel || !slot)return;
        if(!input){
            var field=slot.GetComponentInChildren<InputField>();
            if(!field)return;
            Mount(field);
        }
        if(input.isFocused && !string.IsNullOrEmpty(Input.compositionString))compositionFrame=Time.frameCount;
        RefreshButton();
        Rect vis=desktop.VisibleRect(),p=Pixels(panel);
        if(p.width<1 || p.height<1 || vis.width<32 || vis.height<32)return;
        float relative=panel.localScale.x/originalScale.x;
        float fit=Mathf.Min(1,relative*Mathf.Min((vis.width-20)/p.width,(vis.height-20)/p.height));
        if(Mathf.Abs(fit-relative)>.002f){panel.localScale=originalScale*fit;p=Pixels(panel);}
        Vector2 to=new Vector2(Mathf.Clamp(p.center.x,vis.xMin+10+p.width/2,vis.xMax-10-p.width/2),
                               Mathf.Clamp(p.center.y,vis.yMin+10+p.height/2,vis.yMax-10-p.height/2));
        Shift(panel,to-p.center);
    }
}
