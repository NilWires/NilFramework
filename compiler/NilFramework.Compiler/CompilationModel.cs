// The data model shared by all stages of the compiler: how a type is described (TypeKind, CliType), how the
// fields of a class or struct are laid out (FieldModel, ClassLayout), what is known about a discovered method
// (MethodModel, GenericContext) and what the verifier hands to the emitter (VerifiedBody).
// Signatures.cs produces CliType values while decoding metadata signatures; AotCompiler.Discover and
// AotCompiler.Layout build the method and layout records; IlVerifier and the emitters only read them.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace NilFramework.Compiler;

/// <summary>
/// The category of a <see cref="CliType"/>. The category alone identifies a primitive type; the other
/// categories are refined by the remaining members of the record.
/// </summary>
internal enum TypeKind
{
    // Primitive types. The members further down that have no comment are primitive types as well.
    Void,
    Int32,
    Boolean,
    Byte,
    Char,

    /// <summary>
    /// A reference to a class or interface instance. With a nil definition it is System.Object, or one of the
    /// built-in references told apart by the token (see <see cref="CliType.Disposable"/>).
    /// </summary>
    Reference,

    /// <summary>The type of the value ldnull pushes; assignable to every reference type.</summary>
    Null,

    /// <summary>A single-dimensional zero-based array; the element type is in <c>Element</c>.</summary>
    Array,
    String,

    /// <summary>System.Array, the common base of all arrays.</summary>
    ArrayBase,

    /// <summary>
    /// System.RuntimeFieldHandle. A value pushed by ldtoken for a field with initial data carries the field
    /// token in <c>Token</c>.
    /// </summary>
    DataHandle,

    /// <summary>
    /// One of the System exception classes the runtime implements, listed in <c>ExceptionTypes</c>;
    /// <c>Token</c> is its 1-based number there (1 is System.Exception).
    /// </summary>
    Exception,

    /// <summary>A managed pointer (ref, in, out, the result of ldloca and so on) to an <c>Element</c>.</summary>
    ByRef,

    /// <summary>A struct defined in the compiled assembly.</summary>
    ValueType,

    /// <summary>A reference to a boxed value whose value type is in <c>Element</c>.</summary>
    Boxed,
    UInt16,
    UInt32,
    Int64,
    UInt64,
    Int16,
    SByte,
    Single,
    Double,

    /// <summary>
    /// A delegate reference. For a delegate type defined in the assembly <c>Token</c> starts as the parameter
    /// count of its Invoke method; the two built-in delegates have a nil definition (see
    /// <see cref="CliType.Action"/> and <see cref="CliType.PinCallback"/>).
    /// </summary>
    Delegate,

    /// <summary>
    /// The method pointer ldftn or ldvirtftn pushes; <c>Token</c> is the row number of the target's identity.
    /// </summary>
    MethodHandle,

    /// <summary>System.Enum, the reference type every boxed enum value converts to.</summary>
    EnumBase,

    /// <summary>
    /// Not a type of values. The signature decoder returns it for the custom modifiers InAttribute and
    /// IsReadOnlyAttribute and then turns the modified byref into a read-only one.
    /// </summary>
    ReadOnlyModifier,

    /// <summary>System.IntPtr; <c>Token</c> holds its width in bits for the compilation target.</summary>
    NativeInt,

    /// <summary>System.UIntPtr; <c>Token</c> holds its width in bits.</summary>
    NativeUInt,

    /// <summary>System.ValueType, the reference type every boxed value converts to.</summary>
    ValueTypeBase,
}

