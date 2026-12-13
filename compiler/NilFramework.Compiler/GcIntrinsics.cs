using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private bool NeedsGcStats(MethodModel method)=>method.Instructions.Any(i=>i.Op==OpCodes.Call && GcIntrinsic(i,MetadataTokens.EntityHandle(i.Operand))?.Special=="gc_free");
    private RuntimeIntrinsic? GcIntrinsic(Instruction instruction,EntityHandle handle)
    {
        if(instruction.Op!=OpCodes.Call || handle.Kind!=HandleKind.MethodDefinition)return null;
        var method=metadata.GetMethodDefinition((MethodDefinitionHandle)handle);
        if(TypeName(method.GetDeclaringType())!="System.GcRuntime")return null;
        var signature=method.DecodeSignature(signatures,null);
        if((method.Attributes&MethodAttributes.Static)==0 || method.GetGenericParameters().Count!=0 || signature.ParameterTypes.Length!=0)
            throw new CompilationException("Invalid GC intrinsic signature");
        return metadata.GetString(method.Name) switch {
            "Collect" when signature.ReturnType==CliType.Int32 => new("ha_collect",[],CliType.Int32),
            "FreeBytes" when signature.ReturnType==CliType.UInt32 => new("",[],CliType.UInt32,Special:"gc_free"),
            _=>throw new CompilationException("Unknown GC intrinsic")
        };
    }
    private string? EmitGcIntrinsic(RuntimeIntrinsic intrinsic,Action<string> line,Func<string> fresh,Action<string> label,Func<int,string> failure)
    {
        if(intrinsic.Special!="gc_free")return null;
        // ABI-5 HaHeapStats is nine size_t fields; storage is reserved once in
        // the method prologue, never dynamically inside a managed loop.
        string status=fresh(),ok=fresh(),ready="gc_stats_"+fresh()[1..],address=fresh(),bytes=fresh();
        line($"{status} = call i32 @ha_heap_stats(ptr %ctx,ptr %gc_heap_stats)");
        line($"{ok} = icmp eq i32 {status},0");line($"br i1 {ok},label %{ready},label %{failure(12)}");label(ready);
        line($"{address} = getelementptr [9 x {SizeType}],ptr %gc_heap_stats,i32 0,i32 3");
        line($"{bytes} = load {SizeType},ptr {address},align {pointerBits/8}");
        if(pointerBits==32)return bytes;
        string large=fresh(),bounded=fresh(),result=fresh();
        line($"{large} = icmp ugt i64 {bytes},4294967295");line($"{bounded} = select i1 {large},i64 4294967295,i64 {bytes}");line($"{result} = trunc i64 {bounded} to i32");return result;
    }
}
