using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

if (args.Length != 2)
    throw new ArgumentException("Supply an input manifest and output JSON path.");
var inputs = JsonSerializer.Deserialize<Input[]>(File.ReadAllText(args[0]))!;
var entries = new List<Entry>();
var diagnostics = new List<object>();
var nativeImports = new List<object>();
foreach (var input in inputs)
{
    var options = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: input.Symbols ?? []);
    foreach (string file in input.Files.Order(StringComparer.Ordinal))
    {
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(file), options, file);
        foreach (var diagnostic in tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
            diagnostics.Add(
                new
                {
                    input.Label,
                    file,
                    diagnostic = diagnostic.ToString(),
                }
            );
        var root = tree.GetRoot();
        foreach (
            var method in root.DescendantNodes()
                .OfType<BaseMethodDeclarationSyntax>()
                .Where(m =>
                    m.Modifiers.Any(t => t.IsKind(SyntaxKind.ExternKeyword))
                    || m.AttributeLists.ToString().Contains("InternalCall", StringComparison.Ordinal)
                    || m.AttributeLists.ToString().Contains("DllImport", StringComparison.Ordinal)
                )
        )
        {
            string member =
                method is MethodDeclarationSyntax named ? named.Identifier.ValueText
                : method is ConstructorDeclarationSyntax ? ".ctor"
                : method.Kind().ToString();
            nativeImports.Add(
                new
                {
                    input.Label,
                    file,
                    line = method.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                    method = member,
                    owner = Clean(
                        string.Join(
                            ".",
                            method
                                .Ancestors()
                                .OfType<BaseNamespaceDeclarationSyntax>()
                                .Reverse()
                                .Select(n => n.Name.ToString())
                                .Concat(
                                    method
                                        .Ancestors()
                                        .OfType<BaseTypeDeclarationSyntax>()
                                        .Reverse()
                                        .Select(t => t.Identifier.ValueText)
                                )
                        )
                    ),
                    attributes = method.AttributeLists.ToString(),
                    signature = (method is MethodDeclarationSyntax typed ? typed.ReturnType + " " : "")
                        + member
                        + method.ParameterList,
                }
            );
        }
        foreach (
            var accessor in root.DescendantNodes()
                .OfType<AccessorDeclarationSyntax>()
                .Where(m => m.AttributeLists.ToString().Contains("InternalCall", StringComparison.Ordinal))
        )
            nativeImports.Add(
                new
                {
                    input.Label,
                    file,
                    line = accessor.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                    accessor = accessor.Keyword.Text,
                    property = accessor.Parent?.Parent?.ToString().Split('\n')[0],
                    attributes = accessor.AttributeLists.ToString(),
                }
            );
        foreach (var node in root.DescendantNodes().OfType<MemberDeclarationSyntax>())
        {
            if (!Visible(node))
                continue;
            string? name = null,
                returns = null;
            string kind = node.Kind().ToString();
            ParameterListSyntax? parameters = null;
            int arity = 0;
            switch (node)
            {
                case BaseTypeDeclarationSyntax type:
                    name = type.Identifier.ValueText;
                    break;
                case DelegateDeclarationSyntax type:
                    name = type.Identifier.ValueText;
                    returns = type.ReturnType.ToString();
                    parameters = type.ParameterList;
                    arity = type.TypeParameterList?.Parameters.Count ?? 0;
                    break;
                case ConstructorDeclarationSyntax ctor:
                    name = ".ctor";
                    parameters = ctor.ParameterList;
                    break;
                case MethodDeclarationSyntax method:
                    name = method.Identifier.ValueText;
                    returns = method.ReturnType.ToString();
                    parameters = method.ParameterList;
                    arity = method.TypeParameterList?.Parameters.Count ?? 0;
                    break;
                case PropertyDeclarationSyntax property:
                    name = property.Identifier.ValueText;
                    returns = property.Type.ToString();
                    break;
                case IndexerDeclarationSyntax indexer:
                    name = "this";
                    returns = indexer.Type.ToString();
                    break;
                case EventDeclarationSyntax ev:
                    name = ev.Identifier.ValueText;
                    returns = ev.Type.ToString();
                    break;
                case EnumMemberDeclarationSyntax value:
                    name = value.Identifier.ValueText;
                    returns = "enum-value";
                    break;
                case FieldDeclarationSyntax field:
                    foreach (var variable in field.Declaration.Variables)
                        Add(
                            variable.Identifier.ValueText,
                            field.Declaration.Type.ToString(),
                            null,
                            0,
                            variable.Initializer?.Value.ToString()
                        );
                    continue;
                case EventFieldDeclarationSyntax ev:
                    foreach (var variable in ev.Declaration.Variables)
                        Add(variable.Identifier.ValueText, ev.Declaration.Type.ToString(), null, 0, null);
                    continue;
                case OperatorDeclarationSyntax op:
                    name = "operator " + op.OperatorToken.Text;
                    returns = op.ReturnType.ToString();
                    parameters = op.ParameterList;
                    break;
                case ConversionOperatorDeclarationSyntax op:
                    name = op.ImplicitOrExplicitKeyword.Text;
                    returns = op.Type.ToString();
                    parameters = op.ParameterList;
                    break;
            }
            if (name != null)
                Add(
                    name,
                    returns,
                    parameters,
                    arity,
                    node is EnumMemberDeclarationSyntax e ? e.EqualsValue?.Value.ToString() : null
                );
            void Add(string member, string? result, ParameterListSyntax? args, int genericArity, string? constant)
            {
                string ns = string.Join(
                    ".",
                    node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(n => n.Name.ToString())
                );
                string OwnerType(BaseTypeDeclarationSyntax t) =>
                    t.Identifier.ValueText
                    + (
                        t is TypeDeclarationSyntax td && td.TypeParameterList != null
                            ? "`" + td.TypeParameterList.Parameters.Count
                            : ""
                    );
                var owners = node.Ancestors().OfType<BaseTypeDeclarationSyntax>().Reverse().Select(OwnerType);
                string owner = string.Join(".", new[] { ns }.Where(s => s.Length != 0).Concat(owners));
                if (owner == "NilFramework.CompilerServices.RuntimeType")
                    owner = "System.Type";
                if (owner == "NilFramework.CompilerServices.RuntimeTypeHandle")
                    owner = "System.RuntimeTypeHandle";
                var parameterNodes = args?.Parameters.ToArray()
                    ?? (node is IndexerDeclarationSyntax idx ? idx.ParameterList.Parameters.ToArray() : []);
                string[] signatures = parameterNodes
                    .Select(p =>
                        string.Join(
                            " ",
                            p.Modifiers.Where(m =>
                                    m.IsKind(SyntaxKind.RefKeyword)
                                    || m.IsKind(SyntaxKind.OutKeyword)
                                    || m.IsKind(SyntaxKind.InKeyword)
                                )
                                .Select(m => m.Text)
                                .Append(Normalize(p.Type?.ToString() ?? "?"))
                        )
                    )
                    .ToArray();
                var accessors = node is BasePropertyDeclarationSyntax prop
                    ? prop
                        .AccessorList?.Accessors.Select(a => new
                        {
                            kind = a.Keyword.Text,
                            modifiers = a.Modifiers.ToString(),
                        })
                        .ToArray()
                    : null;
                string shape = node is BaseTypeDeclarationSyntax type
                    ? type.Identifier.ValueText
                        + (
                            type is TypeDeclarationSyntax td && td.TypeParameterList != null
                                ? "`" + td.TypeParameterList.Parameters.Count
                                : ""
                        )
                    : member;
                if (
                    node is BaseTypeDeclarationSyntax
                    && owner == "NilFramework.CompilerServices"
                    && shape is "RuntimeType" or "RuntimeTypeHandle"
                )
                {
                    owner = "System";
                    shape = shape == "RuntimeType" ? "Type" : "RuntimeTypeHandle";
                }
                bool native =
                    node.AttributeLists.ToString().Contains("InternalCall", StringComparison.Ordinal)
                    || node.Modifiers().Any(m => m.IsKind(SyntaxKind.ExternKeyword));
                owner = Clean(owner);
                shape = Clean(shape);
                entries.Add(
                    new(
                        input.Label,
                        file,
                        node.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                        owner,
                        shape,
                        kind,
                        genericArity,
                        signatures,
                        Normalize(result ?? ""),
                        node.Modifiers().ToString(),
                        constant,
                        parameterNodes.Select(p => p.Default?.Value.ToString()).ToArray(),
                        accessors,
                        native,
                        node.DescendantNodes()
                            .OfType<InvocationExpressionSyntax>()
                            .Select(i => i.Expression.ToString())
                            .Distinct()
                            .Order()
                            .ToArray()
                    )
                );
            }
        }
    }
}
File.WriteAllText(
    args[1],
    JsonSerializer.Serialize(
        new
        {
            schemaVersion = 1,
            scope = "Syntax-level API candidates, not semantic or execution coverage; declared public/protected members and all syntactically marked native imports",
            inputs,
            diagnostics,
            nativeImports,
            entries,
        },
        new JsonSerializerOptions { WriteIndented = true }
    )
);

