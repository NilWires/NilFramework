// The exception-handling structure of one method: its try blocks and handlers, queries by IL offset, and the
// rules that restrict control flow around them.
//
// IL metadata lists exception clauses as flat (try range, handler range, kind) records. ExceptionModel wraps
// each clause in a Handler, groups the clauses that protect the same try range into a HandlerGroup, checks that
// the regions are well formed, and answers "which handlers enclose this offset" for the IL verifier
// (IlVerifier.cs), the control-flow lowering (ExceptionLowering.cs), the handler search function
// (ExceptionSearch.cs) and the emitter. All offsets are IL byte offsets in the method body; ranges include their
// start and exclude their end.
using System.Reflection.Emit;
using System.Reflection.Metadata;

namespace NilFramework.Compiler;

/// <summary>One exception clause of a method.</summary>
/// <param name="Id">The index of the clause in the method's exception table; identifies the handler.</param>
/// <param name="Region">The clause as read from metadata.</param>
/// <param name="CatchType">
/// The type a catch clause catches; System.Exception for a filter clause; null for finally and fault.
/// </param>
internal sealed record Handler(int Id, ExceptionRegion Region, CliType? CatchType)
{
    /// <summary>The offset of the first instruction of the protected (try) block.</summary>
    public int TryStart => Region.TryOffset;

    /// <summary>The offset just past the protected block.</summary>
    public int TryEnd => TryStart + Region.TryLength;

    /// <summary>The offset of the first instruction of the handler body.</summary>
    public int Start => Region.HandlerOffset;

    /// <summary>The offset just past the handler body.</summary>
    public int End => Start + Region.HandlerLength;

    /// <summary>
    /// True for a finally clause and for a fault clause. Both run during unwinding and end with endfinally;
    /// the rest of the compiler treats them alike except where it tests the region kind directly.
    /// </summary>
    public bool Finally => Region.Kind is ExceptionRegionKind.Finally or ExceptionRegionKind.Fault;

    /// <summary>True for a filter clause (C# <c>catch ... when (condition)</c>).</summary>
    public bool Filter => Region.Kind == ExceptionRegionKind.Filter;

    /// <summary>
    /// Tells whether an offset lies in the filter expression block of a filter clause, which runs from
    /// FilterOffset up to the handler body.
    /// </summary>
    public bool InFilter(int offset) => Filter && Region.FilterOffset <= offset && offset < Start;

    /// <summary>Tells whether an offset lies in the handler body or in the filter expression block.</summary>
    public bool Contains(int offset) => (Start <= offset && offset < End) || InFilter(offset);
}

/// <summary>The clauses that protect one and the same try range.</summary>
/// <param name="Start">The offset of the first instruction of the try block.</param>
/// <param name="End">The offset just past the try block.</param>
/// <param name="Handlers">The clauses, in the order of the exception table.</param>
internal sealed record HandlerGroup(int Start, int End, Handler[] Handlers);

/// <summary>The validated exception regions of one method and the queries over them.</summary>
internal sealed class ExceptionModel
{
    /// <summary>Every clause of the method; a handler's Id is its index in this array.</summary>
    public Handler[] Handlers { get; }

    /// <summary>The try blocks of the method, shortest first, so that a nested block precedes its enclosers.</summary>
    public HandlerGroup[] Groups { get; }

