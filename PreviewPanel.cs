using System;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;

public sealed class PreviewSnapshot {
    public string Unit, UnitKey, Subtype, Cost;
    public string[] Main, Gear;
    public int[] GearIds, GearStates;
    public float[] BirthColor;
    public int SubspeciesId;
    public float[] Attack, Damage, Avoid, Evade, Immune;
}

public sealed class PreviewPanel : MonoBehaviour
{
    public PreviewPanel(IntPtr ptr) : base(ptr) { }
    static PreviewSnapshot data;
    static string signature;
    static readonly System.Collections.Generic.Dictionary<string,PreviewSnapshot> snapshotCache=new System.Collections.Generic.Dictionary<string,PreviewSnapshot>();
    [HideFromIl2Cpp]
    internal static bool RestoreSnapshot(string key){
        if(!MenuProbe.InLifeTree || !snapshotCache.TryGetValue(key,out var cached))return false;
        signature=key;Publish(cached);
        return true;
    }
    internal static void RememberSnapshot(){
        if(!MenuProbe.InLifeTree || data==null || string.IsNullOrEmpty(signature))return;
        if(snapshotCache.Count>=64 && !snapshotCache.ContainsKey(signature))snapshotCache.Clear();
        snapshotCache[signature]=data;
    }
    internal static void ClearSnapshotCache(){snapshotCache.Clear();CreationPreviewPlugin.ClearNameCache();}

