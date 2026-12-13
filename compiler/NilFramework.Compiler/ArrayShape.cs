using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private readonly HashSet<string> arrayShapes=[];
    private string ArrayShapeRuntime(string name){arrayShapes.Add(name);return "ha_array_shape_"+name;}
    private void EmitArrayShapes(StringBuilder output)
    {
        foreach(string name in arrayShapes) {
            bool dimension=name is "GetLength" or "GetLongLength" or "GetLowerBound" or "GetUpperBound";
            bool wide=name is "get_LongLength" or "GetLongLength";string result=wide?"i64":"i32";
            output.AppendLine($"define private {result} @ha_array_shape_{name}(ptr %ctx, ptr %array{(dimension?", i32 %dimension":"")}) {{\nentry:");
            if(dimension)output.AppendLine($"  %valid = icmp eq i32 %dimension, 0\n  br i1 %valid, label %value, label %invalid\ninvalid:\n  call void @ha_exception_raise(ptr %ctx, i32 4)\n  ret {result} 0\nvalue:");
            if(name=="get_Rank")output.AppendLine("  ret i32 1");
            else if(name=="GetLowerBound")output.AppendLine("  ret i32 0");
            else {
                output.AppendLine("  %length = call i32 @ha_sequence_length(ptr %ctx, ptr %array)");
                if(wide)output.AppendLine("  %wide = zext i32 %length to i64\n  ret i64 %wide");
                else if(name=="GetUpperBound")output.AppendLine("  %upper = sub i32 %length, 1\n  ret i32 %upper");
                else output.AppendLine("  ret i32 %length");
            }
            output.AppendLine("}");
        }
    }
}
