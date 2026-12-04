using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

internal sealed class ChibiUtilitiesMenu : MonoBehaviour
{
    internal const string EntryId="amadeus-utilities";
    internal bool TabOpen {get{return panel && panel.gameObject.activeInHierarchy;}}
    internal bool OwnsPointer {get{return TabOpen || Time.frameCount==closedFrame;}}
    internal bool BlocksCircle(Xamin.CircleSelector ring){return selector==ring && OwnsPointer;}

    Xamin.CircleSelector selector;
    MenuActions host;
    MenuEntry entry;
    RectTransform panel;
    Canvas canvas;
    Camera uiCamera;
    Texture2D plate,dot;
    int openedFrame=-1,closedFrame=-1;

    internal void AddSegment(Xamin.CircleSelector circle,List<GameObject> visible,GameObject template){
        var native=visible.Select(obj=>obj.GetComponent<Xamin.Button>())
            .Where(b=>b && (b.id=="settings" || b.id=="blendshapes" || b.id=="alarm" || b.id=="chibi" || b.id=="macaroon")).ToArray();
        if(native.Length<2)return;
        int slot=visible.IndexOf(native[0].gameObject);
        var more=Instantiate(template);
        more.name="Kurisu utilities";
        var button=more.GetComponent<Xamin.Button>();
        button.id=EntryId;button.unlocked=true;button.image=null;
        var original=more.GetComponent<Image>();if(original)original.enabled=false;
        var icon=ChibiLighting.Node("More",more.transform,Vector2.zero,Vector2.zero);
        icon.anchorMin=Vector2.zero;icon.anchorMax=Vector2.one;
        if(!dot)dot=ChibiLighting.Plate(18,18,9);
        for(int i=-1;i<=1;i++){
            var pip=ChibiLighting.Node("Dot",icon,Vector2.zero,Vector2.zero);
            pip.anchorMin=new Vector2(.43f+i*.28f,.43f);pip.anchorMax=new Vector2(.57f+i*.28f,.57f);
            var img=pip.gameObject.AddComponent<RawImage>();img.texture=dot;img.raycastTarget=false;
        }
        // Keep actual button instances and their serialized callback targets alive.
        // Prefab clones expire with this generation of the ring. Scene sources
        // belong to the selector and can become a standalone sector after a mode change.
        Transform stash=null;
        if(circle.buttonSource==Xamin.CircleSelector.ButtonSource.scene)
            stash=circle.transform.Find("Kurisu native utility sources");
        if(!stash){
            stash=new GameObject("Kurisu native utility sources").transform;
            stash.SetParent(circle.buttonSource==Xamin.CircleSelector.ButtonSource.scene ? circle.transform : more.transform,false);
            stash.gameObject.SetActive(false);
        }
        foreach(var child in native){
            visible.Remove(child.gameObject);
            child.transform.SetParent(stash,false);
        }
        button.action=new UnityEngine.Events.UnityEvent();
        button.action.AddListener(()=>{if(this && isActiveAndEnabled)Open(circle,native);});
        visible.Insert(slot,more);
    }

    void Open(Xamin.CircleSelector circle,Xamin.Button[] sources){
        RemovePanel();
        host=FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
            .FirstOrDefault(h=>h.enabled && h.radialMenuObject==circle.gameObject);
        var shell=circle.GetComponentInParent<Canvas>();
        if(!host || !shell)return;
        selector=circle;canvas=shell.rootCanvas;
        uiCamera=canvas.renderMode==RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        if(!plate)plate=ChibiLighting.Plate(64,64,11);
        const int columns=3;
        int rows=(sources.Length+columns)/columns;
        panel=ChibiLighting.Node("Kurisu utility tools",canvas.transform,Vector2.zero,new Vector2(184,rows*57+14));
        var background=panel.gameObject.AddComponent<RawImage>();
        background.texture=plate;background.color=new Color32(38,35,45,251);
        var back=Tile("Back",new Vector2(-56,(rows-1)*28.5f),new Vector2(40,40));
        foreach(int side in new[]{-1,1}){
            var line=ChibiLighting.Node("Chevron",back.transform,new Vector2(0,side*2.7f),new Vector2(10,2.2f));
            line.localRotation=Quaternion.Euler(0,0,side*38f);
            line.gameObject.AddComponent<Image>().raycastTarget=false;
        }
        back.onClick.AddListener(()=>Close(true));
        for(int i=0;i<sources.Length;i++){
            var source=sources[i];
            int cell=i+1;
            var tile=Tile(source.id,new Vector2((cell%columns-1)*56f,((rows-1)*.5f-cell/columns)*57f),new Vector2(47,46));
            var graphic=ChibiLighting.Node("Icon",tile.transform,Vector2.zero,new Vector2(28,28)).gameObject.AddComponent<Image>();
            graphic.sprite=source.image;graphic.preserveAspect=true;graphic.raycastTarget=false;
            tile.interactable=source.unlocked;
            graphic.color=source.unlocked ? Color.white : new Color32(140,136,146,255);
            tile.onClick.AddListener(()=>{
                if(!source || !source.unlocked)return;
                Close(false);
                source.ExecuteAction();
            });
        }
        var root=(RectTransform)canvas.transform;
        var point=RectTransformUtility.WorldToScreenPoint(uiCamera,circle.transform.position);
        var size=panel.sizeDelta;
        float scale=Mathf.Min(Mathf.Clamp(Screen.height/1080f,.85f,1.4f),Mathf.Min(Screen.width/(size.x+12f),Screen.height/(size.y+12f)));
        var half=(size*.5f+Vector2.one*5f)*scale;
        point=new Vector2(Mathf.Clamp(point.x,half.x,Screen.width-half.x),Mathf.Clamp(point.y,half.y,Screen.height-half.y));
        Vector2 p,q;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(root,point,uiCamera,out p);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(root,point+Vector2.right*100f,uiCamera,out q);
        panel.localPosition=p;panel.localScale=Vector3.one*(Vector2.Distance(p,q)*scale/100f);
        entry=new MenuEntry{menu=panel.gameObject,blockMovement=true,blockHandTracking=true,blockReaction=true};
        host.menuEntries.Add(entry);openedFrame=Time.frameCount;circle.Close();
    }
    Button Tile(string name,Vector2 position,Vector2 size){
        var rect=ChibiLighting.Node(name,panel,position,size);
        var surface=rect.gameObject.AddComponent<RawImage>();surface.texture=plate;
        surface.color=new Color32(73,67,82,255);
        var button=rect.gameObject.AddComponent<Button>();button.targetGraphic=surface;return button;
    }
    void Close(bool returnToRing){
        if(!TabOpen)return;
        panel.gameObject.SetActive(false);closedFrame=Time.frameCount;
        if(returnToRing && selector && selector.isActiveAndEnabled)selector.Open();
    }
    void LateUpdate(){
        if(!TabOpen || Time.frameCount==openedFrame)return;
        if(!host || !host.isActiveAndEnabled || !selector || !selector.isActiveAndEnabled){Close(false);return;}
        if(Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1)){Close(true);return;}
        if(Input.GetMouseButtonDown(0) && !RectTransformUtility.RectangleContainsScreenPoint(panel,Input.mousePosition,uiCamera))Close(false);
    }
    void RemovePanel(){
        Close(false);
        if(host && entry!=null)host.menuEntries.Remove(entry);
        if(panel)Destroy(panel.gameObject);
        panel=null;entry=null;
    }
    void OnDisable(){Close(false);}
    void OnDestroy(){RemovePanel();if(plate)Destroy(plate);if(dot)Destroy(dot);}
}
