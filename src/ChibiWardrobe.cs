using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DefaultExecutionOrder(32000)]
internal sealed class ChibiWardrobe : MonoBehaviour
{
    internal const string EntryId="amadeus-wardrobe";
    internal const string PerformanceEntryId="amadeus-performance";
    const string KhakiSuffix=" [Khaki]",MaidSuffix=" [Maid]";
    const int MaidDress=12,ShyFace=13;
    AmadeusCompanion owner;
    SkinnedMeshRenderer[] lab,khaki,maid;
    Canvas canvas;
    Camera uiCamera;
    MenuActions host;
    MenuEntry entry;
    Xamin.CircleSelector ring;
    RectTransform tray,ghost,back,tabRail,tabDivider;
    CanvasGroup group;
    Texture2D icons,plate,faces,gestures;
    ChibiDeskProps equipment;
    ChibiHemMotion hem;
    internal ChibiMaidSkirt MaidSkirt {get;private set;}
    int hemFrame=-1;
    static readonly string[] Names={"Lab coat","Khaki jacket","Dr Pepper","Notebook","Thinking","Normal",
        "Smile","Tsundere","Surprised","Playful wink","Wave","Nod","Maid dress","Shy","Puzzled",
        "Huffy","Glower","SideEye","Unimpressed","Doze","Fold arms","Thumbs up"};
    static readonly Dictionary<int,ChibiReactionKind> Reactions=new Dictionary<int,ChibiReactionKind>{
        {4,ChibiReactionKind.Think},{5,ChibiReactionKind.None},{6,ChibiReactionKind.Smile},
        {7,ChibiReactionKind.Tsundere},{8,ChibiReactionKind.Surprised},{9,ChibiReactionKind.Cute},
        {10,ChibiReactionKind.Wave},{11,ChibiReactionKind.Nod},{ShyFace,ChibiReactionKind.Shy},{14,ChibiReactionKind.Puzzled},
        {15,ChibiReactionKind.Huffy},{16,ChibiReactionKind.Glower},{17,ChibiReactionKind.SideEye},{18,ChibiReactionKind.Unimpressed},
        {19,ChibiReactionKind.Doze},{20,ChibiReactionKind.FoldArms},{21,ChibiReactionKind.ThumbsUp}};
    static readonly string[] PageNames={"Items tab","Outfits tab","Actions tab","Expressions tab"};
    static readonly int[] InventoryPages={0,1},PerformancePages={3,2};
    int[] openPages=InventoryPages;
    static readonly int[] OutfitItems={0,1,MaidDress};
    static readonly int[] ActionItems={10,11,19,20,21};
    static readonly int[] ExpressionItems={5,6,7,ShyFace,8,14,9,4,15,16,17,18};
    static readonly string[] ExpressionLabels={"平常","微笑","傲娇","害羞","惊讶","疑惑","卖萌","思考","气鼓鼓","黑脸","冷眼","无语"};
    const int PortraitColumns=4,PortraitRowHeight=79;
    static readonly float PortraitTrayHeight=56+PortraitRowHeight*((ExpressionItems.Length+PortraitColumns-1)/PortraitColumns);
    static readonly int[][] PageItems={new[]{2,3},OutfitItems,ActionItems,ExpressionItems};
    const int FirstTabIcon=32;
    static readonly int[] PageIcons={FirstTabIcon+1,FirstTabIcon+2,FirstTabIcon+3,FirstTabIcon};
    readonly GameObject[] cells=new GameObject[Names.Length];
    readonly RawImage[] tabSurfaces=new RawImage[PageNames.Length];
    readonly RawImage[] tabIcons=new RawImage[PageNames.Length];
    int activeOutfit;
    int selected=-1,armedFrame,closedFrame=-1;
    bool dragging;
    internal int ActiveProp {get{return equipment==null ? -1 : equipment.Active;}}
    internal float PropAge {get{return equipment==null ? 0 : equipment.Age;}}
    internal void PauseNotebook(bool pause){if(equipment!=null)equipment.PauseNotebook(pause);}
    internal void StopProp(){if(equipment!=null)equipment.Stop();}
    internal void PutNotebookAway(){if(equipment!=null)equipment.CloseNotebookForPerch();}
    internal Vector3 WorldKeyboardPoint(float side){return equipment.KeyboardPoint(side);}
    internal Vector3 DrinkGripPoint(float sip){return equipment.DrinkGrip(sip);}
    internal bool WearsKhaki {get{return activeOutfit==1;}}
    internal bool WearsMaid {get{return activeOutfit==MaidDress;}}
    static bool IsOutfit(int item){return item==0 || item==1 || item==MaidDress;}
    static string OutfitKey(int item){return item==MaidDress ? "maid" : item==1 ? "khaki" : "lab";}
    internal bool OwnsPointer {get{return selected>=0 || (tray && tray.gameObject.activeInHierarchy) || Time.frameCount==closedFrame;}}
    internal bool BlocksCircle(Xamin.CircleSelector circle){return ring==circle && OwnsPointer;}
    static string SavePath {get{return Path.Combine(PetChatProfile.DirectoryPath,"kurisu-outfit.txt");}}
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool MoveFileExW(string source,string dest,int flags);

