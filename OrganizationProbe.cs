using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Il2CppInterop.Runtime.InteropTypes;

// Observation only: never create, update, render or modify a native unit ourselves.
internal static class OrganizationProbe {
    const BindingFlags Instance=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
    static readonly Dictionary<IntPtr,int> seen=new Dictionary<IntPtr,int>();
    static readonly Dictionary<IntPtr,float> next=new Dictionary<IntPtr,float>();
    static float until;
    static int total;
    static int averageSamples;
    static bool averageInstalled;
    static bool installed, automaticStarted;
    static void Log(string s)=>CreationPreviewPlugin.PanelLog("[PCP org reference] "+s);
    internal static void Install(Harmony harmony,Assembly asm,HashSet<long> addresses){
        try {
            var t=asm.GetType("P1.Bases.Organization.Unit",true);
            if(CreationPreviewPlugin.StartupMetadataCatalog) DescribeStats(asm);
            InstallAverage(harmony,asm,addresses);
            var m=t.GetMethod("render",Instance|BindingFlags.DeclaredOnly,null,Type.EmptyTypes,null);
            long rva=m==null?-1:CreationPreviewPlugin.NativeRva(m);
            if(m==null||m.IsStatic||m.ReturnType!=typeof(void)||rva<=0||addresses.Contains(rva))throw new InvalidOperationException("render signature/RVA mismatch");
            harmony.Patch(m,postfix:new HarmonyMethod(typeof(OrganizationProbe).GetMethod(nameof(Observe),BindingFlags.Public|BindingFlags.Static)));
            addresses.Add(rva);installed=true;Log("hook ready; RVA="+rva.ToString("X")+"; F12 to capture in formation menu");
        }catch(Exception e){Log("hook unavailable: "+e.GetBaseException().Message);}
    }
    static void InstallAverage(Harmony harmony,Assembly asm,HashSet<long> addresses){
        try{
            var t=asm.GetType("P1.Bases.Organization.SquadStatusDisplay",true);
            var squad=asm.GetType("P1.Bases.Organization.SquadSelectMenu",true);
            var damage=typeof(P1.GameSystem.DamageParam);
            var m=t.GetMethod("computeDamageParamAverage",Instance|BindingFlags.Static|BindingFlags.DeclaredOnly,null,new[]{damage.MakeByRefType(),squad},null);
            long rva=m==null?-1:CreationPreviewPlugin.NativeRva(m);
            if(m==null||m.ReturnType!=typeof(void)||rva!=0xA15440||addresses.Contains(rva))throw new InvalidOperationException("average signature/RVA mismatch");
            harmony.Patch(m,postfix:new HarmonyMethod(typeof(OrganizationProbe).GetMethod(nameof(ObserveAverage),BindingFlags.Public|BindingFlags.Static)));
            addresses.Add(rva);averageInstalled=true;Log("average hook ready; RVA="+rva.ToString("X"));
        }catch(Exception e){Log("average hook unavailable: "+e.GetBaseException().Message);}
    }
    // Observe the actual result after the game has calculated it; do not write to the ref argument.
    public static void ObserveAverage(ref P1.GameSystem.DamageParam __0, P1.Bases.Organization.SquadSelectMenu __1){
        if(until<=0||Time.realtimeSinceStartup>=until||averageSamples>=16)return;
        try{
            string label="average sample="+(++averageSamples);
            object result=__0;
            Fields(label,result);
            try{
                var list=Call(__1,"getSelectAddingParam");
                int count=Convert.ToInt32(Call(list,"get_Count")??0);
                Log(label+" selected count="+count);
                var index=list?.GetType().GetMethod("get_Item",Instance,null,new[]{typeof(int)},null);
                for(int i=0;index!=null&&i<Math.Min(count,16);i++){
                    var item=index.Invoke(list,new object[]{i});
                    Fields(label+" selected["+i+"]",item);
                    var equip=item?.GetType().GetProperty("equipParam",Instance)?.GetValue(item);
                    if(equip is System.Collections.IEnumerable entries){int j=0;foreach(var e in entries){if(j>=16)break;Fields(label+" selected["+i+"] equip["+(j++)+"]",e);}}
                }
            }catch(Exception e){Log(label+" selection unavailable: "+e.GetBaseException().Message);}
            if(result==null)return;
            foreach(var name in new[]{"attackBase","attackCalc","attackRatio","sufferDamageRatio","sufferAttackAvoidanceRatio","sufferAvoidRatio","sufferInvalid"}){
                try{
                    var type=result.GetType();
                    var prop=type.GetProperty(name,Instance);
                    var value=prop!=null?prop.GetValue(result):type.GetField(name,Instance)?.GetValue(result);
                    Fields(label+" "+name,value);
                    if(value!=null){
                        string member=name=="sufferInvalid"?"isInvalid":"ratio";
                        var raw=value.GetType().GetProperty(member,Instance)?.GetValue(value);
                        if(raw is System.Collections.IEnumerable arr){int i=0;foreach(var entry in arr){if(i>=32)break;Log(label+" "+name+" "+member+"["+(i++)+"]="+Value(entry));}Log(label+" "+name+" array count="+i);}
                        else if(raw!=null)Log(label+" "+name+" array not enumerable");
                    }
                    if(value!=null)foreach(var f in value.GetType().GetFields(Instance|BindingFlags.DeclaredOnly).Where(f=>Scalar(f.FieldType)))
                        Log(label+" "+name+" "+f.Name+"="+Value(f.GetValue(value)));
                }catch(Exception e){Log(label+" "+name+" unavailable: "+e.GetBaseException().Message);}
            }
        }catch(Exception e){Log("average capture error: "+e.GetBaseException().Message);}
    }
    // Metadata only: identify the actual formation stat API without invoking it.
    static void DescribeStats(Assembly asm){
        try{
            Type[] types;
            try{types=asm.GetTypes();}catch(ReflectionTypeLoadException e){types=e.Types.Where(x=>x!=null).ToArray();}
            var flags=Instance|BindingFlags.Static|BindingFlags.DeclaredOnly;
            foreach(var t in types.Where(x=>x.FullName!=null && x.FullName.StartsWith("P1.") && (x.FullName.StartsWith("P1.Bases.Organization.") || x.Name.Contains("AddingParam") || x.Name.Contains("DamageParam")))){
                try{
                    foreach(var m in t.GetMethods(flags).Where(m=>!m.IsSpecialName && (m.Name.IndexOf("AddingParam",StringComparison.OrdinalIgnoreCase)>=0 || m.Name.IndexOf("DamageParam",StringComparison.OrdinalIgnoreCase)>=0 || m.Name.IndexOf("DamageParamMessage",StringComparison.OrdinalIgnoreCase)>=0)))
                        Log("stat API "+t.FullName+"."+m+"; RVA="+CreationPreviewPlugin.NativeRva(m).ToString("X"));
                    if(t.Name.Contains("AddingParam") || t.Name.Contains("DamageParam"))
                        foreach(var p in t.GetProperties(flags).Where(p=>p.CanRead))Log("stat property "+t.FullName+"."+p.Name+": "+p.PropertyType.FullName);
                }catch(Exception e){Log("stat metadata skipped "+t.FullName+": "+e.GetBaseException().Message);}
            }
            Log("stat API catalog complete");
        }catch(Exception e){Log("stat metadata failed: "+e.GetBaseException().Message);}
    }
    static void CaptureAddingStats(string label,object adding){
        if(adding==null)return;
        try{
            // No additional native methods called: scalar properties already read by Fields.
            Log("live adding type "+label+": "+adding.GetType().FullName);
            foreach(var p in adding.GetType().GetProperties(Instance|BindingFlags.DeclaredOnly).Where(p=>p.CanRead&&p.GetIndexParameters().Length==0)){
                if(p.PropertyType.FullName=="P1.GameSystem.DamageParam" || p.PropertyType.FullName=="P1.GameSystem.DamageParamObject")
                    Log("live damage candidate "+label+": "+p.Name+"; type="+p.PropertyType.FullName);
            }
        }catch(Exception e){Log("live adding metadata error: "+e.GetBaseException().Message);}
    }
    internal static void Poll(){
        if(Input.GetKeyDown(KeyCode.F12)){
            seen.Clear();next.Clear();total=0;averageSamples=0;automaticStarted=true;
            if(!installed&&!averageInstalled){Log("capture unavailable: hook not installed");return;}
            until=Time.realtimeSinceStartup+12f;Log("capture started; keep formation menu visible for 12 seconds");
        }
        if(until>0 && Time.realtimeSinceStartup>=until){until=0;Log("capture finished; units="+seen.Count+"; samples="+total+"; average samples="+averageSamples);}
    }
    static object Call(object o,string name){
        if(o==null)return null;
        try{return o.GetType().GetMethod(name,Instance,null,Type.EmptyTypes,null)?.Invoke(o,null);}catch{return null;}
    }
    static string Value(object o){if(o==null)return "null/unavailable";if(o is Matrix4x4 mat)return mat.ToString();return Convert.ToString(o,System.Globalization.CultureInfo.InvariantCulture);}
    static bool Scalar(Type t)=>t.IsPrimitive||t.IsEnum||t==typeof(string)||t==typeof(Matrix4x4)||t==typeof(Vector2)||t==typeof(Vector3)||t==typeof(Vector4)||t==typeof(Color);
    static void Fields(string label,object o){
        if(o==null){Log(label+" unavailable");return;}
        var props=o.GetType().GetProperties(Instance|BindingFlags.DeclaredOnly).Where(p=>p.CanRead&&p.GetIndexParameters().Length==0).Take(64).ToArray();
        Log(label+" type="+o.GetType().FullName+"; properties="+string.Join(";",props.Select(p=>p.Name+":"+p.PropertyType.Name)));
        foreach(var p in props.Where(p=>Scalar(p.PropertyType))){try{Log(label+" "+p.Name+"="+Value(p.GetValue(o)));}catch(Exception e){Log(label+" "+p.Name+" unavailable: "+e.GetBaseException().Message);}}
    }
    static void Model(string label,object model,bool details){
        if(model==null){Log(label+" model unavailable");return;}
        Log(label+" "+string.Join("; ",new[]{"getMotionId","getMotionFrame","getMotionFrameDirect","getEndFrame","getFrameRate","get_mtx_","getNodeCount"}.Select(n=>n+"="+Value(Call(model,n)))));
        if(!details)return;
        Fields(label+" model",model);
        try{
            int count=Convert.ToInt32(Call(model,"getNodeCount")??0);
            var name=model.GetType().GetMethod("getNodeName",Instance,null,new[]{typeof(uint)},null);
            var matrix=model.GetType().GetMethod("getNodeMtx",Instance,null,new[]{typeof(string),typeof(Matrix4x4).MakeByRefType()},null);
            for(uint i=0;i<Math.Min(count,64);i++){
                var n=name?.Invoke(model,new object[]{i}) as string;
                if(string.IsNullOrEmpty(n))continue;
                var args=new object[]{n,Matrix4x4.identity};
                var local=matrix?.Invoke(model,args);
                Log(label+" node="+n+"; ref matrix after call="+Value(args[1]));
                Log(label+" node="+n+"; identity-parent matrix="+Value(local));
            }
        }catch(Exception e){Log(label+" nodes error="+e.GetBaseException().Message);}
    }
    static void Collection(string label,object list){
        if(list==null){Log(label+" unavailable");return;}
        int count=Convert.ToInt32(Call(list,"get_Count")??Call(list,"get_Length")??0);
        var index=list.GetType().GetMethod("get_Item",Instance,null,new[]{typeof(int)},null);
        Log(label+" count="+count+"; indexer="+(index!=null));
        if(index==null)return;
        for(int i=0;i<Math.Min(count,16);i++){
            try{
                var item=index.Invoke(list,new object[]{i});string key=label+"["+i+"]";Fields(key,item);
                if(item==null)continue;
                foreach(var p in item.GetType().GetProperties(Instance|BindingFlags.DeclaredOnly).Where(p=>p.CanRead&&p.GetIndexParameters().Length==0&&p.PropertyType.FullName=="P1.System.Gfx.Model"))Model(key+"."+p.Name,p.GetValue(item),true);
            }catch(Exception e){Log(label+" item error="+e.GetBaseException().Message);}
        }
    }
    public static void Observe(object __instance){
        if(until<=0||Time.realtimeSinceStartup>=until||total>=48)return;
        try{
            if(!(__instance is Il2CppObjectBase native)||native.Pointer==IntPtr.Zero)return;
            var id=native.Pointer;float now=Time.realtimeSinceStartup;
            seen.TryGetValue(id,out int samples);
            if(samples>=4||(samples==0&&seen.Count>=12)||(next.TryGetValue(id,out float due)&&now<due))return;
            if(!(Call(__instance,"isRenderUnit") is bool visible)||!visible)return;
            var model=Call(__instance,"get_model_");if(model==null)return;
            seen[id]=samples+1;next[id]=now+.45f;total++;
            string label="unit="+id.ToString("X")+" sample="+samples;
            Log(label+" matrix="+Value(Call(__instance,"getMtx")));
            Model(label,model,samples==0);
            if(samples!=0)return;
            var adding=Call(__instance,"getAddingParam");
            Fields(label+" adding",adding);
            CaptureAddingStats(label,adding);
            Collection(label+" equip",Call(__instance,"get_equip_"));
            Collection(label+" render items",Call(__instance,"get_renderItemArray_"));
        }catch(Exception e){Log("capture error="+e.GetBaseException().Message);}
    }
}

