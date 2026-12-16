// Lowering of the IL arithmetic instructions to LLVM IR: add, sub, mul, and, or, xor and the shifts, div and rem, the
// comparisons ceq, cgt and clt, neg, not, ckfinite, the overflow-checked ".ovf" forms and every conv.* conversion.
//
// The method emitter (LlvmEmitter.cs) calls EmitNumeric for each instruction that NumericInstruction accepts. The
// verifier (IlVerifier.cs) uses NumericInstruction and Conversion to type the evaluation stack. A failed check
// (overflow, division by zero, non-finite value) branches to a block that raises the corresponding runtime exception.
//
// Exception kinds used in this file: 9 OverflowException, 10 ArithmeticException, 11 DivideByZeroException.
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>True when the IL instruction is one that EmitNumeric lowers: a binary operator or comparison, a
    /// conversion, neg, not, div, rem, ckfinite or any overflow-checked form.</summary>
    /// <param name="opcodeName">
    /// The name of the instruction as given by OpCode.Name, for example "conv.ovf.i4.un".
    /// </param>
    internal static bool NumericInstruction(string opcodeName) =>
        Binary(opcodeName)
        || opcodeName.StartsWith("conv.")
        || opcodeName is "neg" or "not" or "div" or "div.un" or "rem" or "rem.un" or "ckfinite"
        || opcodeName.Contains(".ovf");

    /// <summary>Translates an LLVM integer comparison predicate to the floating-point predicate used when the
    /// operands of the same IL instruction are floating-point. Equality and the signed predicates become ordered
    /// comparisons, which are false when an operand is NaN. Inequality and the unsigned predicates become unordered
    /// comparisons, which are true when an operand is NaN; that is the meaning of the IL ".un" comparisons for
    /// floating-point operands.</summary>
    private static string FloatPredicate(string integerPredicate) =>
        integerPredicate switch
        {
            "eq" => "oeq",
            "ne" => "une",
            "sgt" => "ogt",
            "sge" => "oge",
            "slt" => "olt",
            "sle" => "ole",
            "ugt" => "ugt",
            "uge" => "uge",
            "ult" => "ult",
            "ule" => "ule",
            _ => throw new CompilationException("Invalid floating comparison"),
        };

    /// <summary>Describes the target of a conv.* instruction.</summary>
    /// <param name="name">The instruction name. The "ovf." and ".un" parts do not affect the result.</param>
    /// <returns>Type: the type left on the evaluation stack, which is Int32 for every integer target of up to 32
    /// bits. Width: the number of significant bits of the target. Unsigned: whether the target is an unsigned
    /// integer.</returns>
    internal (CliType Type, int Width, bool Unsigned) Conversion(string name)
    {
        // The target part of the name, for example "u2" from "conv.ovf.u2.un".
        string code = name.Replace("conv.", "").Replace("ovf.", "").Replace(".un", "");
        return code switch
        {
            "i1" => (CliType.Int32, 8, false),
            "u1" => (CliType.Int32, 8, true),
            "i2" => (CliType.Int32, 16, false),
            "u2" => (CliType.Int32, 16, true),
            "i4" => (CliType.Int32, 32, false),
            "u4" => (CliType.Int32, 32, true),
            "i" => (CliType.Native(pointerBits), pointerBits, false),
            "u" => (CliType.Native(pointerBits), pointerBits, true),
            "i8" => (CliType.Int64, 64, false),
            "u8" => (CliType.Int64, 64, true),
            "r4" => (CliType.Single, 32, false),
            "r8" or "r" => (CliType.Double, 64, false),
            _ => throw new CompilationException($"Unsupported numeric conversion {name}"),
        };
    }

    /// <summary>Formats a floating-point constant as an LLVM hexadecimal literal, which is the 16-digit bit pattern
    /// of a double. A Single constant is rounded to float first, because LLVM accepts a float literal only when the
    /// double written is exactly representable as float.</summary>
    private static string FloatConstant(CliType type, double value) =>
        "0x"
        + unchecked(
            (ulong)BitConverter.DoubleToInt64Bits(type == CliType.Single ? (double)(float)value : value)
        ).ToString("X16");

    /// <summary>Writes the declarations of the external functions that numeric code calls: the runtime's ha_math_*
    /// functions and the LLVM intrinsics for truncation and for saturating conversion from floating point to
    /// integer.</summary>
    private void EmitNumericDeclarations(StringBuilder output)
    {
        // Runtime math functions. Each takes the context pointer first.
        foreach (string name in new[] { "round", "truncate", "floor", "ceiling" })
            output.AppendLine($"declare double @ha_math_{name}(ptr, double)");
        foreach (string name in new[] { "exp", "log", "sqrt" })
            output.AppendLine($"declare double @ha_math_{name}(ptr, double)");
        output.AppendLine("declare double @ha_math_pow(ptr, double, double)");
        // llvm.trunc rounds toward zero. llvm.fptosi.sat and llvm.fptoui.sat convert to a 32- or 64-bit integer; they
        // clamp values outside the integer's range and return 0 for NaN.
        foreach (var floatType in new[] { CliType.Single, CliType.Double })
        {
            string suffix = floatType == CliType.Single ? "f32" : "f64";
            output.AppendLine($"declare {floatType.Llvm} @llvm.trunc.{suffix}({floatType.Llvm})");
            foreach (int width in new[] { 32, 64 })
            foreach (string sign in new[] { "s", "u" })
                output.AppendLine($"declare i{width} @llvm.fpto{sign}i.sat.i{width}.{suffix}({floatType.Llvm})");
        }
    }

    /// <summary>Writes the LLVM IR for one numeric IL instruction. Operands are taken from, and the result is put on,
    /// the emitter's model of the evaluation stack through the callbacks.</summary>
    /// <param name="instruction">The instruction, which must satisfy NumericInstruction.</param>
    /// <param name="pop">Removes the top stack entry and returns its type and LLVM value.</param>
    /// <param name="push">Puts a typed LLVM value on the stack.</param>
    /// <param name="line">Appends one LLVM instruction to the current block.</param>
    /// <param name="fresh">Returns an unused LLVM value name, including the leading "%".</param>
    /// <param name="label">Starts a block with the given label.</param>
    /// <param name="failure">Returns the label of the block that raises the runtime exception of the given kind for
    /// this instruction.</param>
    private void EmitNumeric(
        Instruction instruction,
        Func<(CliType Type, string Value)> pop,
        Action<CliType, string> push,
        Action<string> line,
        Func<string> fresh,
        Action<string> label,
        Func<int, string> failure
    )
    {
        // The name of the IL instruction, for example "add.ovf.un".
        string opcodeName = instruction.Op.Name!;
        // Branches to the failure block of the given exception kind when the i1 value 'bad' is true, and continues in
        // a new block otherwise.
        void Check(string bad, int kind)
        {
            string next = "numeric_ok_" + fresh()[1..];
            line($"br i1 {bad}, label %{failure(kind)}, label %{next}");
            label(next);
        }
        // Changes the bit width of an integer value: truncates when narrowing, zero- or sign-extends when widening,
        // and returns the value unchanged when it already has the requested width.
        string Extend(string value, CliType from, int bits, bool unsigned)
        {
            if (from.Bits == bits)
                return value;
            string result = fresh();
            line(
                $"{result} = {(from.Bits > bits ? "trunc" : unsigned ? "zext" : "sext")} {from.Llvm} {value} to i{bits}"
            );
            return result;
        }
        // Conversions.
        if (opcodeName.StartsWith("conv."))
        {
            var source = pop();
            var target = Conversion(opcodeName);
            string value = source.Value;
            bool overflowChecked = opcodeName.Contains(".ovf"),
                sourceUnsigned = opcodeName.EndsWith(".un");
            if (target.Type.IsFloat)
            {
                // Floating point to floating point: extend or truncate when the precision differs.
                if (source.Type.IsFloat)
                {
                    if (source.Type != target.Type)
                    {
                        value = fresh();
                        line(
                            $"{value} = {(source.Type == CliType.Single ? "fpext" : "fptrunc")} {source.Type.Llvm} {source.Value} to {target.Type.Llvm}"
                        );
                    }
                }
                else
                {
                    // Integer to floating point.
                    // conv.r.un followed immediately by conv.r4 is one unsigned
                    // -> Single conversion in modern C#. Avoid a Double rounding
                    // step for UInt64 halfway+1 values, including at LLVM O0.
                    bool single =
                        opcodeName == "conv.r.un"
                        && activeMethod!.Instructions.Any(following =>
                            following.Offset == instruction.Next
                            && following.Op == System.Reflection.Emit.OpCodes.Conv_R4
                        );
                    // The type the integer is converted to. In the single case the result is widened back to double,
                    // the stack type of this instruction; the conv.r4 that follows narrows it again.
                    var precision = single ? CliType.Single : target.Type;
                    value = fresh();
                    line(
                        $"{value} = {(sourceUnsigned ? "uitofp" : "sitofp")} {source.Type.Llvm} {source.Value} to {precision.Llvm}"
                    );
                    if (single)
                    {
                        string expanded = fresh();
                        line($"{expanded} = fpext float {value} to double");
                        value = expanded;
                    }
                }
            }
            // Floating point to integer.
            else if (source.Type.IsFloat)
            {
                string suffix = source.Type == CliType.Single ? "f32" : "f64";
                // Checked: truncate toward zero and raise OverflowException (kind 9) unless minimum <= value <
                // maximum. The comparisons are unordered, so NaN fails as well.
                if (overflowChecked)
                {
                    string rounded = fresh();
                    line($"{rounded} = call {source.Type.Llvm} @llvm.trunc.{suffix}({source.Type.Llvm} {value})");
                    // The inclusive lower and exclusive upper limit of the target type.
                    double minimum = target.Unsigned ? 0 : -Math.Pow(2, target.Width - 1),
                        maximum = Math.Pow(2, target.Width - (target.Unsigned ? 0 : 1));
                    string low = fresh(),
                        high = fresh(),
                        bad = fresh();
                    line($"{low} = fcmp ult {source.Type.Llvm} {rounded}, {FloatConstant(source.Type, minimum)}");
                    line($"{high} = fcmp uge {source.Type.Llvm} {rounded}, {FloatConstant(source.Type, maximum)}");
                    line($"{bad} = or i1 {low}, {high}");
                    Check(bad, 9);
                }
                // .NET 10 saturates to Int32/UInt32/Int64/UInt64. Narrow unchecked
                // conversions first saturate to Int32, then retain the low bits.
                // The stack width of the result is 32 or 64. The unsigned intrinsic is used only for unsigned
                // targets of at least 32 bits. Narrower targets are cut to size after the conversion, further below.
                int width = target.Type.Bits;
                bool useUnsigned = target.Width >= 32 && target.Unsigned;
                value = fresh();
                line(
                    $"{value} = call i{width} @llvm.fpto{(useUnsigned ? "u" : "s")}i.sat.i{width}.{suffix}({source.Type.Llvm} {source.Value})"
                );
            }
            else
            {
                // Integer to integer. A checked conversion widens the source to 64 bits (zero-extended for ".un") and
                // compares it with the limits of the target; a value outside them raises OverflowException (kind 9).
                if (overflowChecked)
                {
                    string wide = Extend(value, source.Type, 64, sourceUnsigned);
                    // The largest value of the target type.
                    ulong max = target.Unsigned
                        ? target.Width == 64
                            ? ulong.MaxValue
                            : (1UL << target.Width) - 1
                        : (1UL << (target.Width - 1)) - 1;
                    // i1 values that are true when the value is above the maximum or below the minimum. A test that is
                    // not needed stays the constant "false".
                    string high = "false",
                        low = "false";
                    // The upper limit is not tested for an unsigned 64-bit target. The comparison is unsigned when
                    // the source or the target is unsigned.
                    if (!target.Unsigned || target.Width < 64)
                    {
                        high = fresh();
                        line(
                            $"{high} = icmp {(sourceUnsigned || target.Unsigned ? "ugt" : "sgt")} i64 {wide}, {max.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
                        );
                    }
                    // An unsigned source cannot be below the minimum.
                    if (!sourceUnsigned)
                    {
                        string min =
                            target.Unsigned ? "0"
                            : target.Width == 64
                                ? long.MinValue.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            : (-(1L << (target.Width - 1))).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        low = fresh();
                        line($"{low} = icmp slt i64 {wide}, {min}");
                    }
                    string bad = fresh();
                    line($"{bad} = or i1 {low}, {high}");
                    Check(bad, 9);
                }
                // Bring the value to the stack width of the target: zero-extend for conv.u8, conv.u and unsigned
                // sources, sign-extend otherwise.
                value = Extend(
                    value,
                    source.Type,
                    target.Type.Bits,
                    opcodeName is "conv.u8" or "conv.u" || sourceUnsigned
                );
            }
            // A target narrower than 32 bits keeps only its low bits, which are then sign- or zero-extended to the
            // 32-bit stack value.
            if (!target.Type.IsFloat && target.Width < 32)
            {
                string narrow = fresh(),
                    expanded = fresh();
                line($"{narrow} = trunc i32 {value} to i{target.Width}");
                line($"{expanded} = {(target.Unsigned ? "zext" : "sext")} i{target.Width} {narrow} to i32");
                value = expanded;
            }
            push(target.Type, value);
            return;
        }
        // Unary instructions.
        if (opcodeName is "neg" or "not" or "ckfinite")
        {
            var operand = pop();
            string result = fresh();
            // ckfinite: raise ArithmeticException (kind 10) when the value is NaN (unordered with itself) or one of
            // the infinities; otherwise the value passes through unchanged.
            if (opcodeName == "ckfinite")
            {
                string nan = fresh(),
                    infinite = fresh();
                line($"{nan} = fcmp uno {operand.Type.Llvm} {operand.Value}, {operand.Value}");
                line(
                    $"{infinite} = fcmp oeq {operand.Type.Llvm} {operand.Value}, {FloatConstant(operand.Type, double.PositiveInfinity)}"
                );
                string negative = fresh(),
                    both = fresh();
                line(
                    $"{negative} = fcmp oeq {operand.Type.Llvm} {operand.Value}, {FloatConstant(operand.Type, double.NegativeInfinity)}"
                );
                line($"{both} = or i1 {infinite}, {negative}");
                line($"{result} = or i1 {nan}, {both}");
                Check(result, 10);
                result = operand.Value;
            }
            else
                // neg is fneg for floating point and 0 - x for integers; not is x xor -1.
                line(
                    operand.Type.IsFloat ? $"{result} = fneg {operand.Type.Llvm} {operand.Value}"
                    : opcodeName == "neg" ? $"{result} = sub {operand.Type.Llvm} 0, {operand.Value}"
                    : $"{result} = xor {operand.Type.Llvm} {operand.Value}, -1"
                );
            push(operand.Type, result);
            return;
        }
        // Everything below is a binary instruction. The right operand is on top of the stack.
        var right = pop();
        var left = pop();
        // The LLVM type of the operands and the name of the result value.
        string operandType = left.Type.Llvm,
            valueResult = fresh();
        // Comparisons (ceq, cgt, cgt.un, clt, clt.un) produce an i1, which is widened to the Int32 0 or 1 that IL
        // puts on the stack.
        if (opcodeName.StartsWith('c'))
        {
            string predicate = opcodeName switch
            {
                "ceq" => "eq",
                "cgt" => "sgt",
                "cgt.un" => "ugt",
                "clt" => "slt",
                _ => "ult",
            };
            line(
                $"{valueResult} = {(left.Type.IsFloat ? "fcmp " + FloatPredicate(predicate) : "icmp " + predicate)} {operandType} {left.Value}, {right.Value}"
            );
            string expanded = fresh();
            line($"{expanded} = zext i1 {valueResult} to i32");
            push(CliType.Int32, expanded);
            return;
        }
        // Checked add, sub and mul use the llvm.*.with.overflow intrinsics, which return the result together with an
        // overflow bit. A set bit raises OverflowException (kind 9).
        if (opcodeName.Contains(".ovf"))
        {
            string pair = fresh(),
                overflow = fresh();
            // The name of the intrinsic's operation, for example "sadd" or "umul".
            string operation = (opcodeName.EndsWith(".un") ? "u" : "s") + opcodeName.Split('.')[0];
            line(
                $"{pair} = call {{ {operandType}, i1 }} @llvm.{operation}.with.overflow.i{left.Type.Bits}({operandType} {left.Value}, {operandType} {right.Value})"
            );
            line($"{valueResult} = extractvalue {{ {operandType}, i1 }} {pair}, 0");
            line($"{overflow} = extractvalue {{ {operandType}, i1 }} {pair}, 1");
            Check(overflow, 9);
        }
        // Division and remainder.
        else if (opcodeName.StartsWith("div") || opcodeName.StartsWith("rem"))
        {
            // Integer operands: a zero divisor raises DivideByZeroException (kind 11). For the signed forms the
            // minimum value divided by -1 raises OverflowException (kind 9).
            if (!left.Type.IsFloat)
            {
                string zero = fresh();
                line($"{zero} = icmp eq {operandType} {right.Value}, 0");
                Check(zero, 11);
                if (!opcodeName.EndsWith(".un"))
                {
                    string minimum =
                        left.Type.Bits == 64
                            ? long.MinValue.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            : int.MinValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    string min = fresh(),
                        minus = fresh(),
                        bad = fresh();
                    line($"{min} = icmp eq {operandType} {left.Value}, {minimum}");
                    line($"{minus} = icmp eq {operandType} {right.Value}, -1");
                    line($"{bad} = and i1 {min}, {minus}");
                    Check(bad, 9);
                }
            }
            // fdiv or frem for floating point, udiv or urem for the ".un" forms, sdiv or srem otherwise.
            line(
                $"{valueResult} = {(left.Type.IsFloat ? "f" : opcodeName.EndsWith(".un") ? "u" : "s")}{(opcodeName.StartsWith("div") ? "div" : "rem")} {operandType} {left.Value}, {right.Value}"
            );
        }
        else
        {
            // The remaining instructions: add, sub, mul, and, or, xor and the shifts.
            string rightValue = right.Value;
            // IL supplies the shift count as Int32. The count is masked to the operand width minus one, and widened
            // to i64 when the operand has 64 bits.
            if (opcodeName is "shl" or "shr" or "shr.un")
            {
                string mask = fresh();
                line($"{mask} = and i32 {rightValue}, {left.Type.Bits - 1}");
                rightValue = left.Type.Bits == 64 ? Extend(mask, CliType.Int32, 64, true) : mask;
            }
            // Floating-point operands use the opcode with an "f" prefix (fadd, fsub, fmul).
            string opcode = opcodeName switch
            {
                "shr" => "ashr",
                "shr.un" => "lshr",
                _ => left.Type.IsFloat ? "f" + opcodeName : opcodeName,
            };
            line($"{valueResult} = {opcode} {operandType} {left.Value}, {rightValue}");
        }
        push(left.Type, valueResult);
    }
}
