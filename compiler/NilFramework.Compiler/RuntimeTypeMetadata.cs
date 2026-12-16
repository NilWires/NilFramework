// System.Type at run time: typeof(T), Type.Name, IsAssignableFrom, Array.CreateInstance and the like.
//
// There is no reflection data in the firmware. Instead the compiler gives a small integer id to every type the
// program names with ldtoken (and to the types those depend on: array elements, enum and Nullable underlying
// types) and generates one function per property that maps an id to its value with a switch. The set of ids is
// closed when compilation ends and limited to 256; the error messages call this the "bounded type profile".
//
// The managed side is in framework/collections: TypeMetadata.cs declares placeholder methods (Count, Name,
// Namespace, FullName, Flags, Element, Underlying, Code, Assignable, NewArray) and Type.cs the RuntimeType class
// that stands for System.Type. The compiler looks these classes up among the type definitions of the assembly it
// compiles. A call of a placeholder is recognized here (RuntimeTypeIntrinsic) and directed to the generated
// function ha_type_metadata_<name>; TypeMetadata.Get(id) creates the RuntimeType object of an id on first use.
//
// This file registers the types (RememberRuntimeType), resolves the calls and emits the generated functions
// (EmitRuntimeTypeMetadata). The enum-related placeholders of TypeMetadata are handled in EnumTypeAlgorithms.cs,
// Object.GetType in ObjectTypes.cs.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>What the generated functions return for one type id.</summary>
    /// <param name="Type">The compiler's description of the type.</param>
    /// <param name="Name">Type.Name, for example <c>Int32</c> or <c>Int32[]</c>.</param>
    /// <param name="Namespace">Type.Namespace, or null when the type is in the global namespace.</param>
    /// <param name="FullName">Type.FullName, or null for a constructed generic type, which has none here.</param>
    /// <param name="Flags">Bit set read by RuntimeType; the bits are listed in RememberRuntimeType.</param>
    /// <param name="Element">Id of the element type of an array, otherwise -1.</param>
    /// <param name="Underlying">Id of the underlying type of an enum or of a Nullable, otherwise -1.</param>
    private sealed record RuntimeTypeEntry(
        CliType Type,
        string Name,
        string? Namespace,
        string? FullName,
        int Flags,
        int Element,
        int Underlying
    );

    /// <summary>The id of every registered type. An id is an index into <see cref="runtimeTypes"/>.</summary>
    private readonly Dictionary<CliType, int> runtimeTypeIds = [];

    /// <summary>
    /// The registered types by id. A slot is null only while <see cref="RememberRuntimeType"/> is still
    /// computing the entry.
    /// </summary>
    private readonly List<RuntimeTypeEntry?> runtimeTypes = [];

    /// <summary>
    /// The framework method <c>TypeMetadata.Handle(int id)</c> that turns an id into a RuntimeTypeHandle value.
    /// Looked up and checked on the first ldtoken of a type.
    /// </summary>
    private MethodModel? typeHandleFactory;

    /// <summary>True when the program calls TypeMetadata.Assignable, so the generated function is needed.</summary>
    private bool runtimeTypeAssignability;

    /// <summary>
    /// True when the program calls TypeMetadata.NewArray (the framework's TypeMetadata.CreateArray does), so
    /// the generated function is needed.
    /// </summary>
    private bool runtimeArrayCreation;

    /// <summary>
    /// For a type id, the array type whose element is that type. These are the arrays the generated
    /// <c>ha_type_metadata_NewArray</c> can create.
    /// </summary>
    private readonly Dictionary<int, CliType> runtimeArrayFactories = [];

    /// <summary>True once <see cref="runtimeArrayFactories"/> has been filled; it is filled only once.</summary>
    private bool runtimeArrayFactoriesPrepared;

    /// <summary>
    /// Recognizes a call of <c>System.Array.CreateInstance(Type, int)</c> of the reference library and returns
    /// the framework method <c>TypeMetadata.CreateArray(Type, int)</c> to call instead. Returns null for any
    /// other call.
    /// </summary>
    private MethodModel? ResolveRuntimeArrayCreation(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeReference || metadata.GetString(member.Name) != "CreateInstance")
            return null;
        var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (metadata.GetString(parent.Namespace) != "System" || metadata.GetString(parent.Name) != "Array")
            return null;
        // Only the overload (Type elementType, int length) is redirected; any other overload falls through to
        // normal method resolution.
        var requested = member.DecodeMethodSignature(signatures, null);
        if (
            requested.Header.IsInstance
            || requested.GenericParameterCount != 0
            || requested.ReturnType != CliType.ArrayBase
            || requested.ParameterTypes.Length != 2
            || requested.ParameterTypes[1] != CliType.Int32
        )
            return null;
        // The replacement is a framework method, which has to be defined in the assembly being compiled.
        var owner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.TypeMetadata"
        );
        if (owner.IsNil)
            throw new CompilationException("Array.CreateInstance requires the bounded type profile");
        var handle = metadata
            .GetTypeDefinition(owner)
            .GetMethods()
            .Single(methodHandle =>
                metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "CreateArray"
            );
        var signature = metadata.GetMethodDefinition(handle).DecodeSignature(signatures, null);
        // The replacement must have the shape of the call it replaces, with the framework's own Type class as
        // the first parameter, because the call site's arguments are passed to it unchanged.
        if (
            signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ReturnType != CliType.ArrayBase
            || signature.ParameterTypes.Length != 2
            || signature.ParameterTypes[1] != CliType.Int32
            || ProfileTypeName(signature.ParameterTypes[0].Definition) != "System.Type"
            || requested.ParameterTypes[0] != signature.ParameterTypes[0]
        )
            throw new CompilationException("Invalid bounded array creation adapter contract");
        return Discover(handle);
    }

    /// <summary>
    /// The full name of a type definition as the reference library calls it. The framework declares System.Type
    /// and System.RuntimeTypeHandle under the names NilFramework.CompilerServices.RuntimeType and
    /// RuntimeTypeHandle; for these two the System name is returned, for every other type its own name.
    /// </summary>
    private string ProfileTypeName(TypeDefinitionHandle handle)
    {
        var type = metadata.GetTypeDefinition(handle);
        return NilFramework.Experiments.DotNetTypeSystem.ResolverContext.ProfileContractName(
            metadata.GetString(type.Namespace),
            metadata.GetString(type.Name)
        );
    }

    /// <summary>
    /// Recognizes a call of <c>System.Reflection.MemberInfo.get_Name</c> of the reference library (what the C#
    /// compiler emits for <c>type.Name</c>, since Name is declared on MemberInfo) and returns the framework's
    /// <c>get_Name</c> of its Type class to call instead. Returns null for any other call, and when the
    /// assembly defines MemberInfo itself.
    /// </summary>
    private MethodModel? ResolveRuntimeTypeMember(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeReference || metadata.GetString(member.Name) != "get_Name")
            return null;
        var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (
            metadata.GetString(parent.Namespace) != "System.Reflection"
            || metadata.GetString(parent.Name) != "MemberInfo"
        )
            return null;
        // New profiles own MemberInfo and use normal virtual dispatch for Type and method descriptors.
        if (metadata.TypeDefinitions.Any(typeHandle => TypeName(typeHandle) == "System.Reflection.MemberInfo"))
            return null;
        var requested = member.DecodeMethodSignature(signatures, null);
        if (
            !requested.Header.IsInstance
            || requested.ReturnType != CliType.String
            || requested.ParameterTypes.Length != 0
        )
            throw new CompilationException("Invalid bounded Type.Name contract");
        // Find the framework's Type class and its single get_Name, an instance property getter returning string.
        var owner = metadata.TypeDefinitions.FirstOrDefault(typeHandle => ProfileTypeName(typeHandle) == "System.Type");
        if (owner.IsNil)
            throw new CompilationException("Type.Name requires the bounded type profile");
        var handles = metadata
            .GetTypeDefinition(owner)
            .GetMethods()
            .Where(methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "get_Name")
            .ToArray();
        if (handles.Length != 1)
            throw new CompilationException("Invalid bounded Type.Name contract");
        var signature = metadata.GetMethodDefinition(handles[0]).DecodeSignature(signatures, null);
        if (
            !signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ReturnType != CliType.String
            || signature.ParameterTypes.Length != 0
        )
            throw new CompilationException("Invalid bounded Type.Name contract");
        return Discover(handles[0]);
    }

    /// <summary>
    /// Handles an ldtoken with a type operand. Registers the type and returns the framework method that
    /// produces its RuntimeTypeHandle (<c>TypeMetadata.Handle</c>) together with the id to pass to it; the
    /// emitter compiles the instruction as that call. Fails for types that have no metadata identity.
    /// </summary>
    private (MethodModel Factory, int Id) TypeTokenFactory(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        CliType type;
        // typeof(void): a reference to System.Void is mapped to CliType.Void here, without asking TokenType.
        if (
            token.Kind == HandleKind.TypeReference
            && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)token).Namespace) == "System"
            && metadata.GetString(metadata.GetTypeReference((TypeReferenceHandle)token).Name) == "Void"
        )
            type = CliType.Void;
        else
            type = TokenType(instruction);
        // The reference library types System.Delegate, System.RuntimeFieldHandle and (unless the assembly
        // defines it) System.EventArgs get no id; the error message calls them erased intrinsic types.
        // ValidateTypeTokenOrigin (TypeMetadataErasure.cs) rejects Delegate and EventArgs where they occur
        // inside a type specification, for example as a generic argument; the test below rejects all three as
        // the token itself.
        ValidateTypeTokenOrigin(instruction);
        if (token.Kind == HandleKind.TypeReference)
        {
            var reference = metadata.GetTypeReference((TypeReferenceHandle)token);
            if (
                metadata.GetString(reference.Namespace) == "System"
                && (
                    metadata.GetString(reference.Name) is "Delegate" or "RuntimeFieldHandle"
                    || metadata.GetString(reference.Name) == "EventArgs" && !HasOwnedEventArgs()
                )
            )
                throw new CompilationException("This erased intrinsic type has no bounded metadata identity");
        }
        // typeof(List<>) and other open generic types: a generic definition without type arguments.
        if (
            !type.Definition.IsNil
            && metadata.GetTypeDefinition(type.Definition).GetGenericParameters().Count != 0
            && type.GenericArguments == null
        )
            throw new CompilationException("Open generic type tokens are outside the bounded type profile");
        int id = RememberRuntimeType(type);
        // Look the factory up once and check what the emitter relies on: a static, non-generic
        // RuntimeTypeHandle Handle(int), where RuntimeTypeHandle is a struct whose only field is a reference
        // to the framework's Type class (the "type_metadata_wrap"/"unwrap" intrinsics read and build it so).
        if (typeHandleFactory == null)
        {
            var owner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
                TypeName(typeHandle) == "NilFramework.CompilerServices.TypeMetadata"
            );
            if (owner.IsNil)
                throw new CompilationException("Type tokens require the bounded framework type profile");
            var handles = metadata
                .GetTypeDefinition(owner)
                .GetMethods()
                .Where(methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "Handle")
                .ToArray();
            if (handles.Length != 1)
                throw new CompilationException("Invalid bounded type handle factory contract");
            var signature = metadata.GetMethodDefinition(handles[0]).DecodeSignature(signatures, null);
            if (
                signature.Header.IsInstance
                || signature.GenericParameterCount != 0
                || !signature.ParameterTypes.SequenceEqual(new[] { CliType.Int32 })
                || signature.ReturnType.Kind != TypeKind.ValueType
                || ProfileTypeName(signature.ReturnType.Definition) != "System.RuntimeTypeHandle"
            )
                throw new CompilationException("Invalid bounded type handle factory contract");
            var fields = Layout(signature.ReturnType).Fields;
            if (
                fields.Count != 1
                || !fields[0].Type.IsReference
                || fields[0].Type.Definition.IsNil
                || ProfileTypeName(fields[0].Type.Definition) != "System.Type"
            )
                throw new CompilationException("Invalid bounded type handle layout contract");
            typeHandleFactory = Discover(handles[0]);
        }
        return (typeHandleFactory, id);
    }

    /// <summary>
    /// Returns the metadata id of a type, registering the type first when it has none. Registration also
    /// registers the element type of an array and the underlying type of an enum or Nullable, computes the
    /// names and flags the generated functions return, and records the name strings as literals.
    /// </summary>
    private int RememberRuntimeType(CliType type)
    {
        // True when the type is, or is built from, the handle type of an array initializer field.
        bool IntrinsicHandle(CliType candidate) =>
            candidate.Kind == TypeKind.DataHandle
            || candidate.Element != null && IntrinsicHandle(candidate.Element)
            || candidate.GenericArguments != null && candidate.GenericArguments.Any(IntrinsicHandle);
        if (IntrinsicHandle(type))
            throw new CompilationException("Intrinsic field handles are outside the bounded type metadata profile");
        // A built-in type (one without a definition in this assembly) that carries generic arguments.
        if (type.Definition.IsNil && type.GenericArguments is { Length: > 0 })
            throw new CompilationException("Constructed intrinsic type metadata is outside the bounded profile");
        if (runtimeTypeIds.TryGetValue(type, out int known))
            return known;
        if (runtimeTypes.Count >= 256)
            throw new CompilationException("Bounded type metadata budget exceeded (256)");
        // Reserve the id first: the recursive calls below register the types this one depends on under later
        // ids. The slot is filled at the end of this method.
        int id = runtimeTypes.Count;
        runtimeTypeIds.Add(type, id);
        runtimeTypes.Add(null);
        bool array = type.Kind == TypeKind.Array,
            nullable = NullableElement(type) != null;
        int element = array ? RememberRuntimeType(type.Element!) : -1;
        // An enum type is its underlying integer type with a Token that identifies the enum definition;
        // clearing the Token gives the underlying type.
        int underlying =
            nullable ? RememberRuntimeType(type.GenericArguments![0])
            : type.IsEnum ? RememberRuntimeType(type with { Token = 0 })
            : -1;
        bool generic = type.GenericArguments is { Length: > 0 };
        // The flag bits, as RuntimeType (framework/collections/Type.cs) reads them:
        //   1   IsValueType: enums, integer and floating-point types (Boolean, Char and the native integers
        //       count as integers here), structs and void
        //   2   IsPrimitive: the same integer and floating-point types and void, but not enums or structs
        //   4   IsEnum
        //   8   IsInterface
        //   16  IsArray
        //   32  IsGenericType: the type has generic arguments
        //   64  the type is a Nullable; Underlying is then the id of its argument
        //   128 IsIntegral: an integer type of fixed size other than Boolean (Char included), or an enum
        int flags =
            (type.IsEnum || type.IsInteger || type.IsFloat || type.Kind is TypeKind.ValueType or TypeKind.Void ? 1 : 0)
            | (!type.IsEnum && (type.IsInteger || type.IsFloat || type.Kind == TypeKind.Void) ? 2 : 0)
            | (type.IsEnum ? 4 : 0)
            | (type == CliType.Disposable || !type.Definition.IsNil && IsInterface(type.Definition) ? 8 : 0)
            | (array ? 16 : 0)
            | (generic ? 32 : 0)
            | (nullable ? 64 : 0)
            | (type.IsInteger && !type.IsNativeInteger && type.Kind != TypeKind.Boolean ? 128 : 0);
        string name,
            namespaceName;
        string? fullName;
        if (array)
        {
            // An array is named after its element, with "[]" appended, and shares the element's namespace.
            var elementEntry = runtimeTypes[element]!;
            name = elementEntry.Name + "[]";
            namespaceName = elementEntry.Namespace ?? "";
            fullName = elementEntry.FullName == null ? null : elementEntry.FullName + "[]";
        }
        else if (
            !type.Definition.IsNil && ProfileTypeName(type.Definition) is "System.Type" or "System.RuntimeTypeHandle"
        )
        {
            // The framework's stand-ins for System.Type and System.RuntimeTypeHandle report the System names.
            // 7 is the length of "System.", so name is the part after it.
            fullName = ProfileTypeName(type.Definition);
            namespaceName = "System";
            name = fullName[7..];
        }
        else if (type.IsEnum || !type.Definition.IsNil)
        {
            // A type defined in this assembly. The metadata of a nested type has an empty namespace; its
            // namespace is that of the outermost enclosing type.
            var definition = type.IsEnum ? type.EnumDefinition : type.Definition;
            var typeDefinition = metadata.GetTypeDefinition(definition);
            name = metadata.GetString(typeDefinition.Name);
            var outermost = typeDefinition;
            while (!outermost.GetDeclaringType().IsNil)
                outermost = metadata.GetTypeDefinition(outermost.GetDeclaringType());
            namespaceName = metadata.GetString(outermost.Namespace);
            fullName = generic ? null : DisplayTypeName(type);
        }
        else
        {
            // A built-in type, which has no definition to take a name from. The three special cases are
            // checked first; for the kinds not listed in the switch the name of the TypeKind member is the
            // name of the .NET type (Int32, Boolean, String, ...).
            namespaceName = type == CliType.PinCallback ? "System.Device.Gpio" : "System";
            name =
                type == CliType.Disposable ? "IDisposable"
                : type == CliType.Action ? "Action"
                : type == CliType.PinCallback ? "PinChangeEventHandler"
                : type.Kind switch
                {
                    TypeKind.NativeInt => "IntPtr",
                    TypeKind.NativeUInt => "UIntPtr",
                    TypeKind.Reference => "Object",
                    TypeKind.Exception => ExceptionTypes.Name(type.Token),
                    TypeKind.ValueTypeBase => "ValueType",
                    TypeKind.EnumBase => "Enum",
                    TypeKind.ArrayBase => "Array",
                    _ => type.Kind.ToString(),
                };
            fullName = namespaceName + "." + name;
        }
        // The generated functions return these strings through ha_string_literal, which needs their characters.
        RememberLiteral(name);
        if (namespaceName.Length != 0)
            RememberLiteral(namespaceName);
        if (fullName != null)
            RememberLiteral(fullName);
        runtimeTypes[id] = new(
            type,
            name,
            namespaceName.Length == 0 ? null : namespaceName,
            fullName,
            flags,
            element,
            underlying
        );
        return id;
    }

    /// <summary>
    /// Recognizes the calls that are part of the type metadata mechanism: <c>Type.GetTypeFromHandle</c>,
    /// <c>Type.TypeHandle</c>, the framework Type's <c>op_Implicit</c>, and the placeholder methods of
    /// <c>TypeMetadata</c>. Returns null for any other call. Fails when one of them does not have the signature
    /// the generated code assumes.
    /// </summary>
    private RuntimeIntrinsic? RuntimeTypeIntrinsic(Instruction instruction)
    {
        // Conversion between a Type reference and a RuntimeTypeHandle. The handle is a struct with one field
        // that holds the Type reference, so both directions are inline code with no call:
        //   Type.GetTypeFromHandle(handle), static: extract the field ("type_metadata_unwrap");
        //   type.TypeHandle, instance getter: build the struct around the reference ("type_metadata_wrap").
        RuntimeIntrinsic Handle(string name, MethodSignature<CliType> methodSignature, CliType declaringType)
        {
            bool wrap = name == "get_TypeHandle";
            if (methodSignature.GenericParameterCount != 0 || methodSignature.ParameterTypes.Length != (wrap ? 0 : 1))
                throw new CompilationException("Invalid bounded type handle intrinsic contract");
            // The RuntimeTypeHandle struct type is the result when wrapping and the parameter when unwrapping.
            var handleType = wrap ? methodSignature.ReturnType : methodSignature.ParameterTypes[0];
            if (
                !declaringType.IsReference
                || handleType.Kind != TypeKind.ValueType
                || ProfileTypeName(handleType.Definition) != "System.RuntimeTypeHandle"
                || (
                    wrap
                        ? !methodSignature.Header.IsInstance
                        : methodSignature.Header.IsInstance || methodSignature.ReturnType != declaringType
                )
            )
                throw new CompilationException("Invalid bounded type handle intrinsic contract");
            var fields = Layout(handleType).Fields;
            if (fields.Count != 1 || fields[0].Type != declaringType)
                throw new CompilationException("Invalid bounded type handle layout contract");
            return new(
                "",
                wrap ? [declaringType] : [handleType],
                wrap ? handleType : declaringType,
                Receiver: wrap,
                Special: wrap ? "type_metadata_wrap" : "type_metadata_unwrap",
                NullableResult: !wrap
            );
        }
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        // Case 1: the call names System.Type of the reference library (typeof(T) compiles to ldtoken followed
        // by a call of Type.GetTypeFromHandle). Only the two handle conversions are intrinsic.
        if (token.Kind == HandleKind.MemberReference)
        {
            var member = metadata.GetMemberReference((MemberReferenceHandle)token);
            string memberName = metadata.GetString(member.Name);
            if (member.Parent.Kind == HandleKind.TypeReference && memberName is "GetTypeFromHandle" or "get_TypeHandle")
            {
                var parent = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
                if (metadata.GetString(parent.Namespace) == "System" && metadata.GetString(parent.Name) == "Type")
                    return Handle(
                        memberName,
                        member.DecodeMethodSignature(signatures, null),
                        signatures.GetTypeFromReference(
                            metadata,
                            (TypeReferenceHandle)member.Parent,
                            (byte)SignatureTypeKind.Class
                        )
                    );
            }
            return null;
        }
        // Case 2: the call names a method defined in this assembly, that is, framework code calling itself.
        if (token.Kind != HandleKind.MethodDefinition)
            return null;
        var method = metadata.GetMethodDefinition((MethodDefinitionHandle)token);
        // The framework declares an implicit conversion from System.Type to its RuntimeType class. Here both
        // names resolve to that one class, so the conversion returns its argument and no call is emitted.
        if (
            ProfileTypeName(method.GetDeclaringType()) == "System.Type"
            && metadata.GetString(method.Name) == "op_Implicit"
        )
        {
            var identitySignature = method.DecodeSignature(signatures, null);
            var declaringType = DefinedType(method.GetDeclaringType());
            if (
                identitySignature.Header.IsInstance
                || identitySignature.ReturnType != declaringType
                || !identitySignature.ParameterTypes.SequenceEqual(new[] { declaringType })
            )
                throw new CompilationException("Invalid bounded canonical type identity contract");
            return new("", [declaringType], declaringType, Special: "type_metadata_identity", NullableResult: true);
        }
        // The same two handle conversions as in case 1, here declared by the framework's own Type class.
        if (
            ProfileTypeName(method.GetDeclaringType()) == "System.Type"
            && metadata.GetString(method.Name) is "GetTypeFromHandle" or "get_TypeHandle"
        )
        {
            return Handle(
                metadata.GetString(method.Name),
                method.DecodeSignature(signatures, null),
                DefinedType(method.GetDeclaringType())
            );
        }
        // What remains are the placeholder methods of TypeMetadata. A call of one is not compiled as a call of
        // its C# body; it goes to the generated function of the same name.
        if (TypeName(method.GetDeclaringType()) != "NilFramework.CompilerServices.TypeMetadata")
            return null;
        string name = metadata.GetString(method.Name);
        // Array NewArray(int id, int length): create an array whose element type has this id.
        if (name == "NewArray")
        {
            var creation = method.DecodeSignature(signatures, null);
            if (
                creation.Header.IsInstance
                || creation.GenericParameterCount != 0
                || creation.ReturnType != CliType.ArrayBase
                || !creation.ParameterTypes.SequenceEqual(new[] { CliType.Int32, CliType.Int32 })
            )
                throw new CompilationException("Invalid bounded array creation contract");
            runtimeArrayCreation = true;
            return new(
                "ha_type_metadata_NewArray",
                [CliType.Int32, CliType.Int32],
                CliType.ArrayBase,
                Special: "type_metadata_array_new"
            );
        }
        // The lookups by id. Other methods of TypeMetadata (Get, Handle, CreateArray, ...) are ordinary managed
        // code; the enum-related placeholders and ObjectId have recognizers of their own
        // (EnumTypeAlgorithms.cs, ObjectTypes.cs), which Intrinsic() asks separately.
        if (
            name
            is not (
                "Count"
                or "Name"
                or "Namespace"
                or "FullName"
                or "Flags"
                or "Element"
                or "Underlying"
                or "Assignable"
                or "Code"
            )
        )
            return null;
        var signature = method.DecodeSignature(signatures, null);
        // Name, Namespace and FullName return a string; the others return int, Assignable a bool.
        bool returnsString = name is "Name" or "Namespace" or "FullName";
        // Expected shapes: int Count(); bool Assignable(int target, int source); every other one takes the id.
        if (
            signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ReturnType
                != (
                    returnsString ? CliType.String
                    : name == "Assignable" ? CliType.Boolean
                    : CliType.Int32
                )
            || !signature.ParameterTypes.SequenceEqual(
                name == "Count" ? Array.Empty<CliType>()
                : name == "Assignable" ? new[] { CliType.Int32, CliType.Int32 }
                : new[] { CliType.Int32 }
            )
        )
            throw new CompilationException("Invalid bounded type metadata intrinsic contract");
        if (name == "Assignable")
            runtimeTypeAssignability = true;
        // The string lookups are marked NullableResult because Namespace and FullName can return null.
        return new(
            "ha_type_metadata_" + name,
            signature.ParameterTypes.ToArray(),
            signature.ReturnType,
            Special: "type_metadata_" + name,
            NullableResult: returnsString
        );
    }

    /// <summary>
    /// Emits the generated functions behind the TypeMetadata placeholders. Each is a switch over the type id
    /// with one block per registered type. Called after the method bodies have been emitted.
    /// </summary>
    private void EmitRuntimeTypeMetadata(StringBuilder output)
    {
        // ha_type_metadata_NewArray(ctx, id, length): jump to the block of the id, which calls ha_array_new
        // with the descriptor of the array type prepared for that element. An id without an array type raises
        // exception kind 13 (HA_EX_NOT_SUPPORTED, NotSupportedException).
        if (runtimeArrayCreation)
        {
            output.AppendLine(
                "define private ptr @ha_type_metadata_NewArray(ptr %ctx,i32 %id,i32 %length) {\nentry:\n  switch i32 %id,label %invalid ["
            );
            foreach (var pair in runtimeArrayFactories)
                output.AppendLine($"    i32 {pair.Key},label %item{pair.Key}");
            output.AppendLine("  ]");
            foreach (var pair in runtimeArrayFactories)
                output.AppendLine(
                    $"item{pair.Key}:\n  %array{pair.Key} = call ptr @ha_array_new(ptr %ctx,ptr {TypeInfo(pair.Value)},i32 %length)\n  ret ptr %array{pair.Key}"
                );
            output.AppendLine("invalid:\n  call void @ha_exception_raise(ptr %ctx,i32 13)\n  ret ptr null\n}");
        }
        if (runtimeTypes.Count == 0)
            return;
        // ha_type_metadata_Assignable(ctx, target, source): 1 when a value of type source can be assigned to a
        // location of type target. The answer for every pair is computed now. The two 32-bit ids are combined
        // into one 64-bit key (target in the high half) and the switch lists only the keys whose answer is yes;
        // every other key, including ids out of range, takes the default branch and returns 0.
        if (runtimeTypeAssignability)
        {
            output.AppendLine(
                "define private i32 @ha_type_metadata_Assignable(ptr %ctx,i32 %target,i32 %source) {\nentry:\n  %left = zext i32 %target to i64\n  %right = zext i32 %source to i64\n  %high = shl i64 %left,32\n  %key = or i64 %high,%right\n  switch i64 %key,label %no ["
            );
            for (int target = 0; target < runtimeTypes.Count; target++)
            for (int source = 0; source < runtimeTypes.Count; source++)
            {
                var expected = runtimeTypes[target]!.Type;
                var actual = runtimeTypes[source]!.Type;
                bool match = RuntimeTypeAssignable(expected, actual);
                if (match)
                    output.AppendLine($"    i64 {((ulong)target << 32) | (uint)source},label %yes");
            }
            output.AppendLine("  ]\nyes:\n  ret i32 1\nno:\n  ret i32 0\n}");
        }
        // The per-id lookups, one function each. All have the same structure: a switch on %id to a block
        // "item<id>" that returns the value of that type.
        foreach (
            string name in new[] { "Count", "Name", "Namespace", "FullName", "Flags", "Element", "Underlying", "Code" }
        )
        {
            bool returnsString = name is "Name" or "Namespace" or "FullName";
            string result = returnsString ? "ptr" : "i32";
            output.AppendLine(
                $"define private {result} @ha_type_metadata_{name}(ptr %ctx{(name == "Count" ? "" : ",i32 %id")}) {{\nentry:"
            );
            // Count takes no id and returns the number of registered types; the framework sizes its cache of
            // RuntimeType objects with it.
            if (name == "Count")
            {
                output.AppendLine($"  ret i32 {runtimeTypes.Count}\n}}");
                continue;
            }
            output.AppendLine("  switch i32 %id,label %invalid [");
            for (int i = 0; i < runtimeTypes.Count; i++)
                output.AppendLine($"    i32 {i},label %item{i}");
            output.AppendLine("  ]");
            for (int i = 0; i < runtimeTypes.Count; i++)
            {
                var entry = runtimeTypes[i]!;
                output.AppendLine($"item{i}:");
                // A string property returns null when the type has none, otherwise the managed string for the
                // literal's characters. The other properties return the stored integer; Code is computed here.
                if (returnsString)
                {
                    string? value =
                        name == "Name" ? entry.Name
                        : name == "Namespace" ? entry.Namespace
                        : entry.FullName;
                    if (value == null)
                        output.AppendLine("  ret ptr null");
                    else
                        output.AppendLine(
                            $"  %value{i} = call ptr @ha_string_literal(ptr %ctx,ptr @{literals[value]},i32 {value.Length})\n  ret ptr %value{i}"
                        );
                }
                else
                    output.AppendLine(
                        $"  ret i32 {(name == "Flags" ? entry.Flags : name == "Element" ? entry.Element : name == "Code" ? RuntimeTypeCode(entry.Type) : entry.Underlying)}"
                    );
            }
            // An id outside the table raises exception kind 8 (HA_EX_ARGUMENT_RANGE, ArgumentOutOfRangeException).
            output.AppendLine(
                $"invalid:\n  call void @ha_exception_raise(ptr %ctx,i32 8)\n  ret {result} {(returnsString ? "null" : "0")}\n}}"
            );
        }
    }

    /// <summary>
    /// The System.TypeCode value of a type, as an integer (Boolean = 3 ... Double = 14, DateTime = 16,
    /// String = 18). The switch is on the kind, so an enum gets the code of its underlying type. Every type that
    /// is not listed gets 1, TypeCode.Object.
    /// </summary>
    private int RuntimeTypeCode(CliType type) =>
        type.Kind switch
        {
            TypeKind.Boolean => 3,
            TypeKind.Char => 4,
            TypeKind.SByte => 5,
            TypeKind.Byte => 6,
            TypeKind.Int16 => 7,
            TypeKind.UInt16 => 8,
            TypeKind.Int32 => 9,
            TypeKind.UInt32 => 10,
            TypeKind.Int64 => 11,
            TypeKind.UInt64 => 12,
            TypeKind.Single => 13,
            TypeKind.Double => 14,
            TypeKind.String => 18,
            TypeKind.ValueType when !type.Definition.IsNil && ProfileTypeName(type.Definition) == "System.DateTime" =>
                16,
            _ => 1,
        };

    /// <summary>
    /// Decides which arrays <c>ha_type_metadata_NewArray</c> can create: one array type for every type that has
    /// a metadata id at this moment, except void. Called from the discovery loop of the compilation
    /// (AotCompiler.cs) once every reachable method has been verified; does its work only the first time.
    /// </summary>
    private void PrepareRuntimeArrayCreation()
    {
        if (!runtimeArrayCreation || runtimeArrayFactoriesPrepared)
            return;
        // Freeze the program's reachable metadata before array-copy/get/set
        // helpers introduce their own implementation types. Those helpers must
        // not recursively become new dynamic-array construction requests.
        runtimeArrayFactoriesPrepared = true;
        foreach (var pair in runtimeTypeIds.ToArray())
        {
            var type = pair.Key;
            if (type.Kind == TypeKind.Void)
                continue;
            if (runtimeArrayFactories.ContainsKey(pair.Value))
                continue;
            // Register the array type (and, for an array of arrays, its element types) so that descriptors
            // are emitted, and compute the layout of a struct element, which the descriptor needs.
            var array = new CliType(TypeKind.Array, Element: type);
            RememberArrayTypes(array);
            if (type.Kind == TypeKind.ValueType)
                Layout(type);
            runtimeArrayFactories.Add(pair.Value, array);
        }
    }

    /// <summary>
    /// The compile-time answer to <c>expected.IsAssignableFrom(actual)</c> for two registered types.
    /// </summary>
    private bool RuntimeTypeAssignable(CliType expected, CliType actual)
    {
        // The same type, or T assigned to Nullable of T.
        if (expected == actual || NullableElement(expected) == actual)
            return true;
        // Interfaces of built-in types. These types have no definition in this assembly from which the general
        // rule at the end could read an interface list, so what they implement is stated here.
        if (!expected.Definition.IsNil && IsInterface(expected.Definition))
        {
            string name = TypeName(expected.Definition);
            // Numbers (enums included) and strings implement the non-generic IComparable.
            if ((actual.IsInteger || actual.IsFloat || actual == CliType.String) && name == "System.IComparable")
                return true;
            // Numbers (but not enums) and strings implement IComparable and IEquatable of themselves.
            if (
                !actual.IsEnum
                && (actual.IsInteger || actual.IsFloat || actual == CliType.String)
                && name is "System.IComparable`1" or "System.IEquatable`1"
                && expected.GenericArguments is { Length: 1 } args
                && args[0] == actual
            )
                return true;
            // Arrays, System.Array, delegates and strings are ICloneable.
            if (
                (
                    actual.Kind is TypeKind.Array or TypeKind.Delegate
                    || actual == CliType.ArrayBase
                    || actual == CliType.String
                )
                && name == "System.ICloneable"
            )
                return true;
            // System.Array implements the non-generic collection interfaces.
            if (
                actual == CliType.ArrayBase
                && name
                    is "System.Collections.IEnumerable"
                        or "System.Collections.ICollection"
                        or "System.Collections.IList"
            )
                return true;
            // A string is an IEnumerable and an IEnumerable of char.
            if (
                actual == CliType.String
                && (
                    name == "System.Collections.IEnumerable"
                    || name == "System.Collections.Generic.IEnumerable`1"
                        && expected.GenericArguments is { Length: 1 } chars
                        && chars[0] == CliType.Char
                )
            )
                return true;
        }
        // The general rule: the compiler's own assignment compatibility test for references (TypeSystem.cs).
        // A value type is tested in its boxed form, which is what a reference-typed location would hold.
        return expected.IsReference
            && Accepts(expected, actual.IsReference ? actual : new CliType(TypeKind.Boxed, Element: actual));
    }
}
