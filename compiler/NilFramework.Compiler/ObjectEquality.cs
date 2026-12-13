using System.Reflection;
using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private bool needsObjectEquality;
    private readonly Dictionary<(CliType, bool), MethodModel?> equalityOverrides = [];

    private RuntimeIntrinsic? ObjectEqualityIntrinsic(MemberReference member, bool direct)
    {
        if (!IsSystemObject(member.Parent)) return null;
        string name = metadata.GetString(member.Name);
        if (name is not ("Equals" or "GetHashCode" or "ReferenceEquals")) return null;
        var signature = member.DecodeMethodSignature(signatures, null);
        var parameters = signature.ParameterTypes;
        bool instance = signature.Header.IsInstance;
        string? symbol = name switch {
            "ReferenceEquals" when !instance && parameters.SequenceEqual(new[] { CliType.Object, CliType.Object }) && signature.ReturnType == CliType.Boolean => "ha_reference_equals",
            "Equals" when !instance && parameters.SequenceEqual(new[] { CliType.Object, CliType.Object }) && signature.ReturnType == CliType.Boolean => "ha_object_equals_static",
            "Equals" when instance && parameters.SequenceEqual(new[] { CliType.Object }) && signature.ReturnType == CliType.Boolean => "ha_object_equals_instance",
            "GetHashCode" when instance && parameters.Length == 0 && signature.ReturnType == CliType.Int32 => "ha_object_hash",
            _ => null
        };
        if (symbol == null) return null;
        if (direct && instance) symbol = name == "Equals" ? "ha_reference_equals" : "ha_identity_hash";
        needsObjectEquality = true;
        return new(symbol, instance ? new[] { CliType.Object }.Concat(parameters).ToArray() : parameters.ToArray(), signature.ReturnType, Receiver: instance, Special: "object_equality");
    }

    private void DiscoverObjectEquality()
    {
        if (!needsObjectEquality) return;
        // Include nested values: ValueType.Equals compares fields semantically,
        // including overrides on nested structs, never padding bytes.
        foreach (var type in ReferenceCandidates().Select(t => t.Kind == TypeKind.Boxed ? t.Element! : t)
            .Concat(layouts.Values.Where(l => l.ValueType).Select(l => l.Type)).Distinct().ToArray())
        foreach (bool hash in new[] { false, true }) {
            if (equalityOverrides.ContainsKey((type, hash))) continue;
            equalityOverrides.Add((type, hash), null);
            equalityOverrides[(type, hash)] = ResolveEqualityOverride(type, hash, () => LegacyEqualityOverride(type, hash));
            if (equalityOverrides[(type, hash)] != null && !hash && type.Kind == TypeKind.ValueType) RememberBox(type);
        }
    }

    private MethodModel? LegacyEqualityOverride(CliType type, bool hash)
    {
            for (var current = type; current != null && !current.Definition.IsNil; current = Parent(current)) {
                var candidates = metadata.GetTypeDefinition(current.Definition).GetMethods().Where(h => {
                    var method = metadata.GetMethodDefinition(h);
                    if (metadata.GetString(method.Name) != (hash ? "GetHashCode" : "Equals") ||
                        (method.Attributes & (MethodAttributes.Static | MethodAttributes.Virtual | MethodAttributes.NewSlot)) != MethodAttributes.Virtual) return false;
                    var signature = method.DecodeSignature(signatures, TypeContext(current));
                    return signature.ReturnType == (hash ? CliType.Int32 : CliType.Boolean) &&
                        signature.ParameterTypes.SequenceEqual(hash ? [] : new[] { CliType.Object });
                }).ToArray();
                if (candidates.Length == 0) continue;
                if (candidates.Length != 1) throw new CompilationException("Ambiguous Object equality override");
                var result = Discover(candidates[0], context: TypeContext(current));
                return result;
            }
        return null;
    }

    private void EmitObjectEquality(StringBuilder output)
    {
        if (!needsObjectEquality) return;
        int serial = 0;
        bool valueRoots = false;
        string Fresh() => "%eq" + serial++;
        void Line(string text) => output.AppendLine("  " + text);
        string Op(string text) { string value = Fresh(); Line(value + " = " + text); return value; }
        void Return(string value) { if (valueRoots) Line("call i32 @ha_roots_pop(ptr %ctx, ptr %eqframe)"); Line("ret i32 " + value); }
        string Pending(string label)
        {
            string exception = Op("call ptr @ha_exception_pending(ptr %ctx)");
            string ok = Op($"icmp eq ptr {exception}, null");
            Line($"br i1 {ok}, label %{label}, label %fault"); output.AppendLine(label + ":");
            return ok;
        }
        string Scalar(CliType type, string x, string y, bool hash)
        {
            if(type.IsInteger){x=NormalizeStorageValue(type,x,Fresh,Line);if(!hash)y=NormalizeStorageValue(type,y,Fresh,Line);}
            if (type.IsReference) return Op($"call i32 @{(hash ? "ha_object_hash" : "ha_object_equals_static")}(ptr %ctx, ptr {x}" + (hash ? ")" : $", ptr {y})"));
            if (type.Kind == TypeKind.ValueType) return Op($"call i32 @ha_value_{(hash ? "hash" : "equals")}_{type.Symbol}(ptr %ctx, {type.Llvm} {x}" + (hash ? ")" : $", {type.Llvm} {y})"));
            if (!hash) {
                string same = Op($"{(type.IsFloat ? "fcmp oeq" : "icmp eq")} {type.Llvm} {x}, {y}");
                if (type.IsFloat) {
                    string nx = Op($"fcmp uno {type.Llvm} {x}, {x}"), ny = Op($"fcmp uno {type.Llvm} {y}, {y}");
                    string nan = Op($"and i1 {nx}, {ny}"); same = Op($"or i1 {same}, {nan}");
                }
                return Op($"zext i1 {same} to i32");
            }
            string bits = x;
            if (type.IsFloat) {
                bits = Op($"bitcast {type.Llvm} {x} to i{type.Bits}");
                string zero = Op($"fcmp oeq {type.Llvm} {x}, 0.000000e+00"), nan = Op($"fcmp uno {type.Llvm} {x}, {x}");
                bits = Op($"select i1 {zero}, i{type.Bits} 0, i{type.Bits} {bits}");
                bits = Op($"select i1 {nan}, i{type.Bits} {(type.Bits == 32 ? "2143289344" : "9221120237041090560")}, i{type.Bits} {bits}");
            }
            if (type.Bits == 32) return bits;
            string top = Op($"lshr i64 {bits}, 32"), folded = Op($"xor i64 {bits}, {top}");
            return Op($"trunc i64 {folded} to i32");
        }
        string Override(MethodModel method, CliType type, string receiver, string other)
        {
            return Op($"call i32 @{method.Symbol}(ptr %ctx, {method.Arguments[0].Llvm} {receiver}" + (method.Arguments.Length == 1 ? ")" : $", ptr {other})"));
        }
        output.AppendLine("define i32 @ha_reference_equals(ptr %ctx, ptr %x, ptr %y) {\nentry:");
        Return(Op("zext i1 " + Op("icmp eq ptr %x, %y") + " to i32")); output.AppendLine("}");
        output.AppendLine("define i32 @ha_identity_hash(ptr %ctx, ptr %x) {\nentry:"); Return(IdentityHash()); output.AppendLine("}");
        output.AppendLine("define i32 @ha_object_equals_static(ptr %ctx, ptr %x, ptr %y) {\nentry:");
        string sameRef = Op("icmp eq ptr %x, %y"); Line($"br i1 {sameRef}, label %same, label %different");
        output.AppendLine("same:"); Return("1"); output.AppendLine("different:");
        string nullX = Op("icmp eq ptr %x, null"), nullY = Op("icmp eq ptr %y, null"), either = Op($"or i1 {nullX}, {nullY}");
        Line($"br i1 {either}, label %nil, label %compare"); output.AppendLine("nil:"); Return("0");
        output.AppendLine("compare:"); Return(Op("call i32 @ha_object_equals_instance(ptr %ctx, ptr %x, ptr %y)")); output.AppendLine("}");

        foreach (bool hash in new[] { false, true }) {
            output.AppendLine($"define i32 @{(hash ? "ha_object_hash" : "ha_object_equals_instance")}(ptr %ctx, ptr %x{(hash ? "" : ", ptr %y")}) {{\nentry:");
            if (hash) {
                string nil = Op("icmp eq ptr %x, null"); Line($"br i1 {nil}, label %nil, label %nonnull");
                output.AppendLine("nil:"); Return("0"); output.AppendLine("nonnull:");
            }
            var candidates = ReferenceCandidates().Append(CliType.String).Concat(signatures.DelegateInstances).Append(CliType.Action).Append(CliType.PinCallback).Distinct().ToArray();
            foreach (var actual in candidates) {
                string next = "next" + serial++, hit = "hit" + serial++;
                string match = Op($"call i32 @ha_object_type_equals(ptr %x, ptr {TypeInfo(actual)})"), test = Op($"icmp ne i32 {match}, 0");
                Line($"br i1 {test}, label %{hit}, label %{next}"); output.AppendLine(hit + ":");
                CliType type = actual.Kind == TypeKind.Boxed ? actual.Element! : actual;
                if(actual.Kind==TypeKind.Delegate){
                    Return(Op(hash?"call i32 @ha_delegate_hash(ptr %ctx,ptr %x)":"call i32 @ha_delegate_object_equals(ptr %ctx,ptr %x,ptr %y)"));
                }
                else if (equalityOverrides.GetValueOrDefault((type, hash)) is { } custom) {
                    string receiver = actual.Kind == TypeKind.Boxed ? EmitBoxedReceiver(output, actual, "%x", "equality" + serial++) : "%x";
                    Return(Override(custom, type, receiver, "%y"));
                }
                else if (actual == CliType.String) {
                    if(!hash){
                        string compatible=Op($"call i32 @ha_object_type_equals(ptr %y,ptr {TypeInfo(CliType.String)})"),ok=Op($"icmp ne i32 {compatible},0");
                        string yes="string_value"+serial++,no="string_other"+serial++;
                        Line($"br i1 {ok},label %{yes},label %{no}");output.AppendLine(no+":");Return("0");output.AppendLine(yes+":");
                    }
                    Return(Op(hash ? "call i32 @ha_string_hash_code(ptr %ctx, ptr %x)" : "call i32 @ha_string_equals(ptr %ctx, ptr %x, ptr %y)"));
                }
                else if (actual.Kind == TypeKind.Boxed) {
                    if (!hash) {
                        string compatible = Op($"call i32 @ha_object_type_equals(ptr %y, ptr {TypeInfo(actual)})"), ok = Op($"icmp ne i32 {compatible}, 0");
                        string values = "values" + serial++, no = "no" + serial++;
                        Line($"br i1 {ok}, label %{values}, label %{no}"); output.AppendLine(no + ":"); Return("0"); output.AppendLine(values + ":");
                    }
                    string px = Op($"getelementptr %{BoxSymbol(type)}, ptr %x, i32 0, i32 1"), x = Op($"load {type.Llvm}, ptr {px}, align 4"), y = "";
                    if (!hash) { string py = Op($"getelementptr %{BoxSymbol(type)}, ptr %y, i32 0, i32 1"); y = Op($"load {type.Llvm}, ptr {py}, align 4"); }
                    Return(Scalar(type, x, y, hash));
                }
                else Return(hash ? IdentityHash() : Op("call i32 @ha_reference_equals(ptr %ctx, ptr %x, ptr %y)"));
                output.AppendLine(next + ":");
            }
            Return(hash ? IdentityHash() : Op("call i32 @ha_reference_equals(ptr %ctx, ptr %x, ptr %y)")); output.AppendLine("}");
        }
        string IdentityHash()
        {
            string value = Op($"ptrtoint ptr %x to i{pointerBits}");
            return pointerBits == 32 ? value : Op($"trunc i64 {value} to i32");
        }
        foreach (var layout in layouts.Values.Where(l => l.ValueType))
        foreach (bool hash in new[] { false, true }) {
            var type = layout.Type;
            output.AppendLine($"define i32 @ha_value_{(hash ? "hash" : "equals")}_{type.Symbol}(ptr %ctx, {type.Llvm} %x{(hash ? "" : $", {type.Llvm} %y")}) {{\nentry:");
            Line("%eqframe = alloca %ha_root_frame, align 8");
            Line("store %ha_root_frame zeroinitializer, ptr %eqframe, align 8");
            string registered = Op($"call i32 @ha_roots_push(ptr %ctx, ptr %eqframe, ptr null, {SizeType} 0)"), valid = Op($"icmp eq i32 {registered}, 0");
            Line($"br i1 {valid}, label %rooted, label %unregistered"); output.AppendLine("unregistered:"); Return("0"); output.AppendLine("rooted:");
            valueRoots = true;
            foreach (string argument in hash ? new[] { "x" } : new[] { "x", "y" }) {
                Line($"%eq_{argument} = alloca {type.Llvm}, align 8"); Line($"store {type.Llvm} %{argument}, ptr %eq_{argument}, align 8");
                Line($"%eqroot_{argument} = alloca %ha_value_root, align 8");
                Line($"store %ha_value_root zeroinitializer, ptr %eqroot_{argument}, align 8");
                string status = Op($"call i32 @ha_value_root_push(ptr %ctx, ptr %eqroot_{argument}, ptr %eqframe, ptr %eq_{argument}, ptr {TypeInfo(type)})"), ok = Op($"icmp eq i32 {status}, 0");
                Line($"br i1 {ok}, label %rooted_{argument}, label %fault"); output.AppendLine("rooted_" + argument + ":");
            }
            if (hash && equalityOverrides.GetValueOrDefault((type, hash)) is { } custom) {
                string address = Op($"alloca {type.Llvm}, align 8"); Line($"store {type.Llvm} %x, ptr {address}, align 8");
                string pair = Op($"insertvalue {{ ptr, ptr }} zeroinitializer, ptr {address}, 0");
                Return(Override(custom, type, pair, ""));
            }
            else if (!hash && equalityOverrides.GetValueOrDefault((type, hash)) != null) {
                var equals = equalityOverrides[(type, false)]!;
                if (NullableElement(type) != null) {
                    string nullableBox = Op($"call ptr @ha_nullable_box_{type.Symbol}(ptr %ctx, {type.Llvm} %y)");
                    Pending("nullable_ready" + serial++);
                    string nullablePair = Op("insertvalue { ptr, ptr } zeroinitializer, ptr %eq_x, 0");
                    Return(Override(equals,type,nullablePair,nullableBox));
                } else {
                string box = Op($"call ptr @ha_alloc(ptr %ctx, ptr @{BoxSymbol(type)}_info)");
                string missing = Op($"icmp eq ptr {box}, null"), allocated = "allocated" + serial++, oom = "oom" + serial++;
                Line($"br i1 {missing}, label %{oom}, label %{allocated}");
                output.AppendLine(oom + ":"); Line("call void @ha_exception_raise(ptr %ctx, i32 5)"); Line("br label %fault"); output.AppendLine(allocated + ":");
                Pending("box_ready" + serial++);
                string address = Op($"getelementptr %{BoxSymbol(type)}, ptr {box}, i32 0, i32 1"); Line($"store {type.Llvm} %y, ptr {address}, align 4");
                string pair = Op("insertvalue { ptr, ptr } zeroinitializer, ptr %eq_x, 0");
                Return(Override(equals, type, pair, box));
                }
            }
            else {
                string result = hash ? "17" : "1";
                foreach (var field in layout.Fields) {
                    string x = Op($"extractvalue {type.Llvm} %x, {field.Index}"), y = hash ? "" : Op($"extractvalue {type.Llvm} %y, {field.Index}");
                    string part = Scalar(field.Type, x, y, hash);
                    Pending("field" + serial++);
                    if (hash) { string mixed = Op($"mul i32 {result}, 31"); result = Op($"add i32 {mixed}, {part}"); }
                    else {
                        string ok = Op($"icmp ne i32 {part}, 0"), next = "field" + serial++;
                        Line($"br i1 {ok}, label %{next}, label %unequal"); output.AppendLine(next + ":");
                    }
                }
                Return(result);
                if (!hash) { output.AppendLine("unequal:"); Return("0"); }
            }
            output.AppendLine("fault:"); Return("0");
            valueRoots = false;
            output.AppendLine("}");
        }
        EmitStringHash(output);
    }

    private static void EmitStringHash(StringBuilder output)
    {
        output.AppendLine("""
define i32 @ha_string_hash_code(ptr %ctx, ptr %s) {
entry:
  %length = call i32 @ha_sequence_length(ptr %ctx, ptr %s)
  br label %loop
loop:
  %i = phi i32 [ 0, %entry ], [ %next, %body ]
  %hash = phi i32 [ 5381, %entry ], [ %mixed, %body ]
  %done = icmp eq i32 %i, %length
  br i1 %done, label %end, label %body
body:
  %ch = call i32 @ha_string_char(ptr %ctx, ptr %s, i32 %i)
  %shift = mul i32 %hash, 33
  %mixed = xor i32 %shift, %ch
  %next = add i32 %i, 1
  br label %loop
end:
  ret i32 %hash
}
""");
    }
}
