using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    // Explicit continuation blocks; no native stack unwinder or hidden interpreter.
    private sealed class ExceptionLowering(MethodModel method, ExceptionModel model, StringBuilder output, int rootCount, string sizeType,bool registerRoots=true,int callRootCount=0)
    {
        private readonly Dictionary<string, string> routes = [];
        private readonly List<Action> deferred = [];
        private readonly List<Action> ends = [];
        private readonly Dictionary<int, List<string>> continuations = [];
        private int id;
        private string Fresh(string prefix) => "%eh_" + prefix + "_" + id++;
        public void ClearStack()
        {
            for (int i = 0; i < method.MaxStack; ++i) output.AppendLine($"  store ptr null, ptr %p{i}");
            output.AppendLine("  store ptr null, ptr %newroot");
            for(int j=0;j<callRootCount;j++) output.AppendLine($"  store ptr null, ptr %callroot{j}");
        }
        public void Prologue()
        {
            int start = method.Arguments.Length + method.Locals.Length + method.MaxStack + 1;
            foreach (var handler in model.Handlers)
            {
                output.AppendLine($"  %ehslot{handler.Id} = getelementptr [{rootCount} x ptr], ptr %roots, {sizeType} 0, {sizeType} {start + handler.Id}");
                if (handler.Finally) output.AppendLine($"  %ehcont{handler.Id} = alloca i32\n  store i32 -1, ptr %ehcont{handler.Id}\n  %ehstate{handler.Id} = alloca %ha_eh_state");
            }
        }
        public string Failure(int origin, int kind = 0, int operation = 0)
        {
            string label = "eh_failure_" + id++;
            string route = Exceptional(origin);
            deferred.Add(() => {
                output.AppendLine(label + ":"); ClearStack();
                output.AppendLine(kind != 0 ? $"  call void @ha_exception_raise(ptr %ctx, i32 {kind})" : $"  call void @ha_exception_raise_status(ptr %ctx, i32 {operation})");
                output.AppendLine($"  br label %{route}");
            });
            return label;
        }
        private void Cleanup(int origin, int? destination)
        {
            var keep = destination is { } d ? model.Scopes(d).Select(h => h.Id).ToHashSet() : [];
            foreach (var scope in model.Scopes(origin).Where(h => !keep.Contains(h.Id))) output.AppendLine($"  store ptr null, ptr %ehslot{scope.Id}");
        }
        private void EnterFinally(Handler handler, string next)
        {
            if (!continuations.TryGetValue(handler.Id, out var entries)) continuations.Add(handler.Id, entries = []);
            int continuation = entries.Count; entries.Add(next);
            string saved = Fresh("saved");
            output.AppendLine($"  {saved} = call ptr @ha_eh_suspend(ptr %ctx, ptr %ehstate{handler.Id})\n  store ptr {saved}, ptr %ehslot{handler.Id}\n  store i32 {continuation}, ptr %ehcont{handler.Id}\n  br label %il{handler.Start}");
        }
        private void Unwind(int origin,Handler? selected)
        {
            foreach (var group in model.Active(origin)) {
                if (selected != null && group.Handlers.Contains(selected)) break;
                foreach (var handler in group.Handlers.Where(h => h.Finally)) {
                    string next = "eh_after_finally_" + id++;
                    Cleanup(origin,handler.Start); EnterFinally(handler,next); output.AppendLine(next + ":");
                }
            }
            Cleanup(origin,selected?.Start);
            if (selected == null) { output.AppendLine("  br label %eh_unhandled"); return; }
            string exception = Fresh("caught_value");
            output.AppendLine($"  {exception} = call ptr @ha_exception_take(ptr %ctx)\n  store ptr {exception}, ptr %ehslot{selected.Id}\n  store ptr {exception}, ptr %p0\n  br label %il{selected.Start}");
        }
        public string Exceptional(int origin)
        {
            var active = model.Active(origin);
            string key = "ex:" + string.Join(',', active.Select(g => g.Start)) + ":" + string.Join(',', model.Scopes(origin).Select(h => h.Id));
            if (routes.TryGetValue(key,out var existing)) return existing;
            string label="eh_route_"+id++; routes.Add(key,label);
            deferred.Add(() => {
                output.AppendLine(label+":"); ClearStack(); output.AppendLine("  call void @ha_eh_search(ptr %ctx)");
                var candidates=active.SelectMany(g => g.Handlers).Where(h => !h.Finally).ToArray();
                if (candidates.Length!=0) {
                    string selected=Fresh("selected"), unhandled="eh_no_selection_"+id++;
                    var labels=candidates.Select(h => (Handler:h,Label:"eh_selected_"+id++)).ToArray();
                    output.AppendLine($"  {selected} = call i32 @ha_eh_selected(ptr %ctx, ptr %ehframe)\n  switch i32 {selected}, label %{unhandled} [");
                    foreach (var item in labels) output.AppendLine($"    i32 {item.Handler.Id+1}, label %{item.Label}");
                    output.AppendLine("  ]");
                    foreach (var item in labels) { output.AppendLine(item.Label+":"); Unwind(origin,item.Handler); }
                    output.AppendLine(unhandled+":");
                }
                Unwind(origin,null);
            });
            return label;
        }
        public string Leave(int origin, int destination)
        {
            string key = $"leave:{origin}:{destination}";
            if (routes.TryGetValue(key, out var existing)) return existing;
            string label = "eh_leave_" + id++; routes.Add(key, label);
            deferred.Add(() => {
                output.AppendLine(label + ":"); ClearStack();
                foreach (var group in model.Active(origin).Where(g => !(g.Start <= destination && destination < g.End)))
                    foreach (var handler in group.Handlers.Where(h => h.Region.Kind == ExceptionRegionKind.Finally))
                    {
                        string next = "eh_leave_next_" + id++;
                        Cleanup(origin, handler.Start); EnterFinally(handler, next); output.AppendLine(next + ":");
                    }
                Cleanup(origin, destination); output.AppendLine($"  br label %il{destination}");
            });
            return label;
        }
        public void EndFinally(int origin)
        {
            var handler = model.FinallyAt(origin)!;
            string saved = Fresh("restore"), next = Fresh("continuation");
            output.AppendLine($"  {saved} = load ptr, ptr %ehslot{handler.Id}\n  call void @ha_eh_resume(ptr %ctx, ptr %ehstate{handler.Id})\n  store ptr null, ptr %ehslot{handler.Id}\n  {next} = load i32, ptr %ehcont{handler.Id}\n  br label %eh_end_finally_{handler.Id}_{origin}");
            ends.Add(() => {
                output.AppendLine($"eh_end_finally_{handler.Id}_{origin}:");
                output.AppendLine($"  switch i32 {next}, label %fault [");
                if (continuations.TryGetValue(handler.Id, out var entries))
                    for (int i = 0; i < entries.Count; ++i) output.AppendLine($"    i32 {i}, label %{entries[i]}");
                output.AppendLine("  ]");
            });
        }
        public void Finish()
        {
            // Routes register finally continuations; emit them before endfinally switches.
            // Switch actions resolve the final continuation table only when invoked.
            var initial = deferred.ToArray();
            foreach (var action in initial) action();
            foreach (var action in ends) action();
            // Also covers initialization failure before the first source instruction.
            output.AppendLine("eh_unhandled:\n  call void @ha_eh_search(ptr %ctx)");
            if(method.Symbol=="ha_entry") output.AppendLine("  %debug_exception = call ptr @ha_exception_pending(ptr %ctx)\n  call void @ha_debug_exception(ptr %ctx, ptr %debug_exception, i32 2)");
            if(registerRoots) output.AppendLine("  call i32 @ha_roots_pop(ptr %ctx, ptr %rootframe)");
            output.AppendLine(method.Signature.ReturnType == CliType.Void ? "  ret void" : $"  ret {method.Signature.ReturnType.Llvm} {method.Signature.ReturnType.Zero}");
        }
    }
}
