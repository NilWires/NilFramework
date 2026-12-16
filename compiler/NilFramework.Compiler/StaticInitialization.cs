// Static fields and static constructors.
//
// The static fields of a type are not LLVM globals. They live in one block per type that the runtime allocates
// from the managed heap on first use and keeps on a list in the context (HaStatic in nilframework_runtime.h).
// The block starts with a header (type pointer, link to the next block, stored initialization error, state) and
// continues with the fields. For every type with static storage the compiler emits a function
// "ha_static_<type>_init(ctx)" that returns the address of the block and runs the type's static constructor
// (.cctor) the first time it is called. The emitter obtains the block address from that function when a method
// accesses a static field (LlvmEmitter.cs) and addresses the field as member 4 + n of the block.
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

/// <summary>The static storage of one type: its fields and its static constructor.</summary>
internal sealed class StaticLayout(CliType type)
{
    /// <summary>The type that declares the static fields.</summary>
    public CliType Type { get; } = type;

    /// <summary>
    /// The base name of the generated symbols: the LLVM block type "%" + Symbol, the descriptor Symbol + "_info"
    /// and the accessor function Symbol + "_init".
    /// </summary>
    public string Symbol => "ha_static_" + Type.Symbol;

    /// <summary>The static fields that get storage, in declaration order, with their types.</summary>
    public List<(FieldDefinitionHandle Handle, CliType Type)> Fields { get; } = [];

    /// <summary>The static constructor of the type, or null when it has none.</summary>
    public MethodModel? Constructor { get; set; }
}

public sealed partial class AotCompiler
{
    /// <summary>The static layouts created so far, by declaring type.</summary>
    private readonly Dictionary<CliType, StaticLayout> statics = [];

    /// <summary>
    /// Returns the static layout of a type, building it on first request: collects the fields that need
    /// storage and discovers the static constructor so that it is compiled.
    /// </summary>
    private StaticLayout StaticLayout(CliType type)
    {
        if (statics.TryGetValue(type, out var known))
            return known;
        var layout = new StaticLayout(type);
        statics.Add(type, layout);
        var typeDefinition = metadata.GetTypeDefinition(type.Definition);
        foreach (var fieldHandle in typeDefinition.GetFields())
        {
            var fieldDefinition = metadata.GetFieldDefinition(fieldHandle);
            // A field gets storage when it is static, is not a compile-time constant (literal) and has no
            // RVA. An RVA field is initial data embedded in the assembly image.
            if (
                (fieldDefinition.Attributes & FieldAttributes.Static) != 0
                && (fieldDefinition.Attributes & FieldAttributes.Literal) == 0
                && fieldDefinition.GetRelativeVirtualAddress() == 0
            )
                layout.Fields.Add((fieldHandle, fieldDefinition.DecodeSignature(signatures, TypeContext(type))));
        }
        // A struct-typed field is stored inline in the block, so the layout of the struct is requested. A
        // ref struct is refused.
        foreach (var field in layout.Fields.Where(staticField => staticField.Type.Kind == TypeKind.ValueType))
        {
            if (IsByRefLike(field.Type))
                throw new CompilationException("Static fields cannot contain ref-like values");
            Layout(field.Type);
        }
        // The static constructor is the method named ".cctor".
        foreach (var methodHandle in typeDefinition.GetMethods())
            if (metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == ".cctor")
                layout.Constructor = Discover(methodHandle, context: TypeContext(type));
        return layout;
    }

    /// <summary>
    /// Creates the static layout of a type when the type has a static constructor. Called for the declaring
    /// type of every method that is discovered; has an effect only in the managed profile.
    /// </summary>
    private void DiscoverInitializer(CliType type)
    {
        if (!objects)
            return;
        if (
            metadata
                .GetTypeDefinition(type.Definition)
                .GetMethods()
                .Any(methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == ".cctor")
        )
            StaticLayout(type);
    }

    /// <summary>
    /// Resolves the field operand of a static field instruction (ldsfld, ldsflda, stsfld).
    /// </summary>
    /// <returns>
    /// The static layout of the declaring type, the type of the field, and the index of the field among the
    /// members of the LLVM block type: 4 plus its position in <see cref="StaticLayout.Fields"/>, because members
    /// 0 to 3 are the block header.
    /// </returns>
    internal (StaticLayout Layout, CliType Type, int Index) StaticField(Instruction instruction)
    {
        if (!objects)
            throw new CompilationException("Static fields require managed profile");
        var (fieldHandle, owner) = ResolveField(instruction);
        var fieldDefinition = metadata.GetFieldDefinition(fieldHandle);
        if ((fieldDefinition.Attributes & FieldAttributes.Static) == 0)
            throw new CompilationException("Expected static field");
        var layout = StaticLayout(owner);
        // Literal and RVA fields are not in the layout.
        int position = layout.Fields.FindIndex(staticField => staticField.Handle == fieldHandle);
        if (position < 0)
            throw new CompilationException("Unsupported literal/RVA static field access");
        RememberArrayTypes(layout.Fields[position].Type);
        return (layout, layout.Fields[position].Type, 4 + position);
    }

