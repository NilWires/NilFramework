using System.Text.Json;
using System.Security.Cryptography;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private static int DebugAlign(int value,int align) => (value+align-1)/align*align;
    private (int Bytes,int Align) DebugShape(CliType type) => type.Kind==TypeKind.ValueType ? DebugLayout(Layout(type)).Shape : type.IsByRef ? (pointerBits/4,pointerBits/8) : type.IsReference ? (pointerBits/8,pointerBits/8) : (type.Bits/8,type.Bits/8);
    private ((int Bytes,int Align) Shape,List<object> Fields) DebugLayout(ClassLayout layout)
    {
        int offset=0,align=1; var fields=new List<object>();
        if(!layout.ValueType) {
            if(layout.Base is { Definition.IsNil:false } parent) {
                var inherited=DebugLayout(Layout(parent)); offset=inherited.Shape.Bytes; align=inherited.Shape.Align; fields.AddRange(inherited.Fields);
            } else if(layout.Base?.Kind==TypeKind.Exception) {
                foreach(int size in new[]{pointerBits/8,pointerBits/8,pointerBits/8,pointerBits/8,4,pointerBits/8,4}) { offset=DebugAlign(offset,size)+size; align=Math.Max(align,size); }
                offset=DebugAlign(offset,align);
            } else { offset=align=pointerBits/8; }
        }
        foreach(var field in layout.Fields) {
            var shape=DebugShape(field.Type); offset=DebugAlign(offset,shape.Align);
            fields.Add(new { name=field.Name,offset,type=DebugHint(field.Type) }); offset+=shape.Bytes; align=Math.Max(align,shape.Align);
        }
        return ((DebugAlign(Math.Max(offset,1),align),align),fields);
    }
    private object DebugHint(CliType t) => new {
        kind=t.Kind.ToString(), name=t.Definition.IsNil ? t.Kind.ToString() : TypeName(t.Definition),
        symbol=t.Definition.IsNil || t.Kind==TypeKind.Delegate ? null : t.Symbol+"_info",
        element=t.Element==null ? null : DebugHint(t.Element)
    };
    private string DebugContextName(MethodModel m)
    {
        var names=metadata.GetMethodDefinition(m.Handle).GetParameters().Select(metadata.GetParameter).Select(p => metadata.GetString(p.Name)).ToHashSet();
        if(pdb!=null) foreach(var scope in pdb.GetLocalScopes(m.Handle)) foreach(var h in pdb.GetLocalScope(scope).GetLocalVariables()) names.Add(pdb.GetString(pdb.GetLocalVariable(h).Name));
        string name="__nilframework_context"; while(names.Contains(name)) name+="_"; return name;
    }
    public string DebugMap()=>Invariant(DebugMapInvariant);
    private string DebugMapInvariant()
    {
        var methodNames=methods.Values.Where(m => !m.Native).ToDictionary(m => m.Symbol,m => m.Name);
        var scopedVariables=new Dictionary<string,List<object>>();
        var variables=new Dictionary<string,Dictionary<string,object>>();
        foreach(var m in methods.Values.Where(m => !m.Native)) {
            var names=new Dictionary<string,object>();
            for(int i=0;i<m.Arguments.Length;i++) {
                int sequence=m.IsStatic ? i+1 : i;
                string name=!m.IsStatic && i==0 ? "this" : metadata.GetMethodDefinition(m.Handle).GetParameters().Select(metadata.GetParameter)
                    .Where(p => p.SequenceNumber==sequence).Select(p => metadata.GetString(p.Name)).FirstOrDefault() ?? $"arg{i}";
                names[name]=DebugHint(m.Arguments[i]);
            }
            var scopes=new List<object>();
            var points=pdb?.GetMethodDebugInformation(m.Handle).GetSequencePoints().Where(p => !p.IsHidden).ToArray() ?? [];
            var localNames=new Dictionary<int,string>();
            if(pdb!=null) foreach(var scope in pdb.GetLocalScopes(m.Handle)) foreach(var h in pdb.GetLocalScope(scope).GetLocalVariables()) {
                var local=pdb.GetLocalVariable(h); localNames.TryAdd(local.Index,pdb.GetString(local.Name));
                var info=pdb.GetLocalScope(scope);
                int start=points.LastOrDefault(p => p.Offset<=info.StartOffset).StartLine;
                int end=points.LastOrDefault(p => p.Offset<info.StartOffset+info.Length).StartLine;
                scopes.Add(new{name=pdb.GetString(local.Name),type=DebugHint(m.Locals[local.Index]),startLine=start,endLine=end});
            }
            for(int i=0;i<m.Locals.Length;i++) names[localNames.GetValueOrDefault(i,$"local{i}")]=DebugHint(m.Locals[i]);
            variables[m.Symbol]=names; scopedVariables[m.Symbol]=scopes;
        }
        var types=layouts.Values.ToArray().ToDictionary(l => l.Symbol+"_info",l => {
            var layout=DebugLayout(l); return new { name=l.Name,kind=l.ValueType ? "struct" : "object",size=layout.Shape.Bytes,fields=layout.Fields };
        });
        var staticTypes=statics.Values.ToDictionary(l => l.Symbol+"_info",l => {
            int p=pointerBits/8,offset=p*3+4,align=p; var fields=new List<object>();
            foreach(var field in l.Fields) { var shape=DebugShape(field.Type); offset=DebugAlign(offset,shape.Align); fields.Add(new{name=metadata.GetString(metadata.GetFieldDefinition(field.Handle).Name),offset,type=DebugHint(field.Type)}); offset+=shape.Bytes; align=Math.Max(align,shape.Align); }
            return new {name=TypeName(l.Type.Definition),size=DebugAlign(offset,align),fields};
        });
        var boxes=boxedValues.ToDictionary(t => BoxSymbol(t)+"_info",DebugHint);
        var contextVariables=objects ? methods.Values.Where(m => !m.Native).ToDictionary(m => m.Symbol,DebugContextName) : new Dictionary<string,string>();
        var root=methods.Values.Single(m=>m.Symbol=="ha_entry");
        var entryPoint=new {returnKind=root.Signature.ReturnType.Kind.ToString(),arguments=EntryTakesArguments(root) ? [] : root.Arguments.Select(t=>t.Kind.ToString()).ToArray()};
        var compilation = new { reachableMethods = methods.Count, constructedGenericTypes = signatures.ConstructedTypeCount, limits, stackTrace = stackTraceEnabled, weakReferences = weakReferencesEnabled };
        var resolver = new { mode = resolverMode.ToString(), provider = bindingResolver?.Name, declarationSignatureSelections, legacyMethodBindings, legacyFieldBindings, legacyDispatchBindings, checks = bindingAudit };
        return JsonSerializer.Serialize(new { schemaVersion=1,entryPoint,compilation,resolver,nativeExports=marshalExports.Values.ToArray(),usbDebug,usbPoints=usbPoints.Select(p=>new {symbol=p.Symbol,method=p.Method,file=p.File,line=p.Line}),scopedVariables,staticTypes,boxes,contextVariables,pointerBits,assemblySha256=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(assemblyPath))),methods=methodNames,variables,types },new JsonSerializerOptions {WriteIndented=true, MaxDepth=16384});
    }
}
