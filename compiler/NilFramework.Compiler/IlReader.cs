using System.Reflection.Emit;

namespace NilFramework.Compiler;

public sealed class CompilationException(string message) : Exception(message)
{
    internal bool HasDiscoveryContext {get;init;}
}

internal sealed record Instruction(int Offset, int Next, OpCode Op, int Operand, long WideOperand = 0, int[]? Targets = null)
{
    public IEnumerable<int> BranchTargets => Op == OpCodes.Switch ? Targets ?? [] : Op.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch ? [Operand] : [];
}

internal static class IlReader
{
    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields()
        .Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => c.Value);

    public static List<Instruction> Read(byte[] bytes)
    {
        var result = new List<Instruction>();
        int position = 0;
        while (position < bytes.Length)
        {
            int start = position;
            short code = bytes[position++];
            if (code == 0xfe)
            {
                Require(1);
                code = unchecked((short)(0xfe00 | bytes[position++]));
            }
            if (!Codes.TryGetValue(code, out var op)) throw new CompilationException($"Invalid opcode at IL_{start:x4}");
            int operand = 0; long wide = 0; int[]? targets = null;
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineR:
                    Require(4); wide = BitConverter.ToInt32(bytes, position); position += 4; break;
                case OperandType.InlineR:
                case OperandType.InlineI8:
                    Require(8); wide = BitConverter.ToInt64(bytes, position); position += 8; break;
                case OperandType.InlineSwitch:
                    Require(4); int count = BitConverter.ToInt32(bytes, position); position += 4;
                    if (count < 0 || count > (bytes.Length - position) / 4) throw new CompilationException("Truncated or invalid switch table");
                    int end = position + count * 4; targets = new int[count];
                    for (int i = 0; i < count; ++i) {
                        long target = (long)end + BitConverter.ToInt32(bytes, position); position += 4;
                        if (target < 0 || target > int.MaxValue) throw new CompilationException("Invalid switch target");
                        targets[i] = (int)target;
                    }
                    break;
                case OperandType.ShortInlineI:
                    Require(1); operand = (sbyte)bytes[position++]; break;
                case OperandType.ShortInlineVar:
                    Require(1); operand = bytes[position++]; break;
                case OperandType.InlineVar:
                    Require(2); operand = BitConverter.ToUInt16(bytes, position); position += 2; break;
                case OperandType.InlineI:
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                    Require(4); operand = BitConverter.ToInt32(bytes, position); position += 4; break;
                case OperandType.ShortInlineBrTarget:
                    Require(1); operand = (sbyte)bytes[position++]; operand += position; break;
                case OperandType.InlineBrTarget:
                    Require(4); operand = BitConverter.ToInt32(bytes, position); position += 4; operand += position; break;
                default: throw new CompilationException($"Unsupported opcode {op.Name} at IL_{start:x4}");
            }
            result.Add(new(start, position, op, operand, wide, targets));
        }
        return result;

        void Require(int count)
        {
            if (position + count > bytes.Length) throw new CompilationException("Truncated IL operand");
        }
    }
}
