// IL decoding. IlReader turns the raw bytes of one method body into a list of Instruction records, which is the
// form every later stage works on: AotCompiler.Discover scans them for the methods, fields and types they
// reference, IlVerifier assigns evaluation-stack types to them, and the emitter lowers them to LLVM IR.
// The file also declares CompilationException, the one exception type that carries a diagnostic to the user.
using System.Reflection.Emit;

namespace NilFramework.Compiler;

/// <summary>
/// An input the compiler refuses: invalid or unsupported IL, metadata outside the supported profile, or an
/// invalid option. The command line prints the message as diagnostic HA0001 and exits with code 1.
/// </summary>
public sealed class CompilationException(string message) : Exception(message)
{
    /// <summary>
    /// True once <c>AotCompiler.Discover</c> has put the name of the method being discovered in front of the
    /// message. Discovery is recursive (a call instruction discovers its target), and the enclosing discoveries
    /// rethrow such an exception unchanged, so the message names only the method where the error was found.
    /// </summary>
    internal bool HasDiscoveryContext { get; init; }
}

/// <summary>One decoded IL instruction.</summary>
/// <param name="Offset">Offset of the first opcode byte within the method body; the instruction's identity.</param>
/// <param name="Next">Offset of the byte after the operand, that is, of the instruction that follows.</param>
/// <param name="Op">The opcode.</param>
/// <param name="Operand">
/// The operand when it fits 32 bits: an integer constant, an argument or local index, a metadata token, or, for
/// a branch, the absolute offset of the target instruction (the reader has already added the relative
/// displacement to <paramref name="Next"/>). Zero when the opcode has no such operand.
/// </param>
/// <param name="WideOperand">
/// The operand of ldc.i8 as is, or the raw bits of a floating-point constant: the 64 bits of ldc.r8, or the
/// 32 bits of ldc.r4 read as a signed integer.
/// </param>
/// <param name="Targets">For switch only: the absolute offsets of the jump table entries, in table order.</param>
internal sealed record Instruction(
    int Offset,
    int Next,
    OpCode Op,
    int Operand,
    long WideOperand = 0,
    int[]? Targets = null
)
{
    /// <summary>
    /// The offsets this instruction can jump to, not counting the fall-through to <see cref="Next"/>: every
    /// table entry of a switch, the single target of any other branch (leave included), nothing otherwise.
    /// </summary>
    public IEnumerable<int> BranchTargets =>
        Op == OpCodes.Switch ? Targets ?? []
        : Op.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch ? [Operand]
        : [];
}

/// <summary>Decodes the IL byte stream of a method body into <see cref="Instruction"/> records.</summary>
internal static class IlReader
{
    /// <summary>
    /// Every opcode the host's System.Reflection.Emit knows, keyed by <c>OpCode.Value</c>. A one-byte opcode has
    /// its byte as the value; a two-byte opcode (first byte 0xFE) has the value 0xFExx.
    /// </summary>
    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes)
        .GetFields()
        .Where(field => field.FieldType == typeof(OpCode))
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opcode => opcode.Value);

    /// <summary>
    /// Decodes a whole method body, front to back, with no gaps between instructions.
    /// </summary>
    /// <param name="bytes">The IL bytes of the body, without the method header and exception tables.</param>
    /// <returns>The instructions in ascending offset order. Branch operands are absolute offsets.</returns>
    /// <remarks>
    /// Only the byte stream is checked here (known opcodes, complete operands). Whether a branch target is the
    /// start of an instruction, and whether the opcode is supported at all, is decided by <c>IlVerifier</c>.
    /// </remarks>
    public static List<Instruction> Read(byte[] bytes)
    {
        var result = new List<Instruction>();
        int position = 0;
        while (position < bytes.Length)
        {
            int start = position;
            short code = bytes[position++];
            // 0xFE introduces a two-byte opcode; combine both bytes into the value OpCode.Value uses.
            if (code == 0xfe)
            {
                Require(1);
                code = unchecked((short)(0xfe00 | bytes[position++]));
            }
            if (!Codes.TryGetValue(code, out var op))
                throw new CompilationException($"Invalid opcode at IL_{start:x4}");
            // The three operand forms of an Instruction; each case below fills at most one of them.
            int operand = 0;
            long wide = 0;
            int[]? targets = null;
            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                // ldc.r4: keep the four bytes of the float as an integer; the emitter reinterprets the bits.
                case OperandType.ShortInlineR:
                    Require(4);
                    wide = BitConverter.ToInt32(bytes, position);
                    position += 4;
                    break;
                // ldc.r8 (raw bits of the double) and ldc.i8.
                case OperandType.InlineR:
                case OperandType.InlineI8:
                    Require(8);
                    wide = BitConverter.ToInt64(bytes, position);
                    position += 8;
                    break;
                // switch: a 32-bit entry count, then that many 32-bit displacements. The displacements are
                // relative to the end of the whole table, which is where the next instruction starts.
                case OperandType.InlineSwitch:
                    Require(4);
                    int count = BitConverter.ToInt32(bytes, position);
                    position += 4;
                    // Dividing the remaining length, not multiplying the count, keeps a huge count from
                    // overflowing before it is rejected.
                    if (count < 0 || count > (bytes.Length - position) / 4)
                        throw new CompilationException("Truncated or invalid switch table");
                    int end = position + count * 4;
                    targets = new int[count];
                    for (int i = 0; i < count; ++i)
                    {
                        long target = (long)end + BitConverter.ToInt32(bytes, position);
                        position += 4;
                        if (target < 0 || target > int.MaxValue)
                            throw new CompilationException("Invalid switch target");
                        targets[i] = (int)target;
                    }
                    break;
                // ldc.i4.s: a signed byte, sign-extended.
                case OperandType.ShortInlineI:
                    Require(1);
                    operand = (sbyte)bytes[position++];
                    break;
                // Short forms of ldarg/ldarga/starg/ldloc/ldloca/stloc: an unsigned byte index.
                case OperandType.ShortInlineVar:
                    Require(1);
                    operand = bytes[position++];
                    break;
                // Long forms of the same instructions: an unsigned 16-bit index.
                case OperandType.InlineVar:
                    Require(2);
                    operand = BitConverter.ToUInt16(bytes, position);
                    position += 2;
                    break;
                // ldc.i4, and the instructions whose operand is a method, field, type, string or ldtoken token.
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                    Require(4);
                    operand = BitConverter.ToInt32(bytes, position);
                    position += 4;
                    break;
                // Short branches: a signed byte displacement from the end of the instruction. Adding the
                // position after the operand makes it an absolute offset.
                case OperandType.ShortInlineBrTarget:
                    Require(1);
                    operand = (sbyte)bytes[position++];
                    operand += position;
                    break;
                // Long branches: the same with a signed 32-bit displacement.
                case OperandType.InlineBrTarget:
                    Require(4);
                    operand = BitConverter.ToInt32(bytes, position);
                    position += 4;
                    operand += position;
                    break;
                // The remaining operand kinds, such as the signature token of calli.
                default:
                    throw new CompilationException($"Unsupported opcode {op.Name} at IL_{start:x4}");
            }
            // position now points past the operand, so it is the Next offset of the instruction.
            result.Add(new(start, position, op, operand, wide, targets));
        }
        return result;

        // Fails unless count more bytes are available at the current position.
        void Require(int count)
        {
            if (position + count > bytes.Length)
                throw new CompilationException("Truncated IL operand");
        }
    }
}