    /// <summary>
    /// Builds the model from the exception table of <paramref name="method"/> and rejects tables that the
    /// lowering does not support. <paramref name="compiler"/> resolves the catch types.
    /// </summary>
    public ExceptionModel(AotCompiler compiler, MethodModel method)
    {
        // Every offset at which an instruction starts, plus the offset just past the last
        // instruction. Region limits must fall on these.
        var boundaries = method
            .Instructions.Select(instruction => instruction.Offset)
            .Append(method.Instructions.LastOrDefault()?.Next ?? 0)
            .ToHashSet();
        Handlers = method
            .Regions.Select(
                (region, id) =>
                {
                    // A filter block must start at an instruction and lie before its handler body.
                    if (
                        region.Kind == ExceptionRegionKind.Filter
                        && (!boundaries.Contains(region.FilterOffset) || region.FilterOffset >= region.HandlerOffset)
                    )
                        throw new CompilationException("Invalid filter boundary");
                    // The try block and the handler body must be non-empty and start and end at instructions.
                    if (
                        region.TryLength <= 0
                        || region.HandlerLength <= 0
                        || !boundaries.Contains(region.TryOffset)
                        || !boundaries.Contains(region.TryOffset + region.TryLength)
                        || !boundaries.Contains(region.HandlerOffset)
                        || !boundaries.Contains(region.HandlerOffset + region.HandlerLength)
                    )
                        throw new CompilationException("Invalid exception region boundaries");
                    // Interval intersection test between the try range and the handler range.
                    if (
                        region.TryOffset < region.HandlerOffset + region.HandlerLength
                        && region.HandlerOffset < region.TryOffset + region.TryLength
                    )
                        throw new CompilationException("Try overlaps its handler");
                    // A catch clause names its type; a filter clause can receive any exception, so it is typed
                    // as System.Exception; finally and fault receive none.
                    return new Handler(
                        id,
                        region,
                        region.Kind == ExceptionRegionKind.Catch ? compiler.CatchType(region.CatchType)
                            : region.Kind == ExceptionRegionKind.Filter ? CliType.Exception
                            : null
                    );
                }
            )
            .ToArray();
        // Clauses with identical try ranges form one group (the catch clauses of one try statement). Sorting
        // by length puts an inner try block before the blocks that enclose it, the order in which handlers
        // are searched and finally blocks are run.
        Groups = Handlers
            .GroupBy(handler => (handler.TryStart, handler.TryEnd))
            .Select(clauseGroup => new HandlerGroup(
                clauseGroup.Key.TryStart,
                clauseGroup.Key.TryEnd,
                clauseGroup.ToArray()
            ))
            .OrderBy(handlerGroup => handlerGroup.End - handlerGroup.Start)
            .ToArray();
        // A finally or fault clause must be the only clause of its try range. The lowering relies on this:
        // it treats a group either as a set of catch/filter candidates or as one finally.
        foreach (var group in Groups)
            if (group.Handlers.Any(handler => handler.Finally) && group.Handlers.Length != 1)
                throw new CompilationException("Catch and finally clauses must use nested try groups");
        // Two try blocks must be disjoint or nested: reject a block that starts inside another and ends
        // outside it.
        foreach (var first in Groups)
        foreach (var second in Groups)
            if (first.Start < second.Start && second.Start < first.End && first.End < second.End)
                throw new CompilationException("Partially overlapping try regions");
    }

    /// <summary>
    /// Returns the handlers whose body or filter block contains the offset: the handlers that are executing
    /// when the instruction at that offset runs.
    /// </summary>
    public Handler[] Scopes(int offset) => Handlers.Where(handler => handler.Contains(offset)).ToArray();

    /// <summary>Returns the filter clause whose filter expression block contains the offset, or null.</summary>
    public Handler? FilterAt(int offset) => Handlers.FirstOrDefault(handler => handler.InFilter(offset));

    /// <summary>
    /// Returns the innermost catch or filter handler whose body contains the offset, or null. This is the
    /// handler whose exception a <c>rethrow</c> at that offset throws again.
    /// </summary>
    public Handler? CatchAt(int offset) =>
        Handlers
            .Where(handler => handler.CatchType != null && !handler.InFilter(offset) && handler.Contains(offset))
            .OrderBy(handler => handler.End - handler.Start)
            .FirstOrDefault();

    /// <summary>
    /// Returns the innermost finally or fault handler whose body contains the offset, or null. This is the
    /// handler that an <c>endfinally</c> at that offset ends.
    /// </summary>
    public Handler? FinallyAt(int offset) =>
        Handlers
            .Where(handler => handler.Finally && handler.Contains(offset))
            .OrderBy(handler => handler.End - handler.Start)
            .FirstOrDefault();

