using System;
using System.Reflection;
using System.Linq;

// Read-only catalog inspection plus explicit F9 load/free test.
internal static class ModelResourceProbe {
    static bool inspected;
    // Detailed asset enumeration is useful for diagnostics, not the normal preview hot path.
    static bool DetailedAssetDiagnostics=>CreationPreviewPlugin.VerboseDiagnostics;
    internal static void Register(string name) { }
    internal static void CheckPending() { }
    static void Log(string message) => CreationPreviewPlugin.PanelLog("[PCP catalog] "+message);
    static readonly System.Collections.Generic.Dictionary<(Type,string),MethodInfo> readMethods=new System.Collections.Generic.Dictionary<(Type,string),MethodInfo>();
    static object Read(object obj,string name) {
        if(obj==null)return null;
        var key=(obj.GetType(),name);
        if(!readMethods.TryGetValue(key,out var method)){method=key.Item1.GetMethod(name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance,null,Type.EmptyTypes,null);readMethods[key]=method;}
        return method?.Invoke(obj,null);
    }
    internal static void InspectCatalog(){
        if(inspected)return;
        inspected=true;
        var asm=typeof(P1.LaboCommon).Assembly;
        var manager=asm.GetType("P1.Media.MediaManager");
        if(manager==null){Log("manager type missing");return;}
        var methods=new[]{"Load","Loads","LoadAsync","LoadsAsync","LoadModel","LoadModels","GetLoadedModel","AddAssets","get_ActorPac","get__loadedAssets","get_IDENTIFY_NAMES","get_IGNORE_MODELS"};
        foreach(var m in manager.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance|BindingFlags.DeclaredOnly).Where(m=>methods.Contains(m.Name))) {
            try{Log("method="+m+"; RVA="+CreationPreviewPlugin.NativeRva(m).ToString("X"));}
            catch(Exception e){Log("metadata error="+e.GetBaseException().Message);}
        }
        try{
            var instance=CreationPreviewPlugin.FindMediaManager();
            foreach(var getter in new[]{"get_ActorPac","get_UnitBasePac","get_UnitSquadPac","get_ColonyPac","get__loadedAssets"}){
                try{
                    var obj=Read(instance,getter);
                    Log(getter+"; type="+(obj?.GetType().FullName??"null")+"; count="+(Read(obj,"get_Count")?.ToString()??"n/a"));
                    if(getter!="get__loadedAssets" && obj!=null){
                        var bytes=Read(obj,"get_Bytes");
                        Log(getter+"; bytes="+(Read(bytes,"get_Length")?.ToString()??bytes?.GetType().FullName??"null"));
                    }
                }catch(Exception e){Log(getter+" error="+e.GetBaseException().Message);}
            }
        }catch(Exception e){Log("manager read error="+e.GetBaseException().Message);}
        try{
            var resources=typeof(UnityEngine.Resources);
            var find=resources.GetMethods(BindingFlags.Public|BindingFlags.Static).FirstOrDefault(m=>m.Name=="FindObjectsOfTypeAll" && m.IsGenericMethodDefinition && m.GetGenericArguments().Length==1 && m.GetParameters().Length==0);
            if(find==null){Log("FindObjectsOfTypeAll generic unavailable");return;}
            foreach(string name in new[]{"ModelAsset","PacAsset"}){
                try{
                    var type=asm.GetType(name);
                    if(type==null || !typeof(UnityEngine.Object).IsAssignableFrom(type)){Log(name+" type unavailable");continue;}
                    var list=find.MakeGenericMethod(type).Invoke(null,null);
                    var length=Convert.ToInt32(Read(list,"get_Length")??0);
                    Log(name+" count="+length);
                    var get=list?.GetType().GetMethod("get_Item",new[]{typeof(int)});
                    if(get==null){Log(name+" indexer unavailable; array="+list?.GetType().FullName);continue;}
                    for(int i=0;i<Math.Min(length,512);i++){
                        var item=get.Invoke(list,new object[]{i}) as UnityEngine.Object;
                        if(item!=null)Log(name+"["+i+"]="+item.name);
                    }
                }catch(Exception e){Log(name+" scan error="+e.GetBaseException().Message);}
            }
        }catch(Exception e){Log("resource scan error="+e.GetBaseException().Message);}
        Log("inspection finished; no explicit load/free calls");
    }
    static bool attempted;
    static int loadRetries;
    static float retryAt;
    static void RetryResource(string reason){
        if(loadRetries>=8){Log("body resource retry limit reached: "+reason);return;}
        loadRetries++;retryAt=UnityEngine.Time.realtimeSinceStartup+.25f;attempted=false;
        Log("body resource pending; retry="+loadRetries+"/8; "+reason);
    }
    static bool kibaMove=true;
    static bool kibaNativeDraw=false;
    static bool kibaBodyOnly=false, kibaNodesLogged=false;
    internal static void ToggleKibaBodyOnly(){
        if(currentUnit!="unit006_01_01")return;
        kibaBodyOnly=!kibaBodyOnly;
        kibaNodesLogged=false;
        Log("Kiba body-only comparison="+kibaBodyOnly);
    }
    static void LogKibaNodes(){
        if(!DetailedAssetDiagnostics || currentUnit!="unit006_01_01" || kibaNodesLogged)return;
        kibaNodesLogged=true;
        try{
            if(!(Read(clone,"get_mtx_") is UnityEngine.Matrix4x4 parent))return;
            var byRef=typeof(UnityEngine.Matrix4x4).MakeByRefType();
            foreach(string node in new[]{"hbody","htail","hlegb","hlegf","option","body","eye"}){
                try{
                    int index=Convert.ToInt32(Invoke(clone,"getNodeIdx",new[]{typeof(string)},node));
                    if(index<0 || index>=Convert.ToInt32(Read(clone,"getNodeCount")))continue;
                    var value=ResolveSocket(new GearPart{Node=node,NodeIndex=index,Logged=true},byRef);
                    Log("Kiba rig node="+node+"; relative="+(parent.inverse*value));
                }catch(Exception e){Log("Kiba rig node="+node+"; error="+e.GetBaseException().Message);}
            }
        }catch(Exception e){Log("Kiba rig inspection="+e.GetBaseException().Message);}
    }
    internal static void ToggleKibaDraw(){
        if(currentUnit!="unit006_01_01")return;
        kibaNativeDraw=!kibaNativeDraw;
        hasDrawTransform=false;
        Log("Kiba draw comparison: native camera helper every frame="+kibaNativeDraw);
    }
    internal static void ToggleKibaMotion(){
        if(currentUnit!="unit006_01_01")return;
        kibaMove=!kibaMove;
        Log("Kiba pose comparison: requested motion="+(kibaMove?2:1));
        StopAnimation();
        TestVerifiedPath();
    }
    static string currentUnit;
    // Keep only preview-owned body wrappers, scoped to the current birth menu.
    sealed class CachedBody { internal object Model, Asset; internal float Scale; internal GearPart[] Gear; }
    static readonly System.Collections.Generic.Dictionary<string,CachedBody> bodyCache=new System.Collections.Generic.Dictionary<string,CachedBody>();
    static string BodyCacheKey => currentUnit+":"+((currentUnit=="unit006_01_01" && !kibaMove)?1:2);
    static void ParkBody(){
        if(clone==null || source==null || renderFailed || string.IsNullOrEmpty(currentUnit))return;
        if(bodyCache.Count>=8 && !bodyCache.ContainsKey(BodyCacheKey))bodyCache.Clear();
        bodyCache[BodyCacheKey]=new CachedBody{Model=clone,Asset=source,Scale=baseScale,Gear=gearParts.Where(p=>!p.Failed && !p.MotionFailed && p.Model!=null).ToArray()};
        Log("body cache parked; unit="+currentUnit+"; count="+bodyCache.Count);
    }
    static bool RestoreBody(){
        if(!bodyCache.TryGetValue(BodyCacheKey,out var cached)){Log("body cache miss; unit="+currentUnit+"; count="+bodyCache.Count);return false;}
        bodyCache.Remove(BodyCacheKey);
        try{
            if(!(Read(cached.Model,"isValid") is bool valid) || !valid){Log("body cache rejected: invalid model; unit="+currentUnit);return false;}
            if(Read(cached.Asset,"IsReady") is bool ready && !ready){Log("body cache rejected: resource not ready; unit="+currentUnit);return false;}
            clone=cached.Model;source=cached.Asset;
            gearParts.Clear();
            if(cached.Gear!=null)foreach(var part in cached.Gear){
                try{
                    if(!(Read(part.Model,"isValid") is bool gearValid) || !gearValid)continue;
                    if(Read(part.Asset,"IsReady") is bool gearReady && !gearReady)continue;
                    part.MatrixSampled=false;part.MatrixSamples=0;
                    gearParts.Add(part);
                }catch(Exception e){Log("gear cache rejected: "+e.GetBaseException().Message);}
            }
            Log("gear cache candidates="+gearParts.Count+"; unit="+currentUnit);
            baseScale=modelScale=cached.Scale;fitFrames=0;ResetPodium();
            loadRetries=0;retryAt=0f;samples=9;advanced=true;
            animationStart=nextSample=UnityEngine.Time.realtimeSinceStartup;
            Log("body cache hit; unit="+currentUnit);
            return true;
        }catch(Exception e){clone=null;source=null;Log("body cache rejected: "+e.GetBaseException().Message);return false;}
    }
    static readonly System.Collections.Generic.Dictionary<string,object> sources=new System.Collections.Generic.Dictionary<string,object>();
    internal static void EnsureUnit(string key){
        if(string.IsNullOrEmpty(key) || !key.StartsWith("unit",StringComparison.Ordinal) || key.Length!=13)return;
        if(currentUnit!=key){ParkBody();ResetAnimation();currentUnit=key;kibaNodesLogged=false;kibaBodyOnly=false;}
        TestVerifiedPath();
    }
    static readonly System.Collections.Generic.Dictionary<int,string> gearKeys=new System.Collections.Generic.Dictionary<int,string>();
    static readonly System.Collections.Generic.Dictionary<int,string> gearNames=new System.Collections.Generic.Dictionary<int,string>();
    sealed class GearPart { internal object Model, Asset; internal string Node, Path; internal bool Logged, Failed; internal int Priority, NodeIndex, Slot; internal bool RareFront, RarePhaseLogged; internal float MotionEnd; internal bool MotionFailed, MotionLogged, MatrixSampled; internal UnityEngine.Matrix4x4 FirstMatrix; internal int MatrixSamples; internal bool AnchorChecked, AnchorValid; internal UnityEngine.Matrix4x4 AnchorInverse; }
    static readonly System.Collections.Generic.List<GearPart> gearParts=new System.Collections.Generic.List<GearPart>();
    static string gearSignature;
    static int[] lastGearIds,lastGearStates;
    static readonly System.Collections.Generic.HashSet<string> describedBodyPaths=new System.Collections.Generic.HashSet<string>();
    static readonly System.Collections.Generic.HashSet<string> describedGearPaths=new System.Collections.Generic.HashSet<string>();
    internal static void RegisterGear(int id,string name,string key){if(!string.IsNullOrEmpty(name))gearNames[id]=name;if(!string.IsNullOrEmpty(key))gearKeys[id]=key;}
    static GearPart[] pendingPreviousParts;
    static int pendingGearSlot, pendingReused, pendingCreated, lastGearStepFrame=-1;
    internal static bool EnsureGear(int[] ids, int[] states){
        if(!Rendering || ids==null)return true;
        if(!ReferenceEquals(ids,lastGearIds)||!ReferenceEquals(states,lastGearStates)){
            lastGearIds=ids;lastGearStates=states;
            string signature=currentUnit+":"+string.Join(",",ids)+":"+string.Join(",",states??Array.Empty<int>());
            if(signature!=gearSignature){
                pendingPreviousParts=gearParts.Concat(pendingPreviousParts??Array.Empty<GearPart>()).Distinct().ToArray();
                pendingGearSlot=0;pendingReused=0;pendingCreated=0;
                gearSignature=signature;activeFitKey=null;InvalidateRender();depthOrderLogged=false;gearParts.Clear();modelScale=baseScale;fitFrames=0;ResetPodium();hasDrawTransform=false;
            }
        }
        if(pendingPreviousParts==null)return true;
        if(lastGearStepFrame==UnityEngine.Time.frameCount)return false;
        lastGearStepFrame=UnityEngine.Time.frameCount;
        long gearStepStart=System.Diagnostics.Stopwatch.GetTimestamp();
        var previousParts=pendingPreviousParts;
        var asm=typeof(P1.LaboCommon).Assembly;
        var manager=asm.GetType("P1.Media.MediaManager",true);
        var category=asm.GetType("P1.Media.MediaCategory",true);
        var load=manager.GetMethod("LoadModel",BindingFlags.Public|BindingFlags.Static,null,new[]{typeof(string),category},null);
        // Process cheap cached slots together; yield before starting another expensive slot.
        int firstSlot=pendingGearSlot;
        for(int slot=pendingGearSlot;slot<ids.Length;slot++){
            if(slot>firstSlot && (System.Diagnostics.Stopwatch.GetTimestamp()-gearStepStart)*1000.0/System.Diagnostics.Stopwatch.Frequency>=4.0)break;
            pendingGearSlot=slot+1;
            int id=ids[slot];
            try{
                if(!gearNames.TryGetValue(id,out string filename))continue;
                string key=filename.EndsWith(".bnd",StringComparison.OrdinalIgnoreCase)?filename.Substring(0,filename.Length-4):filename;
                // Experimental mount attachment: the Kiba rig contains an option node.
                string node=key.StartsWith("hlm006_1_")?"option":key.StartsWith("hlm000_")?"helm":key.StartsWith("wpn")?"weapon":key.StartsWith("sld")?"shield":null;
                if(node==null){Log("gear skipped; unknown attachment="+key);continue;}
                int state=states!=null && slot<states.Length?states[slot]:0;
                bool rareHelmet=node=="helm" && state==1;
                int index=Convert.ToInt32(Invoke(clone,"getNodeIdx",new[]{typeof(string)},node));
                int nodeCount=Convert.ToInt32(Read(clone,"getNodeCount"));
                // Formation reference: intrinsic helmets hlm010/011/012_01 use the
                // center node matrix (including Z=+2), not the animated helm socket.
                // Use the existing socket API and keep the original fallback if absent.
                if(rareHelmet){
                    int center=Convert.ToInt32(Invoke(clone,"getNodeIdx",new[]{typeof(string)},"center"));
                    if(center>=0 && center<nodeCount){
                        node="center";index=center;
                        Log("rare helmet socket: helm -> center; id="+id+"; index="+index);
                    }else Log("rare helmet center missing; retaining helm; id="+id);
                }
                // Tate's rig has option rather than shield. Try the game's named option socket
                // only for this known class, preserving the original shield socket when present.
                if((index<0 || index>=nodeCount) && node=="shield" && currentUnit=="unit003_01_01"){
                    var unitType=asm.GetType("P1.Game.Unit.UnitModel",true);
                    var getter=unitType.GetMethod("get_optionNodeName_g",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static,null,Type.EmptyTypes,null);
                    string candidate=getter?.Invoke(null,null) as string;
                    if(!string.IsNullOrEmpty(candidate)){
                        int candidateIndex=Convert.ToInt32(Invoke(clone,"getNodeIdx",new[]{typeof(string)},candidate));
                        if(candidateIndex>=0 && candidateIndex<nodeCount){
                            Log("Tate shield socket: shield -> "+candidate+"; index="+candidateIndex+"; id="+id);
                            node=candidate;index=candidateIndex;
                        }
                    }
                }
                if(index<0 || index>=nodeCount){Log("gear skipped; node missing="+node);continue;}
                string path=gearKeys.TryGetValue(id,out string nativeKey)?"P1/"+nativeKey:"P1/stage/"+key+".gxx";
                int priority=rareHelmet?2:node=="weapon"?-3:node=="helm"?-1:node=="option"?1:0;
                var reusable=previousParts.FirstOrDefault(p=>p.Slot==slot && p.Path==path && p.Node==node && p.NodeIndex==index && !p.Failed && !p.MotionFailed && p.Model!=null);
                if(reusable!=null){
                    reusable.Priority=priority;reusable.RareFront=rareHelmet;reusable.RarePhaseLogged=false;
                    gearParts.Add(reusable);
                    pendingReused++;
                    continue;
                }
                if(!sources.TryGetValue(path,out var asset)){asset=load.Invoke(null,new object[]{path,Enum.Parse(category,"None")});if(asset!=null)sources[path]=asset;}
                bool describeGear=DetailedAssetDiagnostics && describedGearPaths.Add(path);
                Log("gear load="+path+"; node="+node+"; success="+(asset!=null));
                if(asset==null)continue;
                var part=Activator.CreateInstance(clone.GetType());
                Invoke(part,"setModel",new[]{asset.GetType()},asset);
                if(!(Read(part,"isValid") is bool valid)||!valid)continue;
                float motionEnd=0f;
                uint motionCount=Convert.ToUInt32(Read(asset,"getMotionCount")??0);
                uint gearMotion=0;
                try{
                    // Inspect actual motion slots, not only the default pose at index zero.
                    uint bodyMotion=Convert.ToUInt32(Read(clone,"getMotionId")??0);
                    float defaultEnd=0f, matchingEnd=0f;
                    // Only slot zero and the matching body slot affect selection.
                    // Preserve the original 256-slot limit and optional full diagnostics.
                    var slots=describeGear
                        ? Enumerable.Range(0,(int)Math.Min(motionCount,256u)).Select(i=>(uint)i)
                        : new uint[]{0u,bodyMotion}.Distinct().Where(i=>i<Math.Min(motionCount,256u));
                    foreach(uint m in slots){
                        float e=Convert.ToSingle(Invoke(asset,"getEndFrame",new[]{typeof(uint)},m));
                        if(describeGear)Log("gear motion slot="+m+"; end="+e+"; path="+path);
                        if(float.IsNaN(e)||float.IsInfinity(e)||e<=0f)continue;
                        if(m==0)defaultEnd=e;
                        if(m==bodyMotion)matchingEnd=e;
                    }
                    // Only use a matching body slot or the original default.
                    // Other slots may be attack/death animations; log them without guessing.
                    if(matchingEnd>0f)gearMotion=bodyMotion;
                    if(motionCount>0){
                        Invoke(part,"setMotion",new[]{typeof(uint),typeof(bool)},gearMotion,true);
                        Invoke(part,"calcMotion",Type.EmptyTypes);
                        motionEnd=Convert.ToSingle(Read(part,"getEndFrame")??0f);
                        if(float.IsNaN(motionEnd)||float.IsInfinity(motionEnd)||motionEnd<=0f)motionEnd=0f;
                    }
                    Log("gear motion selection="+gearMotion+"; count="+motionCount+"; body="+bodyMotion+"; defaultEnd="+defaultEnd+"; matchingEnd="+matchingEnd+"; path="+path);
                }catch(Exception e){
                    motionEnd=0f;
                    Log("gear motion inspection failed="+path+"; "+e.GetBaseException().Message);
                }
                Log("gear motion length="+motionEnd+"; path="+path);
                var gear=new GearPart{Model=part,Asset=asset,Node=node,Path=path,Priority=priority,RareFront=rareHelmet,NodeIndex=index,Slot=slot,MotionEnd=motionEnd};
                Log("gear priority="+priority+"; state="+state+"; node="+node);
                // Native organization matrices already contain the parent transform.
                gearParts.Add(gear);
                pendingCreated++;
                if(describeGear)try{
                    int nodes=Convert.ToInt32(Read(part,"getNodeCount")??0);
                    for(uint j=0;j<Math.Min(nodes,64);j++)Log("gear local node="+key+"; "+j+"="+Invoke(part,"getNodeName",new[]{typeof(uint)},j));
                }catch(Exception e){Log("gear node inspection="+e.GetBaseException().Message);}
            }catch(Exception e){Log("gear setup error id="+id+"; "+e.GetBaseException());}
        }
        Log("[PCP perf] gear step slot="+pendingGearSlot+"/"+ids.Length+"; ms="+((System.Diagnostics.Stopwatch.GetTimestamp()-gearStepStart)*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture));
        if(pendingGearSlot<ids.Length)return false;
        Log("gear refresh; reused="+pendingReused+"; created="+pendingCreated+"; total="+gearParts.Count);
        pendingPreviousParts=null;
        return true;
    }
    // Use the same normalized pose as the body; never advance between render passes.
    static void SyncGearMotion(float phase){
        foreach(var part in gearParts){
            if(part.Failed || part.MotionFailed || part.MotionEnd<=0f)continue;
            try{
                float frame=phase*part.MotionEnd;
                Invoke(part.Model,"setMotionFrame",new[]{typeof(float)},frame);
                Invoke(part.Model,"calcMotion",Type.EmptyTypes);
                if(!part.MotionLogged && phase>.1f){
                    part.MotionLogged=true;
                    Log("gear sync="+part.Path+"; phase="+phase+"; target="+frame+"; actual="+Read(part.Model,"getMotionFrame"));
                }
            }catch(Exception e){
                part.MotionFailed=true;
                Log("gear sync disabled="+part.Path+"; "+e.GetBaseException().Message);
            }
        }
    }
    static MethodInfo indexedSocket, guGet, guSet;
    static bool socketChecked, guChecked, guDisabled, guLogged;
    static UnityEngine.Matrix4x4 ResolveSocket(GearPart part,Type byRef){
        if(!socketChecked){
            socketChecked=true;
            foreach(var m in clone.GetType().GetMethods(BindingFlags.Public|BindingFlags.Instance)){
                var a=m.GetParameters();
                if(m.Name!="getNodeMtx"||a.Length!=2||a[1].ParameterType!=byRef||m.ReturnType!=typeof(UnityEngine.Matrix4x4)||
                   (a[0].ParameterType!=typeof(uint)&&a[0].ParameterType!=typeof(int)))continue;
                if(CreationPreviewPlugin.NativeRva(m)==0x88A2C0){indexedSocket=m;break;}
            }
            Log("native indexed socket verified="+(indexedSocket!=null));
        }
        if(indexedSocket!=null){
            object idx=indexedSocket.GetParameters()[0].ParameterType==typeof(uint)?(object)(uint)part.NodeIndex:(object)part.NodeIndex;
            var args=new object[]{idx,UnityEngine.Matrix4x4.identity};
            var result=indexedSocket.Invoke(clone,args);
            if(result is UnityEngine.Matrix4x4 ret && args[1] is UnityEngine.Matrix4x4 mat){
                if(DetailedAssetDiagnostics && !part.Logged)Log("indexed socket="+part.Node+"; index="+part.NodeIndex+"; return matches ref="+ret.Equals(mat));
                return mat;
            }
        }
        var fallback=Invoke(clone,"getNodeMtx",new[]{typeof(string),byRef},part.Node,UnityEngine.Matrix4x4.identity);
        if(fallback is UnityEngine.Matrix4x4 value)return value;
        throw new InvalidOperationException("node matrix unavailable");
    }
    // Organization.Unit.render (A19C40) saves GU status, sets bit 5, then restores it.
    // Public libgu methods verified against the supplied, hash-gated GameAssembly.
    static bool TryEnterOrganizationState(out object previous){
        previous=null;
        if(guDisabled)return false;
        try{
            if(!guChecked){
                guChecked=true;
                var t=ResolveGuType();
                if(t==null)throw new TypeLoadException("libgu");
                var flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static;
                guGet=t.GetMethod("sceGuGetAllStatus",flags,null,Type.EmptyTypes,null);
                if(guGet==null||(guGet.ReturnType!=typeof(int)&&guGet.ReturnType!=typeof(uint))||CreationPreviewPlugin.NativeRva(guGet)!=0xB92820)
                    throw new InvalidOperationException("GU getter signature/RVA mismatch");
                guSet=t.GetMethod("sceGuSetAllStatus",flags,null,new[]{guGet.ReturnType},null);
                if(guSet==null||guSet.ReturnType!=typeof(void)||CreationPreviewPlugin.NativeRva(guSet)!=0xB92880)
                    throw new InvalidOperationException("GU setter signature/RVA mismatch");
            }
            previous=guGet.Invoke(null,null);
            object next=previous is uint u?(object)(u|32u):(object)(((int)previous)|32);
            guSet.Invoke(null,new[]{next});
            if(!guLogged){guLogged=true;Log("organization GU scope active; original="+previous+"; preview="+next);}
            return true;
        }catch(Exception e){
            if(previous!=null && guSet!=null)try{guSet.Invoke(null,new[]{previous});}catch(Exception restore){Log("GU restore failed="+restore.GetBaseException().Message);}
            previous=null;guDisabled=true;Log("organization GU scope unavailable; fallback="+e.GetBaseException().Message);return false;
        }
    }
    static void LeaveOrganizationState(object previous){
        if(previous==null)return;
        try{guSet.Invoke(null,new[]{previous});}
        catch(Exception e){guDisabled=true;renderFailed=true;Log("GU restore failed; preview disabled="+e.GetBaseException().Message);}
    }
    // Native Organization.Unit.render passes node translation Z into addRenderItem.
    // Use ascending Z (rear negative, front positive), with legacy priority for ties.
    static bool depthOrderLogged;
    static void LogRareTopology(string label,object model){
        try{
            int count=Convert.ToInt32(Read(model,"getNodeCount")??0);
            var names=new System.Collections.Generic.List<string>();
            for(uint i=0;i<Math.Min(count,64);i++)
                names.Add(Convert.ToString(Invoke(model,"getNodeName",new[]{typeof(uint)},i)));
            Log("rare resource topology; unit="+currentUnit+"; subtype="+subspeciesId+"; resource="+label+"; count="+count+"; nodes="+string.Join(",",names));
        }catch(Exception e){Log("rare resource topology unavailable; resource="+label+"; "+e.GetBaseException().Message);}
    }
    static void DrawGearPart(GearPart part,UnityEngine.Matrix4x4 mat,object parent){
        var byRef=typeof(UnityEngine.Matrix4x4).MakeByRefType();
        try{
                // Native organization reference: equipment matrix equals body node world matrix.
                // Do not apply a second socket inverse.
                var drawMatrix=mat;
                if(DetailedAssetDiagnostics && !part.Logged)Log("gear parent pose="+parent+"; node world pose="+mat+"; applied pose="+drawMatrix);
                Invoke(part.Model,"setMtx",new[]{byRef},drawMatrix);
                // Rebuild the static gear pose after applying the current attachment transform.
                Invoke(part.Model,"calcMotion",Type.EmptyTypes);
                if(DetailedAssetDiagnostics && !part.Logged){
                    Log("gear post-transform pose recalculated="+part.Path+"; stored matrix="+Read(part.Model,"get_mtx_"));
                }
                Invoke(part.Model,"setColor",new[]{typeof(float),typeof(float),typeof(float),typeof(float)},1f,1f,1f,1f);
                Invoke(part.Model,"setFogAlpha",new[]{typeof(float)},1f);
                Invoke(part.Model,"render",Type.EmptyTypes);
                if(!part.Logged){
                    part.Logged=true;
                    if(DetailedAssetDiagnostics)Log("gear render="+part.Path+"; node="+part.Node+"; matrix="+mat);
                    // Read-only diagnostic: use matrices already acquired by the render path.
                    // No native camera or matrix inversion calls; log once per part instance.
                    if(DetailedAssetDiagnostics && part.RareFront && parent is UnityEngine.Matrix4x4 body){
                        // Compare resource topology against the existing formation reference.
                        // This executes once per rare part and uses the already established node API.
                        LogRareTopology("body",clone);
                        LogRareTopology(part.Path,part.Model);
                        Log("rare pose audit; unit="+currentUnit+"; subtype="+subspeciesId+"; path="+part.Path+"; socket="+part.Node+"; bodyColor="+BirthPackedColor().ToString("X8")+"; body="+body+"; gear="+drawMatrix);
                    }
                }
                // Compare at the phase captured by OrganizationProbe (frame 3.5 of 15).
                // Only managed arithmetic on matrices already available in the draw path.
                if(DetailedAssetDiagnostics && part.RareFront && !part.RarePhaseLogged && parent is UnityEngine.Matrix4x4 phaseBody &&
                    Math.Abs(lastPreviewMotionTarget-3.5f)<=0.5f && Math.Abs(phaseBody.m11)>0.0001f && Math.Abs(phaseBody.m00)>0.0001f){
                    part.RarePhaseLogged=true;
                    Log("rare phase audit; unit="+currentUnit+"; subtype="+subspeciesId+"; path="+part.Path+
                        "; frameTarget="+lastPreviewMotionTarget+"; localX="+((drawMatrix.m03-phaseBody.m03)/phaseBody.m00)+
                        "; localY="+((drawMatrix.m13-phaseBody.m13)/phaseBody.m11)+"; localZ="+(drawMatrix.m23-phaseBody.m23)+
                        "; scaleX="+(drawMatrix.m00/phaseBody.m00)+"; scaleY="+(drawMatrix.m11/phaseBody.m11)+
                        "; body="+phaseBody+"; gear="+drawMatrix);
                }
                if(DetailedAssetDiagnostics && !part.MatrixSampled && !freezePreview){
                    if(part.MatrixSamples==0)part.FirstMatrix=mat;
                    if(++part.MatrixSamples>=30 || !part.FirstMatrix.Equals(mat)){
                        part.MatrixSampled=true;
                        Log("gear attachment sample="+part.Path+"; node="+part.Node+"; changed="+(!part.FirstMatrix.Equals(mat))+"; samples="+part.MatrixSamples);
                    }
                }
        }catch(Exception e){part.Failed=true;Log("gear render error="+part.Path+"; "+e.GetBaseException());}
    }
    static void DrawGear(bool behind){
        if(currentUnit=="unit006_01_01" && kibaBodyOnly)return;
        var byRef=typeof(UnityEngine.Matrix4x4).MakeByRefType();
        var parent=Read(clone,"get_mtx_");
        if(!(parent is UnityEngine.Matrix4x4))return;
        foreach(var part in gearParts.OrderBy(p=>p.Priority)){
            if(part.Failed || (part.Priority<0)!=behind)continue;
            try{DrawGearPart(part,ResolveSocket(part,byRef),parent);}
            catch(Exception e){part.Failed=true;Log("gear socket error="+part.Path+"; "+e.GetBaseException());}
        }
    }
    static bool DrawSortedPose(){
        if(!(Read(clone,"get_mtx_") is UnityEngine.Matrix4x4 parent))return false;
        var byRef=typeof(UnityEngine.Matrix4x4).MakeByRefType();
        var items=new System.Collections.Generic.List<(GearPart Part,UnityEngine.Matrix4x4 Matrix,float Depth,int Tie)>();
        if(float.IsNaN(parent.m23)||float.IsInfinity(parent.m23))return false;
        items.Add((null,parent,parent.m23,0));
        if(currentUnit=="unit006_01_01" && kibaBodyOnly){Invoke(clone,"render",Type.EmptyTypes);return true;}
        foreach(var part in gearParts){
            if(part.Failed)continue;
            try{
                var mat=ResolveSocket(part,byRef);
                // Original formation captures put built-in rare helmets at priority +2, in front of the body.
                float depth=part.RareFront?parent.m23+2f:mat.m23;
                if(float.IsNaN(depth)||float.IsInfinity(depth))depth=parent.m23+part.Priority;
                items.Add((part,mat,depth,part.Priority));
            }catch(Exception e){part.Failed=true;Log("gear socket error="+part.Path+"; "+e.GetBaseException());}
        }
        var ordered=items.OrderBy(i=>i.Depth).ThenBy(i=>i.Tie).ToArray();
        if(!depthOrderLogged){depthOrderLogged=true;Log("dynamic Z order="+string.Join("; ",ordered.Select(i=>(i.Part==null?"body":i.Part.Node)+"="+i.Depth+" (relative="+(i.Depth-parent.m23)+")")));}
        foreach(var item in ordered){
            if(item.Part==null)Invoke(clone,"render",Type.EmptyTypes);
            else DrawGearPart(item.Part,item.Matrix,parent);
        }
        return true;
    }
    static float[] birthColor=new[]{1f,1f,1f,1f};
    static uint BirthPackedColor(){
        uint packed=0;
        for(int i=0;i<4;i++)packed|=(uint)Math.Max(0,Math.Min(255,(int)Math.Round(birthColor[i]*255f)))<<(8*i);
        return packed;
    }
    static object colorClone;
    static uint lastBirthPacked;
    static bool colorAuditReady;
    static void ApplyBirthColor(){
        uint wanted=BirthPackedColor();
        Invoke(clone,"setColor",new[]{typeof(float),typeof(float),typeof(float),typeof(float)},birthColor[0],birthColor[1],birthColor[2],birthColor[3]);
        // Live Organization.Unit captures expose the actual packed AABBGGRR modelColor_.
        // Prefer exact byte values only if the generated wrapper exposes the typed setter.
        if(!ReferenceEquals(colorClone,clone)||!colorAuditReady||lastBirthPacked!=wanted){
            colorClone=clone;lastBirthPacked=wanted;colorAuditReady=true;
            try{
                var actual=Read(clone,"get_modelColor_");
                if(actual is uint value && value!=wanted){
                    var setter=clone.GetType().GetMethod("set_modelColor_",BindingFlags.Public|BindingFlags.Instance,null,new[]{typeof(uint)},null);
                    // Do not call an unverified native entrypoint; this is a generated field accessor.
                    if(setter!=null){setter.Invoke(clone,new object[]{wanted});actual=Read(clone,"get_modelColor_");}
                }
                Log("appearance packed; subtype="+subspeciesId+"; expected="+wanted.ToString("X8")+"; actual="+(actual is uint a?a.ToString("X8"):"unavailable"));
            }catch(Exception e){Log("appearance packed audit unavailable: "+e.GetBaseException().Message);}
        }else if(Read(clone,"get_modelColor_") is uint current && current!=wanted){
            // setColor can round a byte differently; only correct when a mismatch is observed.
            var setter=clone.GetType().GetMethod("set_modelColor_",BindingFlags.Public|BindingFlags.Instance,null,new[]{typeof(uint)},null);
            if(setter!=null)try{setter.Invoke(clone,new object[]{wanted});}catch{}
        }
    }
    static int subspeciesId=int.MinValue;
    static bool nativeMetadataLogged;
    internal static void SetAppearance(int subtype,float[] rgba){
        if(rgba==null||rgba.Length!=4)return;
        if(subspeciesId!=subtype||!birthColor.SequenceEqual(rgba)){
            InvalidateRender();subspeciesId=subtype;birthColor=(float[])rgba.Clone();
            Log("birth appearance; subtype="+subtype+"; rgba="+string.Join(";",birthColor)+"; packed body color; native reference audit");
        }
        // Metadata discovery completed in earlier tests; avoid scanning on the first visible frame.
        nativeMetadataLogged=true;
    }
    static void InspectNativeAssembly(){
        try{
            var asm=typeof(P1.LaboCommon).Assembly;
            var motionEnum=asm.GetType("P1.Game.Unit.MotionBaseTypeE");
            if(motionEnum!=null && motionEnum.IsEnum)foreach(var v in Enum.GetValues(motionEnum))Log("motion type="+v+"; id="+Convert.ToInt32(v));
            foreach(var t in asm.GetTypes().Where(t=>t.FullName!=null && (t.FullName.StartsWith("P1.Game.Unit.") || t.FullName.StartsWith("P1.Bases.Organization.") || t.FullName.StartsWith("P1.GameSystem.Actor.") || t.FullName.StartsWith("P1.GameSystem.AttachModel") || t.FullName=="P1.System.Gfx.Model" || t.FullName=="P1.System.Gfx.StaticModel"))){
                bool attachmentApi=t.FullName=="P1.Bases.Organization.EquipResource" || t.FullName=="P1.Bases.Organization.UnitResource" || t.FullName=="P1.Game.Unit.UnitModel" || t.FullName=="P1.GameSystem.AttachModel";
                if(attachmentApi)foreach(var ctor in t.GetConstructors(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance))Log("native attachment constructor: "+t.FullName+" "+ctor);
                foreach(var m in t.GetMethods(BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance|BindingFlags.DeclaredOnly)){
                    string n=m.Name.ToLowerInvariant();
                    if(attachmentApi || t.FullName.StartsWith("P1.Game.Unit.MotionTypeParam") || t.FullName=="P1.Bases.Organization.Unit" || t.FullName.StartsWith("P1.GameSystem.AttachModel") || t.FullName=="P1.Game.Unit.UnitAddingParam" || n.Contains("attach")||n.Contains("subspecies")||n.Contains("color")||n.Contains("birth")||n.Contains("equip")||n.Contains("normalunit")||n.Contains("unitmodel")||n.Contains("motiontype")||n.Contains("actormodel"))
                        Log("native visual API: "+t.FullName+" "+m);
                }
            }
        }catch(Exception e){Log("native visual API scan error="+e.GetBaseException().Message);}
    }
    static object clone;
    static int samples;
    static bool advanced;
    static bool renderEntered, renderFailed, renderLogged;
    static float animationStart;
    static int positionMode;
    static object source;
    static float modelScale=1f,baseScale=1f;
    static int fitFrames;
    static float podiumOffset, sampledBodyBottom=float.NegativeInfinity;
    static int podiumSamples;
    static bool podiumAligned;
    static float sampledMinY, sampledMaxY;
    static void ResetPodium(){podiumOffset=0f;podiumAligned=false;ResetPodiumSamples();}
    static void ResetPodiumSamples(){sampledBodyBottom=float.NegativeInfinity;sampledMinY=float.PositiveInfinity;sampledMaxY=float.NegativeInfinity;podiumSamples=0;}
    // Cache measured placement for an exact appearance/equipment/layout combination.
    // Revalidate cached placement over the next normal sample window; never skip clipping checks.
    static readonly System.Collections.Generic.Dictionary<(string Gear,int Subtype,int Width,int Height,int Position,bool BodyOnly,bool Freeze,int CameraSize),(float Scale,float Offset)> fitCache=new System.Collections.Generic.Dictionary<(string Gear,int Subtype,int Width,int Height,int Position,bool BodyOnly,bool Freeze,int CameraSize),(float Scale,float Offset)>();
    static (string Gear,int Subtype,int Width,int Height,int Position,bool BodyOnly,bool Freeze,int CameraSize)? activeFitKey;
    static bool CompleteGearForFit() => lastGearIds!=null &&
        lastGearIds.Count(id=>id>=0)==gearParts.Count &&
        gearParts.All(p=>!p.Failed && !p.MotionFailed && p.Model!=null);
    static void ApplyCachedFit(){
        if(gearSignature==null || PreviewCamera==null)return;
        var key=(gearSignature,subspeciesId,UnityEngine.Screen.width,UnityEngine.Screen.height,
            positionMode,kibaBodyOnly,freezePreview,(int)Math.Round(PreviewCamera.orthographicSize*100f));
        if(activeFitKey.HasValue && activeFitKey.Value.Equals(key))return;
        activeFitKey=key;
        modelScale=baseScale;fitFrames=0;ResetPodium();hasDrawTransform=false;
        if(!CompleteGearForFit() || !fitCache.TryGetValue(key,out var fit))return;
        if(float.IsNaN(fit.Scale) || float.IsInfinity(fit.Scale) || fit.Scale<baseScale*.45f || fit.Scale>baseScale ||
            float.IsNaN(fit.Offset) || float.IsInfinity(fit.Offset) || Math.Abs(fit.Offset)>PreviewLayout.StageHeight*.12f+.01f)return;
        modelScale=fit.Scale;podiumOffset=fit.Offset;podiumAligned=true;
        Log("fit cache hit; unit="+currentUnit+"; scale="+modelScale+"; offset="+podiumOffset);
    }
    static void RememberFit(){
        if(!activeFitKey.HasValue || !podiumAligned || !CompleteGearForFit())return;
        var key=activeFitKey.Value;
        if(fitCache.TryGetValue(key,out var previous) && Math.Abs(previous.Scale-modelScale)<.0001f && Math.Abs(previous.Offset-podiumOffset)<.01f)return;
        if(fitCache.Count>=64 && !fitCache.ContainsKey(key))fitCache.Clear();
        fitCache[key]=(modelScale,podiumOffset);
        Log("fit cache stored; unit="+currentUnit+"; count="+fitCache.Count+"; scale="+modelScale+"; offset="+podiumOffset);
    }
    static float nextFitSample;
    internal static UnityEngine.Camera PreviewCamera {get;private set;}
    internal static float PreviewDepth {get;private set;}
    static MethodInfo cameraDraw,cameraGetter;
    static void FitPreview(){
        if(PreviewCamera==null||source==null||fitFrames>=32 || (fitFrames>=12 && podiumAligned))return;
        float now=UnityEngine.Time.realtimeSinceStartup;
        if(fitFrames>0 && now<nextFitSample)return;
        nextFitSample=now+.12f;
        fitFrames++;
        try{
            var cam=PreviewCamera;
            if(!(Read(source,"GetInstanceBounds") is UnityEngine.Bounds body))return;
            var c=cam.WorldToScreenPoint(body.center);
            PreviewDepth=c.z+Math.Abs(body.extents.z);
            if(Math.Abs(c.x-PreviewLayout.AnchorX)>UnityEngine.Screen.width*.20f){if(fitFrames==1)Log("fit skipped; projection center="+c+"; expected x="+PreviewLayout.AnchorX);return;}
            float minX=float.PositiveInfinity,maxX=float.NegativeInfinity,minY=float.PositiveInfinity,maxY=float.NegativeInfinity;
            void Add(object asset){
                if(!(Read(asset,"GetInstanceBounds") is UnityEngine.Bounds bounds))return;
                var center=bounds.center;var ext=bounds.extents;
                if(ext.x<=0||ext.y<=0||float.IsNaN(ext.x)||float.IsNaN(ext.y))return;
                foreach(int sx in new[]{-1,1})foreach(int sy in new[]{-1,1}){
                    var v=cam.WorldToScreenPoint(new UnityEngine.Vector3(center.x+sx*ext.x,center.y+sy*ext.y,center.z));
                    if(float.IsNaN(v.x)||float.IsNaN(v.y)||float.IsInfinity(v.x)||float.IsInfinity(v.y))continue;
                    float py=UnityEngine.Screen.height-v.y;
                    minX=Math.Min(minX,v.x);maxX=Math.Max(maxX,v.x);minY=Math.Min(minY,py);maxY=Math.Max(maxY,py);
                }
            }
            Add(source);
            float bodyBottom=maxY;
            foreach(var part in gearParts)if(!part.Failed)Add(part.Asset);
            if(float.IsInfinity(minX)||float.IsInfinity(minY))return;
            float ax=PreviewLayout.AnchorX,ay=PreviewLayout.AnchorY+podiumOffset,s=PreviewLayout.Scale;
            float top=PreviewLayout.Y+PreviewLayout.StageTop+12*s;
            float bottom=PreviewLayout.Y+PreviewLayout.StageTop+PreviewLayout.StageHeight-8*s;
            float left=PreviewLayout.X+28*s,right=PreviewLayout.X+PreviewLayout.Width-28*s;
            // Sample a bounded sequence of complete, stable rendered poses.
            // Never grow the model inside this window: avoid oscillation.
            float factor=1f;
            if(minY<top && ay>minY)factor=Math.Min(factor,(ay-top)/(ay-minY));
            if(maxY>bottom && maxY>ay)factor=Math.Min(factor,(bottom-ay)/(maxY-ay));
            if(minX<left && ax>minX)factor=Math.Min(factor,(ax-left)/(ax-minX));
            if(maxX>right && maxX>ax)factor=Math.Min(factor,(right-ax)/(maxX-ax));
            if(factor<.96f && factor>0){
                float before=modelScale;modelScale=Math.Max(baseScale*.45f,modelScale*factor*.98f);
                if(modelScale<before-.001f){
                    ResetPodiumSamples();podiumAligned=false;
                    Log("fit scale="+before+" -> "+modelScale+"; screen bounds="+minX+","+minY+".."+maxX+","+maxY);return;
                }
            }
            // Measure the body, not the equipment: a long weapon must not set the foot line.
            // Use the lowest observed body extent over several stable poses, then correct once.
            if(!podiumAligned && !float.IsInfinity(bodyBottom) && !float.IsNaN(bodyBottom)){
                sampledBodyBottom=Math.Max(sampledBodyBottom,bodyBottom);sampledMinY=Math.Min(sampledMinY,minY);sampledMaxY=Math.Max(sampledMaxY,maxY);podiumSamples++;
            }
            if(!podiumAligned && podiumSamples>=6 && !float.IsInfinity(sampledBodyBottom)){
                float target=PreviewLayout.Y+PreviewLayout.StageTop+PreviewLayout.StageHeight*(207f/265f);
                float limit=PreviewLayout.StageHeight*.12f;
                float low=Math.Max(-limit-podiumOffset,top-sampledMinY);
                float high=Math.Min(limit-podiumOffset,bottom-sampledMaxY);
                float delta=low<=high?Math.Max(low,Math.Min(high,target-sampledBodyBottom)):0f;
                if(Math.Abs(delta)>5*s)podiumOffset+=delta;
                podiumAligned=true;
                Log("podium alignment; body bottom="+sampledBodyBottom+"; target="+target+"; offset="+podiumOffset+"; samples="+podiumSamples);
                ResetPodiumSamples();
            }
            RememberFit();
        }catch(Exception e){fitFrames=15;Log("fit probe error="+e.GetBaseException().Message);}
    }
    internal static bool Rendering => clone!=null && !renderFailed;
    static int lastRenderedFrame=-100;
    internal static void InvalidateRender(){lastRenderedFrame=-100;}
    // Resource readiness does not guarantee that the native render callback ran.
    internal static bool HasRecentRender => Rendering && UnityEngine.Time.frameCount-lastRenderedFrame<=1 && lastRenderedFrame>=0;
    internal static void SwitchPosition(){
        if(!Rendering || source==null)return;
        // Toggle a still pose as a fallback; no manual clip enumeration.
        freezePreview=!freezePreview;animationStart=UnityEngine.Time.realtimeSinceStartup;
        Log("freeze preview="+freezePreview);
    }
    static bool freezePreview,hasDrawTransform;
    static UnityEngine.Vector2 lastDrawPos,lastDrawScale;
    static UnityEngine.Matrix4x4 kibaAnchorMatrix;
    static bool kibaAnchorValid;
    static object kibaAnchorClone;
    static int nativeStageMode=3; // Full artwork; F4 cycles off, gradient, flat, artwork.
    static MethodInfo stageGetTex,stageBindTex,stageGetStatus,stageSetStatus,stageSprite;
    static ConstructorInfo stageSpriteCtor;
    static bool stageSpriteFailed,stageSpriteLogged;
    static bool nativeStageLogged, nativeStageFailed;
    static MethodInfo nativeFill;
    // Row medians from transparent pixels in the original Stage artwork.
    static readonly uint[,] nativeStageArt = new uint[,] {
        { 0u, 44u, 0xFFA9727Au },
        { 44u, 44u, 0xFFB6878Fu },
        { 88u, 44u, 0xFFC39DA5u },
        { 132u, 44u, 0xFFCFB6BFu },
        { 176u, 44u, 0xFFD6C6CFu },
        { 220u, 45u, 0xFFD6C6CFu }
    };

    internal static void CycleNativeStage(){
        nativeStageMode=(nativeStageMode+1)%4;
        nativeStageLogged=false;nativeStageFailed=false;stageSpriteFailed=false;stageSpriteLogged=false;
        Log("native fill mode="+nativeStageMode);
    }
    static MethodInfo RequireStageMethod(Type t,string name,Type result,long rva,params Type[] args){
        var m=t.GetMethod(name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static,null,args,null);
        if(m==null || m.ReturnType!=result || CreationPreviewPlugin.NativeRva(m)!=rva)
            throw new InvalidOperationException(name+" signature/RVA mismatch");
        return m;
    }
    static Type cachedGuType;
    static Type ResolveGuType(){
        if(cachedGuType!=null)return cachedGuType;
        var asm=typeof(P1.LaboCommon).Assembly;
        return cachedGuType=asm.GetType("libgu",false) ?? asm.GetTypes().FirstOrDefault(t=>t.Name=="libgu");
    }
    static void PrepareStageMethods(){
        if(stageSprite==null){
                var asm=typeof(P1.LaboCommon).Assembly;
                var gu=ResolveGuType();
                if(gu==null)throw new TypeLoadException("libgu");
                var renderer=asm.GetType("P1.System.Gfx.Renderer",true);
                var param=asm.GetType("P1.System.Gfx.Sprite.SpriteParam",true);
                stageGetTex=RequireStageMethod(gu,"sceGuGetTexture",typeof(UnityEngine.Texture),0xB92F90);
                stageBindTex=RequireStageMethod(gu,"sceGuCallList",typeof(int),0xB92580,typeof(UnityEngine.Texture));
                stageGetStatus=RequireStageMethod(gu,"sceGuGetAllStatus",typeof(uint),0xB92820);
                stageSetStatus=RequireStageMethod(gu,"sceGuSetAllStatus",typeof(void),0xB92880,typeof(uint));
                stageSpriteCtor=param.GetConstructor(Enumerable.Repeat(typeof(float),8).ToArray());
                if(stageSpriteCtor==null)throw new MissingMethodException("SpriteParam constructor");
                stageSprite=RequireStageMethod(renderer,"renderSprite",typeof(void),0x88B030,param,typeof(UnityEngine.Matrix4x4),typeof(UnityEngine.Color),typeof(int),typeof(bool));
            }
    }
    static bool renderMetadataWarmed;
    internal static void WarmRenderMetadata(){
        if(renderMetadataWarmed)return;
        renderMetadataWarmed=true;
        long start=System.Diagnostics.Stopwatch.GetTimestamp();
        try{PrepareStageMethods();}
        catch(Exception e){Log("render metadata prewarm failed; retry on draw: "+e.GetBaseException().Message);}
        Log("[PCP perf] render metadata prewarm ms="+((System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture));
    }
    static bool DrawNativeStageSprite(float x,float y,float w,float h){
        if(stageSpriteFailed)return false;
        object oldTexture=null,oldStatus=null;
        bool captured=false,drawn=false;
        try{
            PrepareStageMethods();
            var tex=PreviewArt.Get("Stage");
            if(tex==null)throw new InvalidOperationException("Stage texture unavailable");
            // Native Sprite.renderSprite divides UV coordinates by texture width/height.
            var sprite=stageSpriteCtor.Invoke(new object[]{x,y,w,h,0f,0f,(float)tex.width,(float)tex.height});
            oldTexture=stageGetTex.Invoke(null,null);
            oldStatus=stageGetStatus.Invoke(null,null);
            captured=true;
            stageBindTex.Invoke(null,new object[]{tex});
            // Sprite.renderSprite tests GU status bit 9 to select textured vertices.
            stageSetStatus.Invoke(null,new object[]{((uint)oldStatus)|0x200u});
            stageSprite.Invoke(null,new object[]{sprite,UnityEngine.Matrix4x4.identity,new UnityEngine.Color(1f,1f,1f,1f),0,true});
            drawn=true;
            if(!stageSpriteLogged){stageSpriteLogged=true;Log("native Stage sprite returned; rect="+x+","+y+","+w+","+h+"; pixel UV; texture="+tex.width+"x"+tex.height);}
        }catch(Exception e){stageSpriteFailed=true;Log("native Stage sprite unavailable; gradient fallback="+e.GetBaseException().Message);}
        finally{
            if(captured){
                try{stageBindTex.Invoke(null,new object[]{oldTexture});}
                catch(Exception e){stageSpriteFailed=true;Log("Stage texture restore failed="+e.GetBaseException().Message);}
                try{stageSetStatus.Invoke(null,new object[]{oldStatus});}
                catch(Exception e){stageSpriteFailed=true;Log("Stage GU restore failed="+e.GetBaseException().Message);}
            }
        }
        return drawn;
    }
    static void DrawNativeStage(){
        if(nativeStageMode==0 || nativeStageFailed || !PreviewPanel.IsolateLifeTree)return;
        try{
            var t=typeof(P1.LaboCommon).Assembly.GetType("P1.System.Gfx.Renderer",true);
            if(nativeFill==null)nativeFill=t.GetMethod("fillRect",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static,null,new[]{typeof(uint),typeof(float),typeof(float),typeof(float),typeof(float)},null);
            if(nativeFill==null || CreationPreviewPlugin.NativeRva(nativeFill)!=0x88AFD0)throw new InvalidOperationException("fillRect signature/RVA mismatch");
            float sx=480f/UnityEngine.Screen.width,sy=272f/UnityEngine.Screen.height;
            float x=(PreviewLayout.X+16*PreviewLayout.Scale)*sx,y=(PreviewLayout.Y+PreviewLayout.StageTop)*sy;
            float w=(PreviewLayout.Width-32*PreviewLayout.Scale)*sx,h=PreviewLayout.StageHeight*sy;
            if(nativeStageMode==3 && DrawNativeStageSprite(x,y,w,h))return;
            bool gradient=nativeStageMode==1 || nativeStageMode==3;
            // Native packed color is AABBGGRR, verified by the blue/brown test.
            uint color=0xFFA77980u; // RGB #8079A7, muted lavender.
            nativeFill.Invoke(null,new object[]{color,x,y,w,h});
            // Extend the same background colors across the scene, rather than drawing
            // a second inset rectangle with a visible edge inside the aperture.
            for(int i=0;gradient && i<nativeStageArt.GetLength(0);i++){
                nativeFill.Invoke(null,new object[]{nativeStageArt[i,2],x,
                    y+h*nativeStageArt[i,0]/265f,w,h*nativeStageArt[i,1]/265f});
            }

            if(!nativeStageLogged){nativeStageLogged=true;Log("native fill returned; mode="+nativeStageMode+"; rect="+x+","+y+","+w+","+h+"; Stage full-height and full-width palette approximation; fill calls="+(gradient?1+nativeStageArt.GetLength(0):1)+"; verify appearance and instance capacity");}
        }catch(Exception e){nativeStageFailed=true;Log("native fill disabled: "+e.GetBaseException().Message);}
    }
    internal static void RenderPreview(){
        if(!PreviewPanel.AllowNativeRender || !Rendering || pendingPreviousParts!=null || renderEntered)return;
        if(MenuProbe.InventoryOpenAtRender())return;
        renderEntered=true;
        long drawStarted=System.Diagnostics.Stopwatch.GetTimestamp();
        bool firstDraw=!renderLogged;
        object previousGu=null;
        long setupDone=drawStarted,stageDone=drawStarted,scopeDone=drawStarted,poseDone=drawStarted;
        try{
            // Native camera helper signature confirmed from the interop metadata:
            // renderObject(Model model, Vector2 pos, Vector2 scale).
            var cameraType=typeof(P1.LaboCommon).Assembly.GetType("P1.System.Gfx.Camera.CameraController",true);
            var draw=cameraDraw??(cameraDraw=cameraType.GetMethod("renderObject",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static,null,new[]{clone.GetType(),typeof(UnityEngine.Vector2),typeof(UnityEngine.Vector2)},null));
            if(cameraGetter==null)cameraGetter=cameraType.GetMethod("get__camera",BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static,null,Type.EmptyTypes,null);
            PreviewCamera=cameraGetter?.Invoke(null,null) as UnityEngine.Camera;
            if(draw==null)throw new MissingMethodException("CameraController.renderObject");
            ApplyCachedFit();
            // The helper's coordinate convention is not yet verified. Try three explicit conventions.
            float x=PreviewLayout.AnchorX/UnityEngine.Screen.width*480f,y=(PreviewLayout.AnchorY+podiumOffset)/UnityEngine.Screen.height*272f;
            if(positionMode==1)y-=4f;
            if(positionMode==2)y+=4f;
            var pos=new UnityEngine.Vector2(x,y);
            var scale=new UnityEngine.Vector2(modelScale,modelScale);
            ApplyBirthColor();
            Invoke(clone,"setFogAlpha",new[]{typeof(float)},1f);
            if(!renderLogged){
                Log("Kiba native camera draw="+(currentUnit=="unit006_01_01" && kibaNativeDraw));
                Log("camera helper RVA="+CreationPreviewPlugin.NativeRva(draw).ToString("X")+"; pos="+pos+"; scale="+scale);
                var camera=PreviewCamera;
                if(camera!=null)Log("camera="+camera.name+"; pixelRect="+camera.pixelRect+"; orthographic="+camera.orthographic+"; size="+camera.orthographicSize);
            }
            // The helper sets the body matrix and draws it. Reuse its last matrix only
            // when the anchor/scale are unchanged; skip rear gear on transition frames.
            setupDone=System.Diagnostics.Stopwatch.GetTimestamp();
            DrawNativeStage();
            stageDone=System.Diagnostics.Stopwatch.GetTimestamp();
            TryEnterOrganizationState(out previousGu);
            scopeDone=System.Diagnostics.Stopwatch.GetTimestamp();
            bool stable=hasDrawTransform && lastDrawPos.Equals(pos) && lastDrawScale.Equals(scale);
            bool kiba=currentUnit=="unit006_01_01";
            if(kiba && stable && kibaAnchorValid && ReferenceEquals(kibaAnchorClone,clone) && !kibaNativeDraw){
                // Reapply an absolute matrix obtained from the native camera helper,
                // never add an offset to a previously animated/cached matrix.
                try{Invoke(clone,"setMtx",new[]{typeof(UnityEngine.Matrix4x4).MakeByRefType()},kibaAnchorMatrix);}
                catch(Exception e){stable=false;kibaAnchorValid=false;Log("Kiba anchor restore unavailable: "+e.GetBaseException().Message);}
            }
            if(kiba && (!kibaAnchorValid || !ReferenceEquals(kibaAnchorClone,clone)))stable=false;
            // On a transition the native helper establishes the exact screen transform.
            // Stable frames render a single current pose in node-Z order, without moving depth.
            bool sorted=false;
            if(stable && !(currentUnit=="unit006_01_01" && kibaNativeDraw)){
                Invoke(clone,"calcMotion",Type.EmptyTypes);
                sorted=DrawSortedPose();
            }
            if(!sorted){
                if(stable){Invoke(clone,"calcMotion",Type.EmptyTypes);DrawGear(true);}
                draw.Invoke(null,new object[]{clone,pos,scale});
                if(kiba && Read(clone,"get_mtx_") is UnityEngine.Matrix4x4 anchor){
                    if(!stable)Log("Kiba absolute anchor refreshed; x="+anchor.m03+"; y="+anchor.m13+"; scale="+scale);
                    kibaAnchorMatrix=anchor;kibaAnchorClone=clone;kibaAnchorValid=true;
                }
                DrawGear(false);
            }
            poseDone=System.Diagnostics.Stopwatch.GetTimestamp();
            lastDrawPos=pos;lastDrawScale=scale;hasDrawTransform=true;lastRenderedFrame=UnityEngine.Time.frameCount;
            if(stable)LogKibaNodes();
            if(stable)FitPreview();
            if(!renderLogged){renderLogged=true;Log("camera helper returned; bounds="+Read(source,"GetInstanceBounds")+"; native stage mode="+nativeStageMode+"; verify appearance and instance capacity");}
        }catch(Exception e){renderFailed=true;Log("native render error="+e.GetBaseException());}
        finally{LeaveOrganizationState(previousGu);renderEntered=false;}
        if(firstDraw && poseDone>=scopeDone && scopeDone>=stageDone && stageDone>=setupDone && setupDone>=drawStarted && poseDone>drawStarted){
            double factor=1000.0/System.Diagnostics.Stopwatch.Frequency;
            Log("[PCP perf] native render stages ms: setup="+((setupDone-drawStarted)*factor).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+"; stage="+((stageDone-setupDone)*factor).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+"; GU="+((scopeDone-stageDone)*factor).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+"; pose="+((poseDone-scopeDone)*factor).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+"; tail="+((System.Diagnostics.Stopwatch.GetTimestamp()-poseDone)*factor).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture));
        }
        if(firstDraw)Log("[PCP perf] first native render ms="+((System.Diagnostics.Stopwatch.GetTimestamp()-drawStarted)*1000.0/System.Diagnostics.Stopwatch.Frequency).ToString("0.0",System.Globalization.CultureInfo.InvariantCulture));
        if(!renderFailed && lastRenderedFrame==UnityEngine.Time.frameCount){try{PreviewPanel.NativeFrameReady();}catch(Exception e){Log("panel reveal error="+e.GetBaseException());}}
    }
    static float nextSample;
    static float lastPreviewMotionTarget=-100f;
    static readonly System.Collections.Generic.Dictionary<(Type,string,int,Type,Type,Type,Type),MethodInfo> invokeMethods=new System.Collections.Generic.Dictionary<(Type,string,int,Type,Type,Type,Type),MethodInfo>();
    static object Invoke(object obj,string name,Type[] types,params object[] args){
        MethodInfo method;
        if(types.Length<=4){
            var key=(obj.GetType(),name,types.Length,types.Length>0?types[0]:null,types.Length>1?types[1]:null,types.Length>2?types[2]:null,types.Length>3?types[3]:null);
            if(!invokeMethods.TryGetValue(key,out method)){method=key.Item1.GetMethod(name,BindingFlags.Public|BindingFlags.Instance,null,types,null);invokeMethods[key]=method;}
        }else method=obj.GetType().GetMethod(name,BindingFlags.Public|BindingFlags.Instance,null,types,null);
        if(method==null)throw new MissingMethodException(name);
        return method.Invoke(obj,args);
    }
    internal static void TestVerifiedPath(){
        if(attempted || UnityEngine.Time.realtimeSinceStartup<retryAt)return;
        attempted=true;
        if(RestoreBody())return;
        try {
            var asm=typeof(P1.LaboCommon).Assembly;
            var manager=asm.GetType("P1.Media.MediaManager",true);
            var category=asm.GetType("P1.Media.MediaCategory",true);
            var load=manager.GetMethod("LoadModel",BindingFlags.Public|BindingFlags.Static,null,new[]{typeof(string),category},null);
            string path="P1/"+currentUnit;
            if(!sources.TryGetValue(path,out var model)){model=load.Invoke(null,new object[]{path,Enum.Parse(category,"None")});if(model!=null)sources[path]=model;}
            Log("animation source loaded="+(model!=null));
            if(model==null){RetryResource("missing model");return;}
            if(Read(model,"IsReady") is bool ready && !ready){RetryResource("model not ready");return;}
            var t=model.GetType();
            uint count=Convert.ToUInt32(Read(model,"getMotionCount")??0);
            Log("motion count="+count+"; ready="+Read(model,"IsReady"));
            bool describeBody=DetailedAssetDiagnostics && describedBodyPaths.Add(path);
            if(describeBody)for(uint i=0;i<Math.Min(count,32u);i++)
                Log("motion="+i+"; end="+Invoke(model,"getEndFrame",new[]{typeof(uint)},i)+"; rate="+Invoke(model,"getFrameRate",new[]{typeof(uint)},i));
            if(count==0)return;
            uint selected=currentUnit=="unit006_01_01" && !kibaMove?1u:2u;
            if(selected==1 && (count<=1 || Convert.ToSingle(Invoke(model,"getEndFrame",new[]{typeof(uint)},1u))<=0)){
                Log("Kiba Stay unavailable; fallback to Move");selected=2;
            }
            if(count<=selected || Convert.ToSingle(Invoke(model,"getEndFrame",new[]{typeof(uint)},selected))<=0){
                Log("organization idle unavailable for "+currentUnit+"; using existing static preview");return;
            }
            var wrapper=asm.GetType("P1.System.Gfx.Model",true);
            var copy=Activator.CreateInstance(wrapper);
            Log("instance wrapper allocated="+(copy!=null));
            if(copy==null)return;
            Invoke(copy,"setModel",new[]{t},model);
            Log("instance valid="+Read(copy,"isValid")+"; static model="+(Read(copy,"getStaticModel")!=null));
            if(!(Read(copy,"isValid") is bool valid) || !valid)return;
            Invoke(copy,"setMotion",new[]{typeof(uint),typeof(bool)},selected,true);
            Invoke(copy,"setMotionFrame",new[]{typeof(float)},0f);
            Invoke(copy,"calcMotion",Type.EmptyTypes);
            Log("instance motion="+Read(copy,"getMotionId")+"; frame="+Read(copy,"getMotionFrame")+"; end="+Read(copy,"getEndFrame"));
            float radius=Convert.ToSingle(Read(copy,"getRadius")??0f);
            baseScale=modelScale=radius>0.01f && !float.IsInfinity(radius) ? Math.Max(.05f,Math.Min(10f,19f/radius)):1f;fitFrames=0;ResetPodium();
            Log("render radius="+radius+"; scale="+modelScale);
            if(describeBody)try{
                int nodes=Convert.ToInt32(Read(copy,"getNodeCount")??0);
                Log("attachment node count="+nodes+"; unit="+currentUnit);
                for(uint i=0;i<Math.Min(nodes,128);i++)Log("attachment node "+i+"="+Invoke(copy,"getNodeName",new[]{typeof(uint)},i));
                var unitType=asm.GetType("P1.Game.Unit.UnitModel",true);
                foreach(var name in new[]{"get_optionNodeName_g","get_attachBodyNodeName_g"}){
                    var getter=unitType.GetMethod(name,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static,null,Type.EmptyTypes,null);
                    if(getter!=null)Log(name+"="+getter.Invoke(null,null));
                }
            }catch(Exception e){Log("attachment diagnostic error="+e.GetBaseException().Message);}
            loadRetries=0;retryAt=0f;source=model; clone=copy; samples=0; advanced=false; nextSample=UnityEngine.Time.realtimeSinceStartup;
            animationStart=nextSample;
            Log("animation test started; motion="+selected+" (Kiba Stay/Move comparison; other classes unchanged)");
        }catch(Exception e){clone=null;Log("animation setup error="+e.GetBaseException());}
    }
    static object timingClone;
    static float cachedMotionEnd,cachedMotionRate;
    static int lastTickFrame=-1;
    internal static void TickAnimation(){
        if(!Rendering)return;
        int frame=UnityEngine.Time.frameCount;
        if(lastTickFrame==frame && ReferenceEquals(timingClone,clone))return;
        lastTickFrame=frame;
        nextSample=UnityEngine.Time.realtimeSinceStartup;
        try{
            if(!ReferenceEquals(timingClone,clone)){
                cachedMotionEnd=Convert.ToSingle(Read(clone,"getEndFrame")??0f);
                cachedMotionRate=Convert.ToSingle(Read(clone,"getFrameRate")??15f);
                timingClone=clone;
            }
            var before=samples<8?Read(clone,"getMotionFrame"):null;
            float end=cachedMotionEnd;
            if(end<=0){Log("invalid motion length");clone=null;return;}
            float rate=cachedMotionRate;
            float target=freezePreview?0f:((UnityEngine.Time.realtimeSinceStartup-animationStart)*Math.Max(1f,rate))%end;
            lastPreviewMotionTarget=target;
            Invoke(clone,"setMotionFrame",new[]{typeof(float)},target);
            if(samples<8)Log("explicit frame target="+target+"; direct="+Read(clone,"getMotionFrameDirect"));
            Invoke(clone,"calcMotion",Type.EmptyTypes);
            SyncGearMotion(target/end);
            if(samples<8){var after=Read(clone,"getMotionFrame");advanced |= !object.Equals(before,after);Log("animation sample="+samples+"; before="+before+"; after="+after);}
            if(samples<9 && ++samples==8)Log("animation running; advanced="+advanced);
        }catch(Exception e){clone=null;Log("animation update error="+e.GetBaseException());}
    }
    internal static void StopAnimation(){Log("body cache cleared; count="+bodyCache.Count);bodyCache.Clear();fitCache.Clear();ResetAnimation();}
    static void ResetAnimation(){kibaAnchorValid=false;kibaAnchorClone=null;colorClone=null;colorAuditReady=false;timingClone=null;lastTickFrame=-1;lastRenderedFrame=-100;nativeStageLogged=false;depthOrderLogged=false;hasDrawTransform=false;gearParts.Clear();pendingPreviousParts=null;pendingGearSlot=0;gearSignature=null;activeFitKey=null;lastGearIds=null;lastGearStates=null;clone=null;source=null;attempted=false;loadRetries=0;retryAt=0f;renderFailed=false;renderLogged=false;positionMode=0;PreviewCamera=null;PreviewDepth=0;fitFrames=0;ResetPodium();}
}
