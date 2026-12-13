using System.Reflection.Emit;
using System.Reflection.Metadata;

namespace NilFramework.Compiler;

internal sealed record Handler(int Id, ExceptionRegion Region, CliType? CatchType)
{
    public int TryStart => Region.TryOffset;
    public int TryEnd => TryStart + Region.TryLength;
    public int Start => Region.HandlerOffset;
    public int End => Start + Region.HandlerLength;
    public bool Finally => Region.Kind is ExceptionRegionKind.Finally or ExceptionRegionKind.Fault;
    public bool Filter => Region.Kind == ExceptionRegionKind.Filter;
    public bool InFilter(int offset) => Filter && Region.FilterOffset <= offset && offset < Start;
    public bool Contains(int offset) => (Start <= offset && offset < End) || InFilter(offset);
}
internal sealed record HandlerGroup(int Start, int End, Handler[] Handlers);

internal sealed class ExceptionModel
{
    public Handler[] Handlers { get; }
    public HandlerGroup[] Groups { get; }
    public ExceptionModel(AotCompiler compiler, MethodModel method)
    {
        var boundaries = method.Instructions.Select(i => i.Offset).Append(method.Instructions.LastOrDefault()?.Next ?? 0).ToHashSet();
        Handlers = method.Regions.Select((r, id) =>
        {
            if (r.Kind == ExceptionRegionKind.Filter && (!boundaries.Contains(r.FilterOffset) || r.FilterOffset >= r.HandlerOffset)) throw new CompilationException("Invalid filter boundary");
            if (r.TryLength <= 0 || r.HandlerLength <= 0 || !boundaries.Contains(r.TryOffset) || !boundaries.Contains(r.TryOffset + r.TryLength) || !boundaries.Contains(r.HandlerOffset) || !boundaries.Contains(r.HandlerOffset + r.HandlerLength)) throw new CompilationException("Invalid exception region boundaries");
            if (r.TryOffset < r.HandlerOffset + r.HandlerLength && r.HandlerOffset < r.TryOffset + r.TryLength) throw new CompilationException("Try overlaps its handler");
            return new Handler(id, r, r.Kind == ExceptionRegionKind.Catch ? compiler.CatchType(r.CatchType) : r.Kind == ExceptionRegionKind.Filter ? CliType.Exception : null);
        }).ToArray();
        Groups = Handlers.GroupBy(h => (h.TryStart,h.TryEnd)).Select(g => new HandlerGroup(g.Key.TryStart,g.Key.TryEnd,g.ToArray())).OrderBy(g => g.End - g.Start).ToArray();
        foreach (var group in Groups)
            if (group.Handlers.Any(h => h.Finally) && group.Handlers.Length != 1) throw new CompilationException("Catch and finally clauses must use nested try groups");
        foreach (var a in Groups)
            foreach (var b in Groups)
                if (a.Start < b.Start && b.Start < a.End && a.End < b.End) throw new CompilationException("Partially overlapping try regions");
    }
    public Handler[] Scopes(int offset) => Handlers.Where(h => h.Contains(offset)).ToArray();
    public Handler? FilterAt(int offset) => Handlers.FirstOrDefault(h => h.InFilter(offset));
    public Handler? CatchAt(int offset) => Handlers.Where(h => h.CatchType != null && !h.InFilter(offset) && h.Contains(offset)).OrderBy(h => h.End - h.Start).FirstOrDefault();
    public Handler? FinallyAt(int offset) => Handlers.Where(h => h.Finally && h.Contains(offset)).OrderBy(h => h.End - h.Start).FirstOrDefault();
    public HandlerGroup[] Active(int offset) => Groups.Where(g => g.Start <= offset && offset < g.End).ToArray();
    public void ValidateControl(Instruction ins, int? target = null, bool leave = false)
    {
        if (ins.Op == OpCodes.Ret && (Active(ins.Offset).Length != 0 || Scopes(ins.Offset).Length != 0)) throw new CompilationException("ret cannot bypass exception handlers");
        if (ins.Op == OpCodes.Rethrow && CatchAt(ins.Offset) == null) throw new CompilationException("rethrow outside catch");
        if (ins.Op == OpCodes.Endfilter && FilterAt(ins.Offset) == null) throw new CompilationException("endfilter outside filter");
        if (ins.Op == OpCodes.Endfinally && FinallyAt(ins.Offset) == null) throw new CompilationException("endfinally outside finally");
        if (target is not { } destination) return;
        var from = Scopes(ins.Offset).Select(h => h.Id).ToHashSet();
        var to = Scopes(destination).Select(h => h.Id).ToHashSet();
        if (to.Except(from).Any()) throw new CompilationException("Branch enters exception handler");
        if (!leave && !from.SetEquals(to)) throw new CompilationException("Branch bypasses exception handler cleanup");
        if (!leave && Active(ins.Offset).Any(g => !(g.Start <= destination && destination < g.End))) throw new CompilationException("Branch exits try without leave");
        if (Active(destination).Any(g => !(g.Start <= ins.Offset && ins.Offset < g.End) && destination != g.Start)) throw new CompilationException("Branch enters middle of try");
        if (leave && from.Except(to).Any(id => Handlers[id].Finally)) throw new CompilationException("leave exits finally handler");
    }
    public void ValidateFallthrough(Instruction ins, int destination)
    {
        var from = Scopes(ins.Offset).Select(h => h.Id).ToHashSet();
        var to = Scopes(destination).Select(h => h.Id).ToHashSet();
        if (!from.SetEquals(to)) throw new CompilationException("Fallthrough crosses handler boundary");
        if (Active(ins.Offset).Any(g => !(g.Start <= destination && destination < g.End))) throw new CompilationException("Fallthrough exits try without leave");
    }
}
