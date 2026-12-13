using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Text;
namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private bool arraySafety;
    private CliType? arrayMismatchType;
    private const string ArrayMismatchMessage="Attempted to access an element as a type incompatible with the array.";
    private void RememberArrayTypes(CliType type)
    {
        if(type.IsByRef) {RememberArrayTypes(type.Element!);return;}
        if(type.Kind!=TypeKind.Array) return;
        if(!arrays.ContainsKey(type)) arrays.Add(type,"ha_array_"+arrays.Count);
        RememberArrayTypes(type.Element!);
    }
    private void PrepareArraySafety()
    {
        arraySafety=managedArrayCopy;
        foreach(var method in methods.Values) {
            foreach(var type in method.Arguments.Concat(method.Locals).Append(method.Signature.ReturnType)) RememberArrayTypes(type);
            var previous=activeMethod;activeMethod=method;
            try {
                if(method.Instructions.Any(i=>i.Op==OpCodes.Stelem_Ref || (i.Op==OpCodes.Stelem || i.Op==OpCodes.Ldelema) && TokenType(i).IsReference)) arraySafety=true;
            } finally {activeMethod=previous;}
        }
        if(!arraySafety) return;
        foreach(var handle in metadata.TypeDefinitions) {
            var t=metadata.GetTypeDefinition(handle);
            if(metadata.GetString(t.Namespace)=="System" && metadata.GetString(t.Name)=="ArrayTypeMismatchException") {
                arrayMismatchType=DefinedType(handle);
                if(!Accepts(ExceptionTypes.Resolve("SystemException")!,arrayMismatchType)) throw new CompilationException("ArrayTypeMismatchException profile contract must derive from SystemException");
                Layout(arrayMismatchType);break;
            }
        }
        RememberLiteral(ArrayMismatchMessage);
        foreach(var array in arrays.Keys.ToArray()) {
            var element=array.Element!;
            if(!element.IsReference) continue;
            if(InterfaceTest(element)) interfaceTests.Add(element);
            else if(!element.Definition.IsNil) Layout(element);
        }
    }
    private void EmitArraySafety(StringBuilder output)
    {
        if(!arraySafety) return;
        string mismatchInfo;
        if(arrayMismatchType!=null) mismatchInfo=TypeInfo(arrayMismatchType);
        else {
            // Source-only profiles need no framework dependency just to perform
            // a safe store. This descriptor uses the unchanged exception ABI.
            int p=pointerBits/8;
            output.AppendLine($"@ha_array_mismatch_refs = private constant [3 x i32] [i32 {p}, i32 {2*p}, i32 {3*p}]\n@ha_array_mismatch_info = private constant %ha_type_info {{ i32 5, i32 ptrtoint (ptr getelementptr (%ha_exception, ptr null, i32 1) to i32), i32 3, ptr @ha_array_mismatch_refs, i32 0, i32 0, ptr {TypeInfo(ExceptionTypes.Resolve("SystemException")!)} }}");
            mismatchInfo="@ha_array_mismatch_info";
        }
        output.AppendLine($"define private void @ha_array_mismatch(ptr %ctx) {{\nentry:\n  %exception = call ptr @ha_alloc(ptr %ctx, ptr {mismatchInfo})\n  %ok = icmp ne ptr %exception, null\n  br i1 %ok, label %raise, label %oom\noom:\n  call void @ha_exception_raise_status(ptr %ctx, i32 0)\n  ret void\nraise:\n  call void @ha_exception_init(ptr %ctx, ptr %exception, i32 2, ptr null, ptr null, ptr null, i32 0)\n  call void @ha_exception_set_type_message(ptr %exception, ptr @{literals[ArrayMismatchMessage]}, i32 {ArrayMismatchMessage.Length})\n  call void @ha_exception_throw(ptr %ctx, ptr %exception)\n  ret void\n}}");
        output.AppendLine("define private void @ha_array_store_check(ptr %ctx, ptr %array, ptr %value) {\nentry:\n  %nil = icmp eq ptr %value, null\n  br i1 %nil, label %done, label %check\ncheck:");
        int index=0;
        foreach(var array in arrays.Keys.Where(a=>a.Element!.IsReference)) {
            var element=array.Element!;
            output.AppendLine($"  %match{index} = call i32 @ha_object_type_equals(ptr %array, ptr {TypeInfo(array)})\n  %hit{index} = icmp ne i32 %match{index}, 0\n  br i1 %hit{index}, label %value{index}, label %next{index}\nvalue{index}:");
            if(element==CliType.Object) output.AppendLine("  br label %done");
            else {
                string call=InterfaceTest(element) ? $"@{InterfaceTestSymbol(element)}(ptr %value)" : $"@ha_object_is(ptr %value, ptr {TypeInfo(element)})";
                output.AppendLine($"  %allowed{index} = call i32 {call}\n  %valid{index} = icmp ne i32 %allowed{index}, 0\n  br i1 %valid{index}, label %done, label %mismatch");
            }
            output.AppendLine($"next{index}:");index++;
        }
        output.AppendLine("  br label %mismatch\nmismatch:\n  call void @ha_array_mismatch(ptr %ctx)\n  ret void\ndone:\n  ret void\n}");
    }
}
