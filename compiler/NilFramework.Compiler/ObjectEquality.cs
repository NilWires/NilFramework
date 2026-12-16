// Object.Equals, Object.GetHashCode and Object.ReferenceEquals.
//
// System.Object is a built-in type without method bodies in the compiled assembly, and the firmware has no
// vtables, so the virtual Equals and GetHashCode are implemented by generated LLVM functions:
//   ha_reference_equals(ctx, x, y)       pointer identity
//   ha_identity_hash(ctx, x)             hash derived from the object address
//   ha_object_equals_static(ctx, x, y)   Object.Equals(a, b): identity and null checks, then the instance form
//   ha_object_equals_instance(ctx, x, y) x.Equals(y): dispatch on the runtime type of x
//   ha_object_hash(ctx, x)               x.GetHashCode(): dispatch on the runtime type of x
//   ha_value_equals_<struct>(ctx, x, y)  ValueType.Equals for one struct type, taking the structs by value
//   ha_value_hash_<struct>(ctx, x)       ValueType.GetHashCode for one struct type
//   ha_string_hash_code(ctx, s)          string hash
// All return i32 (a boolean as 0 or 1, or the hash).
//
// The two dispatch functions test the runtime type of x against every concrete type and then call the type's own
// override of Equals/GetHashCode if it has one, or apply the default for its category: delegates and strings
// have dedicated helpers, boxed values compare by value, everything else by reference identity.
//
// ObjectEqualityIntrinsic binds call sites to these functions, DiscoverObjectEquality finds the overrides while
// methods are being discovered, and EmitObjectEquality writes the functions.
using System.Reflection;
using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Set when the program uses Object equality or hashing; enables the discovery and the emission in this file.
    /// </summary>
    private bool needsObjectEquality;

    /// <summary>
    /// For each type and operation (false = Equals, true = GetHashCode) the type's own override, or null when
    /// the type has none and the default applies. Boxed values are keyed by their value type.
    /// </summary>
    private readonly Dictionary<(CliType, bool), MethodModel?> equalityOverrides = [];

    /// <summary>
    /// Recognizes a reference to System.Object.Equals (static or instance), GetHashCode or ReferenceEquals and
    /// binds it to the matching generated function.
    /// </summary>
    /// <param name="member">The member reference named by the call instruction.</param>
    /// <param name="direct">
    /// True for a `call` instruction, false for `callvirt`. A non-virtual call of an instance method is how
    /// `base.Equals(...)` and `base.GetHashCode()` are compiled; it is bound to Object's own implementation
    /// instead of the dispatch over overrides.
    /// </param>
    /// <returns>The intrinsic, or null when the reference is not one of these methods and signatures.</returns>
    private RuntimeIntrinsic? ObjectEqualityIntrinsic(MemberReference member, bool direct)
    {
        if (!IsSystemObject(member.Parent))
            return null;
        string name = metadata.GetString(member.Name);
        if (name is not ("Equals" or "GetHashCode" or "ReferenceEquals"))
            return null;
        var signature = member.DecodeMethodSignature(signatures, null);
        var parameters = signature.ParameterTypes;
        bool instance = signature.Header.IsInstance;
        // Select the generated function by name and exact signature:
        //   static bool ReferenceEquals(object, object), static bool Equals(object, object),
        //   bool Equals(object), int GetHashCode().
        string? symbol = name switch
        {
            "ReferenceEquals"
                when !instance
                    && parameters.SequenceEqual(new[] { CliType.Object, CliType.Object })
                    && signature.ReturnType == CliType.Boolean => "ha_reference_equals",
            "Equals"
                when !instance
                    && parameters.SequenceEqual(new[] { CliType.Object, CliType.Object })
                    && signature.ReturnType == CliType.Boolean => "ha_object_equals_static",
            "Equals"
                when instance
                    && parameters.SequenceEqual(new[] { CliType.Object })
                    && signature.ReturnType == CliType.Boolean => "ha_object_equals_instance",
            "GetHashCode" when instance && parameters.Length == 0 && signature.ReturnType == CliType.Int32 =>
                "ha_object_hash",
            _ => null,
        };
        if (symbol == null)
            return null;
        // A non-virtual call of the instance methods gets Object's own behaviour: reference equality and the
        // identity hash.
        if (direct && instance)
            symbol = name == "Equals" ? "ha_reference_equals" : "ha_identity_hash";
        needsObjectEquality = true;
        // For the instance methods the receiver is prepended to the argument list as an Object.
        return new(
            symbol,
            instance ? new[] { CliType.Object }.Concat(parameters).ToArray() : parameters.ToArray(),
            signature.ReturnType,
            Receiver: instance,
            Special: "object_equality"
        );
    }

    /// <summary>
    /// Looks up the Equals and GetHashCode overrides of every type that the generated equality functions can
    /// meet, and records them in <see cref="equalityOverrides"/>. Called from each round of DiscoverDispatch,
    /// because resolving an override discovers a method and can enlarge the set of types; types already
    /// examined are skipped.
    /// </summary>
    private void DiscoverObjectEquality()
    {
        if (!needsObjectEquality)
            return;
        // The types examined: every concrete runtime type (a box counts as its value type) and every struct
        // with a layout, whether boxed or not.
        // Include nested values: ValueType.Equals compares fields semantically,
        // including overrides on nested structs, never padding bytes.
        foreach (
            var type in ReferenceCandidates()
                .Select(candidate => candidate.Kind == TypeKind.Boxed ? candidate.Element! : candidate)
                .Concat(layouts.Values.Where(layout => layout.ValueType).Select(layout => layout.Type))
                .Distinct()
                .ToArray()
        )
        // hash: false looks for Equals, true for GetHashCode.
        foreach (bool hash in new[] { false, true })
        {
            if (equalityOverrides.ContainsKey((type, hash)))
                continue;
            // The entry is first created as null, which marks the type as examined, and then overwritten with
            // the result of the resolution.
            equalityOverrides.Add((type, hash), null);
            equalityOverrides[(type, hash)] = ResolveEqualityOverride(type, hash, () =>
                LegacyEqualityOverride(type, hash)
            );
            // A struct's Equals(object) override takes its argument as an object. The generated
            // ha_value_equals_<struct> receives the other struct by value and has to box it for that call, so
            // the box type must exist.
            if (equalityOverrides[(type, hash)] != null && !hash && type.Kind == TypeKind.ValueType)
                RememberBox(type);
        }
    }

    /// <summary>
    /// Legacy search for the override of Equals(object) or GetHashCode() that applies to
    /// <paramref name="type"/>: the nearest one declared by the type or one of its base classes.
    /// </summary>
    /// <param name="hash">True for GetHashCode, false for Equals.</param>
    /// <returns>The discovered override, or null when no class in the hierarchy declares one.</returns>
    private MethodModel? LegacyEqualityOverride(CliType type, bool hash)
    {
        for (var current = type; current != null && !current.Definition.IsNil; current = Parent(current))
        {
            var candidates = metadata
                .GetTypeDefinition(current.Definition)
                .GetMethods()
                .Where(methodHandle =>
                {
                    // An override is an instance method with the right name that is virtual and reuses a slot:
                    // of the three flags Static, Virtual and NewSlot exactly Virtual is set. A "new virtual"
                    // method of the same name starts its own slot and is not an override.
                    var method = metadata.GetMethodDefinition(methodHandle);
                    if (
                        metadata.GetString(method.Name) != (hash ? "GetHashCode" : "Equals")
                        || (
                            method.Attributes
                            & (MethodAttributes.Static | MethodAttributes.Virtual | MethodAttributes.NewSlot)
                        ) != MethodAttributes.Virtual
                    )
                        return false;
                    // The signature must be exactly int GetHashCode() or bool Equals(object); this excludes
                    // typed overloads such as Equals(T).
                    var signature = method.DecodeSignature(signatures, TypeContext(current));
                    return signature.ReturnType == (hash ? CliType.Int32 : CliType.Boolean)
                        && signature.ParameterTypes.SequenceEqual(hash ? [] : new[] { CliType.Object });
                })
                .ToArray();
            // None at this level: continue with the base class.
            if (candidates.Length == 0)
                continue;
            if (candidates.Length != 1)
                throw new CompilationException("Ambiguous Object equality override");
            var result = Discover(candidates[0], context: TypeContext(current));
            return result;
        }
        return null;
    }

    /// <summary>
    /// Emits the generated equality and hash functions listed at the top of this file. In all of them %x is the
    /// receiver (or left operand) and %y the other operand; hash functions have no %y.
    /// </summary>
    private void EmitObjectEquality(StringBuilder output)
    {
        if (!needsObjectEquality)
            return;
        // One counter for all temporaries ("%eq<n>") and label suffixes, shared by every function emitted here
        // so that names never collide.
        int serial = 0;
        // True while the body of a ha_value_* function is emitted. Those functions register a GC root frame
        // (%eqframe), and every return from them must pop it first.
        bool valueRoots = false;
        // Returns a new temporary name.
        string Fresh() => "%eq" + serial++;
        // Appends one indented instruction line.
        void Line(string text) => output.AppendLine("  " + text);
        // Emits "<fresh> = <text>" and returns the name of the result.
        string Op(string text)
        {
            string value = Fresh();
            Line(value + " = " + text);
            return value;
        }
        // Emits "ret i32 <value>", preceded by the root frame pop inside a ha_value_* function.
        void Return(string value)
        {
            if (valueRoots)
                Line("call i32 @ha_roots_pop(ptr %ctx, ptr %eqframe)");
            Line("ret i32 " + value);
        }
        // Emits a check for a pending managed exception after a call that can raise one: continues at a new
        // block named `label` when there is none, otherwise jumps to the function's `fault` block.
        string Pending(string label)
        {
            string exception = Op("call ptr @ha_exception_pending(ptr %ctx)");
            string ok = Op($"icmp eq ptr {exception}, null");
            Line($"br i1 {ok}, label %{label}, label %fault");
            output.AppendLine(label + ":");
            return ok;
        }
        // Emits the default equality (hash == false) or hash (hash == true) of one value of `type`, as used
        // for a boxed value and for each field of a struct. x and y are operands of type.Llvm; y is unused
        // for a hash. Returns the i32 result operand.
        string Scalar(CliType type, string x, string y, bool hash)
        {
            // 8-bit and 16-bit integers are stored in i32 slots whose upper bits are not significant.
            if (type.IsInteger)
            {
                x = NormalizeStorageValue(type, x, Fresh, Line);
                if (!hash)
                    y = NormalizeStorageValue(type, y, Fresh, Line);
            }
            // A reference field: Object.Equals(x, y) or x.GetHashCode(), both of which accept null.
            if (type.IsReference)
                return Op(
                    $"call i32 @{(hash ? "ha_object_hash" : "ha_object_equals_static")}(ptr %ctx, ptr {x}"
                        + (hash ? ")" : $", ptr {y})")
                );
            // A nested struct: its own generated value function.
            if (type.Kind == TypeKind.ValueType)
                return Op(
                    $"call i32 @ha_value_{(hash ? "hash" : "equals")}_{type.Symbol}(ptr %ctx, {type.Llvm} {x}"
                        + (hash ? ")" : $", {type.Llvm} {y})")
                );
            // Equality of two numbers. For floating point, two NaN values also count as equal ("fcmp uno v, v"
            // is true exactly when v is NaN), as Double.Equals and Single.Equals define it.
            if (!hash)
            {
                string same = Op($"{(type.IsFloat ? "fcmp oeq" : "icmp eq")} {type.Llvm} {x}, {y}");
                if (type.IsFloat)
                {
                    string xIsNan = Op($"fcmp uno {type.Llvm} {x}, {x}"),
                        yIsNan = Op($"fcmp uno {type.Llvm} {y}, {y}");
                    string nan = Op($"and i1 {xIsNan}, {yIsNan}");
                    same = Op($"or i1 {same}, {nan}");
                }
                return Op($"zext i1 {same} to i32");
            }
            // Hash of a number: its bits. Values that compare equal must hash equal, so for floating point
            // +0.0 and -0.0 both hash as 0 and every NaN hashes as the one quiet NaN pattern (0x7FC00000 for
            // float, 0x7FF8000000000000 for double, written in decimal below).
            string bits = x;
            if (type.IsFloat)
            {
                bits = Op($"bitcast {type.Llvm} {x} to i{type.Bits}");
                string zero = Op($"fcmp oeq {type.Llvm} {x}, 0.000000e+00"),
                    nan = Op($"fcmp uno {type.Llvm} {x}, {x}");
                bits = Op($"select i1 {zero}, i{type.Bits} 0, i{type.Bits} {bits}");
                bits = Op(
                    $"select i1 {nan}, i{type.Bits} {(type.Bits == 32 ? "2143289344" : "9221120237041090560")}, i{type.Bits} {bits}"
                );
            }
            // A 32-bit value is its own hash; a 64-bit value is folded by XOR of its two halves.
            if (type.Bits == 32)
                return bits;
            string top = Op($"lshr i64 {bits}, 32"),
                folded = Op($"xor i64 {bits}, {top}");
            return Op($"trunc i64 {folded} to i32");
        }
        // Emits a call of a type's own Equals or GetHashCode override. `receiver` must already have the form
        // the method expects (a reference for a class, a managed pointer pair for a struct). `other` is the
        // object argument of Equals and is ignored for GetHashCode, which has the receiver as its only argument.
        string Override(MethodModel method, CliType type, string receiver, string other)
        {
            return Op(
                $"call i32 @{method.Symbol}(ptr %ctx, {method.Arguments[0].Llvm} {receiver}"
                    + (method.Arguments.Length == 1 ? ")" : $", ptr {other})")
            );
        }
        // ha_reference_equals: 1 when both pointers are the same.
        output.AppendLine("define i32 @ha_reference_equals(ptr %ctx, ptr %x, ptr %y) {\nentry:");
        Return(Op("zext i1 " + Op("icmp eq ptr %x, %y") + " to i32"));
        output.AppendLine("}");
        // ha_identity_hash: Object's default GetHashCode.
        output.AppendLine("define i32 @ha_identity_hash(ptr %ctx, ptr %x) {\nentry:");
        Return(IdentityHash());
        output.AppendLine("}");
        // ha_object_equals_static, the static Object.Equals(x, y): the same reference (including two nulls)
        // is equal; exactly one null is unequal; otherwise the answer is x.Equals(y).
        output.AppendLine("define i32 @ha_object_equals_static(ptr %ctx, ptr %x, ptr %y) {\nentry:");
        string sameRef = Op("icmp eq ptr %x, %y");
        Line($"br i1 {sameRef}, label %same, label %different");
        output.AppendLine("same:");
        Return("1");
        output.AppendLine("different:");
        string nullX = Op("icmp eq ptr %x, null"),
            nullY = Op("icmp eq ptr %y, null"),
            either = Op($"or i1 {nullX}, {nullY}");
        Line($"br i1 {either}, label %nil, label %compare");
        output.AppendLine("nil:");
        Return("0");
        output.AppendLine("compare:");
        Return(Op("call i32 @ha_object_equals_instance(ptr %ctx, ptr %x, ptr %y)"));
        output.AppendLine("}");

        // The two dispatch functions, ha_object_equals_instance (hash == false) and ha_object_hash
        // (hash == true). They share one structure: a chain of exact type tests on %x, each followed by the
        // behaviour for that type.
        foreach (bool hash in new[] { false, true })
        {
            output.AppendLine(
                $"define i32 @{(hash ? "ha_object_hash" : "ha_object_equals_instance")}(ptr %ctx, ptr %x{(hash ? "" : ", ptr %y")}) {{\nentry:"
            );
            // The hash of a null reference is 0. This function is also called for struct fields that hold
            // null, so null is a regular input here.
            if (hash)
            {
                string nil = Op("icmp eq ptr %x, null");
                Line($"br i1 {nil}, label %nil, label %nonnull");
                output.AppendLine("nil:");
                Return("0");
                output.AppendLine("nonnull:");
            }
            // Every concrete type with behaviour other than reference identity can only be among these:
            // classes, boxed values and arrays, plus strings and all delegate types.
            var candidates = ReferenceCandidates()
                .Append(CliType.String)
                .Concat(signatures.DelegateInstances)
                .Append(CliType.Action)
                .Append(CliType.PinCallback)
                .Distinct()
                .ToArray();
            foreach (var actual in candidates)
            {
                // Test whether %x is exactly of type `actual`; block `hit` handles the type, `next` continues
                // with the following candidate.
                string next = "next" + serial++,
                    hit = "hit" + serial++;
                string match = Op($"call i32 @ha_object_type_equals(ptr %x, ptr {TypeInfo(actual)})"),
                    test = Op($"icmp ne i32 {match}, 0");
                Line($"br i1 {test}, label %{hit}, label %{next}");
                output.AppendLine(hit + ":");
                // The type whose override table entry applies; for a box, the value type inside it.
                CliType type = actual.Kind == TypeKind.Boxed ? actual.Element! : actual;
                // Delegates: equality and hash are computed by the generated delegate helpers
                // (ManagedDelegates.cs).
                if (actual.Kind == TypeKind.Delegate)
                {
                    Return(
                        Op(
                            hash
                                ? "call i32 @ha_delegate_hash(ptr %ctx,ptr %x)"
                                : "call i32 @ha_delegate_object_equals(ptr %ctx,ptr %x,ptr %y)"
                        )
                    );
                }
                // The type overrides the method: call the override. A struct's method takes a managed pointer
                // as receiver, so a boxed receiver is converted to a pointer to the value inside the box.
                else if (equalityOverrides.GetValueOrDefault((type, hash)) is { } custom)
                {
                    string receiver =
                        actual.Kind == TypeKind.Boxed
                            ? EmitBoxedReceiver(output, actual, "%x", "equality" + serial++)
                            : "%x";
                    Return(Override(custom, type, receiver, "%y"));
                }
                // Strings compare by content. For equality the other operand must itself be a string,
                // otherwise the result is 0; then ha_string_equals decides.
                else if (actual == CliType.String)
                {
                    if (!hash)
                    {
                        string compatible = Op(
                                $"call i32 @ha_object_type_equals(ptr %y,ptr {TypeInfo(CliType.String)})"
                            ),
                            ok = Op($"icmp ne i32 {compatible},0");
                        string yes = "string_value" + serial++,
                            no = "string_other" + serial++;
                        Line($"br i1 {ok},label %{yes},label %{no}");
                        output.AppendLine(no + ":");
                        Return("0");
                        output.AppendLine(yes + ":");
                    }
                    Return(
                        Op(
                            hash
                                ? "call i32 @ha_string_hash_code(ptr %ctx, ptr %x)"
                                : "call i32 @ha_string_equals(ptr %ctx, ptr %x, ptr %y)"
                        )
                    );
                }
                // A boxed value without an override: the default ValueType behaviour. For equality the other
                // operand must be a box of exactly the same type, otherwise the result is 0. The values are
                // then loaded from the payload field (element 1) of the boxes and compared or hashed by Scalar.
                else if (actual.Kind == TypeKind.Boxed)
                {
                    if (!hash)
                    {
                        string compatible = Op($"call i32 @ha_object_type_equals(ptr %y, ptr {TypeInfo(actual)})"),
                            ok = Op($"icmp ne i32 {compatible}, 0");
                        string values = "values" + serial++,
                            no = "no" + serial++;
                        Line($"br i1 {ok}, label %{values}, label %{no}");
                        output.AppendLine(no + ":");
                        Return("0");
                        output.AppendLine(values + ":");
                    }
                    string xAddress = Op($"getelementptr %{BoxSymbol(type)}, ptr %x, i32 0, i32 1"),
                        x = Op($"load {type.Llvm}, ptr {xAddress}, align 4"),
                        y = "";
                    if (!hash)
                    {
                        string yAddress = Op($"getelementptr %{BoxSymbol(type)}, ptr %y, i32 0, i32 1");
                        y = Op($"load {type.Llvm}, ptr {yAddress}, align 4");
                    }
                    Return(Scalar(type, x, y, hash));
                }
                // A class or array without an override: Object's default, reference identity.
                else
                    Return(hash ? IdentityHash() : Op("call i32 @ha_reference_equals(ptr %ctx, ptr %x, ptr %y)"));
                output.AppendLine(next + ":");
            }
            // No candidate matched (for example a plain Object or a built-in exception): reference identity.
            Return(hash ? IdentityHash() : Op("call i32 @ha_reference_equals(ptr %ctx, ptr %x, ptr %y)"));
            output.AppendLine("}");
        }
        // Emits the identity hash of %x: its address as an integer, truncated to 32 bits on a 64-bit target.
        string IdentityHash()
        {
            string value = Op($"ptrtoint ptr %x to i{pointerBits}");
            return pointerBits == 32 ? value : Op($"trunc i64 {value} to i32");
        }
        // Per struct type: ha_value_equals_<symbol>(ctx, x, y) and ha_value_hash_<symbol>(ctx, x), which take
        // the structs by value.
        foreach (var layout in layouts.Values.Where(structLayout => structLayout.ValueType))
        foreach (bool hash in new[] { false, true })
        {
            var type = layout.Type;
            output.AppendLine(
                $"define i32 @ha_value_{(hash ? "hash" : "equals")}_{type.Symbol}(ptr %ctx, {type.Llvm} %x{(hash ? "" : $", {type.Llvm} %y")}) {{\nentry:"
            );
            // The function can call managed code and allocate, so a garbage collection can happen while the
            // by-value arguments hold object references. Register a root frame without reference slots
            // (%eqframe); the arguments are attached to it below. If the frame cannot be registered, return 0
            // without popping (valueRoots is still false here).
            Line("%eqframe = alloca %ha_root_frame, align 8");
            Line("store %ha_root_frame zeroinitializer, ptr %eqframe, align 8");
            string registered = Op($"call i32 @ha_roots_push(ptr %ctx, ptr %eqframe, ptr null, {SizeType} 0)"),
                valid = Op($"icmp eq i32 {registered}, 0");
            Line($"br i1 {valid}, label %rooted, label %unregistered");
            output.AppendLine("unregistered:");
            Return("0");
            output.AppendLine("rooted:");
            valueRoots = true;
            // Copy each argument to a stack slot (%eq_x, %eq_y) and register the slot with the frame as a
            // value root (%eqroot_x, %eqroot_y), passing the struct's type descriptor, which tells the
            // collector where the references inside the struct are.
            foreach (string argument in hash ? new[] { "x" } : new[] { "x", "y" })
            {
                Line($"%eq_{argument} = alloca {type.Llvm}, align 8");
                Line($"store {type.Llvm} %{argument}, ptr %eq_{argument}, align 8");
                Line($"%eqroot_{argument} = alloca %ha_value_root, align 8");
                Line($"store %ha_value_root zeroinitializer, ptr %eqroot_{argument}, align 8");
                string status = Op(
                        $"call i32 @ha_value_root_push(ptr %ctx, ptr %eqroot_{argument}, ptr %eqframe, ptr %eq_{argument}, ptr {TypeInfo(type)})"
                    ),
                    ok = Op($"icmp eq i32 {status}, 0");
                Line($"br i1 {ok}, label %rooted_{argument}, label %fault");
                output.AppendLine("rooted_" + argument + ":");
            }
            // Case 1: the struct overrides GetHashCode. Store %x in a fresh stack slot and call the override
            // with a managed pointer to it: the pair { address, owner } with a null owner, since the slot is
            // not inside a heap object.
            if (hash && equalityOverrides.GetValueOrDefault((type, hash)) is { } custom)
            {
                string address = Op($"alloca {type.Llvm}, align 8");
                Line($"store {type.Llvm} %x, ptr {address}, align 8");
                string pair = Op($"insertvalue {{ ptr, ptr }} zeroinitializer, ptr {address}, 0");
                Return(Override(custom, type, pair, ""));
            }
            // Case 2: the struct overrides Equals(object). The receiver is a managed pointer to the rooted
            // copy %eq_x; the other struct %y has to be passed as an object, so it is boxed first.
            else if (!hash && equalityOverrides.GetValueOrDefault((type, hash)) != null)
            {
                var equals = equalityOverrides[(type, false)]!;
                // Nullable<T>: box through the nullable helper, which yields null for an empty value and a
                // box of T otherwise, and can raise on allocation failure.
                if (NullableElement(type) != null)
                {
                    string nullableBox = Op($"call ptr @ha_nullable_box_{type.Symbol}(ptr %ctx, {type.Llvm} %y)");
                    Pending("nullable_ready" + serial++);
                    string nullablePair = Op("insertvalue { ptr, ptr } zeroinitializer, ptr %eq_x, 0");
                    Return(Override(equals, type, nullablePair, nullableBox));
                }
                // Any other struct: allocate its box and store %y in the payload field. A failed allocation
                // raises exception kind 5 (OutOfMemoryException, HA_EX_OOM in the runtime).
                else
                {
                    string box = Op($"call ptr @ha_alloc(ptr %ctx, ptr @{BoxSymbol(type)}_info)");
                    string missing = Op($"icmp eq ptr {box}, null"),
                        allocated = "allocated" + serial++,
                        oom = "oom" + serial++;
                    Line($"br i1 {missing}, label %{oom}, label %{allocated}");
                    output.AppendLine(oom + ":");
                    Line("call void @ha_exception_raise(ptr %ctx, i32 5)");
                    Line("br label %fault");
                    output.AppendLine(allocated + ":");
                    Pending("box_ready" + serial++);
                    string address = Op($"getelementptr %{BoxSymbol(type)}, ptr {box}, i32 0, i32 1");
                    Line($"store {type.Llvm} %y, ptr {address}, align 4");
                    string pair = Op("insertvalue { ptr, ptr } zeroinitializer, ptr %eq_x, 0");
                    Return(Override(equals, type, pair, box));
                }
            }
            // Case 3: no override, the default ValueType behaviour computed field by field. Equality: every
            // field must be equal, and the first unequal field jumps to `unequal`. Hash: start at 17 and fold
            // each field in as result = result * 31 + fieldHash.
            else
            {
                // The operand holding the answer so far (the constant 1 for equality).
                string result = hash ? "17" : "1";
                foreach (var field in layout.Fields)
                {
                    string x = Op($"extractvalue {type.Llvm} %x, {field.Index}"),
                        y = hash ? "" : Op($"extractvalue {type.Llvm} %y, {field.Index}");
                    // The equality or hash of this field. A field can run an override that throws, so check
                    // for a pending exception before going on.
                    string part = Scalar(field.Type, x, y, hash);
                    Pending("field" + serial++);
                    if (hash)
                    {
                        string mixed = Op($"mul i32 {result}, 31");
                        result = Op($"add i32 {mixed}, {part}");
                    }
                    else
                    {
                        string ok = Op($"icmp ne i32 {part}, 0"),
                            next = "field" + serial++;
                        Line($"br i1 {ok}, label %{next}, label %unequal");
                        output.AppendLine(next + ":");
                    }
                }
                Return(result);
                if (!hash)
                {
                    output.AppendLine("unequal:");
                    Return("0");
                }
            }
            // fault: reached with an exception pending; pop the root frame and return 0. The caller sees the
            // pending exception.
            output.AppendLine("fault:");
            Return("0");
            valueRoots = false;
            output.AppendLine("}");
        }
        EmitStringHash(output);
    }

    /// <summary>
    /// Emits ha_string_hash_code(ctx, s), the hash of a string's characters: starting from 5381, each UTF-16
    /// code unit is folded in as hash = (hash * 33) XOR unit. The hash of the empty string is 5381.
    /// </summary>
    private static void EmitStringHash(StringBuilder output)
    {
        output.AppendLine(
            """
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
"""
        );
    }
}