/// <summary>
/// A type as the compiler sees it: of a parameter, local, field, array element or evaluation-stack slot. It is
/// a record, so two descriptions are the same type when all members are equal (arrays of generic arguments
/// compare by reference; <c>Signatures.Construct</c> hands out one instance per constructed type).
/// </summary>
/// <param name="Kind">The category.</param>
/// <param name="Definition">
/// The TypeDef row of a class, interface, struct or delegate defined in the compiled assembly; nil for
/// primitive and built-in types.
/// </param>
/// <param name="Element">Array element type, byref target type or boxed value type; null otherwise.</param>
/// <param name="Token">
/// A number whose meaning depends on the kind. Native integers: width in bits. Built-in exceptions: number in
/// <c>ExceptionTypes</c>. Enums: an integer kind with the value -1000 minus the TypeDef row of the enum.
/// Constructed generic types: the ordinal of the instantiation, which makes the symbol unique. Delegates and
/// method handles: see <see cref="TypeKind"/>. Data handles: the field token. Byrefs, inside the verifier
/// only: -1 marks a pointer into the stack storage of the current method (a local or an argument).
/// </param>
/// <param name="GenericArguments">Type arguments of a constructed generic type; null for other types.</param>
/// <param name="ReadOnly">For a byref: the target may be read but not written through this pointer.</param>
/// <param name="Controlled">
/// For a read-only byref, inside the verifier: the pointer is read-only because it came from ldelema with the
/// readonly. prefix (what ECMA-335 calls a controlled-mutability managed pointer) and not because the source
/// declared it read-only. Such a pointer is accepted as the receiver of a constrained call.
/// </param>
internal sealed record CliType(
    TypeKind Kind,
    TypeDefinitionHandle Definition = default,
    CliType? Element = null,
    int Token = 0,
    CliType[]? GenericArguments = null,
    bool ReadOnly = false,
    bool Controlled = false
)
{
    /// <summary>System.IntPtr, or System.UIntPtr when <paramref name="unsigned"/>, of the given width.</summary>
    /// <param name="bits">Pointer width of the compilation target, 32 or 64.</param>
    public static CliType Native(int bits, bool unsigned = false) =>
        new(unsigned ? TypeKind.NativeUInt : TypeKind.NativeInt, Token: bits);

    /// <summary>True for System.IntPtr and System.UIntPtr.</summary>
    public bool IsNativeInteger => Kind is TypeKind.NativeInt or TypeKind.NativeUInt;

    // The built-in types follow, one shared instance each. Those that need more than a kind are commented.
    /// <summary>System.Action: the built-in delegate without parameters (token 0, nil definition).</summary>
    public static readonly CliType Action = new(TypeKind.Delegate, Token: 0);

    /// <summary>
    /// System.Device.Gpio.PinChangeEventHandler: the built-in delegate with two parameters, the sender and
    /// the PinValueChangedEventArgs (token 2, nil definition).
    /// </summary>
    public static readonly CliType PinCallback = new(TypeKind.Delegate, Token: 2);
    public static readonly CliType EnumBase = new(TypeKind.EnumBase);
    public static readonly CliType ValueTypeBase = new(TypeKind.ValueTypeBase);

    /// <summary>A method handle that names no particular method (token 0).</summary>
    public static readonly CliType MethodHandle = new(TypeKind.MethodHandle);
    public static readonly CliType Void = new(TypeKind.Void);
    public static readonly CliType UInt64 = new(TypeKind.UInt64);
    public static readonly CliType Int16 = new(TypeKind.Int16);
    public static readonly CliType SByte = new(TypeKind.SByte);
    public static readonly CliType Single = new(TypeKind.Single);
    public static readonly CliType Double = new(TypeKind.Double);
    public static readonly CliType Int64 = new(TypeKind.Int64);
    public static readonly CliType Int32 = new(TypeKind.Int32);
    public static readonly CliType Boolean = new(TypeKind.Boolean);
    public static readonly CliType Byte = new(TypeKind.Byte);
    public static readonly CliType UInt16 = new(TypeKind.UInt16);
    public static readonly CliType UInt32 = new(TypeKind.UInt32);
    public static readonly CliType Char = new(TypeKind.Char);
    public static readonly CliType String = new(TypeKind.String);
    public static readonly CliType ArrayBase = new(TypeKind.ArrayBase);

    /// <summary>System.RuntimeFieldHandle as a declared type, without a particular field (token 0).</summary>
    public static readonly CliType DataHandle = new(TypeKind.DataHandle);

    /// <summary>System.Object.</summary>
    public static readonly CliType Object = new(TypeKind.Reference);

    /// <summary>System.IDisposable, told apart from System.Object by the token -100.</summary>
    public static readonly CliType Disposable = new(TypeKind.Reference, Token: -100);

    /// <summary>System.Exception, number 1 in <c>ExceptionTypes</c>.</summary>
    public static readonly CliType Exception = new(TypeKind.Exception, Token: 1);

    /// <summary>The type of the null literal.</summary>
    public static readonly CliType Null = new(TypeKind.Null);

    /// <summary>
    /// A text form that is distinct for distinct types: Kind:TypeDefRow:Token, then the element type after
    /// an ampersand and the generic arguments in angle brackets. It serves as a dictionary key (generic
    /// instances, marshalled signatures); it is not a C# type name. <c>Controlled</c> is not part of it.
    /// </summary>
    public override string ToString() =>
        (ReadOnly ? "readonly " : "")
        + $"{Kind}:{MetadataTokens.GetRowNumber(Definition)}:{Token}"
        + (Element == null ? "" : "&" + Element)
        + (
            GenericArguments == null
                ? ""
                : "<" + string.Join(",", GenericArguments.Select(argument => argument.ToString())) + ">"
        );

    /// <summary>
    /// True when a value of this type is an object reference (a pointer to a heap object, or null) and is
    /// therefore traced by the garbage collector. Byrefs and method handles are not references in this sense.
    /// </summary>
    public bool IsReference =>
        Kind
            is TypeKind.Reference
                or TypeKind.Null
                or TypeKind.Array
                or TypeKind.String
                or TypeKind.ArrayBase
                or TypeKind.Exception
                or TypeKind.Boxed
                or TypeKind.Delegate
                or TypeKind.EnumBase
                or TypeKind.ValueTypeBase;

    /// <summary>
    /// True for an enum type. An enum is represented as its underlying integer kind with a token below -1000
    /// that encodes which enum it is; no other integer type has such a token.
    /// </summary>
    public bool IsEnum => IsInteger && Token < -1000;

    /// <summary>The TypeDef row of the enum, decoded from the token; nil when this is not an enum.</summary>
    public TypeDefinitionHandle EnumDefinition => IsEnum ? MetadataTokens.TypeDefinitionHandle(-Token - 1000) : default;

    /// <summary>The type a value of this type has on the evaluation stack.</summary>
    public CliType StackType
    {
        get
        {
            // An enum is its underlying integer on the stack; drop the enum identity and widen that.
            if (IsEnum)
                return new CliType(Kind).StackType;
            // As in ECMA-335, integers narrower than 32 bits are held as int32, and the stack does not
            // distinguish signed from unsigned: the unsigned kinds map to the signed one of the same width.
            return Kind switch
            {
                TypeKind.Boolean
                or TypeKind.Byte
                or TypeKind.Char
                or TypeKind.UInt16
                or TypeKind.UInt32
                or TypeKind.Int16
                or TypeKind.SByte => Int32,
                TypeKind.UInt64 => Int64,
                TypeKind.NativeUInt => Native(Token),
                _ => this,
            };
        }
    }

    /// <summary>True for System.Single and System.Double.</summary>
    public bool IsFloat => Kind is TypeKind.Single or TypeKind.Double;

    /// <summary>
    /// True for every type that is an integer on the evaluation stack: the integer types of all widths, native
    /// integers, enums (they have an integer kind), and also Char and Boolean.
    /// </summary>
    public bool IsInteger =>
        IsNativeInteger
        || Kind
            is TypeKind.Int32
                or TypeKind.UInt32
                or TypeKind.Int64
                or TypeKind.UInt64
                or TypeKind.Int16
                or TypeKind.UInt16
                or TypeKind.Byte
                or TypeKind.SByte
                or TypeKind.Char
                or TypeKind.Boolean;

    /// <summary>
    /// Width in bits of the value on the evaluation stack: the pointer width for native integers, 64 for the
    /// 64-bit integers and Double, 32 for everything else. It is the stack width, not the storage size: Byte
    /// gives 32. Meaningful for numeric types only.
    /// </summary>
    public int Bits =>
        IsNativeInteger ? Token
        : Kind is TypeKind.Int64 or TypeKind.UInt64 or TypeKind.Double ? 64
        : 32;

    /// <summary>The LLVM constant for the default value.</summary>
    public string Zero
    {
        get
        {
            if (Kind is TypeKind.ValueType or TypeKind.ByRef)
                return "zeroinitializer";
            if (IsReference)
                return "null";
            return IsFloat ? "0.000000e+00" : "0";
        }
    }

    /// <summary>One letter that names the kind of an evaluation-stack slot in generated identifiers.</summary>
    public string StackPrefix
    {
        get
        {
            // t: method handle, b: byref, p: object reference, f: Single, d: Double, w: 64-bit integer,
            // s: any other value, which occupies 32 bits.
            if (Kind == TypeKind.MethodHandle)
                return "t";
            if (IsByRef)
                return "b";
            if (IsReference)
                return "p";
            if (Kind == TypeKind.Single)
                return "f";
            if (Kind == TypeKind.Double)
                return "d";
            return Bits == 64 ? "w" : "s";
        }
    }

    /// <summary>True for a managed pointer.</summary>
    public bool IsByRef => Kind == TypeKind.ByRef;

    /// <summary>
    /// Base name of this type in the generated module: ha_t_ and the TypeDef row, plus _g and the instantiation
    /// ordinal for a constructed generic type. The LLVM struct type has this name; the type descriptor and
    /// other per-type globals append a suffix to it. Meaningful for types with a definition.
    /// </summary>
    public string Symbol =>
        "ha_t_" + MetadataTokens.GetRowNumber(Definition) + (GenericArguments == null ? "" : "_g" + Token);

    /// <summary>The LLVM type of a value of this type.</summary>
    public string Llvm
    {
        get
        {
            // A struct is passed and stored by value as its named LLVM struct type.
            if (Kind == TypeKind.ValueType)
                return "%" + Symbol;
            // A managed pointer is the pair { address, owner }; LlvmEmitter.cs describes the two parts.
            if (IsByRef)
                return "{ ptr, ptr }";
            if (IsReference || Kind == TypeKind.MethodHandle)
                return "ptr";
            if (Kind == TypeKind.Void)
                return "void";
            if (Kind is TypeKind.Int64 or TypeKind.UInt64 || IsNativeInteger && Bits == 64)
                return "i64";
            if (Kind == TypeKind.Single)
                return "float";
            // Every remaining integer, the small ones included, is an i32 value.
            return Kind == TypeKind.Double ? "double" : "i32";
        }
    }

    /// <summary>
    /// Whether a value of type <paramref name="value"/> may be used where this type is expected, as far as
    /// that can be decided without metadata. Class inheritance, interfaces, variance and array covariance
    /// need the metadata reader; <c>AotCompiler.Accepts</c> tries this method first and then adds those rules.
    /// </summary>
    /// <remarks>
    /// The alternatives, in order: the two have the same stack type; both are method handles, whatever their
    /// targets; both are byrefs to the same element type and a read-only pointer is not passed as a writable
    /// one; both are built-in exceptions and the value's class derives from the expected one; a field-specific
    /// data handle where RuntimeFieldHandle is expected; any array where System.Array is expected; and, among
    /// references, null to anything and anything to System.Object.
    /// </remarks>
    public bool Accepts(CliType value) =>
        StackType == value.StackType
        || (Kind == TypeKind.MethodHandle && value.Kind == TypeKind.MethodHandle)
        || (IsByRef && value.IsByRef && Element == value.Element && (!value.ReadOnly || ReadOnly))
        || (
            Kind == TypeKind.Exception
            && value.Kind == TypeKind.Exception
            && ExceptionTypes.Assignable(Token, value.Token)
        )
        || (this == DataHandle && value.Kind == TypeKind.DataHandle)
        || (this == ArrayBase && value.Kind == TypeKind.Array)
        || (IsReference && value.IsReference && (value.Kind == TypeKind.Null || this == Object));
}

