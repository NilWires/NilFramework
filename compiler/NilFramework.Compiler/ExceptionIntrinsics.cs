// The members of the built-in exception classes (System.Exception and the types listed in ExceptionTypes.cs).
//
// These classes are implemented by the C runtime (HaException in nilframework_runtime.h), not by IL. A call to
// one of their constructors or properties is replaced by a "runtime intrinsic" (RuntimeIntrinsic in
// Sequences.cs) that names the runtime function to call. ExceptionIntrinsic does that mapping and is consulted
// by the intrinsic lookup in Sequences.cs. CatchType resolves the type named by a catch clause for
// ExceptionModel.cs.
using System.Reflection.Metadata;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Set when the program reads Exception.StackTrace. The emitter then makes every method record a trace
    /// frame and declares the stack trace support functions.
    /// </summary>
    private bool stackTraceEnabled;

    /// <summary>The cached result of <see cref="FindExceptionTextFormatter"/>.</summary>
    private MethodModel? exceptionTextFormatter;

    /// <summary>
    /// Finds and discovers the managed method that produces the text of Exception.ToString:
    /// <c>static string NilFramework.CompilerServices.ExceptionFormatting.Format(Exception)</c>, a type that
    /// must be defined in the compiled assembly. Returns null when the assembly has no such type.
    /// </summary>
    private MethodModel? FindExceptionTextFormatter()
    {
        if (exceptionTextFormatter != null)
            return exceptionTextFormatter;
        var owner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.ExceptionFormatting"
        );
        if (owner.IsNil)
            return null;
        var handle = metadata
            .GetTypeDefinition(owner)
            .GetMethods()
            .Single(methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "Format");
        var signature = metadata.GetMethodDefinition(handle).DecodeSignature(signatures, null);
        // The compiler calls the method with one exception reference and uses the result as a string.
        if (
            signature.Header.IsInstance
            || signature.ReturnType != CliType.String
            || !signature.ParameterTypes.SequenceEqual(new[] { CliType.Exception })
        )
            throw new CompilationException("Invalid exception text formatter contract");
        return exceptionTextFormatter = Discover(handle);
    }

    /// <summary>
    /// Maps an instance member of a built-in exception class to its runtime implementation; returns null
    /// when the member reference is not one of the supported ones.
    /// </summary>
    /// <param name="member">The member reference operand of a call, callvirt or newobj.</param>
    /// <param name="direct">
    /// True when the instruction is <c>call</c>, a non-virtual call (for example <c>base.ToString()</c>). It
    /// affects only ToString.
    /// </param>
    private RuntimeIntrinsic? ExceptionIntrinsic(MemberReference member, bool direct = false)
    {
        // The owner must be a type reference in namespace System whose name ExceptionTypes knows. "type" is
        // then the built-in exception type; its Token is the runtime's exception kind number.
        if (member.Parent.Kind != HandleKind.TypeReference)
            return null;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (
            metadata.GetString(owner.Namespace) != "System"
            || ExceptionTypes.Resolve(metadata.GetString(owner.Name)) is not { } type
        )
            return null;
        var signature = member.DecodeMethodSignature(signatures, null);
        var parameterTypes = signature.ParameterTypes.ToArray();
        string name = metadata.GetString(member.Name);
        if (!signature.Header.IsInstance)
            return null;
        // In the RuntimeIntrinsic values below, the fourth positional argument "true" is Receiver: the first
        // argument is the object the member is called on.
        // StackTrace: enables trace recording for the whole program; the string may be null.
        if (parameterTypes.Length == 0 && name == "get_StackTrace" && signature.ReturnType == CliType.String)
        {
            stackTraceEnabled = true;
            return new("hex_stack_trace", [CliType.Exception], CliType.String, true, NullableResult: true);
        }
        // ToString: the text comes from the managed formatter method.
        if (name == "ToString" && parameterTypes.Length == 0 && signature.ReturnType == CliType.String)
        {
            var formatter = FindExceptionTextFormatter()
                ?? throw new CompilationException(
                    "Exception.ToString requires the compact exception formatting profile"
                );
            // A non-virtual call goes straight to the formatter.
            if (direct)
                return new(formatter.Symbol, [type], CliType.String, true);
            // A virtual call goes through the generated dispatcher ha_enum_object_string (EnumFormatting.cs),
            // which selects the ToString implementation by the run-time type of the object. Setting
            // enumObjectString requests the emission of that dispatcher.
            enumObjectString = true;
            return new(
                "ha_enum_object_string",
                [type],
                CliType.String,
                true,
                Special: "enum_object_string",
                NullableResult: true
            );
        }
        // Constructors. All become ha_exception_create(kind, message, inner, paramName, useDefaultMessage); the
        // Special value tells the emitter how to place the IL arguments. Tokens 6, 7 and 8 are
        // ArgumentException, ArgumentNullException and ArgumentOutOfRangeException, the types with a ParamName.
        if (name == ".ctor" && signature.ReturnType == CliType.Void)
        {
            // ArgumentNullException(paramName) and ArgumentOutOfRangeException(paramName): the single string is
            // the parameter name, not the message.
            if (type.Token is 7 or 8 && parameterTypes.SequenceEqual(new[] { CliType.String }))
                return new(
                    "ha_exception_create",
                    parameterTypes,
                    type,
                    Constructor: true,
                    Special: "exception_param",
                    ExceptionKind: type.Token
                );
            // The two-string constructors of the three types, and ArgumentException(message, paramName, inner).
            // ArgumentException takes (message, paramName); the other two take (paramName, message). The
            // emitter orders them by ExceptionKind.
            if (
                type.Token is 6 or 7 or 8
                && (
                    parameterTypes.SequenceEqual(new[] { CliType.String, CliType.String })
                    || (
                        type.Token == 6
                        && parameterTypes.SequenceEqual(new[] { CliType.String, CliType.String, CliType.Exception })
                    )
                )
            )
                return new(
                    "ha_exception_create",
                    parameterTypes,
                    type,
                    Constructor: true,
                    Special: "exception_param",
                    ExceptionKind: type.Token
                );
            // The common constructors of every built-in exception type: (), (message), (message, inner).
            if (
                parameterTypes.Length == 0
                || (
                    parameterTypes.SequenceEqual(new[] { CliType.String })
                    || parameterTypes.SequenceEqual(new[] { CliType.String, CliType.Exception })
                )
            )
                return new(
                    "ha_exception_create",
                    parameterTypes,
                    type,
                    Constructor: true,
                    Special: "exception_new",
                    ExceptionKind: type.Token
                );
        }
        // Property getters read the fields of the runtime exception object. InnerException and ParamName may
        // be null; ParamName exists only on the three argument exception types.
        if (parameterTypes.Length == 0 && name == "get_Message" && signature.ReturnType == CliType.String)
            return new("ha_exception_message", [CliType.Exception], CliType.String, true);
        if (parameterTypes.Length == 0 && name == "get_InnerException" && signature.ReturnType == CliType.Exception)
            return new("ha_exception_inner", [CliType.Exception], CliType.Exception, true, NullableResult: true);
        if (
            parameterTypes.Length == 0
            && name == "get_ParamName"
            && signature.ReturnType == CliType.String
            && type.Token is 6 or 7 or 8
        )
            return new("ha_exception_param", [CliType.Exception], CliType.String, true, NullableResult: true);
        return null;
    }

    /// <summary>
    /// Resolves the type token of a catch clause to the type the clause catches: System.Object, an exception
    /// class defined in the compiled assembly, or a built-in System exception type. Throws for anything else.
    /// </summary>
    internal CliType CatchType(EntityHandle handle)
    {
        if (IsSystemObject(handle))
            return CliType.Object;
        // A class of the compiled assembly qualifies when it is assignable to System.Exception. Its layout is
        // requested so that its type descriptor exists for the type test of the catch.
        if (handle.Kind == HandleKind.TypeDefinition)
        {
            var userType = DefinedType((TypeDefinitionHandle)handle);
            if (Accepts(CliType.Exception, userType))
            {
                Layout(userType.Definition);
                return userType;
            }
        }
        // Otherwise it must be a reference to one of the System exception types that the runtime implements.
        if (handle.Kind != HandleKind.TypeReference)
            throw new CompilationException("Catch requires a supported built-in exception type");
        var typeReference = metadata.GetTypeReference((TypeReferenceHandle)handle);
        if (
            metadata.GetString(typeReference.Namespace) == "System"
            && ExceptionTypes.Resolve(metadata.GetString(typeReference.Name)) is { } result
        )
            return result;
        throw new CompilationException("Unsupported catch type");
    }
}
