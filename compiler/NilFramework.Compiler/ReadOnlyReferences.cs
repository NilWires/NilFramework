// Read-only managed pointers.
//
// A managed pointer (byref) type in the compiler's model carries a ReadOnly flag (CliType.ReadOnly). The IL
// verifier refuses a store through a read-only pointer. IL signatures do not say which pointers are read-only;
// C# records it in custom attributes and in the readonly. instruction prefix. This file collects the places
// where that information is read:
//   - "in" and "ref readonly" parameters and "ref readonly" returns (ReadOnlySignature),
//   - the "this" pointer of readonly structs and readonly struct members (ReadOnlyReceiver),
//   - the readonly. prefix of ldelema (ReadOnlyArrayAddress, ValidateReadOnlyPrefix),
//   - addresses of initonly (C# "readonly") instance and static fields (ReadOnlyField, ReadOnlyStaticField).
using System.Collections.Immutable;
using System.Reflection.Emit;
using System.Reflection.Metadata;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Tells whether a set of custom attributes contains
    /// System.Runtime.CompilerServices.IsReadOnlyAttribute or RequiresLocationAttribute. The C# compiler puts
    /// IsReadOnlyAttribute on "in" parameters, "ref readonly" returns, readonly structs and readonly members,
    /// and RequiresLocationAttribute on "ref readonly" parameters. Only an attribute whose type is referenced
    /// from another assembly (a type reference) is recognised.
    /// </summary>
    private bool HasReadOnlyAttribute(CustomAttributeHandleCollection attributes)
    {
        foreach (var handle in attributes)
        {
            var customAttribute = metadata.GetCustomAttribute(handle);
            if (customAttribute.Constructor.Kind != HandleKind.MemberReference)
                continue;
            var constructor = metadata.GetMemberReference((MemberReferenceHandle)customAttribute.Constructor);
            if (constructor.Parent.Kind != HandleKind.TypeReference)
                continue;
            var attributeType = metadata.GetTypeReference((TypeReferenceHandle)constructor.Parent);
            if (
                metadata.GetString(attributeType.Namespace) == "System.Runtime.CompilerServices"
                && metadata.GetString(attributeType.Name) is "IsReadOnlyAttribute" or "RequiresLocationAttribute"
            )
                return true;
        }
        return false;
    }

    /// <summary>
    /// Returns a copy of a decoded method signature in which every byref parameter and a byref return type
    /// that the method definition marks as read-only has its ReadOnly flag set.
    /// </summary>
    /// <param name="definition">The method definition whose parameter rows carry the attributes.</param>
    /// <param name="signature">The signature of that method as decoded from metadata.</param>
    private MethodSignature<CliType> ReadOnlySignature(MethodDefinition definition, MethodSignature<CliType> signature)
    {
        var parameterTypes = signature.ParameterTypes.ToArray();
        var result = signature.ReturnType;
        foreach (var handle in definition.GetParameters())
        {
            var parameter = metadata.GetParameter(handle);
            if (!HasReadOnlyAttribute(parameter.GetCustomAttributes()))
                continue;
            // Parameter row 0 describes the return value; rows 1..n describe the parameters in order.
            if (parameter.SequenceNumber == 0 && result.IsByRef)
                result = result with { ReadOnly = true };
            else if (
                parameter.SequenceNumber > 0
                && parameter.SequenceNumber <= parameterTypes.Length
                && parameterTypes[parameter.SequenceNumber - 1].IsByRef
            )
                parameterTypes[parameter.SequenceNumber - 1] = parameterTypes[parameter.SequenceNumber - 1] with
                {
                    ReadOnly = true,
                };
        }
        return new(
            signature.Header,
            result,
            signature.RequiredParameterCount,
            signature.GenericParameterCount,
            parameterTypes.ToImmutableArray()
        );
    }

    /// <summary>
    /// Tells whether the "this" pointer of a struct instance method is read-only: the method or its declaring
    /// type carries the read-only attribute, and the method is not an instance constructor, which must be able
    /// to assign the fields.
    /// </summary>
    private bool ReadOnlyReceiver(MethodDefinition definition) =>
        metadata.GetString(definition.Name) != ".ctor"
        && (
            HasReadOnlyAttribute(definition.GetCustomAttributes())
            || HasReadOnlyAttribute(metadata.GetTypeDefinition(definition.GetDeclaringType()).GetCustomAttributes())
        );

    /// <summary>
    /// Tells whether an ldelema instruction is preceded by the readonly. prefix. The prefix makes the resulting
    /// element pointer read-only; the emitter then omits the check that the array has exactly the static element
    /// type, which protects writes through the pointer.
    /// </summary>
    internal bool ReadOnlyArrayAddress(MethodModel method, Instruction instruction) =>
        method.Instructions.Any(candidate => candidate.Next == instruction.Offset && candidate.Op == OpCodes.Readonly);

    /// <summary>
    /// Checks the use of a readonly. prefix instruction: it must be followed directly by ldelema, and nothing
    /// may separate the two (no branch to the ldelema, no exception region starting or ending at it).
    /// </summary>
    private void ValidateReadOnlyPrefix(MethodModel method, Instruction prefix)
    {
        var next = method.Instructions.FirstOrDefault(instruction => instruction.Offset == prefix.Next);
        if (next == null || next.Op != OpCodes.Ldelema)
            throw new CompilationException("readonly prefix must immediately precede ldelema");
        // A branch to the ldelema, or a region boundary at it, would let it run without its prefix or split
        // the pair between regions.
        if (
            method.Instructions.Any(instruction => instruction.BranchTargets.Contains(next.Offset))
            || method.Regions.Any(region =>
                region.TryOffset == next.Offset
                || region.TryOffset + region.TryLength == next.Offset
                || region.HandlerOffset == next.Offset
                || region.HandlerOffset + region.HandlerLength == next.Offset
                || region.Kind == ExceptionRegionKind.Filter && region.FilterOffset == next.Offset
            )
        )
            throw new CompilationException(
                "Control flow or exception boundary cannot split readonly prefix and ldelema"
            );
    }

    /// <summary>
    /// Tells whether an instance field is read-only for the code of <paramref name="method"/>: the field is
    /// initonly (C# "readonly") and the method is not a constructor of the type that declares the field.
    /// </summary>
    internal bool ReadOnlyField(MethodModel method, FieldModel field) =>
        (metadata.GetFieldDefinition(field.Handle).Attributes & System.Reflection.FieldAttributes.InitOnly) != 0
        && (
            !method.IsConstructor
            || metadata.GetMethodDefinition(method.Handle).GetDeclaringType() != field.Owner.Handle
        );

    /// <summary>
    /// Tells whether the static field named by a static field instruction is read-only for the code of
    /// <paramref name="method"/>: the field is initonly and the method is not the static constructor (.cctor)
    /// of the type that declares the field.
    /// </summary>
    internal bool ReadOnlyStaticField(MethodModel method, Instruction instruction)
    {
        var field = StaticField(instruction);
        // StaticField returns the member index in the static block, which is the field position plus 4 (see
        // StaticInitialization.cs); subtract 4 to index the field list.
        var definition = metadata.GetFieldDefinition(field.Layout.Fields[field.Index - 4].Handle);
        return (definition.Attributes & System.Reflection.FieldAttributes.InitOnly) != 0
            && (
                metadata.GetString(metadata.GetMethodDefinition(method.Handle).Name) != ".cctor"
                || metadata.GetMethodDefinition(method.Handle).GetDeclaringType() != field.Layout.Type.Definition
            );
    }
}
