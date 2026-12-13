using System.Reflection.Metadata;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private RuntimeIntrinsic? NumericBitcastDefinition(MethodDefinitionHandle handle)
    {
        var method=metadata.GetMethodDefinition(handle);var owner=metadata.GetTypeDefinition(method.GetDeclaringType());
        if(metadata.GetString(owner.Namespace)!="System" || metadata.GetString(owner.Name)!="BitConverter")return null;
        var signature=method.DecodeSignature(signatures,null);var parameters=signature.ParameterTypes.ToArray();
        return signature.Header.IsInstance?null:NumericBitcast(metadata.GetString(method.Name),parameters,signature.ReturnType);
    }
    private static RuntimeIntrinsic? NumericBitcast(string name,CliType[] parameters,CliType result)
    {
        if(parameters.Length==1 &&
            ((name=="DoubleToInt64Bits" && parameters[0]==CliType.Double && result==CliType.Int64) ||
             (name=="Int64BitsToDouble" && parameters[0]==CliType.Int64 && result==CliType.Double) ||
             (name=="SingleToInt32Bits" && parameters[0]==CliType.Single && result==CliType.Int32) ||
             (name=="Int32BitsToSingle" && parameters[0]==CliType.Int32 && result==CliType.Single)))
            return new("",parameters,result,Special:"numeric_bitcast");
        return null;
    }
    private RuntimeIntrinsic? NumericIntrinsic(MemberReference member)
    {
        if(member.Parent.Kind!=HandleKind.TypeReference) return null;
        var owner=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
        if(metadata.GetString(owner.Namespace)!="System") return null;
        string type=metadata.GetString(owner.Name), name=metadata.GetString(member.Name);
        if(type is not ("Math" or "MathF" or "Double" or "Single" or "BitConverter")) return null;
        var sig=member.DecodeMethodSignature(signatures,null); var p=sig.ParameterTypes.ToArray();
        if(sig.Header.IsInstance) return null;
        if(type=="BitConverter" && name=="ToString" && sig.ReturnType==CliType.String && p.Length is >=1 and <=3 && p[0].Kind==TypeKind.Array && p[0].Element==CliType.Byte && p.Skip(1).All(t=>t==CliType.Int32)) {
            var helper=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.ByteFormatting");
            if(helper.IsNil)throw new CompilationException("BitConverter.ToString requires the framework byte-formatting profile");
            var matches=metadata.GetTypeDefinition(helper).GetMethods().Where(h=>{
                var method=metadata.GetMethodDefinition(h);var actual=method.DecodeSignature(signatures,null);
                return metadata.GetString(method.Name)=="ToString" && !actual.Header.IsInstance && actual.ReturnType==sig.ReturnType && actual.ParameterTypes.SequenceEqual(p);
            }).ToArray();
            if(matches.Length!=1)throw new CompilationException("Invalid byte-formatting helper contract");
            return new(Discover(matches[0]).Symbol,p,sig.ReturnType,Special:"string_algorithm");
        }
        if(type=="BitConverter" && NumericBitcast(name,p,sig.ReturnType) is {} bitcast)return bitcast;
        if(type is "Double" or "Single" && p.Length==1 && p[0].IsFloat && sig.ReturnType==CliType.Boolean && name is "IsNaN" or "IsInfinity" or "IsFinite")
            return new("",p,sig.ReturnType,Special:"numeric_"+name);
        if(type is "Math" or "MathF") {
            if(type=="Math" && name is "Exp" or "Log" or "Sqrt" && p.SequenceEqual(new[] {CliType.Double}) && sig.ReturnType==CliType.Double)
                return new("ha_math_"+name.ToLowerInvariant(),p,CliType.Double);
            if(type=="Math" && name=="Pow" && p.SequenceEqual(new[] {CliType.Double,CliType.Double}) && sig.ReturnType==CliType.Double)
                return new("ha_math_pow",p,CliType.Double);
            if(name=="Round" && p.SequenceEqual(new[] {CliType.Double}) && sig.ReturnType==CliType.Double)
                return new("ha_math_round",p,CliType.Double);
            if(name is "Truncate" or "Floor" or "Ceiling" && p.SequenceEqual(new[] {CliType.Double}) && sig.ReturnType==CliType.Double)
                return new("ha_math_"+name.ToLowerInvariant(),p,CliType.Double);
            if(name=="Abs" && p.Length==1 && (p[0].IsFloat || p[0]==CliType.Int32 || p[0]==CliType.Int64) && sig.ReturnType==p[0])
                return new("",p,sig.ReturnType,Special:"numeric_abs");
            if(name is "Min" or "Max" && p.Length==2 && p[0]==p[1] && (p[0].IsInteger || p[0].IsFloat) && sig.ReturnType==p[0])
                return new("",p,sig.ReturnType,Special:"numeric_"+name.ToLowerInvariant());
        }
        return null;
    }

    private string? EmitNumericIntrinsic(RuntimeIntrinsic intrinsic,string[] values,Action<string> line,
        Func<string> fresh,Action<string> label,Func<int,string> failure)
    {
        if(!intrinsic.Special.StartsWith("numeric_") || intrinsic.Special=="numeric_enum_compare") return null;
        string type=intrinsic.Arguments[0].Llvm,result=fresh(); var number=intrinsic.Arguments[0];
        if(intrinsic.Special=="numeric_bitcast") line($"{result} = bitcast {type} {values[0]} to {intrinsic.Result.Llvm}");
        else if(intrinsic.Special is "numeric_IsNaN" or "numeric_IsInfinity" or "numeric_IsFinite") {
            string condition=fresh();
            if(intrinsic.Special=="numeric_IsNaN") line($"{condition} = fcmp uno {type} {values[0]}, {values[0]}");
            else {
                string bits=fresh(),exponent=fresh(),all=fresh(); int width=number.Bits;
                string mask=width==64 ? "9218868437227405312" : "2139095040";
                line($"{bits} = bitcast {type} {values[0]} to i{width}");
                line($"{exponent} = and i{width} {bits}, {mask}"); line($"{all} = icmp eq i{width} {exponent}, {mask}");
                if(intrinsic.Special=="numeric_IsFinite") line($"{condition} = xor i1 {all}, true");
                else {
                    string magnitude=fresh(); line($"{magnitude} = and i{width} {bits}, {(width==64 ? "9223372036854775807" : "2147483647")}");
                    line($"{condition} = icmp eq i{width} {magnitude}, {mask}");
                }
            }
            line($"{result} = zext i1 {condition} to i32");
        } else if(intrinsic.Special=="numeric_abs") {
            if(number.IsFloat) {
                string bits=fresh(),positive=fresh(); line($"{bits} = bitcast {type} {values[0]} to i{number.Bits}");
                line($"{positive} = and i{number.Bits} {bits}, {(number.Bits==64 ? "9223372036854775807" : "2147483647")}");
                line($"{result} = bitcast i{number.Bits} {positive} to {type}");
            } else {
                string minimum=number.Bits==64 ? long.MinValue.ToString(System.Globalization.CultureInfo.InvariantCulture) : int.MinValue.ToString(System.Globalization.CultureInfo.InvariantCulture),bad=fresh();
                line($"{bad} = icmp eq {type} {values[0]}, {minimum}"); string next="abs_ok_"+fresh()[1..];
                line($"br i1 {bad}, label %{failure(9)}, label %{next}"); label(next);
                string negative=fresh(),negated=fresh(); line($"{negative} = icmp slt {type} {values[0]}, 0"); line($"{negated} = sub {type} 0, {values[0]}");
                line($"{result} = select i1 {negative}, {type} {negated}, {type} {values[0]}");
            }
        } else {
            bool min=intrinsic.Special=="numeric_min"; string compare=fresh();
            if(!number.IsFloat) {
                bool unsigned=number.Kind is TypeKind.UInt32 or TypeKind.UInt64 or TypeKind.UInt16 or TypeKind.Byte or TypeKind.NativeUInt;
                line($"{compare} = icmp {(unsigned ? "u" : "s")}{(min ? "lt" : "gt")} {type} {values[0]}, {values[1]}");
                line($"{result} = select i1 {compare}, {type} {values[0]}, {type} {values[1]}");
            } else {
                // Preserve NaN propagation and the sign of zero, without fast-math.
                string aNan=fresh(),selected=fresh(),nanSelected=fresh(),aZero=fresh(),bZero=fresh(),bothZero=fresh();
                line($"{compare} = fcmp o{(min ? "lt" : "gt")} {type} {values[0]}, {values[1]}");
                line($"{selected} = select i1 {compare}, {type} {values[0]}, {type} {values[1]}");
                line($"{aNan} = fcmp uno {type} {values[0]}, {values[0]}"); line($"{nanSelected} = select i1 {aNan}, {type} {values[0]}, {type} {selected}");
                line($"{aZero} = fcmp oeq {type} {values[0]}, 0.000000e+00"); line($"{bZero} = fcmp oeq {type} {values[1]}, 0.000000e+00"); line($"{bothZero} = and i1 {aZero}, {bZero}");
                string aBits=fresh(),bBits=fresh(),bits=fresh(),zero=fresh();
                line($"{aBits} = bitcast {type} {values[0]} to i{number.Bits}"); line($"{bBits} = bitcast {type} {values[1]} to i{number.Bits}");
                line($"{bits} = {(min ? "or" : "and")} i{number.Bits} {aBits}, {bBits}"); line($"{zero} = bitcast i{number.Bits} {bits} to {type}");
                line($"{result} = select i1 {bothZero}, {type} {zero}, {type} {nanSelected}");
            }
        }
        return result;
    }
}