    internal static ChibiWardrobe Attach(AmadeusCompanion c) {
        var all=c.Actor.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var alternatives=all.Where(r=>r.name.EndsWith(KhakiSuffix,StringComparison.Ordinal)).ToArray();
        if(alternatives.Length==0)return null;
        var originals=alternatives.Select(alt=>all.FirstOrDefault(r=>r.name==alt.name.Substring(0,alt.name.Length-KhakiSuffix.Length))).ToArray();
        if(originals.Any(r=>!r))return null;
        var result=c.gameObject.AddComponent<ChibiWardrobe>();
        result.owner=c;result.lab=originals;result.khaki=alternatives;
        result.maid=all.Where(r=>r.name.EndsWith(MaidSuffix,StringComparison.Ordinal)).ToArray();
        var skirt=result.maid.FirstOrDefault(r=>r.name.StartsWith("White coat | gathered skirt"));
        if(skirt)result.MaidSkirt=new ChibiMaidSkirt(c,skirt);
        result.hem=new ChibiHemMotion(c,alternatives);
        result.equipment=new ChibiDeskProps(c);
        int savedOutfit=0;
        try {
            string key=File.Exists(SavePath) ? File.ReadAllText(SavePath).Trim() : "lab";
            if(key=="khaki")savedOutfit=1;
            if(key=="maid" && result.maid.Length>0)savedOutfit=MaidDress;
        }
        catch(IOException e){Debug.LogWarning("[Amadeus wardrobe] "+e.Message);}
        result.Wear(savedOutfit,false);
        Debug.Log("[Amadeus] Wardrobe ready, wearing "+OutfitKey(savedOutfit));
        return result;
    }
    void Wear(int outfit,bool save) {
        bool changed=activeOutfit!=outfit;
        if(hem!=null)hem.Reset();
        if(MaidSkirt!=null)MaidSkirt.Reset();
        activeOutfit=outfit;
        foreach(var part in lab)part.gameObject.SetActive(outfit==0);
        foreach(var part in khaki)part.gameObject.SetActive(WearsKhaki);
        foreach(var part in maid)part.gameObject.SetActive(WearsMaid);
        if(changed && save && owner.Reactions!=null)owner.Reactions.OutfitChanged(WearsMaid);
        if(save)try{
            Directory.CreateDirectory(PetChatProfile.DirectoryPath);
            string path=SavePath,tmp=path+".tmp";
            File.WriteAllText(tmp,OutfitKey(outfit));
            if(!MoveFileExW(tmp,path,9))throw new IOException("Could not save outfit: "+Marshal.GetLastWin32Error());
        } catch(Exception e){Debug.LogWarning("[Amadeus wardrobe] "+e.Message);}
        foreach(int i in OutfitItems)if(cells[i])cells[i].GetComponent<RawImage>().color=TileColor(i);
    }
    Color TileColor(int i){
        if(IsOutfit(i))return i==activeOutfit ? new Color32(134,102,89,255) : new Color32(69,65,78,255);
        switch(i){
            case 10: return new Color32(240,214,200,255);
            case 11: return new Color32(239,227,210,255);
            case 19: return new Color32(217,212,235,255);
            case 20: return new Color32(229,213,219,255);
            case 21: return new Color32(210,227,221,255);
        }
        return i>=4 ? new Color32(78,63,76,255) : new Color32(62,69,76,255);
    }
    // -1 is the suitcase on the ring. The outfit tiles retain their original atlas.
    RawImage Icon(RectTransform rect,int index) {
        var g=rect.gameObject.AddComponent<RawImage>();g.raycastTarget=false;
        int gesture=Array.IndexOf(ActionItems,index);
        if(gesture>=0 || index==FirstTabIcon+3){
            if(!gestures){
                using(var stream=typeof(ChibiWardrobe).Assembly.GetManifestResourceStream("Kurisu.Actions.png"))
                using(var memory=new MemoryStream()){
                    stream.CopyTo(memory);gestures=new Texture2D(2,2,TextureFormat.RGBA32,false);
                    gestures.LoadImage(memory.ToArray());gestures.wrapMode=TextureWrapMode.Clamp;
                }
            }
            float width=1f/ActionItems.Length;
            g.texture=gestures;
            g.uvRect=gesture>=0 ? new Rect(gesture*width,0f,width,index==19 ? 1f : 180f/312f)
                : new Rect(0f,1f-64f/312f,64f/960f,64f/312f);
            return g;
        }
        int portrait=Array.IndexOf(ExpressionItems,index);
        if(portrait>=0 || index>=FirstTabIcon){
            if(!faces){
                using(var stream=typeof(ChibiWardrobe).Assembly.GetManifestResourceStream("Kurisu.Expressions.png"))
                using(var bytes=new MemoryStream()){
                    stream.CopyTo(bytes);faces=new Texture2D(2,2,TextureFormat.RGBA32,false);
                    faces.LoadImage(bytes.ToArray());faces.wrapMode=TextureWrapMode.Clamp;
                }
            }
            int slot=portrait>=0?portrait:ExpressionItems.Length+2+index-FirstTabIcon;
            float width=(float)faces.height/faces.width;
            g.texture=faces;g.uvRect=new Rect(slot*width,0,width,1);return g;
        }
        if(!IsOutfit(index)){
            g.texture=equipment.Atlas;g.uvRect=ChibiDeskProps.IconUV(index<0 ? 4 : index-2);return g;
        }
        if(!icons){
            using(var stream=typeof(ChibiWardrobe).Assembly.GetManifestResourceStream("Kurisu.Wardrobe.png"))
            using(var memory=new MemoryStream()){
                stream.CopyTo(memory);icons=new Texture2D(2,2,TextureFormat.RGBA32,false);
                icons.LoadImage(memory.ToArray());icons.wrapMode=TextureWrapMode.Clamp;
            }
        }
        int outfitSlot=index==MaidDress ? 3 : index+1;
        g.texture=icons;g.uvRect=new Rect(outfitSlot/4f,0,.25f,1);
        return g;
    }
    internal void AddSegment(Xamin.CircleSelector circle,List<GameObject> buttons,GameObject template){
        AddTrayButton(circle,buttons,template,EntryId,-1,InventoryPages);
        AddTrayButton(circle,buttons,template,PerformanceEntryId,FirstTabIcon,PerformancePages);
    }
    void AddTrayButton(Xamin.CircleSelector circle,List<GameObject> buttons,GameObject template,string id,int icon,int[] pages){
        var obj=Instantiate(template);obj.name=id;
        var button=obj.GetComponent<Xamin.Button>();button.id=id;button.unlocked=true;button.image=null;
        var old=obj.GetComponent<Image>();if(old)old.enabled=false;
        var rect=ChibiLighting.Node("Icon",obj.transform,Vector2.zero,Vector2.zero);
        rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;Icon(rect,icon);
        button.action=new UnityEngine.Events.UnityEvent();
        button.action.AddListener(()=>{if(this && isActiveAndEnabled)Open(circle,pages);});
        buttons.Add(obj);
    }
    void Open(Xamin.CircleSelector circle,int[] pages) {
        if(!tray || ring!=circle){
            ClearTray();
            host=FindObjectsByType<MenuActions>(FindObjectsInactive.Exclude,FindObjectsSortMode.None)
                .FirstOrDefault(v=>v.enabled && v.radialMenuObject==circle.gameObject);
            canvas=circle.GetComponentInParent<Canvas>().rootCanvas;
            if(!host || !canvas)return;
            uiCamera=canvas.renderMode==RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            ring=circle;
            tray=ChibiLighting.Node("Kurisu clothing props",canvas.transform,Vector2.zero,new Vector2(232,190));
            group=tray.gameObject.AddComponent<CanvasGroup>();
            plate=ChibiLighting.Plate(82,82,12);
            var bg=tray.gameObject.AddComponent<RawImage>();bg.texture=plate;bg.color=new Color32(38,35,45,249);
            tabRail=ChibiLighting.Node("Performance tabs",tray,Vector2.zero,new Vector2(100,33));
            var rail=tabRail.gameObject.AddComponent<RawImage>();rail.texture=plate;rail.color=new Color32(28,25,33,245);rail.raycastTarget=false;
            tabDivider=ChibiLighting.Node("Page divider",tray,Vector2.zero,Vector2.one);
            var divider=tabDivider.gameObject.AddComponent<Image>();divider.color=new Color32(177,145,158,55);divider.raycastTarget=false;
            back=ChibiLighting.Node("Back to ring",tray,Vector2.zero,new Vector2(34,34));
            var backSurface=back.gameObject.AddComponent<Image>();backSurface.color=Color.clear;
            var backButton=back.gameObject.AddComponent<Button>();backButton.targetGraphic=backSurface;
            backButton.onClick.AddListener(ReturnToRing);
            foreach(int sign in new[]{-1,1}){
                var line=ChibiLighting.Node("Chevron",back,new Vector2(0,sign*3.2f),new Vector2(11,2.5f));
                line.localRotation=Quaternion.Euler(0,0,sign*38);
                line.gameObject.AddComponent<Image>().raycastTarget=false;
            }
            for(int page=0;page<PageNames.Length;page++){
                int tab=page;
                var handle=ChibiLighting.Node(PageNames[tab],tray,new Vector2((tab-1.5f)*53,69),new Vector2(48,38));
                var surface=handle.gameObject.AddComponent<RawImage>();surface.texture=plate;tabSurfaces[tab]=surface;
                var button=handle.gameObject.AddComponent<Button>();button.targetGraphic=surface;
                button.onClick.AddListener(()=>ShowPage(tab));
                tabIcons[tab]=Icon(ChibiLighting.Node("Icon",handle,Vector2.zero,new Vector2(30,30)),PageIcons[tab]);
            }
            var labelFont=Resources.FindObjectsOfTypeAll<Font>().FirstOrDefault(f=>f &&
                ExpressionLabels.All(label=>label.All(ch=>f.HasCharacter(ch))));
            for(int i=0;i<Names.Length;i++){
                var tileCenter=new Vector2((i%2-.5f)*82,-16);
                if(IsOutfit(i) && maid.Length>0)
                    tileCenter=new Vector2((Array.IndexOf(OutfitItems,i)-1)*74,-16);
                int face=Array.IndexOf(ExpressionItems,i);
                if(face>=0)
                    tileCenter=new Vector2((face%PortraitColumns-1.5f)*71,PortraitTrayHeight*.5f-89-(face/PortraitColumns)*PortraitRowHeight);
                var size=face>=0?new Vector2(66,74):new Vector2(68,63);
                int pose=Array.IndexOf(ActionItems,i);
                if(pose>=0){
                    if(i==19){tileCenter=new Vector2(-76,-22);size=new Vector2(86,139);}
                    else{
                        int slot=pose<2 ? pose : pose-1;
                        tileCenter=new Vector2(9+(slot%2)*77,14.5f-(slot/2)*73);
                        size=new Vector2(70,66);
                    }
                }
                var tile=ChibiLighting.Node(Names[i],tray,tileCenter,size);
                cells[i]=tile.gameObject;
                var surface=tile.gameObject.AddComponent<RawImage>();surface.texture=plate;surface.color=TileColor(i);
                var action=tile.gameObject.AddComponent<KurisuClothingTile>();action.wardrobe=this;action.index=i;
                if(pose>=0){
                    int item=i;action.commandButton=true;
                    var button=tile.gameObject.AddComponent<Button>();button.targetGraphic=surface;
                    var colors=button.colors;colors.normalColor=new Color32(245,241,244,255);
                    colors.highlightedColor=Color.white;colors.pressedColor=new Color32(218,208,217,255);
                    colors.fadeDuration=.08f;button.colors=colors;
                    button.onClick.AddListener(()=>Pick(item,false,Vector2.zero));
                    Icon(ChibiLighting.Node("Icon",tile,Vector2.zero,size),item);
                }else if(face<0){
                    Icon(ChibiLighting.Node("Icon",tile,Vector2.zero,new Vector2(65,65)),i);
                }else{
                    var icon=ChibiLighting.Node("Icon",tile,new Vector2(0,labelFont?8:0),new Vector2(54,54));
                    Icon(icon,i);
                    if(labelFont){
                        var caption=ChibiLighting.Node("Caption",tile,new Vector2(0,-25),new Vector2(60,18)).gameObject.AddComponent<Text>();
                        caption.font=labelFont;caption.text=ExpressionLabels[face];caption.fontSize=13;
                        caption.color=new Color32(250,241,238,255);caption.alignment=TextAnchor.MiddleCenter;caption.raycastTarget=false;
                    }
                }
            }
            entry=new MenuEntry{menu=tray.gameObject,blockMovement=true,blockHandTracking=true,blockReaction=true};
            host.menuEntries.Add(entry);
        }
        group.alpha=1;
        openPages=pages;ShowPage(pages[0]);
        tray.gameObject.SetActive(true);
        circle.Close();
    }
    void Place(){
        var root=(RectTransform)canvas.transform;
        Vector2 center=RectTransformUtility.WorldToScreenPoint(uiCamera,ring.transform.position);
        var half=tray.sizeDelta*.5f+new Vector2(5,5);
        float scale=Mathf.Clamp(Screen.height/1080f,.85f,1.4f);
        scale=Mathf.Min(scale,Mathf.Min(Screen.width/(half.x*2),Screen.height/(half.y*2)));
        center.x=Mathf.Clamp(center.x,half.x*scale,Screen.width-half.x*scale);
        center.y=Mathf.Clamp(center.y,half.y*scale,Screen.height-half.y*scale);
        Vector2 a,b;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(root,center,uiCamera,out a);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(root,center+Vector2.right*100,uiCamera,out b);
        tray.localScale=Vector3.one*(Vector2.Distance(a,b)*scale/100f);tray.localPosition=a;
    }
    void ShowPage(int page){
        bool portraits=PageItems[page]==ExpressionItems;
        bool actions=PageItems[page]==ActionItems;
        bool performance=actions || portraits;
        tray.sizeDelta=portraits ? new Vector2(296,PortraitTrayHeight) : actions ? new Vector2(260,203) : new Vector2(page==1 ? 232 : 186,136);
        Place();
        float rowY=tray.sizeDelta.y*.5f-26;
        tray.GetComponent<RawImage>().color=performance ? new Color32(47,40,49,252) : new Color32(38,35,45,249);
        tabRail.gameObject.SetActive(performance);tabDivider.gameObject.SetActive(performance);
        tabRail.anchoredPosition=new Vector2(0,rowY);
        tabDivider.anchoredPosition=new Vector2(0,rowY-22);
        tabDivider.sizeDelta=new Vector2(tray.sizeDelta.x-30,1);
        back.anchoredPosition=new Vector2(22-tray.sizeDelta.x*.5f,rowY);
        for(int i=0;i<cells.Length;i++)cells[i].SetActive(Array.IndexOf(PageItems[page],i)>=0 && (i!=MaidDress || maid.Length>0));
        for(int i=0;i<PageNames.Length;i++){
            int slot=Array.IndexOf(openPages,i);
            tabSurfaces[i].gameObject.SetActive(slot>=0);
            if(slot<0)continue;
            tabSurfaces[i].rectTransform.anchoredPosition=new Vector2((slot-.5f)*(performance?48:54),rowY);
            tabSurfaces[i].rectTransform.sizeDelta=performance?new Vector2(46,29):new Vector2(48,38);
            if(performance){
                tabSurfaces[i].color=i==page ? new Color32(244,211,197,255) : Color.clear;
                tabIcons[i].color=i==page ? new Color32(70,45,53,255) : new Color32(220,209,218,255);
                tabIcons[i].rectTransform.sizeDelta=new Vector2(23,23);
            }else{
                tabSurfaces[i].color=i==page?new Color32(129,91,90,255):new Color32(62,60,70,255);
            }
        }
    }
    void ReturnToRing(){
        Close();if(ring && ring.isActiveAndEnabled)ring.Open();
    }
    internal void Pick(int index,bool drag,Vector2 p){
        if(!tray || !tray.gameObject.activeInHierarchy || index<0 || index>=Names.Length || !cells[index].activeInHierarchy)return;
        if(Reactions.TryGetValue(index,out var reaction)){
            if(!drag){StopProp();Close();if(owner.Reactions!=null)owner.Reactions.Play(reaction);}
            return;
        }
        selected=index;dragging=drag;armedFrame=Time.frameCount;
        // Keep the source active until Unity delivers EndDrag.
        group.alpha=0f;
        if(ghost)Destroy(ghost.gameObject);
        ghost=ChibiLighting.Node(IsOutfit(index)?"Held outfit":"Held prop",canvas.transform,Vector2.zero,new Vector2(46,46));
        ghost.localScale=tray.localScale;Icon(ghost,index);MoveGhost(p);
    }
    internal void MoveGhost(Vector2 p){
        if(!ghost)return;
        Vector2 local;
        if(RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)canvas.transform,p,uiCamera,out local))ghost.localPosition=local;
    }
    internal void Drop(Vector2 p){
        if(selected<0)return;
        if(owner && owner.Limbs!=null && owner.Limbs.HitsAvatar(p)){
            if(IsOutfit(selected)){Wear(selected,true);StopProp();}
            else equipment.Start(selected);
        }
        Close();
    }
    void Close(){
        selected=-1;dragging=false;closedFrame=Time.frameCount;
        if(ghost){ghost.gameObject.SetActive(false);Destroy(ghost.gameObject);ghost=null;}
        if(tray){group.alpha=1;tray.gameObject.SetActive(false);}
    }
    internal void UpdateHem(){
        if(!WearsKhaki || hem==null || hemFrame==Time.frameCount)return;
        hemFrame=Time.frameCount;hem.Step();
    }
    void LateUpdate(){
        UpdateHem();
        if(WearsMaid && MaidSkirt!=null)MaidSkirt.Step();
        if(equipment!=null){
            if(ActiveProp>=0 && (Input.GetKeyDown(KeyCode.Escape) || owner.Actor.GetBool("isDragging") || owner.Actor.GetBool("isDancing")))StopProp();
            else equipment.Step();
        }
        if(selected<0 && (!tray || !tray.gameObject.activeInHierarchy))return;
        HandleInput(Input.mousePosition,Input.GetMouseButtonDown(0),Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1));
    }
    internal void HandleInput(Vector2 pointer,bool leftDown,bool cancel){
        if(selected>=0){
            if(!tray || !tray.gameObject.activeInHierarchy || cancel){Close();return;}
            MoveGhost(pointer);
            if(!dragging && Time.frameCount>armedFrame && leftDown)Drop(pointer);
        }else if(tray && tray.gameObject.activeInHierarchy){
            if(cancel)ReturnToRing();
            else if(leftDown && !RectTransformUtility.RectangleContainsScreenPoint(tray,pointer,uiCamera))Close();
        }
    }
    void OnDisable(){Close();StopProp();if(hem!=null)hem.Reset();if(MaidSkirt!=null)MaidSkirt.Reset();}
    void ClearTray(){
        Close();
        if(host && entry!=null)host.menuEntries.Remove(entry);
        if(tray)Destroy(tray.gameObject);if(plate)Destroy(plate);
        entry=null;tray=null;
    }
    void OnDestroy(){ClearTray();if(icons)Destroy(icons);if(faces)Destroy(faces);if(gestures)Destroy(gestures);if(equipment!=null)equipment.Dispose();if(hem!=null)hem.Dispose();if(MaidSkirt!=null)MaidSkirt.Dispose();}
}

internal sealed class KurisuClothingTile : MonoBehaviour,IBeginDragHandler,IDragHandler,IEndDragHandler,IPointerClickHandler
{
    internal ChibiWardrobe wardrobe;
    internal int index;
    internal bool commandButton;
    public void OnBeginDrag(PointerEventData e){
        if(e.button!=PointerEventData.InputButton.Left)return;
        e.eligibleForClick=false;wardrobe.Pick(index,true,e.position);
    }
    public void OnDrag(PointerEventData e){if(e.button==PointerEventData.InputButton.Left)wardrobe.MoveGhost(e.position);}
    public void OnEndDrag(PointerEventData e){if(e.button==PointerEventData.InputButton.Left)wardrobe.Drop(e.position);}
    public void OnPointerClick(PointerEventData e){if(!commandButton && e.button==PointerEventData.InputButton.Left && !e.dragging)wardrobe.Pick(index,false,e.position);}
}
