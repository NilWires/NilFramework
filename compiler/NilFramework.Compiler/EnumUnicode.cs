// Case folding for the case-insensitive comparison of enum names (Enum.Parse and TryParse with ignoreCase).
//
// EnumMetadata`1 calls a stub Fold(int scalar). EnumTextIntrinsic (EnumFormatting.cs) replaces the call with a
// per-enum function ha_enum_fold_N, which this file emits. The function knows only the characters that can match a
// name of that enum. EmitEnumFolds is called from the module writer (AotCompiler.cs).
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    // Host-only discovery. Firmware receives just the case classes used by its
    // reachable enum names, not a Unicode database or a globalization runtime.
    /// <summary>The case-fold map over all Unicode scalars, built on first use: each entry maps a scalar to the
    /// lowest scalar that equals it under OrdinalIgnoreCase. Scalars that are their own representative have no
    /// entry.</summary>
    private static readonly Lazy<Dictionary<int, int>> ordinalScalarFolds = new(BuildOrdinalScalarFolds);

    /// <summary>For each enum whose Fold stub is called, the part of the fold map that can matter for its
    /// names.</summary>
    private readonly Dictionary<CliType, Dictionary<int, int>> enumFolds = [];

    /// <summary>Builds the fold map by grouping every scalar that has an upper- or lower-case mapping with the
    /// scalars equal to it under StringComparer.OrdinalIgnoreCase. The first, and therefore lowest, scalar of a group
    /// is its representative.</summary>
    private static Dictionary<int, int> BuildOrdinalScalarFolds()
    {
        // The representative scalar of each case-insensitive equivalence class, keyed by the scalar's text.
        var groups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var folds = new Dictionary<int, int>();
        for (int scalar = 0; scalar <= 0x10ffff; scalar++)
        {
            // Surrogate code points are not scalars.
            if (!Rune.IsValid(scalar))
                continue;
            var rune = new Rune(scalar);
            // A scalar without case mappings needs no entry.
            if (Rune.ToUpperInvariant(rune) == rune && Rune.ToLowerInvariant(rune) == rune)
                continue;
            string text = rune.ToString();
            // A later member of a known class maps to the representative of the class; otherwise this scalar starts a
            // class.
            if (groups.TryGetValue(text, out int canonical))
                folds.Add(scalar, canonical);
            else
                groups.Add(text, scalar);
        }
        return folds;
    }

    /// <summary>Records which fold entries an enum needs: those whose target is the folded form of a character that
    /// occurs in one of the enum's names.</summary>
    private void RememberEnumFold(EnumText info)
    {
        if (enumFolds.ContainsKey(info.Type))
            return;
        // The folded scalars of every character of every name.
        var allFolds = ordinalScalarFolds.Value;
        var used = info
            .Names.SelectMany(entry =>
                entry.Name.EnumerateRunes().Select(rune => allFolds.GetValueOrDefault(rune.Value, rune.Value))
            )
            .ToHashSet();
        enumFolds.Add(
            info.Type,
            allFolds.Where(fold => used.Contains(fold.Value)).ToDictionary(fold => fold.Key, fold => fold.Value)
        );
    }

    /// <summary>Writes ha_enum_fold_N(ctx, scalar) for each recorded enum: a switch that returns the representative
    /// for the listed scalars and the scalar itself for all others.</summary>
    private void EmitEnumFolds(StringBuilder output)
    {
        foreach (var item in enumFolds)
        {
            output.AppendLine(
                $"define private i32 @ha_enum_fold_{MetadataTokens.GetRowNumber(item.Key.EnumDefinition)}(ptr %ctx,i32 %scalar) {{\nentry:\n  switch i32 %scalar,label %unchanged ["
            );
            // One case per scalar that folds, jumping to a block shared by all scalars with the same representative.
            foreach (var pair in item.Value.OrderBy(fold => fold.Key))
                output.AppendLine($"    i32 {pair.Key},label %fold{pair.Value}");
            output.AppendLine("  ]\nunchanged:\n  ret i32 %scalar");
            foreach (int value in item.Value.Values.Distinct().Order())
                output.AppendLine($"fold{value}:\n  ret i32 {value}");
            output.AppendLine("}");
        }
    }
}
