// Normalization of 8-bit and 16-bit integers held in 32-bit storage.
//
// Byte, SByte, Int16, UInt16 and Char values have the LLVM type i32 in the generated code (CliType.Llvm). Only
// the low 8 or 16 bits are significant: a write through a managed pointer changes only those, so the upper bits
// of a slot need not be the sign or zero extension of the low ones. The helpers here emit the IR that rebuilds
// a well-formed i32 from the low bits. The emitter applies it when a value is pushed on the evaluation stack
// (LlvmEmitter.cs); the marshalling stubs and the equality and hash helpers apply it to values they load
// (Marshalling.cs, ObjectEquality.cs).
namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    // Managed ABI slots keep their existing i32 layout. A managed byref can
    // update only the low byte/word, so normalize before using a typed value.
    /// <summary>
    /// Emits IR that normalizes a value of <paramref name="type"/> and returns the name of the normalized value.
    /// A small integer is truncated to its width and extended again (sign extension for SByte and Int16, zero
    /// extension for Byte, UInt16 and Char); a struct has each affected field normalized recursively; any other
    /// value is returned unchanged without emitting anything.
    /// </summary>
    /// <param name="type">Type of the value.</param>
    /// <param name="value">LLVM operand holding the value (i32 for a small integer, a struct for a value type).</param>
    /// <param name="fresh">Supplies a new temporary name.</param>
    /// <param name="emit">Appends one instruction line to the function being emitted.</param>
    private string NormalizeStorageValue(CliType type, string value, Func<string> fresh, Action<string> emit)
    {
        // Number of significant bits; 32 stands for "nothing to do at this level".
        int width =
            type.Kind is TypeKind.Byte or TypeKind.SByte ? 8
            : type.Kind is TypeKind.Char or TypeKind.UInt16 or TypeKind.Int16 ? 16
            : 32;
        if (width < 32)
        {
            // low: the significant bits; result: those bits extended back to 32.
            string low = fresh(),
                result = fresh();
            emit($"{low} = trunc i32 {value} to i{width}");
            emit(
                $"{result} = {(type.Kind is TypeKind.SByte or TypeKind.Int16 ? "sext" : "zext")} i{width} {low} to i32"
            );
            return result;
        }
        // A struct value: take out each field that contains small integers, normalize it and put it back.
        // Each insertvalue yields a new struct value, which replaces `value` for the next field.
        if (type.Kind == TypeKind.ValueType)
            foreach (var field in Layout(type).Fields.Where(candidate => NeedsStorageNormalization(candidate.Type)))
            {
                string part = fresh();
                emit($"{part} = extractvalue {type.Llvm} {value},{field.Index}");
                string normalized = NormalizeStorageValue(field.Type, part, fresh, emit),
                    updated = fresh();
                emit($"{updated} = insertvalue {type.Llvm} {value},{field.Type.Llvm} {normalized},{field.Index}");
                value = updated;
            }
        return value;
    }

    /// <summary>
    /// Whether <see cref="NormalizeStorageValue"/> would emit anything for <paramref name="type"/>: it is an
    /// 8-bit or 16-bit integer, or a struct that contains one at any depth.
    /// </summary>
    private bool NeedsStorageNormalization(CliType type) =>
        type.Kind is TypeKind.Byte or TypeKind.SByte or TypeKind.Char or TypeKind.UInt16 or TypeKind.Int16
        || type.Kind == TypeKind.ValueType && Layout(type).Fields.Any(field => NeedsStorageNormalization(field.Type));
}
