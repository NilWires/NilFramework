using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    internal static bool NumericInstruction(string n) => Binary(n) || n.StartsWith("conv.") ||
        n is "neg" or "not" or "div" or "div.un" or "rem" or "rem.un" or "ckfinite" || n.Contains(".ovf");
    private static string FloatPredicate(string integerPredicate) => integerPredicate switch {
        "eq"=>"oeq", "ne"=>"une", "sgt"=>"ogt", "sge"=>"oge", "slt"=>"olt", "sle"=>"ole",
        "ugt"=>"ugt", "uge"=>"uge", "ult"=>"ult", "ule"=>"ule", _=>throw new CompilationException("Invalid floating comparison")
    };
    internal (CliType Type,int Width,bool Unsigned) Conversion(string name)
    {
        string code=name.Replace("conv.","").Replace("ovf.","").Replace(".un","");
        return code switch {
            "i1"=>(CliType.Int32,8,false), "u1"=>(CliType.Int32,8,true),
            "i2"=>(CliType.Int32,16,false), "u2"=>(CliType.Int32,16,true),
            "i4"=>(CliType.Int32,32,false), "u4"=>(CliType.Int32,32,true),
            "i"=>(CliType.Native(pointerBits),pointerBits,false), "u"=>(CliType.Native(pointerBits),pointerBits,true),
            "i8"=>(CliType.Int64,64,false), "u8"=>(CliType.Int64,64,true),
            "r4"=>(CliType.Single,32,false), "r8" or "r"=>(CliType.Double,64,false),
            _=>throw new CompilationException($"Unsupported numeric conversion {name}")
        };
    }
    private static string FloatConstant(CliType type,double value) => "0x"+
        unchecked((ulong)BitConverter.DoubleToInt64Bits(type==CliType.Single ? (double)(float)value : value)).ToString("X16");

    private void EmitNumericDeclarations(StringBuilder output)
    {
        foreach(string name in new[] {"round","truncate","floor","ceiling"}) output.AppendLine($"declare double @ha_math_{name}(ptr, double)");
        foreach(string name in new[] {"exp","log","sqrt"}) output.AppendLine($"declare double @ha_math_{name}(ptr, double)");
        output.AppendLine("declare double @ha_math_pow(ptr, double, double)");
        foreach(var fp in new[] {CliType.Single,CliType.Double}) {
            string suffix=fp==CliType.Single ? "f32" : "f64";
            output.AppendLine($"declare {fp.Llvm} @llvm.trunc.{suffix}({fp.Llvm})");
            foreach(int width in new[] {32,64}) foreach(string sign in new[] {"s","u"})
                output.AppendLine($"declare i{width} @llvm.fpto{sign}i.sat.i{width}.{suffix}({fp.Llvm})");
        }
    }

    private void EmitNumeric(Instruction ins,Func<(CliType Type,string Value)> pop,Action<CliType,string> push,
        Action<string> line,Func<string> fresh,Action<string> label,Func<int,string> failure)
    {
        string n=ins.Op.Name!;
        void Check(string bad,int kind) {
            string next="numeric_ok_"+fresh()[1..]; line($"br i1 {bad}, label %{failure(kind)}, label %{next}"); label(next);
        }
        string Extend(string value,CliType from,int bits,bool unsigned) {
            if(from.Bits==bits) return value;
            string result=fresh(); line($"{result} = {(from.Bits>bits ? "trunc" : unsigned ? "zext" : "sext")} {from.Llvm} {value} to i{bits}"); return result;
        }
        if(n.StartsWith("conv.")) {
            var source=pop(); var target=Conversion(n); string value=source.Value;
            bool check=n.Contains(".ovf"), unsigned=n.EndsWith(".un");
            if(target.Type.IsFloat) {
                if(source.Type.IsFloat) {
                    if(source.Type!=target.Type) { value=fresh(); line($"{value} = {(source.Type==CliType.Single ? "fpext" : "fptrunc")} {source.Type.Llvm} {source.Value} to {target.Type.Llvm}"); }
                } else {
                    // conv.r.un followed immediately by conv.r4 is one unsigned
                    // -> Single conversion in modern C#. Avoid a Double rounding
                    // step for UInt64 halfway+1 values, including at LLVM O0.
                    bool single=n=="conv.r.un" && activeMethod!.Instructions.Any(i => i.Offset==ins.Next && i.Op==System.Reflection.Emit.OpCodes.Conv_R4);
                    var precision=single ? CliType.Single : target.Type;
                    value=fresh(); line($"{value} = {(unsigned ? "uitofp" : "sitofp")} {source.Type.Llvm} {source.Value} to {precision.Llvm}");
                    if(single) { string expanded=fresh(); line($"{expanded} = fpext float {value} to double"); value=expanded; }
                }
            } else if(source.Type.IsFloat) {
                string suffix=source.Type==CliType.Single ? "f32" : "f64";
                if(check) {
                    string rounded=fresh(); line($"{rounded} = call {source.Type.Llvm} @llvm.trunc.{suffix}({source.Type.Llvm} {value})");
                    double minimum=target.Unsigned ? 0 : -Math.Pow(2,target.Width-1), maximum=Math.Pow(2,target.Width-(target.Unsigned ? 0 : 1));
                    string low=fresh(),high=fresh(),bad=fresh();
                    line($"{low} = fcmp ult {source.Type.Llvm} {rounded}, {FloatConstant(source.Type,minimum)}");
                    line($"{high} = fcmp uge {source.Type.Llvm} {rounded}, {FloatConstant(source.Type,maximum)}");
                    line($"{bad} = or i1 {low}, {high}"); Check(bad,9);
                }
                // .NET 10 saturates to Int32/UInt32/Int64/UInt64. Narrow unchecked
                // conversions first saturate to Int32, then retain the low bits.
                int width=target.Type.Bits; bool useUnsigned=target.Width>=32 && target.Unsigned;
                value=fresh(); line($"{value} = call i{width} @llvm.fpto{(useUnsigned ? "u" : "s")}i.sat.i{width}.{suffix}({source.Type.Llvm} {source.Value})");
            } else {
                if(check) {
                    string wide=Extend(value,source.Type,64,unsigned);
                    ulong max=target.Unsigned ? target.Width==64 ? ulong.MaxValue : (1UL<<target.Width)-1 : (1UL<<(target.Width-1))-1;
                    string high="false", low="false";
                    if(!target.Unsigned || target.Width<64) {
                        high=fresh(); line($"{high} = icmp {(unsigned || target.Unsigned ? "ugt" : "sgt")} i64 {wide}, {max.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                    }
                    if(!unsigned) {
                        string min=target.Unsigned ? "0" : target.Width==64 ? long.MinValue.ToString(System.Globalization.CultureInfo.InvariantCulture) : (-(1L<<(target.Width-1))).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        low=fresh(); line($"{low} = icmp slt i64 {wide}, {min}");
                    }
                    string bad=fresh(); line($"{bad} = or i1 {low}, {high}"); Check(bad,9);
                }
                value=Extend(value,source.Type,target.Type.Bits,n is "conv.u8" or "conv.u" || unsigned);
            }
            if(!target.Type.IsFloat && target.Width<32) {
                string narrow=fresh(),expanded=fresh(); line($"{narrow} = trunc i32 {value} to i{target.Width}");
                line($"{expanded} = {(target.Unsigned ? "zext" : "sext")} i{target.Width} {narrow} to i32"); value=expanded;
            }
            push(target.Type,value); return;
        }
        if(n is "neg" or "not" or "ckfinite") {
            var operand=pop(); string result=fresh();
            if(n=="ckfinite") {
                string nan=fresh(),infinite=fresh();
                line($"{nan} = fcmp uno {operand.Type.Llvm} {operand.Value}, {operand.Value}");
                line($"{infinite} = fcmp oeq {operand.Type.Llvm} {operand.Value}, {FloatConstant(operand.Type,double.PositiveInfinity)}");
                string negative=fresh(),both=fresh(); line($"{negative} = fcmp oeq {operand.Type.Llvm} {operand.Value}, {FloatConstant(operand.Type,double.NegativeInfinity)}");
                line($"{both} = or i1 {infinite}, {negative}"); line($"{result} = or i1 {nan}, {both}"); Check(result,10); result=operand.Value;
            } else line(operand.Type.IsFloat ? $"{result} = fneg {operand.Type.Llvm} {operand.Value}" : n=="neg" ? $"{result} = sub {operand.Type.Llvm} 0, {operand.Value}" : $"{result} = xor {operand.Type.Llvm} {operand.Value}, -1");
            push(operand.Type,result); return;
        }
        var right=pop(); var left=pop(); string type=left.Type.Llvm, valueResult=fresh();
        if(n.StartsWith('c')) {
            string predicate=n switch {"ceq"=>"eq","cgt"=>"sgt","cgt.un"=>"ugt","clt"=>"slt",_=>"ult"};
            line($"{valueResult} = {(left.Type.IsFloat ? "fcmp "+FloatPredicate(predicate) : "icmp "+predicate)} {type} {left.Value}, {right.Value}");
            string expanded=fresh(); line($"{expanded} = zext i1 {valueResult} to i32"); push(CliType.Int32,expanded); return;
        }
        if(n.Contains(".ovf")) {
            string pair=fresh(),overflow=fresh(); string op=(n.EndsWith(".un") ? "u" : "s")+n.Split('.')[0];
            line($"{pair} = call {{ {type}, i1 }} @llvm.{op}.with.overflow.i{left.Type.Bits}({type} {left.Value}, {type} {right.Value})");
            line($"{valueResult} = extractvalue {{ {type}, i1 }} {pair}, 0"); line($"{overflow} = extractvalue {{ {type}, i1 }} {pair}, 1"); Check(overflow,9);
        } else if(n.StartsWith("div") || n.StartsWith("rem")) {
            if(!left.Type.IsFloat) {
                string zero=fresh(); line($"{zero} = icmp eq {type} {right.Value}, 0"); Check(zero,11);
                if(!n.EndsWith(".un")) {
                    string minimum=left.Type.Bits==64 ? long.MinValue.ToString(System.Globalization.CultureInfo.InvariantCulture) : int.MinValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    string min=fresh(),minus=fresh(),bad=fresh(); line($"{min} = icmp eq {type} {left.Value}, {minimum}"); line($"{minus} = icmp eq {type} {right.Value}, -1"); line($"{bad} = and i1 {min}, {minus}"); Check(bad,9);
                }
            }
            line($"{valueResult} = {(left.Type.IsFloat ? "f" : n.EndsWith(".un") ? "u" : "s")}{(n.StartsWith("div") ? "div" : "rem")} {type} {left.Value}, {right.Value}");
        } else {
            string rhs=right.Value;
            if(n is "shl" or "shr" or "shr.un") {
                string mask=fresh(); line($"{mask} = and i32 {rhs}, {left.Type.Bits-1}"); rhs=left.Type.Bits==64 ? Extend(mask,CliType.Int32,64,true) : mask;
            }
            string op=n switch {"shr"=>"ashr","shr.un"=>"lshr",_=>left.Type.IsFloat ? "f"+n : n};
            line($"{valueResult} = {op} {type} {left.Value}, {rhs}");
        }
        push(left.Type,valueResult);
    }
}
