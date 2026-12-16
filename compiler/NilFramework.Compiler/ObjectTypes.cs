// Support for Object.GetType().
//
// System.Type objects are produced by managed library code, the class NilFramework.CompilerServices.TypeMetadata
// (framework/collections/TypeMetadata.cs), which identifies each type by a small integer id assigned by the
// compiler (RememberRuntimeType in RuntimeTypeMetadata.cs). This file connects GetType() to that class:
//   - obj.GetType() on a reference is redirected to TypeMetadata.OfObject(obj), which calls the private
//     TypeMetadata.ObjectId(obj) to obtain the id of the object's runtime type;
//   - the managed body of ObjectId is a placeholder that throws; calls of it are bound to the generated function
//     ha_object_type_id, a chain of exact type comparisons that returns the id (EmitObjectTypes);
//   - GetType() on a value type through a constrained call needs no lookup: the type is known while compiling
//     and the call becomes TypeMetadata.Get(id) with a constant id.
// ObjectTypeIntrinsic is called from the intrinsic lookup in Sequences.cs.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Set when the program needs the type id of an arbitrary object, so that ha_object_type_id must be emitted
    /// and ids must be assigned to all concrete types.
    /// </summary>
    private bool objectTypes;

    /// <summary>
    /// The type metadata id returned by ha_object_type_id for each concrete runtime type. A boxed value maps to
    /// the id of its value type.
    /// </summary>
    private readonly Dictionary<CliType, int> objectTypeIds = [];

    /// <summary>
    /// Recognizes the calls involved in Object.GetType(): the library's TypeMetadata.ObjectId and a reference to
    /// GetType on a built-in base type.
    /// </summary>
    /// <param name="instruction">A call-like instruction in <see cref="activeMethod"/>.</param>
    /// <returns>The intrinsic that replaces the call, or null when the instruction is neither of the two.</returns>
    /// <exception cref="CompilationException">A recognized method or helper has an unexpected shape.</exception>
    private RuntimeIntrinsic? ObjectTypeIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        // Case 1: the library's own call of TypeMetadata.ObjectId(object), a static int method. It is replaced
        // by a call of the generated function ha_object_type_id.
        if (token.Kind == HandleKind.MethodDefinition)
        {
            var method = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
            if (
                TypeName(method.GetDeclaringType()) != "NilFramework.CompilerServices.TypeMetadata"
                || metadata.GetString(method.Name) != "ObjectId"
            )
                return null;
            var signature = method.DecodeSignature(signatures, null);
            if (
                signature.Header.IsInstance
                || signature.GenericParameterCount != 0
                || signature.ReturnType != CliType.Int32
                || !signature.ParameterTypes.SequenceEqual(new[] { CliType.Object })
            )
                throw new CompilationException("Invalid Object.GetType descriptor contract");
            objectTypes = true;
            return new("ha_object_type_id", [CliType.Object], CliType.Int32, Special: "type_metadata_object_id");
        }
        // Case 2: a call of GetType() referenced on a built-in type: Object, ValueType, Enum, Array, String,
        // Delegate, Type or one of the built-in exception classes.
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeReference || metadata.GetString(member.Name) != "GetType")
            return null;
        var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        string parentName = metadata.GetString(parent.Name);
        if (
            metadata.GetString(parent.Namespace) != "System"
            || parentName is not ("Object" or "ValueType" or "Enum" or "Array" or "String" or "Delegate" or "Type")
                && ExceptionTypes.Resolve(parentName) == null
        )
            return null;
        // The signature of the referenced GetType.
        var requested = member.DecodeMethodSignature(signatures, null);
        // System.Type also has GetType overloads that are static or take parameters. Those are not this
        // intrinsic and are left to ordinary resolution.
        if (parentName == "Type" && (!requested.Header.IsInstance || requested.ParameterTypes.Length != 0))
            return null;
        // Anything else must be the parameterless instance method returning the profile's System.Type.
        if (
            !requested.Header.IsInstance
            || requested.GenericParameterCount != 0
            || requested.ParameterTypes.Length != 0
            || requested.ReturnType.Definition.IsNil
            || ProfileTypeName(requested.ReturnType.Definition) != "System.Type"
        )
            throw new CompilationException("Invalid Object.GetType call contract");
        // The library class that implements type metadata. GetType() cannot be compiled for an assembly that
        // does not contain it.
        var owner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.TypeMetadata"
        );
        if (owner.IsNil)
            throw new CompilationException("Object.GetType requires the bounded type profile");
        // A "constrained. T" prefix directly before the call means the receiver on the stack is a managed
        // pointer to a T. constrained is then T; it is null for an ordinary call on an object reference.
        var previous = activeMethod?.Instructions.LastOrDefault(candidate => candidate.Next == instruction.Offset);
        CliType? constrained = previous?.Op == System.Reflection.Emit.OpCodes.Constrained ? TokenType(previous) : null;
        if (constrained != null)
            ValidateConstrainedIntrinsic(instruction);
        // Constrained call on a value type: the runtime type is T itself, known now. Register T for runtime
        // metadata and bind the call to TypeMetadata.Get(int) with T's id. For Nullable<T> the id is that of
        // the underlying type, as GetType() on a nullable with a value reports the underlying type.
        if (constrained is { IsReference: false })
        {
            int id = RememberRuntimeType(NullableElement(constrained) ?? constrained);
            // The helper is found by name and must be the single static method Get(int) returning System.Type.
            var getters = metadata
                .GetTypeDefinition(owner)
                .GetMethods()
                .Where(methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "Get")
                .ToArray();
            if (getters.Length != 1)
                throw new CompilationException("Invalid known value GetType helper contract");
            var get = getters[0];
            var getSignature = metadata.GetMethodDefinition(get).DecodeSignature(signatures, null);
            if (
                getSignature.Header.IsInstance
                || getSignature.GenericParameterCount != 0
                || getSignature.ReturnType != requested.ReturnType
                || !getSignature.ParameterTypes.SequenceEqual(new[] { CliType.Int32 })
            )
                throw new CompilationException("Invalid known value GetType helper contract");
            // The receiver argument is the managed pointer to the value. The id travels in the ExceptionKind
            // field, which the "type_metadata_known" emitter code reads as the type metadata id.
            var getter = Discover(get);
            return new(
                getter.Symbol,
                [new CliType(TypeKind.ByRef, Element: constrained, ReadOnly: true)],
                requested.ReturnType,
                Receiver: true,
                Special: "type_metadata_known",
                ExceptionKind: id
            );
        }
        // Receiver is an object reference (plain call, or constrained call on a reference type): the type is
        // known only at run time. Bind the call to the single static helper OfObject(object) returning
        // System.Type.
        var handles = metadata
            .GetTypeDefinition(owner)
            .GetMethods()
            .Where(methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "OfObject")
            .ToArray();
        if (handles.Length != 1)
            throw new CompilationException("Invalid Object.GetType helper contract");
        var definition = metadata.GetMethodDefinition(handles[0]);
        var signatureOfObject = definition.DecodeSignature(signatures, null);
        if (
            signatureOfObject.Header.IsInstance
            || signatureOfObject.GenericParameterCount != 0
            || signatureOfObject.ReturnType != requested.ReturnType
            || !signatureOfObject.ParameterTypes.SequenceEqual(new[] { CliType.Object })
        )
            throw new CompilationException("Invalid Object.GetType helper contract");
        objectTypes = true;
        // For a constrained call on a reference type the argument is a managed pointer to the reference; the
        // "constrained_reference" emitter code loads the reference from it before the call.
        var target = Discover(handles[0]);
        return new(
            target.Symbol,
            constrained == null
                ? [CliType.Object]
                : [new CliType(TypeKind.ByRef, Element: constrained, ReadOnly: true)],
            target.Signature.ReturnType,
            Receiver: true,
            Special: constrained == null ? "type_metadata_object_get" : "constrained_reference"
        );
    }

    /// <summary>
    /// Assigns a type metadata id to every concrete type an object can have at run time and records it in
    /// <see cref="objectTypeIds"/>. Runs in each round of the discovery loop because the set of concrete types
    /// grows as more code is discovered; types already recorded are skipped.
    /// </summary>
    private void DiscoverObjectTypes()
    {
        if (!objectTypes)
            return;
        // Classes, boxed values and arrays, plus the types ReferenceCandidates does not list: Object, String,
        // the 19 built-in exception kinds (Token 1 to 19) and all delegate types.
        var candidates = ReferenceCandidates()
            .Append(CliType.Object)
            .Append(CliType.String)
            .Concat(
                Enumerable.Range(1, 19).Select(exceptionKind => new CliType(TypeKind.Exception, Token: exceptionKind))
            )
            .Concat(signatures.DelegateInstances)
            .Append(CliType.Action)
            .Append(CliType.PinCallback)
            .Distinct()
            .ToArray();
        foreach (var actual in candidates)
        {
            if (objectTypeIds.ContainsKey(actual))
                continue;
            // GetType() on a boxed value reports the value type, so the box shares the value type's id.
            var type = actual.Kind == TypeKind.Boxed ? actual.Element! : actual;
            objectTypeIds.Add(actual, RememberRuntimeType(type));
        }
    }

    /// <summary>
    /// Emits `i32 @ha_object_type_id(ctx, object)`: compares the object's runtime type descriptor with each
    /// entry of <see cref="objectTypeIds"/> and returns the id of the first match.
    /// </summary>
    private void EmitObjectTypes(StringBuilder output)
    {
        if (!objectTypes)
            return;
        output.AppendLine("define private i32 @ha_object_type_id(ptr %ctx,ptr %object) {\nentry:");
        // index numbers the tests to keep their labels and temporaries unique. Each test returns its id from
        // block hit<n> or continues at next<n>.
        int index = 0;
        foreach (var pair in objectTypeIds)
        {
            output.AppendLine(
                $"  %match{index} = call i32 @ha_object_type_equals(ptr %object,ptr {TypeInfo(pair.Key)})\n  %ok{index} = icmp ne i32 %match{index},0\n  br i1 %ok{index},label %hit{index},label %next{index}\nhit{index}:\n  ret i32 {pair.Value}\nnext{index}:"
            );
            index++;
        }
        // No known type matched: raise exception kind 13 (NotSupportedException, HA_EX_NOT_SUPPORTED in the
        // runtime) and return -1.
        output.AppendLine("  call void @ha_exception_raise(ptr %ctx,i32 13)\n  ret i32 -1\n}");
    }
}
