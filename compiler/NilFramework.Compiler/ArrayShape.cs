// The members of System.Array that describe the shape of an array: Rank, LongLength, GetLength, GetLongLength,
// GetLowerBound and GetUpperBound.
//
// Every array here is a single-dimensional, zero-based vector, so the answers follow from the length alone.
// For each of these members that the program calls, one small function ha_array_shape_<member> is emitted.
// Intrinsic() (Sequences.cs) directs the calls to them; the call site checks the array for null.
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>The metadata names of the shape members the program calls (for example <c>get_Rank</c>).</summary>
    private readonly HashSet<string> arrayShapes = [];

    /// <summary>
    /// Returns the name of the function that implements the shape member <paramref name="name"/> and notes
    /// that it has to be emitted.
    /// </summary>
    private string ArrayShapeRuntime(string name)
    {
        arrayShapes.Add(name);
        return "ha_array_shape_" + name;
    }

    /// <summary>Emits one function for every shape member in <see cref="arrayShapes"/>.</summary>
    private void EmitArrayShapes(StringBuilder output)
    {
        foreach (string name in arrayShapes)
        {
            bool takesDimension = name is "GetLength" or "GetLongLength" or "GetLowerBound" or "GetUpperBound";
            bool returnsLong = name is "get_LongLength" or "GetLongLength";
            string result = returnsLong ? "i64" : "i32";
            output.AppendLine(
                $"define private {result} @ha_array_shape_{name}(ptr %ctx, ptr %array{(takesDimension ? ", i32 %dimension" : "")}) {{\nentry:"
            );
            // The only valid dimension is 0. Any other raises kind 4 (HA_EX_INDEX, IndexOutOfRangeException).
            if (takesDimension)
                output.AppendLine(
                    $"  %valid = icmp eq i32 %dimension, 0\n  br i1 %valid, label %value, label %invalid\ninvalid:\n  call void @ha_exception_raise(ptr %ctx, i32 4)\n  ret {result} 0\nvalue:"
                );
            // Rank is always 1 and the lower bound always 0. The remaining members read the length: the two
            // long forms widen it to 64 bits, GetUpperBound returns length - 1, GetLength returns it as it is.
            if (name == "get_Rank")
                output.AppendLine("  ret i32 1");
            else if (name == "GetLowerBound")
                output.AppendLine("  ret i32 0");
            else
            {
                output.AppendLine("  %length = call i32 @ha_sequence_length(ptr %ctx, ptr %array)");
                if (returnsLong)
                    output.AppendLine("  %wide = zext i32 %length to i64\n  ret i64 %wide");
                else if (name == "GetUpperBound")
                    output.AppendLine("  %upper = sub i32 %length, 1\n  ret i32 %upper");
                else
                    output.AppendLine("  ret i32 %length");
            }
            output.AppendLine("}");
        }
    }
}