/// <summary>One instance field of a laid-out class or struct.</summary>
/// <param name="Handle">The FieldDef row.</param>
/// <param name="Name">The field name from metadata.</param>
/// <param name="Type">The field type, with the generic arguments of the owner substituted.</param>
/// <param name="Index">
/// Position of the field among the members of the owner's LLVM struct type. In a struct the fields start at 0.
/// In a class they start at 1, because member 0 is the base part: the struct of the base class, the runtime's
/// exception struct for a class derived from a built-in exception, or otherwise one pointer-typed member.
/// </param>
/// <param name="Owner">The layout that declares the field.</param>
internal sealed record FieldModel(
    FieldDefinitionHandle Handle,
    string Name,
    CliType Type,
    int Index,
    ClassLayout Owner
);

/// <summary>
/// The layout of one concrete class, interface or struct: a closed type with its generic arguments fixed.
/// <c>AotCompiler.Layout</c> creates and fills it; the emitter turns it into an LLVM struct type and a type
/// descriptor.
/// </summary>
/// <param name="type">The type that is laid out.</param>
/// <param name="name">Its full name from metadata, for diagnostics and generated metadata.</param>
internal sealed class ClassLayout(CliType type, string name)
{
    /// <summary>The type that is laid out.</summary>
    public CliType Type { get; } = type;