    /// <summary>
    /// Returns the try blocks that contain the offset, innermost first: the blocks whose handlers protect the
    /// instruction at that offset.
    /// </summary>
    public HandlerGroup[] Active(int offset) =>
        Groups.Where(handlerGroup => handlerGroup.Start <= offset && offset < handlerGroup.End).ToArray();

    /// <summary>
    /// Checks one instruction against the control-flow rules of exception regions and throws a
    /// <see cref="CompilationException"/> on a violation.
    /// </summary>
    /// <param name="instruction">The instruction.</param>
    /// <param name="target">A branch target of the instruction; null to check only the instruction itself.</param>
    /// <param name="leave">True when the instruction is <c>leave</c> or <c>leave.s</c>.</param>
    public void ValidateControl(Instruction instruction, int? target = null, bool leave = false)
    {
        // Instructions that are legal only in a particular place: ret outside every try block and handler,
        // rethrow inside a catch handler, endfilter inside a filter block, endfinally inside a finally or fault.
        if (
            instruction.Op == OpCodes.Ret
            && (Active(instruction.Offset).Length != 0 || Scopes(instruction.Offset).Length != 0)
        )
            throw new CompilationException("ret cannot bypass exception handlers");
        if (instruction.Op == OpCodes.Rethrow && CatchAt(instruction.Offset) == null)
            throw new CompilationException("rethrow outside catch");
        if (instruction.Op == OpCodes.Endfilter && FilterAt(instruction.Offset) == null)
            throw new CompilationException("endfilter outside filter");
        if (instruction.Op == OpCodes.Endfinally && FinallyAt(instruction.Offset) == null)
            throw new CompilationException("endfinally outside finally");
        if (target is not { } destination)
            return;
        var sourceHandlerIds = Scopes(instruction.Offset).Select(handler => handler.Id).ToHashSet();
        var targetHandlerIds = Scopes(destination).Select(handler => handler.Id).ToHashSet();
        // A handler is entered only by the exception machinery, never by a branch.
        if (targetHandlerIds.Except(sourceHandlerIds).Any())
            throw new CompilationException("Branch enters exception handler");
        // An ordinary branch must stay in the same handlers; only leave may exit a handler.
        if (!leave && !sourceHandlerIds.SetEquals(targetHandlerIds))
            throw new CompilationException("Branch bypasses exception handler cleanup");
        // An ordinary branch must stay in the same try blocks; only leave may exit a try block.
        if (
            !leave
            && Active(instruction.Offset)
                .Any(handlerGroup => !(handlerGroup.Start <= destination && destination < handlerGroup.End))
        )
            throw new CompilationException("Branch exits try without leave");
        // A try block is entered from outside only at its first instruction.
        if (
            Active(destination)
                .Any(handlerGroup =>
                    !(handlerGroup.Start <= instruction.Offset && instruction.Offset < handlerGroup.End)
                    && destination != handlerGroup.Start
                )
        )
            throw new CompilationException("Branch enters middle of try");
        // A finally or fault handler ends with endfinally; leave may exit catch and filter handlers only.
        if (leave && sourceHandlerIds.Except(targetHandlerIds).Any(id => Handlers[id].Finally))
            throw new CompilationException("leave exits finally handler");
    }

    /// <summary>
    /// Checks that execution may continue from an instruction into the next one at
    /// <paramref name="destination"/> without a branch: both must lie in the same handlers, and the next
    /// instruction must not be outside a try block that contains the first.
    /// </summary>
    public void ValidateFallthrough(Instruction instruction, int destination)
    {
        var sourceHandlerIds = Scopes(instruction.Offset).Select(handler => handler.Id).ToHashSet();
        var targetHandlerIds = Scopes(destination).Select(handler => handler.Id).ToHashSet();
        if (!sourceHandlerIds.SetEquals(targetHandlerIds))
            throw new CompilationException("Fallthrough crosses handler boundary");
        if (
            Active(instruction.Offset)
                .Any(handlerGroup => !(handlerGroup.Start <= destination && destination < handlerGroup.End))
        )
            throw new CompilationException("Fallthrough exits try without leave");
    }
}
