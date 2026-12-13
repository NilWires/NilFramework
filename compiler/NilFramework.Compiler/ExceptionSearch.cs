using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private static string FilterSymbol(MethodModel method,Handler filter) => method.Symbol+"_filter"+filter.Id;
    private void EmitExceptionSearch(StringBuilder output,MethodModel method,ExceptionModel model)
    {
        output.AppendLine($"define i32 @{method.Symbol}_search(ptr %ctx, ptr %environment, i32 %ip) {{\nentry:\n  switch i32 %ip, label %none [");
        var routes=new Dictionary<string,(string Label,Handler[] Handlers)>();
        foreach (var ins in method.Instructions.Where(i => model.FilterAt(i.Offset)==null)) {
            var handlers=model.Active(ins.Offset).SelectMany(g => g.Handlers).Where(h => !h.Finally).ToArray();
            if (handlers.Length==0) continue;
            string key=string.Join(',',handlers.Select(h => h.Id));
            if (!routes.TryGetValue(key,out var route)) { route=("search"+routes.Count,handlers); routes.Add(key,route); }
            output.AppendLine($"    i32 {ins.Offset}, label %{route.Label}");
        }
        output.AppendLine("  ]"); int id=0;
        foreach (var route in routes.Values) {
            output.AppendLine(route.Label+":");
            foreach (var handler in route.Handlers) {
                int index=id++;
                string call=handler.Filter ? $"@ha_filter_invoke(ptr %ctx, ptr @{FilterSymbol(method,handler)}, ptr %environment)"
                    : handler.CatchType!.Definition.IsNil ? $"@ha_exception_matches(ptr %ctx, i32 {(handler.CatchType==CliType.Object ? 1 : handler.CatchType.Token)})"
                    : $"@ha_exception_matches_type(ptr %ctx, ptr {TypeInfo(handler.CatchType)})";
                output.AppendLine($"  %match{index} = call i32 {call}\n  %accept{index} = icmp ne i32 %match{index}, 0\n  br i1 %accept{index}, label %selected{index}, label %next{index}\nselected{index}:\n  ret i32 {handler.Id+1}\nnext{index}:");
            }
            output.AppendLine("  br label %none");
        }
        output.AppendLine("none:\n  ret i32 0\n}");
    }
}