    /// <summary>Its TypeDef row.</summary>
    public TypeDefinitionHandle Handle => Type.Definition;

    /// <summary>Namespace.Name of the type definition.</summary>
    public string Name { get; } = name;

    /// <summary>Base name of the generated symbols of this type; see <see cref="CliType.Symbol"/>.</summary>
    public string Symbol => Type.Symbol;

    /// <summary>
    /// The instance fields this type declares itself, in metadata order. Inherited fields are not repeated;
    /// they belong to the layout of <see cref="Base"/>.
    /// </summary>
    public List<FieldModel> Fields { get; } = [];

    /// <summary>The base type, or null where the type system defines none (structs, for example).</summary>
    public CliType? Base { get; set; }

    /// <summary>True when the type is an interface.</summary>
    public bool Interface { get; set; }

    /// <summary>True when the type derives directly from System.ValueType, that is, it is a struct.</summary>
    public bool ValueType { get; set; }
}

/// <summary>
/// One method the compilation reaches, as <c>AotCompiler.Discover</c> recorded it. A generic method or a method
/// of a generic type has one record per combination of type arguments it is used with.
/// </summary>
/// <param name="Handle">The MethodDef row the method was read from.</param>
/// <param name="Name">Namespace.Type.Method, for diagnostics and the debug map.</param>
/// <param name="Symbol">
/// The LLVM function name: ha_entry for the entry method, the imported C symbol for a native method, otherwise
/// ha_m_ and the row number of <paramref name="Identity"/>.
/// </param>
/// <param name="Signature">The decoded signature, with generic parameters substituted.</param>
/// <param name="Arguments">
/// The types of the IL arguments, which is what ldarg indexes: for an instance method the receiver comes first
/// (a byref for a struct method), followed by the signature parameters.
/// </param>
/// <param name="Native">True for a DllImport method; it has no IL body.</param>
/// <param name="IsStatic">True when the method has no receiver.</param>
/// <param name="IsConstructor">True for an instance constructor (.ctor).</param>
/// <param name="Instructions">The decoded body; empty for native and abstract methods.</param>
/// <param name="Locals">The types of the local variables, which is what ldloc indexes.</param>
/// <param name="MaxStack">The evaluation-stack depth the method header declares.</param>
/// <param name="Regions">The exception-handling clauses of the body, in metadata order.</param>
/// <param name="Identity">
/// The key of this record among all discovered methods. It equals <paramref name="Handle"/> for a method that
/// is not generic in any way; an instantiation gets a made-up handle whose row number starts at 0x800000.
/// </param>
/// <param name="Generic">The type arguments this record was instantiated with.</param>
/// <param name="Marshalled">
/// True for a native method marked with NilFramework.Interop.NativeMarshallingAttribute, whose arguments are
/// converted by generated marshalling code instead of being passed as they are.
/// </param>
internal sealed record MethodModel(
    MethodDefinitionHandle Handle,
    string Name,
    string Symbol,
    MethodSignature<CliType> Signature,
    CliType[] Arguments,
    bool Native,
    bool IsStatic,
    bool IsConstructor,
    List<Instruction> Instructions,
    CliType[] Locals,
    int MaxStack,
    ExceptionRegion[] Regions,
    MethodDefinitionHandle Identity,
    GenericContext Generic,
    bool Marshalled = false
);

/// <summary>
/// The type arguments in effect while a signature or a method body is decoded. A generic parameter in a
/// signature is replaced by the entry at its index.
/// </summary>
/// <param name="Types">Arguments for the generic parameters of the declaring type (!0, !1, ...).</param>
/// <param name="Methods">Arguments for the generic parameters of the method itself (!!0, !!1, ...).</param>
internal sealed record GenericContext(CliType[] Types, CliType[] Methods)
{
    /// <summary>The context of code that is not generic.</summary>
    public static readonly GenericContext Empty = new([], []);

    /// <summary>
    /// A text that is equal for equal argument lists. Together with the MethodDef row it identifies a method
    /// instance; the record's own equality would compare the two arrays by reference.
    /// </summary>
    public string Key =>
        string.Join(";", Types.Select(argument => argument.ToString()))
        + "|"
        + string.Join(";", Methods.Select(argument => argument.ToString()));
}

/// <summary>The result of verifying one method body.</summary>
/// <param name="Inputs">
/// For every reachable instruction, keyed by IL offset: the types on the evaluation stack just before the
/// instruction executes, bottom first. An offset without an entry is unreachable code.
/// </param>
internal sealed record VerifiedBody(Dictionary<int, CliType[]> Inputs);