// Metadata-only discovery of the game's own 2D submission API.
// Do not invoke unknown native signatures or mutate graphics state.
internal static class NativeStageProbe {
    internal static void Describe(Assembly asm){
        const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance|BindingFlags.DeclaredOnly;
        try{
            Type[] types;
            try{types=asm.GetTypes();}catch(ReflectionTypeLoadException ex){types=ex.Types.Where(t=>t!=null).ToArray();}
            var candidates=types.Where(t=>t.FullName!=null && (t.FullName.StartsWith("P1.System.Gfx.") || t.FullName=="P1.System.Gfx" || t.FullName.StartsWith("P1.Bases.Organization.BackGround") || t.FullName.StartsWith("P1.Media.MediaManager") || t.FullName.StartsWith("P1.Bases.Camp.Controller"))).OrderBy(t=>t.FullName).ToArray();
            int count=0;
            foreach(var t in candidates){
                try{
                    var methods=t.GetMethods(flags).Where(m=>!m.IsSpecialName && (new[]{"draw","render","sprite","texture","rect","vertex","sceGu","primitive","submit","flush","blit","begin","end","loadimage","loadtex"}.Any(k=>m.Name.IndexOf(k,StringComparison.OrdinalIgnoreCase)>=0))).ToArray();
                    if(methods.Length==0)continue;
                    CreationPreviewPlugin.PanelLog("[PCP native stage] type="+t.FullName+"; methods="+methods.Length);
                    foreach(var m in methods){
                        long rva=-1;try{rva=CreationPreviewPlugin.NativeRva(m);}catch{}
                        CreationPreviewPlugin.PanelLog("[PCP native stage] "+(m.IsStatic?"static ":"instance ")+t.FullName+"."+m.ReturnType.FullName+" "+m.Name+"("+string.Join(", ",m.GetParameters().Select(p=>p.ParameterType.FullName+" "+p.Name))+"); RVA="+rva.ToString("X"));count++;
                    }
                }catch(Exception e){CreationPreviewPlugin.PanelLog("[PCP native stage] type skipped: "+t.FullName+"; "+e.GetBaseException().Message);}
            }
            // Locate the verified texture binding callee and the corresponding state accessors.
            // Read metadata only; never change the game's global texture binding here.
            foreach(var t in types.Where(t=>t.Name=="libgu")){
                try{
                    foreach(var f in t.GetFields(flags))
                        CreationPreviewPlugin.PanelLog("[PCP GU texture] field "+f.FieldType.FullName+" "+f.Name);
                    foreach(var prop in t.GetProperties(flags))
                        CreationPreviewPlugin.PanelLog("[PCP GU texture] property "+prop.PropertyType.FullName+" "+prop.Name+"; write="+prop.CanWrite);
                    foreach(var m in t.GetMethods(flags)){
                        long rva=-1;try{rva=CreationPreviewPlugin.NativeRva(m);}catch{}
                        if(rva==0xB92580 || m.Name.IndexOf("tex",StringComparison.OrdinalIgnoreCase)>=0 || m.Name.IndexOf("status",StringComparison.OrdinalIgnoreCase)>=0 || m.Name.IndexOf("blend",StringComparison.OrdinalIgnoreCase)>=0)
                            CreationPreviewPlugin.PanelLog("[PCP GU texture] method "+m+"; RVA="+rva.ToString("X"));
                    }
                }catch(Exception e){CreationPreviewPlugin.PanelLog("[PCP GU texture] skipped: "+e.GetBaseException().Message);}
            }
            // Read-only inventory of sprite and texture structures, including accessors
            // that the previous method-name filter skipped. No game objects are created.
            foreach(var t in types.Where(t=>t.FullName!=null && (t.FullName=="P1.System.Gfx.Sprite.SpriteParam" || t.FullName=="P1.System.Gfx.Sprite.BlendOp" || t.FullName=="P1.System.Gfx.TextureBundleCore" || t.FullName=="P1.System.Gfx.TextureBundleInterface+Texture" || t.FullName=="P1.System.Gfx.Sprite.Node"))){
                try{
                    CreationPreviewPlugin.PanelLog("[PCP sprite layout] type="+t.FullName+"; valueType="+t.IsValueType+"; enum="+t.IsEnum);
                    foreach(var f in t.GetFields(flags))CreationPreviewPlugin.PanelLog("[PCP sprite layout] field "+f.FieldType.FullName+" "+f.Name);
                    foreach(var prop in t.GetProperties(flags))CreationPreviewPlugin.PanelLog("[PCP sprite layout] property "+prop.PropertyType.FullName+" "+prop.Name+"; write="+prop.CanWrite);
                    foreach(var ctor in t.GetConstructors(flags))CreationPreviewPlugin.PanelLog("[PCP sprite layout] ctor "+ctor);
                    foreach(var m in t.GetMethods(flags))CreationPreviewPlugin.PanelLog("[PCP sprite layout] method "+m);
                    if(t.IsEnum)foreach(var name in Enum.GetNames(t))CreationPreviewPlugin.PanelLog("[PCP sprite layout] enum "+name+"="+Convert.ToInt64(Enum.Parse(t,name)));
                }catch(Exception e){CreationPreviewPlugin.PanelLog("[PCP sprite layout] skipped "+t.FullName+": "+e.GetBaseException().Message);}
            }
            CreationPreviewPlugin.PanelLog("[PCP native stage] catalog complete; types="+candidates.Length+"; methods="+count);
        }catch(Exception e){CreationPreviewPlugin.PanelLog("[PCP native stage] catalog failed: "+e.GetBaseException().Message);}
    }
}
