using System.Reflection.Metadata.Ecma335;
using System.Text;
namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    // Host-only discovery. Firmware receives just the case classes used by its
    // reachable enum names, not a Unicode database or a globalization runtime.
    private static readonly Lazy<Dictionary<int,int>> ordinalScalarFolds=new(BuildOrdinalScalarFolds);
    private readonly Dictionary<CliType,Dictionary<int,int>> enumFolds=[];
    private static Dictionary<int,int> BuildOrdinalScalarFolds()
    {
        var groups=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        var folds=new Dictionary<int,int>();
        for(int scalar=0;scalar<=0x10ffff;scalar++){
            if(!Rune.IsValid(scalar))continue;
            var rune=new Rune(scalar);
            if(Rune.ToUpperInvariant(rune)==rune && Rune.ToLowerInvariant(rune)==rune)continue;
            string text=rune.ToString();
            if(groups.TryGetValue(text,out int canonical))folds.Add(scalar,canonical);
            else groups.Add(text,scalar);
        }
        return folds;
    }
    private void RememberEnumFold(EnumText info)
    {
        if(enumFolds.ContainsKey(info.Type))return;
        var all=ordinalScalarFolds.Value;
        var used=info.Names.SelectMany(n=>n.Name.EnumerateRunes().Select(r=>all.GetValueOrDefault(r.Value,r.Value))).ToHashSet();
        enumFolds.Add(info.Type,all.Where(p=>used.Contains(p.Value)).ToDictionary(p=>p.Key,p=>p.Value));
    }
    private void EmitEnumFolds(StringBuilder output)
    {
        foreach(var item in enumFolds){
            output.AppendLine($"define private i32 @ha_enum_fold_{MetadataTokens.GetRowNumber(item.Key.EnumDefinition)}(ptr %ctx,i32 %scalar) {{\nentry:\n  switch i32 %scalar,label %unchanged [");
            foreach(var pair in item.Value.OrderBy(p=>p.Key))output.AppendLine($"    i32 {pair.Key},label %fold{pair.Value}");
            output.AppendLine("  ]\nunchanged:\n  ret i32 %scalar");
            foreach(int value in item.Value.Values.Distinct().Order())output.AppendLine($"fold{value}:\n  ret i32 {value}");
            output.AppendLine("}");
        }
    }
}