static bool Visible(MemberDeclarationSyntax node)
{
    if (node is BaseNamespaceDeclarationSyntax)
        return false;
    foreach (var outer in node.Ancestors().OfType<BaseTypeDeclarationSyntax>())
        if (!outer.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword)))
            return false;
    if (node is EnumMemberDeclarationSyntax)
        return true;
    var tokens = node.Modifiers();
    return tokens.Any(m => m.IsKind(SyntaxKind.PublicKeyword) || m.IsKind(SyntaxKind.ProtectedKeyword))
        || node.Parent is InterfaceDeclarationSyntax && !tokens.Any(m => m.IsKind(SyntaxKind.PrivateKeyword));
}
static string Clean(string text) =>
    new string(
        text.Where(c =>
                System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)
                != System.Globalization.UnicodeCategory.Format
            )
            .ToArray()
    );
static string Normalize(string text)
{
    text = Clean(text).Replace("global::", "").Replace("?", "");
    var aliases = new Dictionary<string, string>
    {
        { "bool", "Boolean" },
        { "byte", "Byte" },
        { "sbyte", "SByte" },
        { "char", "Char" },
        { "short", "Int16" },
        { "ushort", "UInt16" },
        { "int", "Int32" },
        { "uint", "UInt32" },
        { "long", "Int64" },
        { "ulong", "UInt64" },
        { "float", "Single" },
        { "double", "Double" },
        { "string", "String" },
        { "object", "Object" },
        { "void", "Void" },
        { "RuntimeType", "Type" },
    };
    text = Regex.Replace(text, @"\b\w+\b", m => aliases.GetValueOrDefault(m.Value, m.Value));
    text = Regex.Replace(text, @"\b(?:[A-Za-z_]\w*\.)+([A-Za-z_]\w*)", m => m.Groups[1].Value);
    return Regex.Replace(text, @"\s+", "");
}

record Input(string Label, string[] Files, string[]? Symbols);

record Entry(
    string Label,
    string File,
    int Line,
    string Owner,
    string Name,
    string Kind,
    int Arity,
    string[] Parameters,
    string Return,
    string Modifiers,
    string? Constant,
    string?[] Defaults,
    object? Accessors,
    bool Native,
    string[] Calls
);

static class SyntaxExtensions
{
    public static SyntaxTokenList Modifiers(this MemberDeclarationSyntax node) =>
        node switch
        {
            BaseTypeDeclarationSyntax n => n.Modifiers,
            BaseMethodDeclarationSyntax n => n.Modifiers,
            BasePropertyDeclarationSyntax n => n.Modifiers,
            BaseFieldDeclarationSyntax n => n.Modifiers,
            DelegateDeclarationSyntax n => n.Modifiers,
            _ => default,
        };
}