    static bool menuOpen;
    static PreviewPanel pendingReveal;
    float revealSince=-1f;
    // The native callback, rather than object allocation, commits the initial reveal.
    internal static void NativeFrameReady(){
        var target=pendingReveal;
        if(target==null || !AllowNativeRender || target.displayed!=data || target.root==null)return;
        pendingReveal=null;
        target.revealSince=-1f;
        target.RefreshStageDisplay(true);
        target.root.SetActive(true);
        target.visible=true;
        CreationPreviewPlugin.PanelLog("[PCP canvas] shown after native draw; active-to-draw ms="+((Time.realtimeSinceStartup-target.activeSince)*1000f).ToString("0.0",CultureInfo.InvariantCulture));
    }
    internal static bool IsolateLifeTree {get;private set;}
    internal static bool AllowNativeRender {get;private set;}
    bool manualOverride;
    bool autoOpen, inventoryOpen;
    float nextProbe, inactiveSince=-1f, activeSince=-1f, closeGuardUntil, outsideTreeSince=-1f;
    public static bool HasSignature(string value)=>data!=null && signature==value;
    public static void Begin(string value){signature=value;data=null;AllowNativeRender=false;ModelResourceProbe.InvalidateRender();}
    public static void Clear(){signature=null;data=null;AllowNativeRender=false;ModelResourceProbe.InvalidateRender();}
    [HideFromIl2Cpp]
    public static void Publish(PreviewSnapshot value){if(!ReferenceEquals(data,value)){AllowNativeRender=false;ModelResourceProbe.InvalidateRender();}data=value;}
    public static void Names(string unit,string subtype){if(data==null)return;if(!string.IsNullOrEmpty(unit))data.Unit=unit;data.Subtype=subtype;}
    public static void Gear(string[] gear){if(data!=null)data.Gear=gear;}
    GameObject root, stageRoot;
    Material stageMaterial;
    CommandBuffer stageCommands;
    CameraEvent stageEvent;
    RawImage stageMaterialSource, stageDisplay;
    Text stageUnavailableLabel;
    int stageMode=0; // 0: off, 1-3: camera command buffer pass comparison
    bool stageEnabled=true,stageFailed;
    bool stageQuadEnabled=false; // experimental camera-space background; F4 toggles
    bool stageApertureEnabled=true; // Restore decorative frame after the body-only comparison.
    Camera stageCamera;
    bool stageLayoutLogged;
    int stageCameraMask;
    RectTransform panel;
    Font font;
    PreviewSnapshot displayed;
    PreviewSnapshot bodyDeferredFor, gearDeferredFor;
    const double PreparationBudgetMs=8.0;
    int lastWidth,lastHeight;
    bool disabled, firstUpdate, visible, displayedHole;
    bool animationParked;
    bool builtRussian;
    PreviewSnapshot warmedSnapshot;
    bool hiddenBodyPrepared;
    bool hiddenGearPrepared;
    RawImage classIcon;
    Text unitLabel,costLabel;
    readonly Text[] mainLabels=new Text[6],damageLabels=new Text[7],attackLabels=new Text[5],avoidLabels=new Text[5];
    readonly System.Collections.Generic.List<Text> gearLabels=new System.Collections.Generic.List<Text>();
    float gearX,gearY,gearW,gearRow; int gearFont;
    string displayedIcon;
    float nextSlowUpdateLog;
    static string ClassIcon(PreviewSnapshot d)=>d.UnitKey=="unit002_01_01"?"Bow":d.UnitKey=="unit003_01_01"?"Axe":d.UnitKey=="unit004_01_01"?"Spear":d.UnitKey=="unit006_01_01"?"Horse":"Other";
    static void SetLabel(Text label,string value){if(label!=null && label.text!=value)label.text=value;}
    [HideFromIl2Cpp]
    void UpdateContent(PreviewSnapshot d){
        string icon=ClassIcon(d);
        if(classIcon!=null && displayedIcon!=icon){classIcon.texture=PreviewArt.Get(icon);displayedIcon=icon;}
        SetLabel(unitLabel,d.Unit+(string.IsNullOrEmpty(d.Subtype)?"":" · "+d.Subtype));
        SetLabel(costLabel,PreviewLanguage.Text("Стоимость: ","Cost: ")+d.Cost);
        for(int i=0;i<6;i++)SetLabel(mainLabels[i],MainValue(d,i));
        for(int i=0;i<7;i++)SetLabel(damageLabels[i],DamageDisplay(d,i));
        for(int i=0;i<5;i++)SetLabel(attackLabels[i],Percent(d.Attack[i]));
        for(int i=0;i<5;i++)SetLabel(avoidLabels[i],AvoidDisplay(d,i));
        int count=d.Gear?.Length??0;
        while(gearLabels.Count<count)gearLabels.Add(FitSingleLine(Label(gearX,gearY+gearLabels.Count*gearRow,gearW,gearRow,"",gearFont)));
        for(int i=0;i<gearLabels.Count;i++){
            bool used=i<count;
            if(used)SetLabel(gearLabels[i],d.Gear[i]);
            if(gearLabels[i].enabled!=used)gearLabels[i].enabled=used;
        }
        CreationPreviewPlugin.PanelLog("[PCP canvas] content updated in place");
    }
    Color ink=new Color(.20f,.12f,.055f,1f),paper=new Color(1f,.925f,.76f,1f),orange=new Color(1f,.85f,.36f,1f);
    static readonly string[] mainNamesRu={"Здоровье","Урон","Скорость движения","Интервал атаки","Сила отбрасывания","Стойкость"};
    static readonly string[] mainNamesEn={"Health","Damage","Move speed","Attack interval","Knockback power","Stagger resistance"};
    static readonly string[] effectsRu={"Критический удар","Отбрасывание","Оглушение","Поджог","Сон"};
    static readonly string[] effectsEn={"Critical hit","Knockback","Stagger","Ignite","Sleep"};
    static readonly string[] damageNamesRu={"Ближний бой","Пики","Мет. копья","Стрелы","Камни","Пушки","Огонь"};
    static readonly string[] damageNamesEn={"Melee","Pikes","Javelins","Arrows","Rocks","Cannons","Fire"};
    [HideFromIl2Cpp]
    string MainValue(PreviewSnapshot d,int i)=>i==3&&!string.IsNullOrEmpty(d.Main[i])?d.Main[i]+PreviewLanguage.Text(" с"," s"):d.Main[i];
    readonly System.Collections.Generic.Dictionary<KeyCode,float> lastKeyPress = new System.Collections.Generic.Dictionary<KeyCode,float>();
    bool Pressed(KeyCode key){
        if(!Input.GetKeyDown(key))return false;
        float now=Time.realtimeSinceStartup;
        if(lastKeyPress.TryGetValue(key,out float last) && now-last<.25f)return false;
        lastKeyPress[key]=now;return true;
    }
    static readonly string[] WarmArtworkNames={"Stage","StageAperture","Header","HeaderEn","CornerTL","CornerTR","CornerBL","CornerBR","Footer","Divider","Squad","Bow","RibbonMain","RibbonAttack","RibbonDamage","RibbonAvoid","RibbonGear","Spear","Axe","Horse","Other","RoundCorner"};
    int warmArtworkIndex;
    bool warmArtworkFailed;
    bool WarmArtworkStep(){
        if(warmArtworkFailed || warmArtworkIndex>=WarmArtworkNames.Length)return false;
        long batchStart=Stopwatch.GetTimestamp();
        int count=0;
        do {
            string name=WarmArtworkNames[warmArtworkIndex++];
            long start=Stopwatch.GetTimestamp();
            try{PreviewArt.Get(name);}
            catch(Exception e){warmArtworkFailed=true;CreationPreviewPlugin.PanelLog("[PCP perf] art prewarm stopped: "+e.Message);return false;}
            CreationPreviewPlugin.PanelLog("[PCP perf] art prewarm "+name+" ms="+((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture));
            count++;
        } while(warmArtworkIndex<WarmArtworkNames.Length && count<6 && (Stopwatch.GetTimestamp()-batchStart)*1000.0/Stopwatch.Frequency<4.0);
        return true;
    }
    void Update(){
        long started=Stopwatch.GetTimestamp(), probeDone=started, bodyDone=started, gearDone=started, modelDone=started;
        bool profiledActive=false;
        OrganizationProbe.Poll();
        if(disabled){AllowNativeRender=false;if(!Pressed(KeyCode.F8))return;disabled=false;menuOpen=false;CreationPreviewPlugin.PanelLog("[PCP canvas] retry requested");}
        try {
            if(Pressed(KeyCode.F8)){
                manualOverride=true;menuOpen=!visible;
                CreationPreviewPlugin.PanelLog("[PCP canvas] F8 requested="+menuOpen+"; snapshot="+(data!=null));
            }
            bool closing=Input.GetKeyDown(KeyCode.Escape)||Input.GetKeyDown(KeyCode.Backspace);
            if(closing){menuOpen=false;manualOverride=false;autoOpen=false;nextProbe=0f;closeGuardUntil=Time.realtimeSinceStartup+.20f;}
            if(Time.realtimeSinceStartup>=nextProbe){
                nextProbe=Time.realtimeSinceStartup+(MenuProbe.InLifeTree ? 0f : .05f);
                MenuProbe.Read(out autoOpen,out inventoryOpen);
            }
            if(!MenuProbe.InLifeTree || (!autoOpen && !inventoryOpen && !manualOverride)){manualOverride=false;menuOpen=false;}
            float now=Time.realtimeSinceStartup;
            if(MenuProbe.InLifeTree)outsideTreeSince=-1f;
            else {if(outsideTreeSince<0f)outsideTreeSince=now;warmedSnapshot=null;hiddenBodyPrepared=false;hiddenGearPrepared=false;}
            bool hardClose=closing || now<closeGuardUntil || inventoryOpen || !MenuProbe.InLifeTree || (manualOverride && !menuOpen);
            bool active=!hardClose && (manualOverride?menuOpen:autoOpen) && data!=null;
            if(active){inactiveSince=-1f;if(activeSince<0)activeSince=now;}
            else {activeSince=-1f;if(inactiveSince<0)inactiveSince=now;}
            // Retain the last complete panel during brief focus/snapshot gaps.
            if(!active && visible && !hardClose && autoOpen && data==null && now-inactiveSince<.15f){AllowNativeRender=false;RefreshStageDisplay(false);return;}
            if(!firstUpdate){firstUpdate=true;CreationPreviewPlugin.PanelLog("[PCP canvas] Update running");}
            if(!active){pendingReveal=null;revealSince=-1f;AllowNativeRender=false;IsolateLifeTree=false;HideStage();if(!animationParked && outsideTreeSince>=0f && now-outsideTreeSince>=.75f){ModelResourceProbe.StopAnimation();ClearSnapshotCache();bodyDeferredFor=null;gearDeferredFor=null;animationParked=true;}if(root!=null&&visible){root.SetActive(false);visible=false;CreationPreviewPlugin.PanelLog("[PCP canvas] hidden");}if(MenuProbe.CanPrewarm && root!=null){ModelResourceProbe.WarmRenderMetadata();if(!closing && now>=closeGuardUntil && (Stopwatch.GetTimestamp()-started)*1000.0/Stopwatch.Frequency<4.0)WarmHiddenModel();}if(MenuProbe.CanPrewarm && root==null){
                // Warm artwork while scrolling through camp, before entering LifeTree.
                if(!WarmArtworkStep() && !closing && now>=closeGuardUntil && !inventoryOpen &&
                   (Stopwatch.GetTimestamp()-started)*1000.0/Stopwatch.Frequency<PreparationBudgetMs){
                    BuildHiddenPanel();
                }
            }return;}
            // Decode artwork on the Unity main thread in small time-budgeted batches.
            if(root==null && WarmArtworkStep()){AllowNativeRender=false;return;}
            if(root==null){
                AllowNativeRender=false;
                BuildHiddenPanel();
                return;
            }
            probeDone=Stopwatch.GetTimestamp();profiledActive=true;
            animationParked=false;
            // Keep the camp tree visible during cold preparation. Arm isolation only
            // when the complete preview is ready for its native draw.
            IsolateLifeTree=visible && stageEnabled;
            ModelResourceProbe.CheckPending();
            ModelResourceProbe.EnsureUnit(data.UnitKey);
            if(Pressed(KeyCode.F9)){ModelResourceProbe.StopAnimation();ModelResourceProbe.EnsureUnit(data.UnitKey);}
            if(Pressed(KeyCode.F2)) ModelResourceProbe.ToggleKibaBodyOnly();
            if(Pressed(KeyCode.F3)){stageApertureEnabled=!stageApertureEnabled;if(root!=null){root.SetActive(false);UnityEngine.Object.Destroy(root);root=null;}CreationPreviewPlugin.PanelLog("[PCP stage] UI aperture enabled="+stageApertureEnabled);}
            if(Pressed(KeyCode.F4)) ModelResourceProbe.CycleNativeStage();
            if(Pressed(KeyCode.F5)) ModelResourceProbe.ToggleKibaDraw();
            if(Pressed(KeyCode.F6)) ModelResourceProbe.ToggleKibaMotion();
            if(Pressed(KeyCode.F7)) CreationPreviewPlugin.CycleFacilityScope();
            if(Pressed(KeyCode.F10)) ModelResourceProbe.SwitchPosition();
            if(Pressed(KeyCode.F11)){stageEnabled=!stageEnabled;if(root!=null){root.SetActive(false);UnityEngine.Object.Destroy(root);root=null;}CreationPreviewPlugin.PanelLog("[PCP stage] stage aperture enabled="+stageEnabled);}
            bodyDone=Stopwatch.GetTimestamp();
            // Expensive cold loads must not accumulate with gear and UI work in one frame.
            if(displayed!=data && !ReferenceEquals(bodyDeferredFor,data) &&
               (bodyDone-started)*1000.0/Stopwatch.Frequency>=PreparationBudgetMs){
                bodyDeferredFor=data;
                CreationPreviewPlugin.PanelLog("[PCP perf] split body ms="+((bodyDone-started)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture));
                AllowNativeRender=false;
                ModelResourceProbe.InvalidateRender();
                if(visible)RefreshStageDisplay(false);
                CreationPreviewPlugin.PanelLog("[PCP perf] preparation split: body");
                return;
            }
            ModelResourceProbe.SetAppearance(data.SubspeciesId,data.BirthColor);
            if(!ModelResourceProbe.EnsureGear(data.GearIds,data.GearStates)){
                AllowNativeRender=false;
                ModelResourceProbe.InvalidateRender();
                if(visible)RefreshStageDisplay(false);
                return;
            }
            gearDone=Stopwatch.GetTimestamp();
            ModelResourceProbe.TickAnimation();
            modelDone=Stopwatch.GetTimestamp();
            if(displayed!=data && !ReferenceEquals(gearDeferredFor,data) &&
               (modelDone-started)*1000.0/Stopwatch.Frequency>=16.0){
                gearDeferredFor=data;
                CreationPreviewPlugin.PanelLog("[PCP perf] split gear ms="+((modelDone-started)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture));
                AllowNativeRender=false;
                ModelResourceProbe.InvalidateRender();
                if(visible)RefreshStageDisplay(false);
                CreationPreviewPlugin.PanelLog("[PCP perf] preparation split: gear/animation");
                return;
            }

            bool hole=ModelResourceProbe.HasRecentRender;
            if(root==null || lastWidth!=Screen.width || lastHeight!=Screen.height || builtRussian!=PreviewLanguage.Russian){
                AllowNativeRender=false;ModelResourceProbe.InvalidateRender();hole=false;
                var previous=root;
                HideStage();root=null;
                long buildStarted=Stopwatch.GetTimestamp();
                 Build();root.SetActive(false);
                 CreationPreviewPlugin.PanelLog("[PCP perf] UI build ms="+((Stopwatch.GetTimestamp()-buildStarted)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture));
                if(previous!=null){previous.SetActive(false);UnityEngine.Object.Destroy(previous);}
                visible=false;displayed=data;lastWidth=Screen.width;lastHeight=Screen.height;
            }
            if(displayed!=data){
                AllowNativeRender=false;ModelResourceProbe.InvalidateRender();hole=false;
                UpdateContent(data);displayed=data;
            }
            // Body and gear are now prepared. Open the aperture before the native
            // draw in this frame, not one frame after its first successful draw.
            // Keep the opaque fallback if the model is unavailable or rendering failed.
            bool readyToDraw=ModelResourceProbe.Rendering;
            RefreshStageDisplay(hole || readyToDraw);
            if(!visible){
                if(revealSince<0f)revealSince=now;
                if(readyToDraw && now-revealSince<.30f){
                    pendingReveal=this;
                    IsolateLifeTree=stageEnabled;
                    AllowNativeRender=displayed==data;
                    return;
                }
                // Failed or missing native callback: retain the original UI fallback.
                pendingReveal=null;revealSince=-1f;
                RefreshStageDisplay(ModelResourceProbe.HasRecentRender);
                root.SetActive(true);visible=true;
                CreationPreviewPlugin.PanelLog("[PCP canvas] shown via fallback; model ready="+readyToDraw);
            }
            if(stageRoot!=null)HideStage();
            IsolateLifeTree=visible && stageEnabled;
            AllowNativeRender=visible && root!=null && root.activeInHierarchy && displayed==data;
        }catch(Exception e){pendingReveal=null;revealSince=-1f;AllowNativeRender=false;IsolateLifeTree=false;HideStage();ModelResourceProbe.StopAnimation();disabled=true;visible=false;if(root!=null){root.SetActive(false);UnityEngine.Object.Destroy(root);root=null;}CreationPreviewPlugin.PanelLog("[PCP canvas error] "+e);}
        finally{double elapsed=(Stopwatch.GetTimestamp()-started)*1000.0/Stopwatch.Frequency;float time=Time.realtimeSinceStartup;if(elapsed>=16 && time>=nextSlowUpdateLog){nextSlowUpdateLog=time+.5f;CreationPreviewPlugin.PanelLog("[PCP perf] panel update ms="+elapsed.ToString("0.0",CultureInfo.InvariantCulture)+(profiledActive && modelDone>=gearDone && gearDone>=bodyDone && bodyDone>=probeDone?"; probe="+((probeDone-started)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture)+"; model="+((modelDone-probeDone)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture)+"; body="+((bodyDone-probeDone)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture)+"; appearance/gear="+((gearDone-bodyDone)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture)+"; animation="+((modelDone-gearDone)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture)+"; ui="+(elapsed-(modelDone-started)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture):"; inactive/early return"));}}
    }
    void WarmHiddenModel(){
        if(!MenuProbe.InLifeTree || inventoryOpen || autoOpen || manualOverride || root==null || data==null)return;
        if(hiddenGearPrepared)return;
        if(warmedSnapshot!=data){warmedSnapshot=data;hiddenBodyPrepared=false;}
        var snapshot=warmedSnapshot;
        long start=Stopwatch.GetTimestamp();
        if(!hiddenBodyPrepared){
            ModelResourceProbe.EnsureUnit(snapshot.UnitKey);
            if(!ModelResourceProbe.Rendering)return;
            hiddenBodyPrepared=true;animationParked=false;
            CreationPreviewPlugin.PanelLog("[PCP perf] hidden body prepared; unit="+snapshot.UnitKey+"; ms="+((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture));
            return;
        }
        ModelResourceProbe.SetAppearance(snapshot.SubspeciesId,snapshot.BirthColor);
        if(!ModelResourceProbe.EnsureGear(snapshot.GearIds,snapshot.GearStates))return;
        hiddenGearPrepared=true;
        CreationPreviewPlugin.PanelLog("[PCP perf] hidden gear prepared; unit="+snapshot.UnitKey+"; ms="+((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture));
    }
    void OnDestroy(){if(pendingReveal==this)pendingReveal=null;bodyDeferredFor=null;gearDeferredFor=null;ClearSnapshotCache();AllowNativeRender=false;IsolateLifeTree=false;HideStage();ModelResourceProbe.StopAnimation();if(root!=null)UnityEngine.Object.Destroy(root);}
    GameObject Node(string name,Transform parent){
        var go=new GameObject(name,new Il2CppSystem.Type[]{Il2CppType.Of<RectTransform>()});
        if(parent!=null)go.transform.SetParent(parent,false);
        return go;
    }
    RectTransform Place(GameObject go,float x,float y,float w,float h){
        var rt=go.GetComponent<RectTransform>();
        rt.anchorMin=new Vector2(0,1);rt.anchorMax=new Vector2(0,1);rt.pivot=new Vector2(0,1);
        rt.anchoredPosition=new Vector2(x,-y);rt.sizeDelta=new Vector2(w,h);return rt;
    }
    void Fill(string name,float x,float y,float w,float h,Color c){
        var go=Node(name,panel);Place(go,x,y,w,h);var image=go.AddComponent<Image>();image.color=c;image.raycastTarget=false;
    }
    RawImage Art(string name,Transform parent,float x,float y,float w,float h){
        var tex=PreviewArt.Get(name);if(tex==null)return null;
        var go=Node("PCP Art "+name,parent);Place(go,x,y,w,h);
        var image=go.AddComponent<RawImage>();image.texture=tex;image.raycastTarget=false;stageMaterialSource=image;return image;
    }
    void RefreshStageDisplay(bool hole){
        if(stageDisplay==null)return;
        bool showTexture=!hole || (stageEnabled && stageApertureEnabled);
        var tex=PreviewArt.Get(hole?"StageAperture":"Stage");
        if(stageDisplay.texture!=tex)stageDisplay.texture=tex;
        if(stageDisplay.enabled!=showTexture)stageDisplay.enabled=showTexture;
        bool unavailable=!hole && !ModelResourceProbe.Rendering;
        if(stageUnavailableLabel!=null && stageUnavailableLabel.enabled!=unavailable)stageUnavailableLabel.enabled=unavailable;
        if(displayedHole!=hole)CreationPreviewPlugin.PanelLog("[PCP canvas] stage texture swapped; aperture="+hole);
        displayedHole=hole;
    }
    void HideStage(){
        if(stageCommands!=null){
            try{if(stageCamera!=null)stageCamera.RemoveCommandBuffer(stageEvent,stageCommands);}
            finally{stageCommands.Release();stageCommands=null;}
        }
        if(stageRoot!=null){stageRoot.SetActive(false);UnityEngine.Object.Destroy(stageRoot);}
        if(stageMaterial!=null)UnityEngine.Object.Destroy(stageMaterial);
        stageRoot=null;stageMaterial=null;stageCamera=null;stageLayoutLogged=false;
    }
    void RefreshStage(){
        if(!stageEnabled||!stageQuadEnabled||stageFailed||!ModelResourceProbe.Rendering){if(stageRoot!=null)HideStage();return;}
        try{
            var cam=ModelResourceProbe.PreviewCamera;
            float depth=ModelResourceProbe.PreviewDepth;
            if(cam==null||depth<=cam.nearClipPlane||float.IsNaN(depth)||float.IsInfinity(depth))return;
            float plane=Math.Min(cam.farClipPlane-.05f,depth+12f);
            if(plane<=cam.nearClipPlane||plane>=cam.farClipPlane)return;
            if(stageRoot==null||stageCamera!=cam||stageCameraMask!=cam.cullingMask){
                HideStage();
                var tex=PreviewArt.Get("Stage");if(tex==null)return;
                int mask=cam.cullingMask;
                int layer=cam.gameObject.layer;
                if((mask & (1<<layer))==0){
                    layer=-1;
                    for(int i=0;i<32;i++)if((mask & (1<<i))!=0){layer=i;break;}
                }
                if(layer<0){CreationPreviewPlugin.PanelLog("[PCP stage] camera has no visible layers");stageFailed=true;return;}
                stageCameraMask=mask;
                // A regular mesh uses the camera geometry pass, not CanvasRenderer.
                stageRoot=GameObject.CreatePrimitive(PrimitiveType.Quad);
                stageRoot.name="PCP Stage Mesh";
                stageRoot.layer=layer;
                stageRoot.SetActive(false);
                var renderer=stageRoot.GetComponent<MeshRenderer>();
                // No physics reference required: disable the primitive collider by removing it via reflection.
                var collider=stageRoot.GetComponent("MeshCollider");
                if(collider!=null)UnityEngine.Object.Destroy(collider);
                string shaderName="Sprites/Default";
                var shader=Shader.Find(shaderName);
                if(shader==null||!shader.isSupported)throw new InvalidOperationException("Mesh shader unavailable: "+shaderName);
                stageMaterial=new Material(shader);
                stageMaterial.mainTexture=tex;
                if(stageMaterial.HasProperty("_Color"))stageMaterial.SetColor("_Color",Color.white);
                stageMaterial.renderQueue=2000;
                renderer.sharedMaterial=stageMaterial;
                renderer.enabled=false; // only the explicit camera pass draws this mesh
                stageCamera=cam;
                stageEvent=stageMode==1?CameraEvent.BeforeForwardAlpha:stageMode==2?CameraEvent.AfterForwardAlpha:CameraEvent.AfterEverything;
                stageCommands=new CommandBuffer();
                stageCommands.name="PCP Stage "+stageEvent;
                cam.AddCommandBuffer(stageEvent,stageCommands);
                stageRoot.SetActive(true);
                CreationPreviewPlugin.PanelLog("[PCP stage] mesh created; shader="+shader.name+"; queue="+stageMaterial.renderQueue+"; plane="+plane);
            }
            float sc=PreviewLayout.Scale;
            float left=PreviewLayout.X+16*sc;
            float top=Screen.height-PreviewLayout.Y-PreviewLayout.StageTop;
            float width=PreviewLayout.Width-32*sc;
            float height=PreviewLayout.StageHeight;
            if(width<=0 || height<=0)return;
            float bottom=top-height;
            var bl=cam.ScreenToWorldPoint(new Vector3(left,bottom,plane));
            var br=cam.ScreenToWorldPoint(new Vector3(left+width,bottom,plane));
            var tl=cam.ScreenToWorldPoint(new Vector3(left,top,plane));
            var dx=br-bl;var dy=tl-bl;
            float sx=Vector3.Dot(dx,cam.transform.right)/width;
            float sy=Vector3.Dot(dy,cam.transform.up)/height;
            if(float.IsNaN(sx)||float.IsNaN(sy)||float.IsInfinity(sx)||float.IsInfinity(sy)||Math.Abs(sx)<1e-8f||Math.Abs(sy)<1e-8f)return;
            var parent=stageRoot.transform;
            parent.position=bl+(dx+dy)*.5f;
            bool reverseFacing=true;
            parent.rotation=reverseFacing?cam.transform.rotation*Quaternion.Euler(0f,180f,0f):cam.transform.rotation;
            parent.localScale=new Vector3(Math.Abs(sx)*width,Math.Abs(sy)*height,1f);
            bool flipU=(sx<0)^reverseFacing;
            stageMaterial.mainTextureScale=new Vector2(flipU?-1f:1f,sy<0?-1f:1f);
            stageMaterial.mainTextureOffset=new Vector2(flipU?1f:0f,sy<0?1f:0f);
            var mesh=stageRoot.GetComponent<MeshFilter>().sharedMesh;
            if(mesh==null||stageCommands==null)throw new InvalidOperationException("Stage command mesh unavailable");
            stageCommands.Clear();
            // Draw in clip space independently of the mirrored game projection.
            // Restore the camera matrices before returning to the game's render pass.
            float screenW=Screen.width,screenH=Screen.height;
            var clipCenter=new Vector3(2f*(left+width*.5f)/screenW-1f,2f*(bottom+height*.5f)/screenH-1f,.1f);
            var clipScale=new Vector3(2f*width/screenW,2f*height/screenH,1f);
            stageMaterial.mainTextureScale=Vector2.one;
            stageMaterial.mainTextureOffset=Vector2.zero;
            stageCommands.SetViewProjectionMatrices(Matrix4x4.identity,Matrix4x4.identity);
            stageCommands.DrawMesh(mesh,Matrix4x4.TRS(clipCenter,Quaternion.identity,clipScale),stageMaterial,0,0);
            stageCommands.SetViewProjectionMatrices(cam.worldToCameraMatrix,cam.projectionMatrix);
            if(!stageLayoutLogged){
                CreationPreviewPlugin.PanelLog("[PCP stage] clip-space command submitted; event="+stageEvent+"; mesh="+mesh.name+"; pass=0");
                stageLayoutLogged=true;
                try{
                    foreach(var c in Camera.allCameras){
                        if(c==null)continue;
                        CreationPreviewPlugin.PanelLog("[PCP stage camera] name="+c.name+"; depth="+c.depth+"; mask="+c.cullingMask+"; layer="+stageRoot.layer+"; visibleLayer="+((c.cullingMask & (1<<stageRoot.layer))!=0)+"; target="+(c.targetTexture!=null?(c.targetTexture.width+"x"+c.targetTexture.height):"screen")+"; clear="+c.clearFlags+"; pixelRect="+c.pixelRect);
                    }
                }catch(Exception e){CreationPreviewPlugin.PanelLog("[PCP stage camera] diagnostic unavailable: "+e.GetBaseException().Message);}
                CreationPreviewPlugin.PanelLog("[PCP stage] world layout: screen="+left+","+bottom+","+width+","+height+"; projectionScale="+sx+","+sy+"; actualScale="+parent.localScale+"; mode="+stageMode+"; world="+parent.position+"; plane="+plane+"; projected="+cam.WorldToScreenPoint(parent.position));
            }
        }catch(Exception e){stageFailed=true;HideStage();CreationPreviewPlugin.PanelLog("[PCP stage] camera command buffer disabled: "+e.GetBaseException());}
    }
    void Rounded(string name,float x,float y,float w,float h,float r,Color c){
        // Always reserve the native stage aperture, including when the UI is prebuilt before the model.
        if(name=="Border" || name=="Paper"){
            float scale=PreviewLayout.Scale;
            float top=PreviewLayout.StageTop,bottom=top+PreviewLayout.StageHeight,left=16*scale,right=PreviewLayout.Width-left;
            Fill(name,x,y+r,w,top-y-r,c);
            Fill(name,x,bottom,w,y+h-r-bottom,c);
            Fill(name,x,top,left-x,bottom-top,c);
            Fill(name,right,top,x+w-right,bottom-top,c);
        }else Fill(name,x,y+r,w,h-2*r,c);
        Fill(name,x+r,y,w-2*r,r,c);
        Fill(name,x+r,y+h-r,w-2*r,r,c);
        var tex=PreviewArt.Get("RoundCorner");
        for(int i=0;i<4;i++){
            bool right=(i&1)!=0,bottom=(i&2)!=0;
            var go=Node(name+" smooth corner",panel);
            Place(go,right?x+w-r:x,bottom?y+h-r:y,r,r);
            var image=go.AddComponent<RawImage>();image.texture=tex;image.color=c;image.raycastTarget=false;
            image.uvRect=new Rect(right?1f:0f,bottom?0f:1f,right?-1f:1f,bottom?1f:-1f);
        }
    }
    void Ribbon(string icon,string title,float x,float y,float w,float h,float scale){
        Art("Ribbon"+icon,panel,x,y,w,h);
        FitSingleLine(Label(x+49*scale,y,w-57*scale,h,title,(int)(19*scale),true));
    }
    Text Label(float x,float y,float w,float h,string value,int size,bool bold=false){
        var go=Node("PCP Label",panel);Place(go,x,y,w,h);var label=go.AddComponent<Text>();
        label.font=font;label.fontSize=Math.Max(9,size);label.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
        label.verticalOverflow=VerticalWrapMode.Overflow;label.alignment=TextAnchor.MiddleLeft;label.color=ink;label.raycastTarget=false;label.text=value??"";return label;
    }
    Text StatRow(float x,float y,float w,float h,string name,string value,int size,float valueFraction=.38f){
        float valueWidth=w*valueFraction;
        FitSingleLine(Label(x,y,w-valueWidth-4,h,name,size));
        var number=FitSingleLine(Label(x+w-valueWidth,y,valueWidth-4,h,value,size));
        number.alignment=TextAnchor.MiddleRight;
        return number;
    }
    Text FitSingleLine(Text label){
        label.resizeTextForBestFit=true;
        label.resizeTextMinSize=Math.Max(9,(int)(label.fontSize*.72f));
        label.resizeTextMaxSize=label.fontSize;
        label.horizontalOverflow=HorizontalWrapMode.Wrap;
        label.verticalOverflow=VerticalWrapMode.Truncate;
        return label;
    }
    [HideFromIl2Cpp]
    string DamageDisplay(PreviewSnapshot d,int i) {
        // All seven entries share EnumSufferDamageRatio. Extra slots use the same
        // inferred armor convention; their actual combat behavior is not verified.
        string value=GamePercent(1f-d.Damage[i]);
        return value+(d.Evade[i]>0 && d.Evade[i]<=1?PreviewLanguage.Text(" / укл. "," / evade ")+Percent(d.Evade[i]):"");
    }
    // The formation screen shows the avoidance ratio independently of invalid flags.
    [HideFromIl2Cpp]
    string AvoidDisplay(PreviewSnapshot d,int i) {
        return Percent(d.Avoid[i])+(d.Immune[0]>0||d.Immune[i+2]>0?PreviewLanguage.Text(" (иммун.)"," (immune)"):"");
    }
    string GamePercent(float x)=>Math.Round(x*100f,MidpointRounding.AwayFromZero).ToString("0",CultureInfo.InvariantCulture)+"%";
    string Percent(float x)=>(x*100f).ToString("0.#",CultureInfo.InvariantCulture)+"%";
    Font ResolveFont(){
        foreach(string name in new[]{"LegacyRuntime.ttf","Arial.ttf"}){
            try {
                var f=Resources.GetBuiltinResource<Font>(name);
                if(f!=null){CreationPreviewPlugin.PanelLog("[PCP font] builtin "+name);return f;}
            }catch(Exception e){CreationPreviewPlugin.PanelLog("[PCP font] builtin "+name+": "+e.Message);}
        }
        try {
            var fonts=Resources.FindObjectsOfTypeAll<Font>();
            if(fonts!=null){
                Font fallback=null;
                foreach(var f in fonts){
                    if(f==null)continue;
                    CreationPreviewPlugin.PanelLog("[PCP font] loaded "+f.name);
                    if(fallback==null)fallback=f;
                    try{if(f.HasCharacter('Ж') && f.HasCharacter('Я') && f.HasCharacter('0'))return f;}catch(Exception){ }
                }
                if(fallback!=null)return fallback;
            }
        }catch(Exception e){CreationPreviewPlugin.PanelLog("[PCP font] enumeration: "+e.Message);}
        return null;
    }
    void BuildHiddenPanel(){
        long start=Stopwatch.GetTimestamp();
        AllowNativeRender=false;
        Build();
        root.SetActive(false);
        visible=false;
        displayed=null; // Do not mark model preparation complete just because UI exists.
        lastWidth=Screen.width;lastHeight=Screen.height;
        RefreshStageDisplay(false);
        CreationPreviewPlugin.PanelLog("[PCP perf] UI hidden prebuild ms="+((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency).ToString("0.0",CultureInfo.InvariantCulture));
    }
    void Build(){
        builtRussian=PreviewLanguage.Russian;
        var mainNames=builtRussian?mainNamesRu:mainNamesEn;
        var effects=builtRussian?effectsRu:effectsEn;
        var damageNames=builtRussian?damageNamesRu:damageNamesEn;
        var d=data ?? new PreviewSnapshot {
            Unit="", UnitKey="", Subtype="", Cost="", Main=new string[]{"","","","","",""}, Gear=new string[]{"","",""},
            Damage=new float[7], Evade=new float[7], Attack=new float[5], Avoid=new float[5], Immune=new float[7]
        };
        gearLabels.Clear();
        CreationPreviewPlugin.PanelLog("[PCP canvas] create root");
        root=Node("PCP Creation Preview",transform);root.SetActive(false);
        var canvas=root.AddComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=100;
        CreationPreviewPlugin.PanelLog("[PCP canvas] root created");
        if(font==null)font=ResolveFont();
        if(font==null)throw new InvalidOperationException("No usable Unity Font found");
        CreationPreviewPlugin.PanelLog("[PCP canvas] font selected: "+font.name);
        float scale=PreviewLayout.Scale;if(scale<=0)throw new InvalidOperationException("invalid screen size");
        float w=PreviewLayout.Width,h=PreviewLayout.Height;
        var p=Node("PCP Panel",root.transform);panel=Place(p,PreviewLayout.X,PreviewLayout.Y,w,h);
        float pad=25*scale,row=20*scale,col=(w-3*pad)/2,b=pad+col+pad;int normal=(int)(19*scale),small=(int)(18*scale);
        // Header, corners and stage art follow the user-approved mockup.
        paper=new Color(1f,.925f,.77f,1f);
        Rounded("Border",0,53*scale,w,h-53*scale,30*scale,ink);
        Rounded("Paper",4*scale,57*scale,w-8*scale,h-61*scale,25*scale,paper);
        Art("CornerTL",panel,9*scale,65*scale,45*scale,48*scale);
        Art("CornerTR",panel,w-54*scale,65*scale,45*scale,48*scale);
        Art("CornerBL",panel,9*scale,h-62*scale,52*scale,49*scale);
        Art("CornerBR",panel,w-61*scale,h-62*scale,52*scale,49*scale);
        Art(PreviewLanguage.Text("Header","HeaderEn"),panel,12*scale,0,w-24*scale,96*scale);
        displayedIcon=ClassIcon(d);
        classIcon=Art(displayedIcon,panel,58*scale,91*scale,53*scale,53*scale);
        Art("Squad",panel,w-161*scale,91*scale,126*scale,55*scale);
        unitLabel=FitSingleLine(Label(125*scale,92*scale,w-292*scale,29*scale,d.Unit+(string.IsNullOrEmpty(d.Subtype)?"":" · "+d.Subtype),(int)(24*scale),true));
        costLabel=Label(125*scale,121*scale,w-292*scale,23*scale,PreviewLanguage.Text("Стоимость: ","Cost: ")+d.Cost,normal);
        var stageGo=Node("PCP Art StageDisplay",panel);
        Place(stageGo,16*scale,PreviewLayout.StageTop,w-32*scale,PreviewLayout.StageHeight);
        stageDisplay=stageGo.AddComponent<RawImage>();stageDisplay.raycastTarget=false;
        stageUnavailableLabel=Label(2*pad,PreviewLayout.StageTop+20*scale,w-4*pad,row,PreviewLanguage.Text("Модель недоступна · F9 — повторить","Model unavailable · F9 to retry"),small);
        RefreshStageDisplay(ModelResourceProbe.HasRecentRender);
        float a=PreviewLayout.StageTop+PreviewLayout.StageHeight;
        Art("Divider",panel,pad,a+3*scale,w-2*pad,21*scale);
        a+=28*scale;
        float ribbonH=27*scale;
        Fill("Column rule",w/2-.6f*scale,a+14*scale,1.2f*scale,h-a-67*scale,new Color(.72f,.55f,.34f,.65f));
        float left=a,right=a;
        Ribbon("Main",PreviewLanguage.Text("Характеристики","Stats"),pad,left,col,ribbonH,scale);left+=ribbonH+3*scale;
        for(int i=0;i<6;i++)mainLabels[i]=StatRow(pad+9*scale,left+i*row,col-9*scale,row,mainNames[i],MainValue(d,i),normal);
        left+=6*row+8*scale;
        Ribbon("Damage",PreviewLanguage.Text("Броня / уклонение","Armor / evasion"),pad,left,col,ribbonH,scale);left+=ribbonH+3*scale;
        for(int i=0;i<7;i++)damageLabels[i]=StatRow(pad+9*scale,left+i*row,col-9*scale,row,damageNames[i],DamageDisplay(d,i),small,.55f);
        Ribbon("Attack",PreviewLanguage.Text("Боевые эффекты","Attack effects"),b,right,col,ribbonH,scale);right+=ribbonH+3*scale;
        for(int i=0;i<5;i++)attackLabels[i]=StatRow(b+9*scale,right+i*row,col-9*scale,row,effects[i],Percent(d.Attack[i]),normal);
        right+=5*row+7*scale;
        Ribbon("Avoid",PreviewLanguage.Text("Защита от эффектов","Effect resistance"),b,right,col,ribbonH,scale);right+=ribbonH+3*scale;
        for(int i=0;i<5;i++)avoidLabels[i]=StatRow(b+9*scale,right+i*row,col-9*scale,row,effects[i],AvoidDisplay(d,i),small);
        right+=5*row+7*scale;
        Ribbon("Gear",PreviewLanguage.Text("Экипировка","Equipment"),b,right,col,ribbonH,scale);right+=ribbonH+3*scale;
        gearX=b+9*scale;gearY=right;gearW=col-9*scale;gearRow=row;gearFont=small;
        foreach(var item in d.Gear){gearLabels.Add(FitSingleLine(Label(gearX,right,gearW,row,item,small)));right+=row;}
        Label(pad+30*scale,h-47*scale,w-2*pad-60*scale,17*scale,PreviewLanguage.Text("Характеристики предварительные","Estimated stats"),(int)(13*scale)).alignment=TextAnchor.MiddleCenter;
        Art("Footer",panel,57*scale,h-29*scale,w-114*scale,23*scale);
        CreationPreviewPlugin.PanelLog("[PCP canvas] labels built");
    }
}

internal static class PreviewLayout {
    internal static float Scale=>Math.Min(Screen.width/1664f,Screen.height/928f);
    internal static float X=>Screen.width*.045f;
    internal static float Y=>Screen.height*.023f;
    internal static float Width=>Screen.width*.44f;
    internal static float Height=>Screen.height*.885f;
    internal static float StageTop=>148*Scale;
    internal static float StageHeight=>232*Scale;
    internal static float AnchorX=>X+Width*.5f;
    internal static float AnchorY=>Y+StageTop+StageHeight*.758f;
}

// Managed-only observer. No native lifecycle hooks or modifications to game objects.
internal static class MenuProbe {
    static readonly System.Reflection.BindingFlags B=System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Static;
    static string last;
    static bool failed;
    internal static bool InLifeTree { get; private set; }
    internal static bool CanPrewarm { get; private set; }
    static readonly System.Collections.Generic.Dictionary<(Type,string),System.Reflection.MethodInfo> callCache=new System.Collections.Generic.Dictionary<(Type,string),System.Reflection.MethodInfo>();
    static object Call(object o,string method){
        if(o==null)return null;
        var key=(o.GetType(),method);
        if(!callCache.TryGetValue(key,out var m)){m=key.Item1.GetMethod(method,B,null,Type.EmptyTypes,null);callCache[key]=m;}
        return m?.Invoke(o,null);
    }
    static object Member(object o,string name){
        if(o==null)return null;
        var t=o.GetType();
        return t.GetProperty(name,B)?.GetValue(o)??t.GetField(name,B)?.GetValue(o)??Call(o,"get_"+name);
    }
    static object At(object o,int i){
        if(o==null)return null;
        return o.GetType().GetMethod("get_Item",B,null,new[]{typeof(int)},null)?.Invoke(o,new object[]{i});
    }
    static string Title(object a){
        if(a==null)return "";
        if(a is string str)return str;
        var len=Member(a,"Length")??Member(a,"Count");
        if(len==null)return "";
        var sb=new System.Text.StringBuilder();
        for(int i=0;i<Math.Min(256,Convert.ToInt32(len));i++){
            var v=At(a,i);if(v==null)break;
            char ch=Convert.ToChar(v);if(ch=='\0')break;sb.Append(ch);
        }
        return sb.ToString();
    }
    static bool IsBirthTitle(string name){
        string n=name.Trim().ToLowerInvariant();
        return n.Contains("новый патапон") || n.Contains("new patapon") || n.Contains("birth") || n.Contains("newunit");
    }
    static bool SameWindow(P1.System.Gfx.Window.CommandWindow a,P1.System.Gfx.Window.CommandWindow b){
        return a!=null && b!=null && a.Pointer==b.Pointer;
    }
    static string WindowTitle(P1.System.Gfx.Window.CommandWindow window){
        if(window==null)return "";
        var image=window.TryCast<P1.GameSystem.ImageCommandWindow>();
        return image==null?"":(Call(image,"get_tabName_")?.ToString()??"");
    }
    static bool InspectSelector(object sel,P1.System.Gfx.Window.CommandWindow focus,ref string description){
        if(sel==null)return false;
        var win=Call(sel,"getCommandWindow") as P1.System.Gfx.Window.CommandWindow;
        string name=Title(Call(sel,"getName"));
        bool running=Call(sel,"isRunning") is bool r && r;
        bool focused=SameWindow(win,focus) || (Call(sel,"isForcus") is bool f && f);
        var commands=Call(sel,"get_cmdAry_");
        description+="[name="+name+";running="+running+";focus="+focused+";commands="+(Member(commands,"Count")??"?")+"]";
        return running && focused && IsBirthTitle(name);
    }
    static bool FindBirthSelector(object controller,out string description){
        description="";
        var windowType=typeof(P1.System.Gfx.Window.CommandWindow);
        var focus=windowType.GetMethod("get_forcusWindow_g",B,null,Type.EmptyTypes,null)?.Invoke(null,null) as P1.System.Gfx.Window.CommandWindow;
        bool found=false;
        if(focus!=null){
            string title=WindowTitle(focus);
            var previous=Call(focus,"get_lastForcusWindow_") as P1.System.Gfx.Window.CommandWindow;
            string previousTitle=WindowTitle(previous);
            description="focusTab="+title+"; previousTab="+previousTitle+"; focusCommands="+(Call(focus,"get_commandMax_")??"?")+"; ";
            found=IsBirthTitle(title);
        }else description="focusWindow=null; ";
        if(found)return true;
        try{found=InspectSelector(Call(controller,"get_cmdSelector_"),focus,ref description);}catch(Exception e){description+="direct error="+e.GetBaseException().Message+"; ";}
        if(found)return true;
        try{
            var pool=Call(controller,"getCmdSelectorPoolList");
            var list=Call(pool,"get_selectorList_");
            int count=Convert.ToInt32(Member(list,"Count")??0);
            description+="poolCount="+count+"; ";
            // Observed in v0.2.8: class list=1, birth editor=2. Only queried inside LifeTree with no inventory.
            if(count==2)found=true;
            for(int i=0;i<Math.Min(count,64);i++){
                var pair=At(list,i);var sel=Member(pair,"Key");
                if(InspectSelector(sel,focus,ref description))found=true;
            }
        }catch(Exception e){description+="pool error="+e.GetBaseException().Message;}
        return found;
    }
    static System.Reflection.MethodInfo renderMenuGetter;
    static bool renderMenuGuardFailed;
    // Native drawing may run after the game's menu transition but before our Update.
    internal static bool InventoryOpenAtRender(){
        if(renderMenuGuardFailed)return false;
        try{
            if(renderMenuGetter==null){
                var t=typeof(P1.Bases.Camp.Controller).Assembly.GetType("P1.Bases.Talk.CommandItem");
                renderMenuGetter=t?.GetMethod("get_itemMenuManager_",B,null,Type.EmptyTypes,null);
            }
            var manager=renderMenuGetter?.Invoke(null,null);
            var kind=Call(manager,"getCurrentMenuType")?.ToString();
            return kind=="MenuType_Select" || kind=="MenuType_Stare" || kind=="MenuType_Present";
        }catch(Exception e){renderMenuGuardFailed=true;CreationPreviewPlugin.PanelLog("[PCP render menu guard disabled] "+e.GetBaseException().Message);return false;}
    }
    internal static void Read(out bool birth,out bool inventory){
        birth=false;inventory=false;InLifeTree=false;CanPrewarm=false;
        if(failed)return;
        try{
            var asm=typeof(P1.Bases.Camp.Controller).Assembly;
            var t=asm.GetType("P1.Bases.Talk.CommandItem");
            var manager=t?.GetMethod("get_itemMenuManager_",B,null,Type.EmptyTypes,null)?.Invoke(null,null);
            if(manager==null)return;
            var kind=Call(manager,"getCurrentMenuType")?.ToString()??"unknown";
            inventory=kind=="MenuType_Select" || kind=="MenuType_Stare" || kind=="MenuType_Present";
            var select=Call(manager,"getSelectItemMenu");
            var controller=Call(select,"get_campController_");
            var key=Call(controller,"getKeyGuideId");
            var et=typeof(P1.Bases.Camp.Controller).GetNestedType("KeyGuideType",B);
            string guide=key==null?"unknown":key.ToString();
            if(key!=null && et!=null && et.IsEnum)guide=Enum.ToObject(et,Convert.ToUInt32(key)).ToString();
            InLifeTree=guide=="KeyGuideType_LifeTree";
            CanPrewarm=InLifeTree || guide=="KeyGuideType_Scroll";
            // Focused native window title is checked only in LifeTree.
            string selectors="";
            if(guide=="KeyGuideType_LifeTree" && kind=="MenuType_None"){
                try{birth=FindBirthSelector(controller,out selectors);}catch(Exception e){selectors="probe error: "+e.GetBaseException().Message;}
            }
            string state="menu="+kind+"; guide="+guide+"; auto="+birth+"; inventory="+inventory+"; selectors="+selectors;
            if(state!=last){last=state;CreationPreviewPlugin.PanelLog("[PCP menu probe] "+state);}
        }catch(Exception e){failed=true;CreationPreviewPlugin.PanelLog("[PCP menu probe disabled] "+e.GetBaseException().Message);}
    }
}
