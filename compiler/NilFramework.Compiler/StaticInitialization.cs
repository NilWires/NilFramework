using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

internal sealed class StaticLayout(CliType type)
{
    public CliType Type { get; } = type;
    public string Symbol => "ha_static_" + Type.Symbol;
    public List<(FieldDefinitionHandle Handle, CliType Type)> Fields { get; } = [];
    public MethodModel? Constructor { get; set; }
}
public sealed partial class AotCompiler
{
    private readonly Dictionary<CliType,StaticLayout> statics = [];
    private StaticLayout StaticLayout(CliType type)
    {
        if (statics.TryGetValue(type,out var known)) return known;
        var layout = new StaticLayout(type); statics.Add(type,layout);
        var td = metadata.GetTypeDefinition(type.Definition);
        foreach (var fh in td.GetFields())
        {
            var fd = metadata.GetFieldDefinition(fh);
            if ((fd.Attributes & FieldAttributes.Static) != 0 && (fd.Attributes & FieldAttributes.Literal) == 0 && fd.GetRelativeVirtualAddress() == 0)
                layout.Fields.Add((fh,fd.DecodeSignature(signatures,TypeContext(type))));
        }
        foreach (var field in layout.Fields.Where(f => f.Type.Kind == TypeKind.ValueType)) {
            if (IsByRefLike(field.Type)) throw new CompilationException("Static fields cannot contain ref-like values");
            Layout(field.Type);
        }
        foreach (var mh in td.GetMethods())
            if (metadata.GetString(metadata.GetMethodDefinition(mh).Name) == ".cctor") layout.Constructor = Discover(mh,context:TypeContext(type));
        return layout;
    }
    private void DiscoverInitializer(CliType type)
    {
        if (!objects) return;
        if (metadata.GetTypeDefinition(type.Definition).GetMethods().Any(h => metadata.GetString(metadata.GetMethodDefinition(h).Name) == ".cctor")) StaticLayout(type);
    }
    internal (StaticLayout Layout,CliType Type,int Index) StaticField(Instruction ins)
    {
        if (!objects) throw new CompilationException("Static fields require managed profile");
        var (fh,owner) = ResolveField(ins); var fd = metadata.GetFieldDefinition(fh);
        if ((fd.Attributes & FieldAttributes.Static) == 0) throw new CompilationException("Expected static field");
        var layout = StaticLayout(owner);
        int i = layout.Fields.FindIndex(f => f.Handle == fh);
        if (i < 0) throw new CompilationException("Unsupported literal/RVA static field access");
        RememberArrayTypes(layout.Fields[i].Type);
        return (layout,layout.Fields[i].Type,4+i);
    }
    private void EmitStatics(StringBuilder output)
    {
        output.AppendLine("declare ptr @ha_static_get(ptr, ptr)\ndeclare i32 @ha_static_state(ptr, ptr)\ndeclare void @ha_static_complete(ptr, ptr)");
        foreach (var layout in statics.Values)
        {
            string type = "%" + layout.Symbol;
            output.AppendLine($"{type} = type {{ ptr, ptr, ptr, i32{(layout.Fields.Count == 0 ? "" : ", " + string.Join(", ",layout.Fields.Select(f => f.Type.Llvm)))} }}");
            var paths = new List<int[]> { new[] {1}, new[] {2} };
            for (int i=0;i<layout.Fields.Count;i++) {
                var field=layout.Fields[i];
                if (field.Type.IsReference) paths.Add([i+4]);
                else if (field.Type.Kind == TypeKind.ValueType) foreach (var path in ReferencePaths(Layout(field.Type))) paths.Add(new[] {i+4}.Concat(path).ToArray());
            }
            output.AppendLine($"@{layout.Symbol}_refs = private constant [{paths.Count} x i32] [{string.Join(", ",paths.Select(path => $"i32 ptrtoint (ptr getelementptr ({type}, ptr null, i32 0, {string.Join(", ",path.Select(i => "i32 " + i))}) to i32)"))}]");
            output.AppendLine($"@{layout.Symbol}_info = {DescriptorLinkage} constant %ha_type_info {{ i32 5, i32 ptrtoint (ptr getelementptr ({type}, ptr null, i32 1) to i32), i32 {paths.Count}, ptr @{layout.Symbol}_refs, i32 0, i32 0, ptr null }}");
            output.AppendLine($"define ptr @{layout.Symbol}_init(ptr %ctx) {{\nentry:\n  %boundary = alloca %ha_eh_boundary\n  %storage = call ptr @ha_static_get(ptr %ctx, ptr @{layout.Symbol}_info)\n  %valid = icmp ne ptr %storage, null\n  br i1 %valid, label %check, label %error\ncheck:\n  %state = call i32 @ha_static_state(ptr %ctx, ptr %storage)\n  switch i32 %state, label %done [ i32 0, label %initialize i32 3, label %error ]\ninitialize:");
            if (layout.Constructor is { } ctor) output.AppendLine($"  call void @ha_eh_boundary_enter(ptr %ctx, ptr %boundary)\n  call void @{ctor.Symbol}(ptr %ctx)\n  call void @ha_eh_boundary_leave(ptr %ctx, ptr %boundary)");
            output.AppendLine("  call void @ha_static_complete(ptr %ctx, ptr %storage)\n  %pending = call ptr @ha_exception_pending(ptr %ctx)\n  %ok = icmp eq ptr %pending, null\n  br i1 %ok, label %done, label %error\ndone:\n  ret ptr %storage\nerror:\n  ret ptr null\n}");
        }
    }
}