    /// <summary>
    /// Emits, for every static layout, the block type, its garbage collection descriptor and the
    /// "_init" accessor function, preceded by the declarations of the runtime functions they use.
    /// </summary>
    private void EmitStatics(StringBuilder output)
    {
        output.AppendLine(
            "declare ptr @ha_static_get(ptr, ptr)\ndeclare i32 @ha_static_state(ptr, ptr)\ndeclare void @ha_static_complete(ptr, ptr)"
        );
        foreach (var layout in statics.Values)
        {
            string type = "%" + layout.Symbol;
            // The block type: the HaStatic header { type pointer, next block, initialization error, state }
            // followed by the static fields.
            output.AppendLine(
                $"{type} = type {{ ptr, ptr, ptr, i32{(layout.Fields.Count == 0 ? "" : ", " + string.Join(", ", layout.Fields.Select(staticField => staticField.Type.Llvm)))} }}"
            );
            // The member index paths of every object reference in the block, for the collector. Members
            // 1 and 2 of the header (next block, stored error) are references; then each reference-typed field
            // and each reference inside a struct-typed field.
            var paths = new List<int[]> { new[] { 1 }, new[] { 2 } };
            for (int i = 0; i < layout.Fields.Count; i++)
            {
                var field = layout.Fields[i];
                if (field.Type.IsReference)
                    paths.Add([i + 4]);
                else if (field.Type.Kind == TypeKind.ValueType)
                    foreach (var path in ReferencePaths(Layout(field.Type)))
                        paths.Add(new[] { i + 4 }.Concat(path).ToArray());
            }
            // The byte offsets of those references, computed by LLVM from the member paths.
            output.AppendLine(
                $"@{layout.Symbol}_refs = private constant [{paths.Count} x i32] [{string.Join(", ", paths.Select(path => $"i32 ptrtoint (ptr getelementptr ({type}, ptr null, i32 0, {string.Join(", ", path.Select(memberIndex => "i32 " + memberIndex))}) to i32)"))}]"
            );
            // The type descriptor of the block (HaType): ABI version 5, block size, reference count, reference
            // offsets, kind 0 (HA_TYPE_FIXED, a fixed-size object), no element size, no base type. The runtime
            // allocates the block with this descriptor and also uses its address to identify the block.
            output.AppendLine(
                $"@{layout.Symbol}_info = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 ptrtoint (ptr getelementptr ({type}, ptr null, i32 1) to i32), i32 {paths.Count}, ptr @{layout.Symbol}_refs, i32 0, i32 0, ptr null }}"
            );
            // The accessor "ptr @<symbol>_init(ptr %ctx)". It returns the block, or null with an exception
            // pending.
            //   - ha_static_get finds the block of this type or allocates it; null means allocation failed.
            //   - ha_static_state returns the initialization state and, when it is 0 (not started), marks the
            //     block as being initialized. 0 leads to "initialize". 3 (initialization failed earlier) leads
            //     to "error"; the runtime has made the stored error pending again. Any other state (running or
            //     complete) returns the block at once, so code running inside the static constructor can use
            //     the fields.
            output.AppendLine(
                $"define ptr @{layout.Symbol}_init(ptr %ctx) {{\nentry:\n  %boundary = alloca %ha_eh_boundary\n  %storage = call ptr @ha_static_get(ptr %ctx, ptr @{layout.Symbol}_info)\n  %valid = icmp ne ptr %storage, null\n  br i1 %valid, label %check, label %error\ncheck:\n  %state = call i32 @ha_static_state(ptr %ctx, ptr %storage)\n  switch i32 %state, label %done [ i32 0, label %initialize i32 3, label %error ]\ninitialize:"
            );
            // Run the static constructor inside an exception handling boundary, which keeps the handler search
            // of an exception thrown by the constructor from reaching the frames of the code that triggered
            // the initialization.
            if (layout.Constructor is { } staticConstructor)
                output.AppendLine(
                    $"  call void @ha_eh_boundary_enter(ptr %ctx, ptr %boundary)\n  call void @{staticConstructor.Symbol}(ptr %ctx)\n  call void @ha_eh_boundary_leave(ptr %ctx, ptr %boundary)"
                );
            // ha_static_complete records the outcome: without a pending exception the state becomes 2
            // (complete); with one, the runtime wraps it in a TypeInitializationException, stores it in the
            // block, sets state 3 and leaves it pending, and the accessor returns null.
            output.AppendLine(
                "  call void @ha_static_complete(ptr %ctx, ptr %storage)\n  %pending = call ptr @ha_exception_pending(ptr %ctx)\n  %ok = icmp eq ptr %pending, null\n  br i1 %ok, label %done, label %error\ndone:\n  ret ptr %storage\nerror:\n  ret ptr null\n}"
            );
        }
    }
}
