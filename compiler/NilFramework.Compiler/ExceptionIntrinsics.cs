using System.Reflection.Metadata;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private bool stackTraceEnabled;
    private MethodModel? exceptionTextFormatter;
    private MethodModel? FindExceptionTextFormatter(){
        if(exceptionTextFormatter!=null)return exceptionTextFormatter;
        var owner=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.ExceptionFormatting");
        if(owner.IsNil)return null;
        var handle=metadata.GetTypeDefinition(owner).GetMethods().Single(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="Format");
        var signature=metadata.GetMethodDefinition(handle).DecodeSignature(signatures,null);
        if(signature.Header.IsInstance || signature.ReturnType!=CliType.String || !signature.ParameterTypes.SequenceEqual(new[]{CliType.Exception}))throw new CompilationException("Invalid exception text formatter contract");
        return exceptionTextFormatter=Discover(handle);
    }
    private RuntimeIntrinsic? ExceptionIntrinsic(MemberReference member,bool direct=false)
    {
        if (member.Parent.Kind != HandleKind.TypeReference) return null;
        var owner = metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if (metadata.GetString(owner.Namespace) != "System" || ExceptionTypes.Resolve(metadata.GetString(owner.Name)) is not { } type) return null;
        var signature = member.DecodeMethodSignature(signatures, null);
        var args = signature.ParameterTypes.ToArray();
        string name = metadata.GetString(member.Name);
        if (!signature.Header.IsInstance) return null;
        if(args.Length==0 && name=="get_StackTrace" && signature.ReturnType==CliType.String){stackTraceEnabled=true;return new("hex_stack_trace",[CliType.Exception],CliType.String,true,NullableResult:true);}
        if(name=="ToString" && args.Length==0 && signature.ReturnType==CliType.String){
            var formatter=FindExceptionTextFormatter()??throw new CompilationException("Exception.ToString requires the compact exception formatting profile");
            if(direct)return new(formatter.Symbol,[type],CliType.String,true);
            enumObjectString=true;
            return new("ha_enum_object_string",[type],CliType.String,true,Special:"enum_object_string",NullableResult:true);
        }
        if (name == ".ctor" && signature.ReturnType == CliType.Void)
        {
            if (type.Token is 7 or 8 && args.SequenceEqual(new[] { CliType.String }))
                return new("ha_exception_create", args, type, Constructor: true, Special: "exception_param", ExceptionKind: type.Token);
            if (type.Token is 6 or 7 or 8 && (args.SequenceEqual(new[] { CliType.String, CliType.String }) || (type.Token == 6 && args.SequenceEqual(new[] { CliType.String, CliType.String, CliType.Exception }))))
                return new("ha_exception_create", args, type, Constructor: true, Special: "exception_param", ExceptionKind: type.Token);
            if (args.Length == 0 || (args.SequenceEqual(new[] { CliType.String }) || args.SequenceEqual(new[] { CliType.String, CliType.Exception })))
                return new("ha_exception_create", args, type, Constructor: true, Special: "exception_new", ExceptionKind: type.Token);
        }
        if (args.Length == 0 && name == "get_Message" && signature.ReturnType == CliType.String) return new("ha_exception_message", [CliType.Exception], CliType.String, true);
        if (args.Length == 0 && name == "get_InnerException" && signature.ReturnType == CliType.Exception) return new("ha_exception_inner", [CliType.Exception], CliType.Exception, true, NullableResult: true);
        if (args.Length == 0 && name == "get_ParamName" && signature.ReturnType == CliType.String && type.Token is 6 or 7 or 8) return new("ha_exception_param", [CliType.Exception], CliType.String, true, NullableResult: true);
        return null;
    }

    internal CliType CatchType(EntityHandle handle)
    {
        if (IsSystemObject(handle)) return CliType.Object;
        if (handle.Kind == HandleKind.TypeDefinition) { var user = DefinedType((TypeDefinitionHandle)handle); if (Accepts(CliType.Exception,user)) { Layout(user.Definition); return user; } }
        if (handle.Kind != HandleKind.TypeReference) throw new CompilationException("Catch requires a supported built-in exception type");
        var type = metadata.GetTypeReference((TypeReferenceHandle)handle);
        if (metadata.GetString(type.Namespace) == "System" && ExceptionTypes.Resolve(metadata.GetString(type.Name)) is { } result) return result;
        throw new CompilationException("Unsupported catch type");
    }
}
