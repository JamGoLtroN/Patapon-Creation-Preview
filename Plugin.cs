using System;
using System.Linq;
using System.Globalization;
using System.Reflection;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

[BepInPlugin("patapon.creation.preview", "Patapon Creation Preview", "0.4.47")]
public sealed class CreationPreviewPlugin : BasePlugin
{
    static ManualLogSource log;
    static bool verboseDiagnostics;
    static bool auditStats;
    internal static bool StartupMetadataCatalog { get; private set; }
    internal static bool VerboseDiagnostics=>verboseDiagnostics;
    static readonly HashSet<long> addresses = new HashSet<long>();
    static readonly Dictionary<string,string> last = new Dictionary<string,string>();
    static int changes;
    const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    const string Root = "P1.Bases.Camp.SelectItem.Behavior.";
    public override void Load()
    {
        log = Log;
        if (!Config.Bind("General", "Enabled", true, "Enable Patapon 1 creation preview.").Value) return;
        PreviewLanguage.Configure(Config.Bind("General", "Language", "Auto", "Preview labels: Auto, English or Russian. Restart the game after changing. Auto detects Russian from localized unit names; other languages use English labels.").Value);
        verboseDiagnostics=Config.Bind("Diagnostics","VerboseResourceLogging",false,"Enable detailed resource and statistics diagnostics.").Value;
        auditStats=Config.Bind("Diagnostics","AuditPreviewStats",false,"Log one compact reconstructed stat record per uncached birth calculation.").Value;
        StartupMetadataCatalog=Config.Bind("Diagnostics","StartupMetadataCatalog",false,"Enable exhaustive read-only startup metadata catalogs for development.").Value;
        var assembly = typeof(P1.Bases.Camp.Controller).Assembly;
        if(StartupMetadataCatalog) foreach (var name in new[]{"NewUnit","EnagyValueDisp","ItemSlot","BirthButton","BirthParam","UnitBirthParamTable"})
        {
            var t = assembly.GetType(Root + name);
            if(t == null) {log.LogWarning("[PCP missing] " + name);continue;}
            foreach(var m in t.GetMethods(Instance | BindingFlags.DeclaredOnly))
                if(new[]{"getBirthParam","getBattleUnitParam","getItemPair","getDefaultItemPair","noticeItemSlot","getEnergy","getItemId","checkIsBirthEnable","getItemParam","getCorrectionParamId"}.Contains(m.Name))
                    try { log.LogInfo($"[PCP method] {t.FullName}.{m}; RVA={NativeRva(m):X}"); } catch(Exception e) {log.LogWarning("[PCP metadata] "+e.Message);}
            if(name=="BirthParam" || name=="NewUnit" || name=="EnagyValueDisp")
                foreach(var p in t.GetProperties(Instance | BindingFlags.DeclaredOnly)) log.LogInfo($"[PCP property] {name}.{p.Name}: {p.PropertyType.FullName}");
        }
        using(var process=Process.GetCurrentProcess()) {
            var module=process.Modules.Cast<ProcessModule>().FirstOrDefault(x=>string.Equals(x.ModuleName,"GameAssembly.dll",StringComparison.OrdinalIgnoreCase));
            if(module==null || Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.IO.File.ReadAllBytes(module.FileName))).ToLowerInvariant()!="5b81b400377bf18e5fcaac8018fedbf953ea0aa061e96083094dcaf977922137") { log.LogWarning("[PCP unsupported binary; no hooks]"); return; }
        }
        if(StartupMetadataCatalog) try { DescribeCorrectionMetadata(assembly); } catch(Exception e) { log.LogWarning("[PCP metadata scan] "+e.GetBaseException().Message); }
        var harmony = new Harmony("patapon.creation.preview");
        try {
            var t = assembly.GetType(Root+"UnitBirthParamTable");
            var resultType = assembly.GetType(Root+"BirthParam");
            var args = new[]{typeof(string).MakeByRefType(), typeof(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>).MakeByRefType()};
            var m = t?.GetMethod("getBattleUnitParam", Instance | BindingFlags.DeclaredOnly, null, args, null);
            if(m==null || m.IsStatic || m.ReturnType!=resultType || NativeRva(m)!=0xA79A90) throw new InvalidOperationException("birth lookup signature/RVA mismatch");
            harmony.Patch(m, postfix:new HarmonyMethod(typeof(CreationPreviewPlugin).GetMethod(nameof(BirthObserved),BindingFlags.Public|BindingFlags.Static)));
            addresses.Add(0xA79A90); log.LogInfo("[PCP hook] getBattleUnitParam; RVA=A79A90; result only");
        } catch(Exception e) { log.LogWarning("[PCP hook failed] "+e.Message); }
        try {
            var manager=assembly.GetType("P1.Media.MediaManager",true);
            var cat=assembly.GetType("P1.Media.MediaCategory",true);
            var m=manager.GetMethod("LoadModel",BindingFlags.Public|BindingFlags.Static,null,new[]{typeof(string),cat},null);
            if(m==null || NativeRva(m)!=0x772A60 || m.ReturnType.FullName!="P1.System.Gfx.StaticModel") throw new InvalidOperationException("LoadModel signature/RVA mismatch");
            harmony.Patch(m,postfix:new HarmonyMethod(typeof(CreationPreviewPlugin).GetMethod(nameof(ModelObserved),BindingFlags.Public|BindingFlags.Static)));
            addresses.Add(0x772A60); log.LogInfo("[PCP hook] LoadModel; observation only");
        }catch(Exception e){log.LogWarning("[PCP model hook failed] "+e.GetBaseException().Message);}
        try {
            var m=typeof(P1.Bases.Camp.Controller).GetMethod("renderCampKeyGuide", Instance | BindingFlags.DeclaredOnly,null,Type.EmptyTypes,null);
            long rva=m==null?-1:NativeRva(m);
            if(m==null || m.IsStatic || m.ReturnType!=typeof(void) || rva<=0 || rva==0x44B000 || addresses.Contains(rva)) throw new InvalidOperationException("render hook signature/RVA mismatch");
            harmony.Patch(m,postfix:new HarmonyMethod(typeof(CreationPreviewPlugin).GetMethod(nameof(PreviewRenderObserved),BindingFlags.Public|BindingFlags.Static)));
            addresses.Add(rva); log.LogInfo("[PCP hook] renderCampKeyGuide; RVA="+rva.ToString("X"));
        }catch(Exception e){log.LogWarning("[PCP render hook failed] "+e.GetBaseException().Message);}
        if(StartupMetadataCatalog) NativeStageProbe.Describe(assembly);
        else log.LogInfo("[PCP diagnostics] startup metadata catalogs skipped; F12 and stat audit remain available");
        OrganizationProbe.Install(harmony,assembly,addresses);
        InstallAttachmentObserver(harmony,assembly);
        InstallTreeIsolation(harmony,assembly);
        try {
            AddComponent<PreviewPanel>();
            log.LogInfo("[PCP panel ready] Canvas focused window probe; F8 override; no lifecycle hooks");
        }catch(Exception e){log.LogWarning("[PCP panel unavailable] "+e.GetBaseException().Message);}
        log.LogInfo($"[PCP ready] hooks={addresses.Count}; P1 only; no birth or inventory changes");
    }
    static MethodInfo facilityIdGetter;
    static MethodInfo[] facilityAttachGetters=Array.Empty<MethodInfo>();
    static readonly Dictionary<IntPtr,(long Id,int Frame,bool Conflict)> facilityAttachOwners=new Dictionary<IntPtr,(long,int,bool)>();
    static readonly HashSet<long> attachOwnerLogged=new HashSet<long>();
    static readonly HashSet<long> sortSuppressedLogged=new HashSet<long>();
    static bool sortIsolationFailed,attachGetterFailed;
    static int sortDiagnosticCount;
    static void RegisterFacilityAttachment(P1.Bases.Camp.Facility.Facility facility,long id){
        if(attachGetterFailed || facilityAttachGetters.Length==0)return;
        try{
            int frame=UnityEngine.Time.frameCount;
            if(facilityAttachOwners.Count>256)facilityAttachOwners.Clear();
            foreach(var getter in facilityAttachGetters){
                var attach=getter.Invoke(facility,null) as P1.GameSystem.AttachModel;
                if(attach==null || attach.Pointer==IntPtr.Zero)continue;
                var ptr=attach.Pointer;
                bool conflict=facilityAttachOwners.TryGetValue(ptr,out var old) && old.Frame>=frame-1 && (old.Conflict||old.Id!=id);
                facilityAttachOwners[ptr]=(id,frame,conflict);
                if(VerboseDiagnostics && attachOwnerLogged.Add(id))log.LogInfo("[PCP tree sort] owner id="+id+"; getter="+getter.Name);
            }
        }catch(Exception e){attachGetterFailed=true;facilityAttachOwners.Clear();log.LogWarning("[PCP tree sort] owner lookup disabled: "+e.GetBaseException().Message);}
    }
    public static bool AllowFacilityAttachmentSort(P1.GameSystem.AttachModel __instance){
        if(sortIsolationFailed||treeIsolationFailed||attachGetterFailed||!PreviewPanel.IsolateLifeTree||!ModelResourceProbe.Rendering)return true;
        try{
            if(__instance==null)return true;
            if(!facilityAttachOwners.TryGetValue(__instance.Pointer,out var owner)){
                if(VerboseDiagnostics && sortDiagnosticCount++<8)log.LogInfo("[PCP tree sort] active call without registered owner");
                return true;
            }
            if(VerboseDiagnostics && sortDiagnosticCount++<8)log.LogInfo("[PCP tree sort] active call; owner="+owner.Id+"; age="+(UnityEngine.Time.frameCount-owner.Frame)+"; conflict="+owner.Conflict);
            if(owner.Conflict||owner.Frame<UnityEngine.Time.frameCount-1||!ShouldSuppressFacility(owner.Id))return true;
            if(sortSuppressedLogged.Add(owner.Id))log.LogInfo("[PCP tree sort] attachment sort suppressed; id="+owner.Id);
            return false;
        }catch(Exception e){sortIsolationFailed=true;log.LogWarning("[PCP tree sort] disabled: "+e.GetBaseException().Message);return true;}
    }
    static void InstallFacilitySortIsolation(Harmony harmony,Assembly assembly,Type facilityType){
        try{
            var attachType=assembly.GetType("P1.GameSystem.AttachModel",true);
            // Only typed field/property accessors; never dereference raw native offsets.
            facilityAttachGetters=facilityType.GetMethods(Instance).Where(g=>g.Name.StartsWith("get_",StringComparison.Ordinal) && g.GetParameters().Length==0 && g.ReturnType==attachType).ToArray();
            log.LogInfo("[PCP tree sort] typed owner getters="+string.Join(",",facilityAttachGetters.Select(g=>g.Name)));
            if(facilityAttachGetters.Length==0)return;
            var m=attachType.GetMethod("sortRender",Instance|BindingFlags.DeclaredOnly,null,new[]{typeof(int)},null);
            if(m==null||m.IsStatic||m.ReturnType!=typeof(void)||NativeRva(m)!=0x7F9F90||addresses.Contains(0x7F9F90))throw new InvalidOperationException("sortRender signature/RVA mismatch");
            harmony.Patch(m,prefix:new HarmonyMethod(typeof(CreationPreviewPlugin).GetMethod(nameof(AllowFacilityAttachmentSort),BindingFlags.Public|BindingFlags.Static)));
            addresses.Add(0x7F9F90);log.LogInfo("[PCP tree sort] hook installed; RVA=7F9F90");
        }catch(Exception e){sortIsolationFailed=true;log.LogWarning("[PCP tree sort] hook unavailable: "+e.GetBaseException().Message);}
    }
    static void InstallDerivedFacilityIsolation(Harmony harmony,Assembly assembly,Type facilityType){
        try{
            foreach(var t in assembly.GetTypes().Where(t=>t!=facilityType && facilityType.IsAssignableFrom(t))){
                var m=t.GetMethod("render",Instance|BindingFlags.DeclaredOnly,null,Type.EmptyTypes,null);
                if(m==null||m.IsStatic||m.ReturnType!=typeof(void))continue;
                try{
                    long rva=NativeRva(m);if(rva<=0||rva==0x44B000||addresses.Contains(rva))continue;
                    harmony.Patch(m,prefix:new HarmonyMethod(typeof(CreationPreviewPlugin).GetMethod(nameof(AllowFacilityRender),BindingFlags.Public|BindingFlags.Static)));
                    addresses.Add(rva);log.LogInfo("[PCP tree] derived render hook="+t.FullName+"; RVA="+rva.ToString("X"));
                }catch(Exception e){log.LogWarning("[PCP tree] derived hook skipped: "+e.GetBaseException().Message);}
            }
        }catch(Exception e){log.LogWarning("[PCP tree] derived scan unavailable: "+e.GetBaseException().Message);}
    }
    // Keep the visually verified ID 3 as default. Retain comparison
    // and fallback modes without restarting the game.
    static int facilityScope;
    internal static void CycleFacilityScope(){
        facilityScope=(facilityScope+1)%5;
        suppressedFacilityIds.Clear();sortSuppressedLogged.Clear();sortDiagnosticCount=0;
        log.LogInfo("[PCP tree] F7 scope="+facilityScope+"; "+new[]{"3 only (verified)","2-8 (fallback)","3-8 (fallback)","4-8 only","0-8 (fallback)"}[facilityScope]);
    }
    static bool ShouldSuppressFacility(long id){
        switch(facilityScope){
            case 0:return id==3;
            case 1:return id>=2 && id<=8;
            case 2:return id>=3 && id<=8;
            case 3:return lifeTreeFacilityIds.Contains(id);
            default:return id>=0 && id<=8;
        }
    }
    static long lifeTreeId;
    static bool treeIsolationFailed;
    static readonly HashSet<long> suppressedFacilityIds = new HashSet<long>();
    static readonly HashSet<long> lifeTreeFacilityIds = new HashSet<long>{4,5,6,7,8};
    static readonly HashSet<long> observedFacilityIds = new HashSet<long>();
    static void InstallTreeIsolation(Harmony harmony, Assembly assembly){
        try{
            var t=assembly.GetType("P1.Bases.Camp.Facility.Facility",true);
            var constant=assembly.GetType("P1.External",true).GetField("FACILITYID_LIFETREE",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static);
            // Metadata v31, field 6607: compressed signed default 0x08 => 4.
            // Interop may omit literal fields. Restrict fallback to the known game build.
            if(constant!=null && constant.IsLiteral){
                lifeTreeId=Convert.ToInt64(constant.GetRawConstantValue());
            }else{
                var birth=assembly.GetType(Root+"UnitBirthParamTable")?.GetMethods(Instance|BindingFlags.DeclaredOnly)
                    .FirstOrDefault(x=>x.Name=="getBattleUnitParam" && NativeRva(x)==0xA79A90);
                if(birth==null)throw new InvalidOperationException("LifeTree constant unavailable on unknown build");
                lifeTreeId=4;
                log.LogInfo("[PCP tree] using metadata v31 LifeTree ID=4; build fingerprint A79A90");
            }
            if(lifeTreeId!=4)throw new InvalidOperationException("Unexpected LifeTree ID; isolation disabled");
            facilityIdGetter=t.GetMethod("getId",Instance,null,Type.EmptyTypes,null);
            var m=t.GetMethod("render",Instance|BindingFlags.DeclaredOnly,null,Type.EmptyTypes,null);
            if(facilityIdGetter==null || facilityIdGetter.IsStatic || m==null || m.IsStatic || m.ReturnType!=typeof(void))throw new InvalidOperationException("Facility signature mismatch");
            long rva=NativeRva(m);
            if(rva<=0||rva==0x44B000||addresses.Contains(rva))throw new InvalidOperationException("Facility render RVA mismatch");
            harmony.Patch(m,prefix:new HarmonyMethod(typeof(CreationPreviewPlugin).GetMethod(nameof(AllowFacilityRender),BindingFlags.Public|BindingFlags.Static)));
            addresses.Add(rva);log.LogInfo("[PCP tree] hook installed; diagnostic scope=selectable camp facility groups; RVA="+rva.ToString("X"));
            InstallFacilitySortIsolation(harmony,assembly,t);
            InstallDerivedFacilityIsolation(harmony,assembly,t);
        }catch(Exception e){treeIsolationFailed=true;log.LogWarning("[PCP tree] hook unavailable: "+e.GetBaseException().Message);}
    }
    public static bool AllowFacilityRender(P1.Bases.Camp.Facility.Facility __instance){
        if(treeIsolationFailed)return true;
        try{
            long id=Convert.ToInt64(facilityIdGetter.Invoke(__instance,null));
            if(observedFacilityIds.Count<32 && observedFacilityIds.Add(id))
                log.LogInfo("[PCP tree] Facility.render observed; id="+id);
            if(PreviewPanel.IsolateLifeTree && ModelResourceProbe.Rendering)RegisterFacilityAttachment(__instance,id);
            if(!PreviewPanel.IsolateLifeTree)return true;
            if(!ShouldSuppressFacility(id))return true;
            if(suppressedFacilityIds.Add(id))log.LogInfo("[PCP tree] Diagnostic camp facility render suppressed; id="+id+"; scope="+facilityScope);
            return false;
        }catch(Exception e){treeIsolationFailed=true;log.LogWarning("[PCP tree] isolation disabled: "+e.GetBaseException().Message);return true;}
    }
    static readonly HashSet<string> attachmentCalls = new HashSet<string>();
    static void InstallAttachmentObserver(Harmony harmony, Assembly assembly){
        try{
            var t=assembly.GetType("P1.GameSystem.AttachModel",true);
            var asset=assembly.GetType("P1.System.Gfx.StaticModel",true);
            var model=assembly.GetType("P1.System.Gfx.Model",true);
            foreach(var m in t.GetMethods(Instance | BindingFlags.DeclaredOnly)){
                if(!new[]{"setModel","setChildModel","updateChild","updateModel","renderModel"}.Contains(m.Name))continue;
                log.LogInfo("[PCP attach signature] "+m+"; "+string.Join(", ",m.GetParameters().Select(p=>p.Name+":"+p.ParameterType)));
                
                var a=m.GetParameters().Select(p=>p.ParameterType).ToArray();
                bool child=m.Name=="setChildModel" && a.SequenceEqual(new[]{typeof(uint).MakeByRefType(),asset,typeof(int).MakeByRefType()});
                bool parent=m.Name=="setModel" && a.Length==2 && (a[0]==asset||a[0]==model) && a[1]==typeof(int).MakeByRefType();
                bool update=m.Name=="updateModel" && a.SequenceEqual(new[]{model,typeof(uint),typeof(bool).MakeByRefType()});
                bool render=m.Name=="renderModel" && a.Length==0;
                if((!child&&!parent&&!update&&!render)||m.IsStatic||m.ReturnType!=typeof(void))continue;
                long rva=NativeRva(m);
                if(rva<=0||rva==0x44B000||addresses.Contains(rva))continue;
                try{
                    string callback=child?nameof(ObserveChildAttach):parent?nameof(ObserveParentAttach):update?nameof(ObserveAttachUpdate):nameof(ObserveAttachRender);
                    harmony.Patch(m,prefix:new HarmonyMethod(typeof(CreationPreviewPlugin).GetMethod(callback,BindingFlags.Public|BindingFlags.Static)));
                    addresses.Add(rva);log.LogInfo("[PCP attach hook] "+m+"; RVA="+rva.ToString("X"));
                }catch(Exception e){log.LogWarning("[PCP attach hook failed] "+e.GetBaseException().Message);}
            }
        }catch(Exception e){log.LogWarning("[PCP attach observer failed] "+e.GetBaseException().Message);}
    }
    public static void ObserveAttachUpdate(uint __1, ref bool __2){
        try{LogAttachmentCall("updateModel invoked; isUpdate="+__2);}catch(Exception){}
    }
    public static void ObserveAttachRender(){
        try{LogAttachmentCall("renderModel invoked");}catch(Exception){}
    }
    public static void ObserveChildAttach(ref uint __0, ref int __2){
        try{LogAttachmentCall("child node="+__0+"; int="+__2);}catch(Exception){}
    }
    public static void ObserveParentAttach(ref int __1){
        try{LogAttachmentCall("parent int="+__1);}catch(Exception){}
    }
    static void LogAttachmentCall(string line){
        if(attachmentCalls.Count<128 && attachmentCalls.Add(line))log.LogInfo("[PCP attach observed] "+line);
    }
    public static void PreviewRenderObserved(){ModelResourceProbe.RenderPreview();}
    static readonly HashSet<string> modelCalls=new HashSet<string>();
    public static void ModelObserved(string __0, P1.Media.MediaCategory __1, P1.System.Gfx.StaticModel __result)
    {
        if(!verboseDiagnostics)return;
        try {
            string line=$"path={__0}; category={__1}; success={__result!=null}";
            if(modelCalls.Count<600 && modelCalls.Add(line))log.LogInfo("[PCP native model] "+line);
        }catch(Exception e){log?.LogWarning("[PCP native model error] "+e.GetBaseException().Message);}
    }
    internal static void PanelLog(string message){log?.LogInfo(message);}
    static readonly object nativeRvaLock = new object();
    static readonly Dictionary<MethodInfo,long> nativeRvaCache = new Dictionary<MethodInfo,long>();
    static long gameModuleBase;
    static int gameModuleSize;
    internal static long NativeRva(MethodInfo m)
    {
        if(m==null)return -1;
        lock(nativeRvaLock){
            if(nativeRvaCache.TryGetValue(m,out long cached))return cached;
            long result=ResolveNativeRva(m);
            if(result>0)nativeRvaCache[m]=result;
            return result;
        }
    }
    static long ResolveNativeRva(MethodInfo m)
    {
        var il=m.GetMethodBody()?.GetILAsByteArray(); if(il==null)return -1;
        var fields=new HashSet<FieldInfo>();
        for(int i=0;i+4<il.Length;i++) if(il[i]==0x7e) try {
            var f=m.Module.ResolveField(BitConverter.ToInt32(il,i+1));
            if(f!=null && f.DeclaringType==m.DeclaringType && f.IsStatic && f.FieldType==typeof(IntPtr) && f.Name.StartsWith("NativeMethodInfoPtr_"+m.Name+"_",StringComparison.Ordinal))fields.Add(f);
        }catch(ArgumentException){}
        if(fields.Count!=1 || !(fields.First().GetValue(null) is IntPtr info) || info==IntPtr.Zero)return -1;
        var address=Marshal.ReadIntPtr(info);
        if(gameModuleBase==0 || gameModuleSize<=0){
            using var process=Process.GetCurrentProcess();
            var module=process.Modules.Cast<ProcessModule>().FirstOrDefault(x=>string.Equals(x.ModuleName,"GameAssembly.dll",StringComparison.OrdinalIgnoreCase));
            if(module==null)return -1;
            gameModuleBase=module.BaseAddress.ToInt64();gameModuleSize=module.ModuleMemorySize;
        }
        long rva=address.ToInt64()-gameModuleBase;return rva>0 && rva<gameModuleSize?rva:-1;
    }
    static readonly Dictionary<(Type,string),MethodInfo> readMethods=new Dictionary<(Type,string),MethodInfo>();
    static object Read(object o,string method)
    {
        if(o==null)return null;
        var key=(o.GetType(),method);
        if(!readMethods.TryGetValue(key,out var m)){m=key.Item1.GetMethod(method,Instance,null,Type.EmptyTypes,null);readMethods[key]=m;}
        return m?.Invoke(o,null);
    }
    static string Value(object o,string method) => Convert.ToString(Read(o,method)) ?? "?";
    static void Emit(string kind,string value)
    {
        if(changes>=150)return;
        if(last.TryGetValue(kind,out var previous)&&previous==value)return;
        last[kind]=value;changes++;log.LogInfo("[PCP "+kind+"] "+value);
    }
    static string ArrayText(object value)
    {
        if(value is string str)return str;
        if(value is System.Collections.IEnumerable seq) {
            var items=new List<string>(); foreach(var item in seq) { if(items.Count>=64)break; items.Add(Convert.ToString(item,CultureInfo.InvariantCulture)); }
            return "["+string.Join(";",items)+"]";
        }
        return Convert.ToString(value,CultureInfo.InvariantCulture) ?? "?";
    }
    public static void BirthObserved(P1.Bases.Camp.SelectItem.Behavior.BirthParam __result)
    {
        if(__result==null){PreviewPanel.Clear();return;}
        long started=Stopwatch.GetTimestamp();
        try {
            var vals=new List<string>();
            foreach(var name in new[]{"id","subspeciesNameId","unitNameId","unitName","itemId","defaultEquipItemId","defaultEquipState","adjustDamageParamName","rgba","cost"}) {
                vals.Add(name+"="+ArrayText(Prop(__result,name)));
            }
            var signature=string.Join("; ",vals);
            if(PreviewPanel.HasSignature(signature))return;
            if(PreviewPanel.RestoreSnapshot(signature)){PanelLog("[PCP perf] snapshot cache hit");return;}
            PreviewPanel.Begin(signature);
            Emit("birth",signature);
            InspectStats(__result);
            PreviewPanel.RememberSnapshot();
        } catch(Exception e) { Emit("birth error",e.GetBaseException().Message); }
        finally { double ms=(Stopwatch.GetTimestamp()-started)*1000.0/Stopwatch.Frequency; if(ms>=8)PanelLog("[PCP perf] birth observation ms="+ms.ToString("0.0",CultureInfo.InvariantCulture)); }
    }
    static object ExistingItemOperator()
    {
        var t=typeof(P1.LaboCommon).Assembly.GetType("P1.Bases.Talk.CommandItem");
        var getter=t?.GetMethod("get_itemOperator_",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static,null,Type.EmptyTypes,null);
        if(getter==null || getter.ReturnType.FullName!="P1.GameSystem.Item.Operator")return null;
        return getter.Invoke(null,null);
    }
    static readonly HashSet<int> mappedItems=new HashSet<int>();
    static void InspectEquipment(object manager,object birth, List<object> modifiers, List<int> resolved)
    {
        var op=ExistingItemOperator();
        if(op==null){Emit("item operator","existing camp talk operator unavailable");return;}
        var lookup=op.GetType().GetMethod("getItemParam",Instance,null,new[]{typeof(int)},null);
        if(lookup==null || lookup.ReturnType.FullName!="P1.GameSystem.Item.Param") {Emit("item operator","lookup signature mismatch");return;}
        var map=GetMap(manager,"get_ActorEquipData");
        var arr=Prop(birth,"defaultEquipItemId") as System.Collections.IEnumerable;
        if(arr==null || map==null)return;
        int count=0;
        foreach(var value in arr){
            if(++count>8)break;
            int id=Convert.ToInt32(value);if(id<0 || id>4096)continue;
            var item=lookup.Invoke(op,new object[]{id});
            if(item==null){Emit("item missing",id.ToString());continue;}
            if(Convert.ToInt64(Prop(item,"id"))!=id){Emit("item id mismatch",id+" returned "+ArrayText(Prop(item,"id")));continue;}
            var fields=new[]{"id","categoryId","subCategoryId","userString","iconModelName","modelName","nameId","slotId"};
            if(verboseDiagnostics && mappedItems.Add(id))log.LogInfo("[PCP item mapping] requested="+id+"; "+string.Join("; ",fields.Select(f=>f+"="+ArrayText(Prop(item,f)))));
            var candidates=new Dictionary<string,object>();
            foreach(var field in new[]{"userString","modelName","iconModelName"}){
                var key=Prop(item,field) as string;
                if(string.IsNullOrEmpty(key))continue;
                if(candidates.ContainsKey(key))continue;
                var entry=Lookup(map,key);if(entry!=null)candidates.Add(key,entry);
                // Report filename-based candidates separately; never treat them as proven mappings.
            }
            if(candidates.Count==1){
                var match=candidates.First();var key=match.Key;var param=Prop(match.Value,"equipParam");
                if(verboseDiagnostics)log.LogInfo("[PCP item exact key] id="+id+"; key="+key+"; model="+ArrayText(Prop(param,"modelFilename")));
                ModelResourceProbe.RegisterGear(id,Prop(param,"modelFilename") as string,key);
                var damage=Prop(param,"damageParam");
                Damage("equipment raw "+id,damage);
                if(damage!=null){modifiers.Add(damage);resolved.Add(id);}
            }else log.LogInfo("[PCP item unresolved] id="+id+"; exact keys="+string.Join(",",candidates.Keys));
        }
    }
    static readonly Dictionary<(Type,string),PropertyInfo> propertyCache=new Dictionary<(Type,string),PropertyInfo>();
    static object Prop(object o,string name){
        if(o==null)return null;
        var key=(o.GetType(),name);
        if(!propertyCache.TryGetValue(key,out var p)){p=key.Item1.GetProperty(name,Instance);propertyCache[key]=p;}
        return p?.GetValue(o);
    }
    static readonly Dictionary<Type,(MethodInfo Contains,MethodInfo Item)> mapMethods=new Dictionary<Type,(MethodInfo,MethodInfo)>();
    static object Lookup(object map,string key)
    {
        if(map==null || string.IsNullOrEmpty(key))return null;
        var t=map.GetType();
        if(!mapMethods.TryGetValue(t,out var methods)){
            methods=(t.GetMethod("ContainsKey",Instance,null,new[]{typeof(string)},null),t.GetMethod("get_Item",Instance,null,new[]{typeof(string)},null));mapMethods[t]=methods;
        }
        var contains=methods.Contains;var item=methods.Item;
        if(contains==null || item==null || !(contains.Invoke(map,new object[]{key}) is bool found) || !found)return null;
        return item.Invoke(map,new object[]{key});
    }
    static void DescribeMap(string name,object map)
    {
        if(map==null){log.LogInfo("[PCP table] "+name+" unavailable");return;}
        log.LogInfo($"[PCP table] {name}; type={map.GetType()}; count={Value(map,"get_Count")}");
        var keys=Read(map,"get_Keys");
        if(keys==null)return;
        var enumerator=Read(keys,"GetEnumerator");
        if(enumerator==null)return;
        var list=new List<string>();
        try {
            for(int i=0;i<80;i++) {
                if(!(Read(enumerator,"MoveNext") is bool more)||!more)break;
                list.Add(Convert.ToString(Read(enumerator,"get_Current")) ?? "?");
            }
        } finally { Read(enumerator,"Dispose"); }
        log.LogInfo("[PCP keys] "+name+"; "+string.Join(",",list));
    }
    static readonly HashSet<string> rawDamageLogged=new HashSet<string>();
    static void Damage(string source,object damage)
    {
        if(!verboseDiagnostics || !rawDamageLogged.Add(source))return;
        if(damage==null){log.LogInfo("[PCP damage missing] "+source);return;}
        var vals=new List<string>();
        foreach(var group in new[]{"attackBase","attackCalc","attackRatio","sufferDamageRatio","sufferAttackAvoidanceRatio","sufferAvoidRatio","sufferInvalid"}) {
            var obj=Prop(damage,group); if(obj==null)continue;
            foreach(var field in group=="attackBase"?new[]{"hitPoint","moveSpeed","attackWait","knockBackDir","isWeapon"}:group=="attackCalc"?new[]{"minBaseDamage","maxBaseDamage","attackNBPower","sufferNBPower","missilePierceFlag","attackMaterialType"}:new[]{"ratio","isInvalid"}) {
                var v=Prop(obj,field);if(v!=null)vals.Add(group+"."+field+"="+ArrayText(v));
            }
        }
        log.LogInfo("[PCP raw damage] "+source+"; "+string.Join("; ",vals));
    }
    static bool unitMapLogged;
    internal static object FindMediaManager()
    {
        var asm=typeof(P1.LaboCommon).Assembly;
        var media=asm.GetType("P1.Media.MediaManager");
        var unity=Type.GetType("UnityEngine.Object, UnityEngine.CoreModule");
        if(media==null || unity==null || !unity.IsAssignableFrom(media)) return null;
        var find=unity.GetMethods(BindingFlags.Public|BindingFlags.Static).FirstOrDefault(m=>m.Name=="FindObjectOfType" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length==1 && m.GetParameters().Length==0);
        if(find==null) return null;
        return find.MakeGenericMethod(media).Invoke(null,null);
    }
    static object GetMap(object manager,string getter)
    {
        var data=Read(manager,getter);
        if(data==null)return null;
        return Prop(data,"items");
    }
    static void InspectStats(P1.Bases.Camp.SelectItem.Behavior.BirthParam birth)
    {
        long statsStarted=Stopwatch.GetTimestamp();
        object manager=null;
        object baseDamage=null;
        var modifiers=new List<object>(); var resolved=new List<int>();
        try { manager=FindMediaManager(); }
        catch(Exception e){log.LogWarning("[PCP media lookup] "+e.GetBaseException().Message);}
        if(manager==null){Emit("media","manager unavailable; no loading attempted");return;}
        Emit("media","manager found; reading existing actor data");
        try {
            var units=GetMap(manager,"get_ActorUnitData");
            if(verboseDiagnostics && units!=null && !unitMapLogged){unitMapLogged=true;try{DescribeMap("ActorUnitData",units);}catch(Exception e){log.LogWarning("[PCP unit keys] "+e.GetBaseException().Message);}}
            string key=Prop(birth,"unitName") as string;
            var unit=Lookup(units,key);
            if(unit==null) {log.LogInfo("[PCP unit lookup missing] key="+key);}
            else {
                var chara=Prop(unit,"charaParam");
                log.LogInfo("[PCP unit lookup] key="+key+"; charaType="+chara?.GetType().FullName);
                if(chara!=null){
                    if(verboseDiagnostics)log.LogInfo("[PCP chara] name="+ArrayText(Prop(chara,"name"))+"; model="+ArrayText(Prop(chara,"modelFilename"))+"; actor="+ArrayText(Prop(chara,"actorName")));
                    ModelResourceProbe.Register(Prop(chara,"modelFilename") as string);
                    baseDamage=Prop(chara,"damageParam_old");
                    Damage("character raw "+key,baseDamage);
                }
            }
        } catch(Exception e){log.LogWarning("[PCP unit diagnostic] "+e.GetBaseException().Message);}
        long unitDone=Stopwatch.GetTimestamp();
        try { InspectEquipment(manager,birth,modifiers,resolved);
            long equipmentDone=Stopwatch.GetTimestamp();
            ReportEstimate(birth,baseDamage,modifiers,resolved);
            double total=(Stopwatch.GetTimestamp()-statsStarted)*1000.0/Stopwatch.Frequency;
            if(total>=8)PanelLog(FormattableString.Invariant($"[PCP perf] stats total ms={total:0.0}; unit={(unitDone-statsStarted)*1000.0/Stopwatch.Frequency:0.0}; equipment={(equipmentDone-unitDone)*1000.0/Stopwatch.Frequency:0.0}; correction/names={total-(equipmentDone-statsStarted)*1000.0/Stopwatch.Frequency:0.0}"));
        }
        catch(Exception e){log.LogWarning("[PCP equip diagnostic] "+e.GetBaseException().Message);}
    }
    static void DescribeCorrectionMetadata(Assembly asm)
    {
        foreach(var name in new[]{"DamageParam","DamageCollection","DamageParamObject","DamageParamPtrWrapper","AttackRatio","SufferDamageRatio","SufferAttackAvoidanceRatio","SufferAvoidRatio","SufferInvalid"}) {
            var t=asm.GetType("P1.GameSystem."+name); if(t==null)continue;
            foreach(var m in t.GetMethods(Instance|BindingFlags.Static|BindingFlags.DeclaredOnly)) {
                if(!new[]{"calcBaseParamCorrection","CopyFrom","clear","addDamageParam","updateDamageParam","reset","updateUseDamageParam","getDamageParam","getBaseDamageParam"}.Contains(m.Name))continue;
                try {log.LogInfo($"[PCP calculation metadata] {t.FullName}.{m}; RVA={NativeRva(m):X}");}catch(Exception e){log.LogWarning("[PCP calculation metadata] "+e.GetBaseException().Message);}
            }
        }
        foreach(var t in asm.GetTypes().Where(t=>t.IsEnum && t.FullName!=null && t.FullName.StartsWith("P1.") && new[]{"AttackAttribute","InvalidFlag","AttackMaterial","Damage","AbnormalStatus","AttackRatio","Suffer"}.Any(k=>t.FullName.Contains(k)))) {
            try {log.LogInfo("[PCP enum] "+t.FullName+"; "+string.Join("; ",Enum.GetNames(t).Select(n=>n+"="+Convert.ToInt64(Enum.Parse(t,n),CultureInfo.InvariantCulture))));}catch(Exception e){log.LogWarning("[PCP enum] "+e.GetBaseException().Message);}
        }
    }
    static double ScalarGroup(object groupObject,string group,string field)
    {
        var v=Prop(groupObject,field); if(v==null)throw new InvalidOperationException("missing "+group+"."+field);
        double x=Convert.ToDouble(v,CultureInfo.InvariantCulture); if(double.IsNaN(x)||double.IsInfinity(x))throw new InvalidOperationException("nonfinite "+field);return x;
    }
    static void ReportEstimate(object birth,object d,List<object> modifiers,List<int> resolved)
    {
        if(d==null)return;
        var expected=new List<int>();
        if(!(Prop(birth,"defaultEquipItemId") is System.Collections.IEnumerable arr))return;
        foreach(var v in arr){int id=Convert.ToInt32(v);if(id>=0)expected.Add(id);if(expected.Count>8)return;}
        if(!expected.SequenceEqual(resolved)){log.LogInfo("[PCP estimate unavailable] incomplete equipment resolution");return;}
        var baseAttack=Prop(d,"attackBase"); var baseCalc=Prop(d,"attackCalc");
        float hp=(float)ScalarGroup(baseAttack,"attackBase","hitPoint"), speed=(float)ScalarGroup(baseAttack,"attackBase","moveSpeed"), wait=(float)ScalarGroup(baseAttack,"attackBase","attackWait"), min=(float)ScalarGroup(baseCalc,"attackCalc","minBaseDamage"), max=(float)ScalarGroup(baseCalc,"attackCalc","maxBaseDamage");
        var groups=new[]{"attackRatio","sufferDamageRatio","sufferAttackAvoidanceRatio","sufferAvoidRatio","sufferInvalid"};
        var values=groups.Select(g=>ReadEight(d,g)).ToArray();
        float knock=(float)ScalarGroup(baseAttack,"attackBase","knockBackDir"), attackNB=(float)ScalarGroup(baseCalc,"attackCalc","attackNBPower"), sufferNB=(float)ScalarGroup(baseCalc,"attackCalc","sufferNBPower");
        foreach(var mod in modifiers){
            var modAttack=Prop(mod,"attackBase"); var modCalc=Prop(mod,"attackCalc");
            hp+=(float)ScalarGroup(modAttack,"attackBase","hitPoint");
            speed=FactorOrReplace(speed,(float)ScalarGroup(modAttack,"attackBase","moveSpeed"));
            wait=FactorOrReplace(wait,(float)ScalarGroup(modAttack,"attackBase","attackWait"));
            knock*=(float)ScalarGroup(modAttack,"attackBase","knockBackDir");
            min=AddOrFactor(min,(float)ScalarGroup(modCalc,"attackCalc","minBaseDamage"));
            max=AddOrFactor(max,(float)ScalarGroup(modCalc,"attackCalc","maxBaseDamage"));
            attackNB=Math.Max(0f,attackNB+(float)ScalarGroup(modCalc,"attackCalc","attackNBPower"));
            sufferNB=Math.Max(0f,sufferNB+(float)ScalarGroup(modCalc,"attackCalc","sufferNBPower"));
            for(int g=0;g<groups.Length;g++){
                var v=ReadEight(mod,groups[g]);
                for(int i=0;i<8;i++){
                    if(g==4){if(v[i]>=0)values[g][i]=v[i];}
                    else if(v[i]<0)values[g][i]=-v[i];
                    else if(g==1)values[g][i]=Math.Clamp(values[g][i]*v[i],0f,1f);
                    else values[g][i]+=v[i];
                }
            }
        }
        if(verboseDiagnostics)log.LogInfo(FormattableString.Invariant($"[PCP reconstructed correction] id={Prop(birth,"id")}; hp={hp:0.###}; damage={min:0.###}..{max:0.###}; moveSpeed={speed:0.###}; attackWait={wait:0.###}; knockBackDir={knock:0.###}; attackNBPower={attackNB:0.###}; sufferNBPower={sufferNB:0.###}; equipment={string.Join(";",resolved)}; not validated against live unit"));
        if(verboseDiagnostics)for(int g=0;g<groups.Length;g++)log.LogInfo("[PCP reconstructed array] "+groups[g]+"="+ArrayText(values[g]));
        var snapshot=new PreviewSnapshot {
            Unit=ArrayText(Prop(birth,"unitName")), UnitKey=Prop(birth,"unitName") as string, Cost=ArrayText(Prop(birth,"cost")),
            Main=new[]{GameInteger(hp),GameInteger(min)+"–"+GameInteger(max),Fmt(speed),Fmt(wait),Fmt(attackNB),Fmt(sufferNB)},
            Attack=values[0].Take(5).ToArray(), Damage=values[1].Take(7).ToArray(), Avoid=values[3].Take(5).ToArray(), Evade=values[2].Take(7).ToArray(), Immune=values[4].Take(7).ToArray(),
            Gear=resolved.Where(x=>!IsRareAppearanceItem(x)).Select(x=>"#"+x).ToArray(), GearIds=resolved.ToArray(), GearStates=ReadGearStates(birth), BirthColor=ReadBirthColor(birth), SubspeciesId=Convert.ToInt32(Prop(birth,"subspeciesNameId"))
        };
        PreviewPanel.Publish(snapshot);
        if(auditStats){
            string Ratios(float[] a)=>string.Join(",",a.Select(x=>x.ToString("0.####",CultureInfo.InvariantCulture)));
            log.LogInfo(FormattableString.Invariant($"[PCP stats audit] unit={snapshot.UnitKey}; subtype={snapshot.SubspeciesId}; birth={Prop(birth,"id")}; cost={snapshot.Cost}; gear={string.Join(",",snapshot.GearIds)}; states={string.Join(",",snapshot.GearStates)}; hp={hp:0.####}; min={min:0.####}; max={max:0.####}; speed={speed:0.####}; wait={wait:0.####}; attackNB={attackNB:0.####}; sufferNB={sufferNB:0.####}; attack={Ratios(snapshot.Attack)}; damage={Ratios(snapshot.Damage)}; evade={Ratios(snapshot.Evade)}; avoid={Ratios(snapshot.Avoid)}; immune={Ratios(snapshot.Immune)}; reconstructed, not live-unit verified"));
        }
        long namesStarted=Stopwatch.GetTimestamp();
        ReportNames(birth,resolved);
        double namesMs=(Stopwatch.GetTimestamp()-namesStarted)*1000.0/Stopwatch.Frequency;
        if(namesMs>=2)PanelLog(FormattableString.Invariant($"[PCP perf] localization ms={namesMs:0.0}"));

    }
    static int[] ReadGearStates(object birth){
        var ids=Prop(birth,"defaultEquipItemId") as System.Collections.IEnumerable;
        var states=Prop(birth,"defaultEquipState") as System.Collections.IEnumerable;
        if(ids==null||states==null)return Array.Empty<int>();
        var a=ids.Cast<object>().Select(Convert.ToInt32).ToArray();
        var b=states.Cast<object>().Select(Convert.ToInt32).ToArray();
        return a.Select((id,i)=>new {id,i}).Where(x=>x.id>=0).Select(x=>x.i<b.Length?b[x.i]:0).ToArray();
    }
    static float[] ReadBirthColor(object birth){
        var result=new[]{1f,1f,1f,1f};
        if(Prop(birth,"rgba") is System.Collections.IEnumerable values){int i=0;foreach(var value in values){if(i>=4)break;result[i++]=Convert.ToSingle(value)/255f;}}
        return result;
    }
    static string GameInteger(float x)=>Math.Truncate(x).ToString("0",CultureInfo.InvariantCulture);
    static string Fmt(float x)=>x.ToString("0.##",CultureInfo.InvariantCulture);
    static float FactorOrReplace(float a,float b)=>b<0?-b:a*b;
    static float AddOrFactor(float a,float b)=>b<0?a*(-b):a+b;
    static float[] ReadEight(object d,string group){
        var raw=Prop(Prop(d,group),group=="sufferInvalid"?"isInvalid":"ratio");
        var result=new float[8];
        if(raw is Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float> floats){
            if(floats.Length!=8)throw new InvalidOperationException("array length "+group);
            for(int i=0;i<8;i++){float f=floats[i];if(float.IsNaN(f)||float.IsInfinity(f))throw new InvalidOperationException("nonfinite "+group);result[i]=f;}
            return result;
        }
        if(raw is Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int> ints){
            if(ints.Length!=8)throw new InvalidOperationException("array length "+group);
            for(int i=0;i<8;i++)result[i]=ints[i];
            return result;
        }
        if(!(raw is System.Collections.IEnumerable arr))throw new InvalidOperationException("missing "+group);
        int count=0;
        foreach(var x in arr){if(count==8)throw new InvalidOperationException("array too long "+group);float f=Convert.ToSingle(x,CultureInfo.InvariantCulture);if(float.IsNaN(f)||float.IsInfinity(f))throw new InvalidOperationException("nonfinite "+group);result[count++]=f;}
        if(count!=8)throw new InvalidOperationException("array length "+group);return result;
    }
    static List<string> cachedUnitNames;
    static readonly Dictionary<int,string> cachedGearNames=new Dictionary<int,string>();
    internal static void ClearNameCache(){cachedUnitNames=null;cachedGearNames.Clear();}
    // These observed default rare-species helmets are intrinsic appearance/stat items.
    static bool IsRareAppearanceItem(int id)=>id>=170&&id<=173;
    static void ReportNames(object birth,List<int> resolved){
        try {
            var labo=typeof(P1.LaboCommon).GetMethod("getInstance",BindingFlags.Public|BindingFlags.Static,null,Type.EmptyTypes,null)?.Invoke(null,null);
            if(labo==null)return;
            if(cachedUnitNames==null){
                var names=Read(labo,"get_getUnitNameMsgs") as System.Collections.IEnumerable;
                if(names!=null){var entries=new List<string>();foreach(var x in names){if(entries.Count>=256)break;entries.Add(Convert.ToString(x));}if(entries.Count>0)cachedUnitNames=entries;}
            }
            var list=cachedUnitNames;
            if(list!=null){
                int u=Convert.ToInt32(Prop(birth,"unitNameId")), r=Convert.ToInt32(Prop(birth,"subspeciesNameId"));
                string unit=u>=0&&u<list.Count?list[u]:null;
                string subtype=r>=0&&r<list.Count?list[r]:null;
                PreviewLanguage.ObserveUnitName(unit);
                PreviewPanel.Names(unit,subtype);
                if(verboseDiagnostics)log.LogInfo("[PCP name candidates] unit="+(u>=0&&u<list.Count?list[u]:"?")+"; subtype="+(r>=0&&r<list.Count?list[r]:"?")+"; count="+list.Count);
            }
            var lm=Read(labo,"getLocalizeManager");var op=ExistingItemOperator();if(lm==null||op==null)return;
            var get=lm.GetType().GetMethod("getStringFromIndex",Instance,null,new[]{typeof(uint)},null);
            var item=op.GetType().GetMethod("getItemParam",Instance,null,new[]{typeof(int)},null);
            if(get==null||item==null)return;
            var gear=new List<string>();
            foreach(int id in resolved){if(IsRareAppearanceItem(id))continue;if(cachedGearNames.TryGetValue(id,out var cached)){gear.Add(cached);continue;}var p=item.Invoke(op,new object[]{id});var n=Prop(p,"nameId");if(n==null){gear.Add(PreviewLanguage.ItemFallback(id));continue;}int index=Convert.ToInt32(n);var label=index>=0?Convert.ToString(get.Invoke(lm,new object[]{(uint)index})):null;if(verboseDiagnostics)log.LogInfo("[PCP localized item] id="+id+"; name="+label);if(!string.IsNullOrWhiteSpace(label)&&!label.Contains("перевод не требуется",StringComparison.OrdinalIgnoreCase)&&!label.Contains("translation not required",StringComparison.OrdinalIgnoreCase)){gear.Add(label);cachedGearNames[id]=label;}else gear.Add(PreviewLanguage.ItemFallback(id));}
            PreviewPanel.Gear(gear.ToArray());
        }catch(Exception e){log.LogWarning("[PCP names optional] "+e.GetBaseException().Message);}
    }
}

// Managed-only localization: no additional IL2CPP calls or native hooks.
internal static class PreviewLanguage {
    static bool automatic=true;
    static bool russian=false;
    internal static bool Russian=>russian;
    internal static void Configure(string value){
        string mode=(value??"Auto").Trim();
        automatic=!string.Equals(mode,"Russian",StringComparison.OrdinalIgnoreCase)&&!string.Equals(mode,"English",StringComparison.OrdinalIgnoreCase);
        russian=automatic?CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ru":string.Equals(mode,"Russian",StringComparison.OrdinalIgnoreCase);
    }
    internal static void ObserveUnitName(string value){
        if(!automatic||string.IsNullOrWhiteSpace(value))return;
        bool letters=false;
        foreach(char c in value){if(c>='\u0400'&&c<='\u052f'){russian=true;return;}if(char.IsLetter(c))letters=true;}
        if(letters)russian=false;
    }
    internal static string Text(string ru,string en)=>russian?ru:en;
    internal static string ItemFallback(int id)=>id>=170&&id<=180?Text("Шлем редкого вида","Rare helmet"):Text("Предмет #","Item #")+id;
}
