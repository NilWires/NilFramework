// Lowering of try/catch/finally/leave/endfinally to ordinary LLVM control flow inside one method.
//
// How exceptions work in generated code: throwing stores the exception object as "pending" in the runtime
// context and returns normally. After every operation that can throw, the emitter (LlvmEmitter.cs) tests for a
// pending exception and branches to a label obtained from this class. The blocks behind those labels decide
// where control goes:
//   - ha_eh_search asks the runtime to find the handler. The runtime walks the chain of registered methods and
//     calls each method's "_search" function (ExceptionSearch.cs) with the IL offset the method was executing;
//     the first one that reports a matching catch or filter becomes the target.
//   - If the target is a handler of this method, the finally handlers between the throwing instruction and
//     that handler run first, then control enters the handler with the exception on the evaluation stack.
//   - Otherwise the finally handlers of this method run and the method returns to its caller with the exception
//     still pending; the caller's own check then does the same.
// A finally handler is an ordinary block of the method that several paths enter. Before entering, a path stores
// a number in the handler's continuation variable; endfinally switches on that number to resume the path.
// ExceptionModel.cs supplies the region structure. One ExceptionLowering instance serves one emitted method.
using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    // Explicit continuation blocks; no native stack unwinder or hidden interpreter.
    /// <summary>
    /// Emits the exception-handling control flow of one method. Labels are handed out while the method body is
    /// emitted; most of the blocks behind them are written by <see cref="Finish"/> after the body.
    /// </summary>
    /// <param name="method">The method being emitted.</param>
    /// <param name="model">The exception regions of the method.</param>
    /// <param name="output">The module text; lines are appended to the current function.</param>
    /// <param name="rootCount">The length of the method's <c>%roots</c> array of garbage collector roots.</param>
    /// <param name="sizeType">The LLVM integer type of pointer width, used for array indices.</param>
    /// <param name="registerRoots">
    /// True when the method pushed a root frame (<c>%rootframe</c>) that must be popped before returning.
    /// </param>
    /// <param name="callRootCount">The number of <c>%callroot</c> slots to clear in <see cref="ClearStack"/>.</param>
    private sealed class ExceptionLowering(
        MethodModel method,
        ExceptionModel model,
        StringBuilder output,
        int rootCount,
        string sizeType,
        bool registerRoots = true,
        int callRootCount = 0
    )
    {
        /// <summary>
        /// The route blocks already requested, by a key that captures everything their code depends on, with
        /// their labels. Lets instructions in the same handler context share one block.
        /// </summary>
        private readonly Dictionary<string, string> routes = [];

        /// <summary>The emitters of the failure and route blocks, run by <see cref="Finish"/>.</summary>
        private readonly List<Action> deferred = [];

        /// <summary>
        /// The emitters of the dispatch switch of each endfinally, run by <see cref="Finish"/> after
        /// <see cref="deferred"/>.
        /// </summary>
        private readonly List<Action> ends = [];

        /// <summary>
        /// For each finally handler (by handler id), the labels to resume at when the handler ends. The index of
        /// a label in the list is the number stored in the handler's continuation variable.
        /// </summary>
        private readonly Dictionary<int, List<string>> continuations = [];

        /// <summary>The counter that makes the labels and value names of this method unique.</summary>
        private int id;

        /// <summary>Returns an unused LLVM value name of the form "%eh_prefix_N".</summary>
        private string Fresh(string prefix) => "%eh_" + prefix + "_" + id++;

        /// <summary>
        /// Emits stores of null into the root slots of the evaluation stack (<c>%p0</c>...), the slot of a
        /// newly allocated object (<c>%newroot</c>) and the call-argument slots (<c>%callroot0</c>...). An
        /// exception or a leave abandons the evaluation stack, so these slots must stop keeping objects alive.
        /// </summary>
        public void ClearStack()
        {
            for (int i = 0; i < method.MaxStack; ++i)
                output.AppendLine($"  store ptr null, ptr %p{i}");
            output.AppendLine("  store ptr null, ptr %newroot");
            for (int j = 0; j < callRootCount; j++)
                output.AppendLine($"  store ptr null, ptr %callroot{j}");
        }

        /// <summary>
        /// Emits, in the entry block of the method, the per-handler storage: for every handler a root slot
        /// <c>%ehslot{id}</c> that holds the exception object the handler is working on, and for every
        /// finally or fault handler a continuation variable <c>%ehcont{id}</c> and a state block
        /// <c>%ehstate{id}</c>.
        /// </summary>
        public void Prologue()
        {
            // The index of the first handler slot in %roots. The array holds the arguments, the locals,
            // MaxStack evaluation stack slots and the %newroot slot before it.
            int firstHandlerSlot = method.Arguments.Length + method.Locals.Length + method.MaxStack + 1;
            foreach (var handler in model.Handlers)
            {
                output.AppendLine(
                    $"  %ehslot{handler.Id} = getelementptr [{rootCount} x ptr], ptr %roots, {sizeType} 0, {sizeType} {firstHandlerSlot + handler.Id}"
                );
                // %ehcont starts at -1, which matches no continuation. %ehstate is a HaEhState: the pending
                // exception and the handler-search result that are set aside while the handler runs.
                if (handler.Finally)
                    output.AppendLine(
                        $"  %ehcont{handler.Id} = alloca i32\n  store i32 -1, ptr %ehcont{handler.Id}\n  %ehstate{handler.Id} = alloca %ha_eh_state"
                    );
            }
        }

        /// <summary>
        /// Returns the label of a block that raises a runtime exception for the instruction at IL offset
        /// <paramref name="origin"/> and then handles it like any other exception thrown there. The emitter
        /// branches to it from a failed inline check (null reference, bounds, failed allocation and so on).
        /// </summary>
        /// <param name="origin">The IL offset of the failing instruction.</param>
        /// <param name="kind">
        /// The exception kind to raise (the HA_EX_* numbering of the runtime, equal to the Token of the built-in
        /// exception types in ExceptionTypes.cs); 0 to derive the kind from the status code that the failed
        /// runtime call left in the context.
        /// </param>
        /// <param name="operation">
        /// With <paramref name="kind"/> 0, a hint passed to ha_exception_raise_status that selects between
        /// possible exception kinds for the same status.
        /// </param>
        public string Failure(int origin, int kind = 0, int operation = 0)
        {
            string label = "eh_failure_" + id++;
            // The block that dispatches a pending exception at this offset.
            string route = Exceptional(origin);
            deferred.Add(() =>
            {
                output.AppendLine(label + ":");
                ClearStack();
                output.AppendLine(
                    kind != 0
                        ? $"  call void @ha_exception_raise(ptr %ctx, i32 {kind})"
                        : $"  call void @ha_exception_raise_status(ptr %ctx, i32 {operation})"
                );
                output.AppendLine($"  br label %{route}");
            });
            return label;
        }

        /// <summary>
        /// Emits stores that clear the exception slot of every handler whose body contains
        /// <paramref name="origin"/> but not <paramref name="destination"/>, that is, of every handler that the
        /// transfer leaves. A null destination means that control leaves the method.
        /// </summary>
        private void Cleanup(int origin, int? destination)
        {
            // The ids of the handlers that enclose the destination and therefore stay active.
            var retainedIds = destination is { } destinationOffset
                ? model.Scopes(destinationOffset).Select(handler => handler.Id).ToHashSet()
                : [];
            foreach (var scope in model.Scopes(origin).Where(handler => !retainedIds.Contains(handler.Id)))
                output.AppendLine($"  store ptr null, ptr %ehslot{scope.Id}");
        }

        /// <summary>
        /// Emits a jump into a finally or fault handler that will come back to the label
        /// <paramref name="next"/> when the handler executes endfinally.
        /// </summary>
        private void EnterFinally(Handler handler, string next)
        {
            if (!continuations.TryGetValue(handler.Id, out var entries))
                continuations.Add(handler.Id, entries = []);
            // The number that identifies this return point in the handler's endfinally switch.
            int continuation = entries.Count;
            entries.Add(next);
            string saved = Fresh("saved");
            // ha_eh_suspend moves the pending exception (if any) and the search result into %ehstate and clears
            // them in the context, so the code of the handler runs as normal code. The exception object is also
            // stored in the handler's root slot to keep it alive. Then the continuation number is recorded and
            // control goes to the first instruction of the handler.
            output.AppendLine(
                $"  {saved} = call ptr @ha_eh_suspend(ptr %ctx, ptr %ehstate{handler.Id})\n  store ptr {saved}, ptr %ehslot{handler.Id}\n  store i32 {continuation}, ptr %ehcont{handler.Id}\n  br label %il{handler.Start}"
            );
        }

        /// <summary>
        /// Emits the second pass of exception handling for an exception pending at <paramref name="origin"/>:
        /// run the finally and fault handlers that lie between the instruction and the chosen handler, then
        /// transfer to that handler.
        /// </summary>
        /// <param name="origin">The IL offset where the exception is pending.</param>
        /// <param name="selected">
        /// The catch or filter handler of this method that takes the exception, or null when no handler of this
        /// method does and the exception leaves the method.
        /// </param>
        private void Unwind(int origin, Handler? selected)
        {
            // model.Active returns the try groups that enclose the offset, innermost first.
            foreach (var group in model.Active(origin))
            {
                // Stop at the try block that owns the selected handler; groups outside it are not left.
                if (selected != null && group.Handlers.Contains(selected))
                    break;
                // Run the finally or fault handler of this group and continue below at "next" when it ends.
                foreach (var handler in group.Handlers.Where(candidate => candidate.Finally))
                {
                    string next = "eh_after_finally_" + id++;
                    Cleanup(origin, handler.Start);
                    EnterFinally(handler, next);
                    output.AppendLine(next + ":");
                }
            }
            Cleanup(origin, selected?.Start);
            // No handler here: go to the common exit block, which returns with the exception still pending.
            if (selected == null)
            {
                output.AppendLine("  br label %eh_unhandled");
                return;
            }
            string exception = Fresh("caught_value");
            // Enter the handler: ha_exception_take returns the pending exception and clears it in the context.
            // The object is stored in the handler's root slot (rethrow reads it from there) and in %p0, the
            // first evaluation stack slot, because IL enters a catch handler with the exception as the only
            // stack item. %il{offset} is the label of the block of the IL instruction at that offset.
            output.AppendLine(
                $"  {exception} = call ptr @ha_exception_take(ptr %ctx)\n  store ptr {exception}, ptr %ehslot{selected.Id}\n  store ptr {exception}, ptr %p0\n  br label %il{selected.Start}"
            );
        }

        /// <summary>
        /// Returns the label to branch to when an exception is pending after the instruction at IL offset
        /// <paramref name="origin"/>. The block behind it runs the handler search and dispatches to a handler
        /// of this method or out of the method.
        /// </summary>
        public string Exceptional(int origin)
        {
            var active = model.Active(origin);
            // The emitted code depends only on the enclosing try groups and the enclosing handler bodies, so
            // every offset with the same two sets shares one block.
            string key =
                "ex:"
                + string.Join(',', active.Select(tryGroup => tryGroup.Start))
                + ":"
                + string.Join(',', model.Scopes(origin).Select(handler => handler.Id));
            if (routes.TryGetValue(key, out var existing))
                return existing;
            string label = "eh_route_" + id++;
            routes.Add(key, label);
            deferred.Add(() =>
            {
                output.AppendLine(label + ":");
                ClearStack();
                // First pass: ha_eh_search finds the method and handler that take the pending exception. It
                // does nothing when the search for this exception has already been done (for example by a
                // callee that the exception came out of).
                output.AppendLine("  call void @ha_eh_search(ptr %ctx)");
                // The catch and filter handlers of the try blocks around the instruction.
                var candidates = active
                    .SelectMany(tryGroup => tryGroup.Handlers)
                    .Where(handler => !handler.Finally)
                    .ToArray();
                if (candidates.Length != 0)
                {
                    string selected = Fresh("selected"),
                        unhandled = "eh_no_selection_" + id++;
                    var labels = candidates
                        .Select(handler => (Handler: handler, Label: "eh_selected_" + id++))
                        .ToArray();
                    // ha_eh_selected returns the number of the selected handler (handler id + 1, the value this
                    // method's "_search" function returned) when the search chose this method's frame, else 0.
                    // The switch goes to the unwinding code of that handler, or to the "no selection" code.
                    output.AppendLine(
                        $"  {selected} = call i32 @ha_eh_selected(ptr %ctx, ptr %ehframe)\n  switch i32 {selected}, label %{unhandled} ["
                    );
                    foreach (var item in labels)
                        output.AppendLine($"    i32 {item.Handler.Id + 1}, label %{item.Label}");
                    output.AppendLine("  ]");
                    foreach (var item in labels)
                    {
                        output.AppendLine(item.Label + ":");
                        Unwind(origin, item.Handler);
                    }
                    output.AppendLine(unhandled + ":");
                }
                // The exception is not for this method: run the enclosing finally handlers and leave.
                Unwind(origin, null);
            });
            return label;
        }

        /// <summary>
        /// Returns the label that implements a <c>leave</c> instruction at IL offset <paramref name="origin"/>
        /// with target <paramref name="destination"/>: the block empties the evaluation stack, runs the finally
        /// handlers of the try blocks being exited, innermost first, and jumps to the destination.
        /// </summary>
        public string Leave(int origin, int destination)
        {
            string key = $"leave:{origin}:{destination}";
            if (routes.TryGetValue(key, out var existing))
                return existing;
            string label = "eh_leave_" + id++;
            routes.Add(key, label);
            deferred.Add(() =>
            {
                output.AppendLine(label + ":");
                ClearStack();
                // The try groups that contain the leave but not its destination are the ones exited. Only
                // finally handlers run here; a fault handler runs only when an exception passes through.
                foreach (
                    var group in model
                        .Active(origin)
                        .Where(tryGroup => !(tryGroup.Start <= destination && destination < tryGroup.End))
                )
                foreach (
                    var handler in group.Handlers.Where(candidate =>
                        candidate.Region.Kind == ExceptionRegionKind.Finally
                    )
                )
                {
                    string next = "eh_leave_next_" + id++;
                    Cleanup(origin, handler.Start);
                    EnterFinally(handler, next);
                    output.AppendLine(next + ":");
                }
                Cleanup(origin, destination);
                output.AppendLine($"  br label %il{destination}");
            });
            return label;
        }

        /// <summary>
        /// Emits the code of an <c>endfinally</c> instruction at IL offset <paramref name="origin"/>: restore
        /// the exception state that was set aside on entry and resume the path that entered the handler.
        /// </summary>
        public void EndFinally(int origin)
        {
            // The innermost finally or fault handler that contains the instruction.
            var handler = model.FinallyAt(origin)!;
            string saved = Fresh("restore"),
                next = Fresh("continuation");
            // ha_eh_resume puts the pending exception and the search result from %ehstate back into the
            // context; the handler's root slot is cleared; the continuation number is loaded and control goes
            // to the dispatch block of this endfinally. The value loaded from the slot into "saved" is not used
            // by the emitted code.
            output.AppendLine(
                $"  {saved} = load ptr, ptr %ehslot{handler.Id}\n  call void @ha_eh_resume(ptr %ctx, ptr %ehstate{handler.Id})\n  store ptr null, ptr %ehslot{handler.Id}\n  {next} = load i32, ptr %ehcont{handler.Id}\n  br label %eh_end_finally_{handler.Id}_{origin}"
            );
            // The dispatch block is written later because the list of continuations is complete only when all
            // routes have been emitted. It switches on the continuation number; a number without a
            // continuation goes to the method's "fault" block, which traps.
            ends.Add(() =>
            {
                output.AppendLine($"eh_end_finally_{handler.Id}_{origin}:");
                output.AppendLine($"  switch i32 {next}, label %fault [");
                if (continuations.TryGetValue(handler.Id, out var entries))
                    for (int i = 0; i < entries.Count; ++i)
                        output.AppendLine($"    i32 {i}, label %{entries[i]}");
                output.AppendLine("  ]");
            });
        }

        /// <summary>
        /// Emits, after the method body, every block requested so far: the failure and route blocks, the
        /// endfinally dispatch blocks and the common exit block <c>eh_unhandled</c> through which an exception
        /// leaves the method.
        /// </summary>
        public void Finish()
        {
            // Routes register finally continuations; emit them before endfinally switches.
            // Switch actions resolve the final continuation table only when invoked.
            var initial = deferred.ToArray();
            foreach (var action in initial)
                action();
            foreach (var action in ends)
                action();
            // Also covers initialization failure before the first source instruction.
            output.AppendLine("eh_unhandled:\n  call void @ha_eh_search(ptr %ctx)");
            // In the program entry method an exception that reaches this point is unhandled by managed code;
            // report it to the debugger hook with phase 2 ("exception escaping the managed entry").
            if (method.Symbol == "ha_entry")
                output.AppendLine(
                    "  %debug_exception = call ptr @ha_exception_pending(ptr %ctx)\n  call void @ha_debug_exception(ptr %ctx, ptr %debug_exception, i32 2)"
                );
            // Unregister the method's root frame and return the zero value; the exception stays pending and
            // the caller's check after the call picks it up.
            if (registerRoots)
                output.AppendLine("  call i32 @ha_roots_pop(ptr %ctx, ptr %rootframe)");
            output.AppendLine(
                method.Signature.ReturnType == CliType.Void
                    ? "  ret void"
                    : $"  ret {method.Signature.ReturnType.Llvm} {method.Signature.ReturnType.Zero}"
            );
        }
    }
}
