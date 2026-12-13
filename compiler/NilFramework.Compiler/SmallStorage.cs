namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    // Managed ABI slots keep their existing i32 layout. A managed byref can
    // update only the low byte/word, so normalize before using a typed value.
    private string NormalizeStorageValue(CliType type,string value,Func<string> fresh,Action<string> emit)
    {
        int width=type.Kind is TypeKind.Byte or TypeKind.SByte?8:type.Kind is TypeKind.Char or TypeKind.UInt16 or TypeKind.Int16?16:32;
        if(width<32){
            string low=fresh(),result=fresh();emit($"{low} = trunc i32 {value} to i{width}");
            emit($"{result} = {(type.Kind is TypeKind.SByte or TypeKind.Int16?"sext":"zext")} i{width} {low} to i32");return result;
        }
        if(type.Kind==TypeKind.ValueType)
            foreach(var field in Layout(type).Fields.Where(f=>NeedsStorageNormalization(f.Type))){
                string part=fresh();emit($"{part} = extractvalue {type.Llvm} {value},{field.Index}");
                string normalized=NormalizeStorageValue(field.Type,part,fresh,emit),updated=fresh();
                emit($"{updated} = insertvalue {type.Llvm} {value},{field.Type.Llvm} {normalized},{field.Index}");value=updated;
            }
        return value;
    }
    private bool NeedsStorageNormalization(CliType type)=>type.Kind is TypeKind.Byte or TypeKind.SByte or TypeKind.Char or TypeKind.UInt16 or TypeKind.Int16 ||
        type.Kind==TypeKind.ValueType && Layout(type).Fields.Any(f=>NeedsStorageNormalization(f.Type));
}
