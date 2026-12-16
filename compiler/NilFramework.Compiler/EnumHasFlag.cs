// Enum.HasFlag. Two shapes of call are replaced by generated functions:
//   - a constrained callvirt on the address of an enum value calls ha_enum_hasflag_<enum>(ctx, receiver, flag),
//     one function per enum type, and the receiver is not boxed;
//   - a call on a boxed receiver calls ha_enum_hasflag(ctx, value, flag), which finds the enum type at run time.
// In both the flag argument is a boxed enum and must have the type of the receiver.
//
// EnumHasFlagIntrinsic is called from Intrinsic (Sequences.cs) and EmitEnumHasFlag from the module writer
// (AotCompiler.cs).
//
// Exception kinds passed to ha_exception_raise in this file: 3 NullReferenceException, 6 ArgumentException, 7
// ArgumentNullException.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>Set when a HasFlag call with a boxed receiver exists, so that ha_enum_hasflag must be
    /// emitted.</summary>
    private bool enumHasFlag;

    /// <summary>The enum types that are receivers of a constrained HasFlag call. Each gets its own
    /// function.</summary>
    private readonly HashSet<CliType> constrainedEnumHasFlags = [];

    /// <summary>Recognises a call to System.Enum.HasFlag(Enum) and returns the intrinsic for it, or null for any
    /// other instruction.</summary>
    private RuntimeIntrinsic? EnumHasFlagIntrinsic(Instruction instruction)
    {
        if (
            instruction.Op != System.Reflection.Emit.OpCodes.Call
            && instruction.Op != System.Reflection.Emit.OpCodes.Callvirt
        )
            return null;
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeReference || metadata.GetString(member.Name) != "HasFlag")
            return null;
        var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (metadata.GetString(parent.Namespace) != "System" || metadata.GetString(parent.Name) != "Enum")
            return null;
        // HasFlag has one shape: an instance method bool HasFlag(Enum).
        var signature = member.DecodeMethodSignature(signatures, null);
        if (
            !signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ReturnType != CliType.Boolean
            || !signature.ParameterTypes.SequenceEqual(new[] { CliType.EnumBase })
        )
            throw new CompilationException("Invalid Enum.HasFlag contract");
        // The instruction immediately before the call. A constrained prefix that names an enum type means the
        // receiver is the address of an unboxed enum value.
        var preceding = activeMethod?.Instructions.LastOrDefault(candidate => candidate.Next == instruction.Offset);
        if (
            preceding?.Op == System.Reflection.Emit.OpCodes.Constrained
            && TokenType(preceding) is { IsEnum: true } type
        )
        {
            ValidateConstrainedIntrinsic(instruction);
            // The generated function compares the flag argument with the box type of this enum, so the box type must
            // exist.
            RememberBox(type);
            constrainedEnumHasFlags.Add(type);
            return new(
                "ha_enum_hasflag_" + ValueSymbol(type),
                [new CliType(TypeKind.ByRef, Element: type, ReadOnly: true), CliType.EnumBase],
                CliType.Boolean,
                Receiver: true,
                Special: "constrained_enum_hasflag"
            );
        }
        // Otherwise the receiver is a boxed enum.
        enumHasFlag = true;
        return new(
            "ha_enum_hasflag",
            [CliType.EnumBase, CliType.EnumBase],
            CliType.Boolean,
            Receiver: true,
            Special: "enum_hasflag"
        );
    }

    /// <summary>Writes the HasFlag functions. Each returns 1 when every bit of the flag is set in the receiver. A
    /// null flag raises ArgumentNullException (kind 7) and a flag whose type differs from the receiver's raises
    /// ArgumentException (kind 6).</summary>
    private void EmitEnumHasFlag(StringBuilder output)
    {
        // One function per enum type used through a constrained call. The receiver is a by-ref pair whose element 0
        // is the address of the value; a null address raises NullReferenceException (kind 3).
        foreach (var type in constrainedEnumHasFlags)
        {
            string boxSymbol = BoxSymbol(type),
                byRefType = new CliType(TypeKind.ByRef, Element: type).Llvm;
            // 8 or 16 when the receiver is read from memory as a narrow integer and extended to i32; 0 when it is read
            // in its LLVM type.
            int width =
                type.Kind is TypeKind.SByte or TypeKind.Byte ? 8
                : type.Kind is TypeKind.Int16 or TypeKind.UInt16 ? 16
                : 0;
            // The instructions that read the receiver into %left.
            string load =
                width == 0
                    ? $"  %left = load {type.Llvm},ptr %address,align 4"
                    : $"  %small = load i{width},ptr %address,align 1\n  %left = {(type.Kind is TypeKind.SByte or TypeKind.Int16 ? "sext" : "zext")} i{width} %small to i32";
            output.AppendLine(
                $"define private i32 @ha_enum_hasflag_{ValueSymbol(type)}(ptr %ctx,{byRefType} %receiver,ptr %flag) {{\nentry:\n  %address = extractvalue {byRefType} %receiver,0\n  %badreceiver = icmp eq ptr %address,null\n  br i1 %badreceiver,label %receiver_null,label %checkflag\nreceiver_null:\n  call void @ha_exception_raise(ptr %ctx,i32 3)\n  ret i32 0\ncheckflag:\n  %nil = icmp eq ptr %flag,null\n  br i1 %nil,label %null,label %check\nnull:\n  call void @ha_exception_raise(ptr %ctx,i32 7)\n  ret i32 0\ncheck:\n  %same = call i32 @ha_object_type_equals(ptr %flag,ptr @{boxSymbol}_info)\n  %valid = icmp ne i32 %same,0\n  br i1 %valid,label %bits,label %invalid\nbits:\n  %flagptr = getelementptr %{boxSymbol},ptr %flag,i32 0,i32 1\n{load}\n  %right = load {type.Llvm},ptr %flagptr,align 4\n  %masked = and {type.Llvm} %left,%right\n  %contains = icmp eq {type.Llvm} %masked,%right\n  %result = zext i1 %contains to i32\n  ret i32 %result\ninvalid:\n  call void @ha_exception_raise(ptr %ctx,i32 6)\n  ret i32 0\n}}"
            );
        }
        if (!enumHasFlag)
            return;
        // ha_enum_hasflag for boxed receivers: try each boxed enum type in turn. When the receiver has that type the
        // flag must be a box of the same type. A receiver that is not a boxed enum ends in the block that raises
        // ArgumentException.
        output.AppendLine(
            "define private i32 @ha_enum_hasflag(ptr %ctx,ptr %value,ptr %flag) {\nentry:\n  %nil = icmp eq ptr %flag,null\n  br i1 %nil,label %null,label %check\nnull:\n  call void @ha_exception_raise(ptr %ctx,i32 7)\n  ret i32 0\ncheck:"
        );
        int index = 0;
        foreach (var type in boxedValues.Where(boxedType => boxedType.IsEnum))
        {
            string boxSymbol = BoxSymbol(type);
            output.AppendLine(
                $"  %match{index} = call i32 @ha_object_type_equals(ptr %value,ptr @{boxSymbol}_info)\n  %hit{index} = icmp ne i32 %match{index},0\n  br i1 %hit{index},label %flag{index},label %next{index}\nflag{index}:\n  %same{index} = call i32 @ha_object_type_equals(ptr %flag,ptr @{boxSymbol}_info)\n  %valid{index} = icmp ne i32 %same{index},0\n  br i1 %valid{index},label %bits{index},label %invalid\nbits{index}:\n  %leftptr{index} = getelementptr %{boxSymbol},ptr %value,i32 0,i32 1\n  %rightptr{index} = getelementptr %{boxSymbol},ptr %flag,i32 0,i32 1\n  %left{index} = load {type.Llvm},ptr %leftptr{index},align 4\n  %right{index} = load {type.Llvm},ptr %rightptr{index},align 4\n  %masked{index} = and {type.Llvm} %left{index},%right{index}\n  %contains{index} = icmp eq {type.Llvm} %masked{index},%right{index}\n  %result{index} = zext i1 %contains{index} to i32\n  ret i32 %result{index}\nnext{index}:"
            );
            index++;
        }
        output.AppendLine(
            "  br label %invalid\ninvalid:\n  call void @ha_exception_raise(ptr %ctx,i32 6)\n  ret i32 0\n}"
        );
    }
}
