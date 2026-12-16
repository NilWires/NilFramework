// The handler search function of a method: the first pass of two-pass exception handling.
//
// A method with catch or filter clauses registers an exception frame with the runtime (ha_eh_push, emitted in
// LlvmEmitter.cs) that carries a pointer to its "<method>_search" function and an "ip" field, which the method
// updates with the IL offset of the instruction it is executing. When an exception is pending, the runtime's
// ha_eh_search walks the frames from the innermost and calls each search function with that offset. The
// function answers which of the method's handlers, if any, takes the pending exception. It evaluates filter
// expressions but runs no catch or finally handler; unwinding is done afterwards by the code that
// ExceptionLowering.cs emits.
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// The symbol of the function into which the emitter outlines the filter expression block of a filter
    /// clause, so that the search can evaluate the filter without entering the method.
    /// </summary>
    private static string FilterSymbol(MethodModel method, Handler filter) => method.Symbol + "_filter" + filter.Id;

    /// <summary>
    /// Emits <c>i32 @{method}_search(ptr %ctx, ptr %environment, i32 %ip)</c>. It returns the number of the
    /// handler (handler id + 1) that takes the pending exception when the method is at IL offset
    /// <c>%ip</c>, or 0 when none does. <c>%environment</c> is the method's block of captured arguments and
    /// locals, passed on to filter functions.
    /// </summary>
    private void EmitExceptionSearch(StringBuilder output, MethodModel method, ExceptionModel model)
    {
        // The function is one switch over the IL offset; offsets without a case go to "none".
        output.AppendLine(
            $"define i32 @{method.Symbol}_search(ptr %ctx, ptr %environment, i32 %ip) {{\nentry:\n  switch i32 %ip, label %none ["
        );
        // One test sequence per distinct list of candidate handlers, keyed by the handler ids, so that
        // all instructions protected by the same handlers share a block.
        var routes = new Dictionary<string, (string Label, Handler[] Handlers)>();
        // Instructions inside a filter expression block get no case: they are emitted in the outlined filter
        // function, not in this method.
        foreach (
            var instruction in method.Instructions.Where(instruction => model.FilterAt(instruction.Offset) == null)
        )
        {
            // The catch and filter clauses of the try blocks around the instruction, innermost try
            // block first and, within a block, in exception table order. Finally and fault clauses never take
            // an exception.
            var handlers = model
                .Active(instruction.Offset)
                .SelectMany(handlerGroup => handlerGroup.Handlers)
                .Where(handler => !handler.Finally)
                .ToArray();
            if (handlers.Length == 0)
                continue;
            string key = string.Join(',', handlers.Select(handler => handler.Id));
            if (!routes.TryGetValue(key, out var route))
            {
                route = ("search" + routes.Count, handlers);
                routes.Add(key, route);
            }
            output.AppendLine($"    i32 {instruction.Offset}, label %{route.Label}");
        }
        output.AppendLine("  ]");
        // Numbers the tests to keep value and label names unique.
        int id = 0;
        foreach (var route in routes.Values)
        {
            output.AppendLine(route.Label + ":");
            // Test the candidates in order; the first that accepts the exception is returned.
            foreach (var handler in route.Handlers)
            {
                int index = id++;
                // The test for this handler.
                //   - Filter clause: ha_filter_invoke runs the outlined filter function with the pending
                //     exception and returns non-zero when the filter accepts it.
                //   - Catch of a built-in type (no type definition): ha_exception_matches compares by exception
                //     kind number. catch (object) is tested as kind 1, System.Exception.
                //   - Catch of a class defined in the assembly: ha_exception_matches_type tests the pending
                //     exception against the type descriptor of the class.
                string call =
                    handler.Filter
                        ? $"@ha_filter_invoke(ptr %ctx, ptr @{FilterSymbol(method, handler)}, ptr %environment)"
                    : handler.CatchType!.Definition.IsNil
                        ? $"@ha_exception_matches(ptr %ctx, i32 {(handler.CatchType == CliType.Object ? 1 : handler.CatchType.Token)})"
                    : $"@ha_exception_matches_type(ptr %ctx, ptr {TypeInfo(handler.CatchType)})";
                output.AppendLine(
                    $"  %match{index} = call i32 {call}\n  %accept{index} = icmp ne i32 %match{index}, 0\n  br i1 %accept{index}, label %selected{index}, label %next{index}\nselected{index}:\n  ret i32 {handler.Id + 1}\nnext{index}:"
                );
            }
            // No candidate accepted the exception.
            output.AppendLine("  br label %none");
        }
        output.AppendLine("none:\n  ret i32 0\n}");
    }
}
