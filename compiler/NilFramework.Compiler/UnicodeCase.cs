using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private readonly HashSet<bool> unicodeCaseOperations=[];
    private static readonly Lazy<(int Input,int Lower,int Upper)[]> unicodeCaseMappings=new(()=>{
        var result=new List<(int,int,int)>();
        for(int scalar=0;scalar<=0x10ffff;scalar++){
            if(!Rune.IsValid(scalar))continue;
            var rune=new Rune(scalar);int lower=Rune.ToLowerInvariant(rune).Value,upper=Rune.ToUpperInvariant(rune).Value;
            if(lower!=scalar || upper!=scalar)result.Add((scalar,lower,upper));
        }
        return result.ToArray();
    });
    private RuntimeIntrinsic? UnicodeCaseIntrinsic(Instruction instruction)
    {
        var token=MetadataTokens.EntityHandle(instruction.Operand);
        if(token.Kind==HandleKind.MemberReference){
            var member=metadata.GetMemberReference((MemberReferenceHandle)token);
            if(member.Parent.Kind!=HandleKind.TypeReference)return null;
            var parent=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
            string operation=metadata.GetString(member.Name);
            if(metadata.GetString(parent.Namespace)!="System" || metadata.GetString(parent.Name)!="Char" || operation is not ("ToLower" or "ToLowerInvariant" or "ToUpper" or "ToUpperInvariant"))return null;
            var requested=member.DecodeMethodSignature(signatures,null);
            if(requested.Header.IsInstance || requested.GenericParameterCount!=0 || requested.ReturnType!=CliType.Char || !requested.ParameterTypes.SequenceEqual(new[]{CliType.Char}))return null;
            bool charUpper=operation is "ToUpper" or "ToUpperInvariant";unicodeCaseOperations.Add(charUpper);
            return new(charUpper?"ha_unicode_upper":"ha_unicode_lower",[CliType.Char],CliType.Char,Special:"string_algorithm");
        }
        if(token.Kind!=HandleKind.MethodDefinition)return null;
        var method=metadata.GetMethodDefinition((MethodDefinitionHandle)token);
        string name=metadata.GetString(method.Name);
        if(TypeName(method.GetDeclaringType())!="NilFramework.CompilerServices.StringAlgorithms" || name is not ("LowerScalar" or "UpperScalar"))return null;
        var signature=method.DecodeSignature(signatures,null);
        if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=CliType.Int32 || !signature.ParameterTypes.SequenceEqual(new[]{CliType.Int32}))throw new CompilationException("Invalid Unicode casing helper contract");
        bool upper=name=="UpperScalar";unicodeCaseOperations.Add(upper);
        return new(upper?"ha_unicode_upper":"ha_unicode_lower",[CliType.Int32],CliType.Int32,Special:"string_algorithm");
    }
    private void EmitUnicodeCase(StringBuilder output)
    {
        foreach(bool upper in unicodeCaseOperations){
            string operation=upper?"upper":"lower";
            var mappings=unicodeCaseMappings.Value.Where(pair=>(upper?pair.Upper:pair.Lower)!=pair.Input).ToArray();
            var ranges=new List<(int Start,int End,int Mask,int Delta)>();
            for(int i=0;i<mappings.Length;){
                int start=mappings[i].Input,delta=(upper?mappings[i].Upper:mappings[i].Lower)-start,end=start,step=1;
                if(i+1<mappings.Length){var next=mappings[i+1];int distance=next.Input-start;
                    if(distance is 1 or 2 && (upper?next.Upper:next.Lower)-next.Input==delta)step=distance;
                }
                i++;
                while(i<mappings.Length && mappings[i].Input-end==step && (upper?mappings[i].Upper:mappings[i].Lower)-mappings[i].Input==delta)end=mappings[i++].Input;
                ranges.Add((start,end,step-1,delta));
            }
            string row="{ i32, i32, i32, i32 }",table=$"[{ranges.Count} x {row}]",symbol="ha_unicode_"+operation+"_ranges";
            output.AppendLine($"@{symbol} = private constant {table} [{string.Join(", ",ranges.Select(r=>$"{row} {{ i32 {r.Start}, i32 {r.End}, i32 {r.Mask}, i32 {r.Delta} }}"))}]");
            output.AppendLine($"define private i32 @ha_unicode_{operation}(ptr %ctx,i32 %scalar) {{\nentry:\n  br label %search\nsearch:\n  %low = phi i32 [0,%entry],[%low,%left],[%next,%right]\n  %high = phi i32 [{ranges.Count},%entry],[%mid,%left],[%high,%right]\n  %more = icmp ult i32 %low,%high\n  br i1 %more,label %probe,label %identity\nprobe:\n  %sum = add i32 %low,%high\n  %mid = lshr i32 %sum,1\n  %base = getelementptr {table},ptr @{symbol},i32 0,i32 %mid\n  %startptr = getelementptr {row},ptr %base,i32 0,i32 0\n  %start = load i32,ptr %startptr\n  %below = icmp ult i32 %scalar,%start\n  br i1 %below,label %left,label %checkend\ncheckend:\n  %endptr = getelementptr {row},ptr %base,i32 0,i32 1\n  %end = load i32,ptr %endptr\n  %above = icmp ugt i32 %scalar,%end\n  br i1 %above,label %right,label %mapped\nleft:\n  br label %search\nright:\n  %next = add i32 %mid,1\n  br label %search\nmapped:\n  %maskptr = getelementptr {row},ptr %base,i32 0,i32 2\n  %mask = load i32,ptr %maskptr\n  %offset = sub i32 %scalar,%start\n  %parity = and i32 %offset,%mask\n  %included = icmp eq i32 %parity,0\n  %deltaptr = getelementptr {row},ptr %base,i32 0,i32 3\n  %delta = load i32,ptr %deltaptr\n  %value = add i32 %scalar,%delta\n  %result = select i1 %included,i32 %value,i32 %scalar\n  ret i32 %result\nidentity:\n  ret i32 %scalar\n}}");
        }
    }
}
