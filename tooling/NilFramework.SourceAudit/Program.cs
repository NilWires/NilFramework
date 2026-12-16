using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

if (args.Length == 2 && args[0] == "layout")
{
    string source = File.ReadAllText(args[1]);
    // Consumers use Python character offsets. Reject supplementary characters
    // rather than silently exposing incompatible UTF-16 offsets.
    if (source.Any(char.IsSurrogate))
        throw new ArgumentException("Layout input must contain BMP characters only.");
    var tree = CSharpSyntaxTree.ParseText(
        source,
        new CSharpParseOptions(
            LanguageVersion.Latest,
            preprocessorSymbols: new[] { "DEBUG", "TRACE", "NANOFRAMEWORK_1_0" }
        )
    );
    var errors = tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length != 0)
        throw new ArgumentException(string.Join("\n", errors.Select(e => e.ToString())));
    object Span(SyntaxNode node) => new { start = node.SpanStart, end = node.Span.End };
    var classes = tree.GetRoot()
        .DescendantNodes()
        .OfType<ClassDeclarationSyntax>()
        .Select(c => new
        {
            name = c.Identifier.ValueText,
            span = Span(c),
            close = c.CloseBraceToken.SpanStart,
            fields = c
                .Members.OfType<FieldDeclarationSyntax>()
                .Select(f => new
                {
                    span = Span(f),
                    type = Span(f.Declaration.Type),
                    names = f.Declaration.Variables.Select(v => v.Identifier.ValueText),
                }),
            methods = c
                .Members.OfType<MethodDeclarationSyntax>()
                .Select(m => new
                {
                    name = m.Identifier.ValueText,
                    span = Span(m),
                    body = m.Body == null ? null : Span(m.Body),
                    loops = m.DescendantNodes()
                        .OfType<WhileStatementSyntax>()
                        .Select(w => new
                        {
                            span = Span(w),
                            condition = Span(w.Condition),
                            body = Span(w.Statement),
                            continues = w.DescendantNodes()
                                .OfType<ContinueStatementSyntax>()
                                .Where(s =>
                                    s.Ancestors()
                                        .First(n =>
                                            n
                                                is WhileStatementSyntax
                                                    or ForStatementSyntax
                                                    or ForEachStatementSyntax
                                                    or DoStatementSyntax
                                        ) == w
                                )
                                .Select(Span),
                        }),
                }),
        });
    Console.WriteLine(
        JsonSerializer.Serialize(
            new
            {
                format = 1,
                offsets = "BMP characters",
                classes,
            }
        )
    );
    return 0;
}

if (args.Length == 3 && args[0] == "compare-il")
{
    string[] Snapshot(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        return reader
            .MethodDefinitions.Select(handle =>
            {
                var method = reader.GetMethodDefinition(handle);
                string body =
                    method.RelativeVirtualAddress == 0
                        ? "native-or-abstract"
                        : Convert.ToHexString(
                            SHA256.HashData(pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes()!)
                        );
                return MetadataTokens.GetToken(handle).ToString("x8")
                    + ":"
                    + reader.GetString(method.Name)
                    + ":"
                    + body;
            })
            .ToArray();
    }
    var left = Snapshot(args[1]);
    var right = Snapshot(args[2]);
    bool equal = left.SequenceEqual(right);
    Console.WriteLine(JsonSerializer.Serialize(new { equal, methodCount = left.Length }));
    return equal ? 0 : 1;
}

if (args.Length == 2 && args[0] == "entry")
{
    using var stream = File.OpenRead(args[1]);
    using var pe = new PEReader(stream);
    var reader = pe.GetMetadataReader();
    int token = pe.PEHeaders.CorHeader?.EntryPointTokenOrRelativeVirtualAddress ?? 0;
    string Name(TypeDefinitionHandle handle)
    {
        var type = reader.GetTypeDefinition(handle);
        var parent = type.GetDeclaringType();
        return parent.IsNil
            ? string.Join(
                ".",
                new[] { reader.GetString(type.Namespace), reader.GetString(type.Name) }.Where(s => s.Length != 0)
            )
            : Name(parent) + "." + reader.GetString(type.Name);
    }
    string? entry = null;
    if (token != 0 && MetadataTokens.EntityHandle(token).Kind == HandleKind.MethodDefinition)
    {
        var method = reader.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(token));
        entry = Name(method.GetDeclaringType()) + "." + reader.GetString(method.Name);
    }
    if (entry == null)
    {
        var candidates = new List<string>();
        foreach (var typeHandle in reader.TypeDefinitions)
        foreach (var handle in reader.GetTypeDefinition(typeHandle).GetMethods())
        {
            var method = reader.GetMethodDefinition(handle);
            if (
                reader.GetString(method.Name) == "Main"
                && (method.Attributes & System.Reflection.MethodAttributes.Static) != 0
            )
                candidates.Add(Name(typeHandle) + ".Main");
        }
        if (candidates.Count == 1)
            entry = candidates[0];
    }
    Console.WriteLine(JsonSerializer.Serialize(new { entry }));
    return 0;
}
if (args.Length != 3 || args[0] != "syntax")
    return 2;
string root = Path.GetFullPath(args[1]);
var files = JsonSerializer.Deserialize<string[]>(File.ReadAllText(args[2]))!;
var rows = new List<object>();
foreach (string file in files)
{
    string path = Path.GetFullPath(Path.Combine(root, file));
    if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        throw new Exception("Source path escaped snapshot");
    if (Path.GetExtension(file) != ".cs")
        continue;
    var checks = new List<object>();
    foreach (string configuration in new[] { "Debug", "Release" })
    foreach (bool nanoFramework in new[] { false, true })
    {
        var symbols = (configuration == "Debug" ? new[] { "DEBUG", "TRACE" } : new[] { "TRACE" })
            .Concat(nanoFramework ? new[] { "NANOFRAMEWORK_1_0" } : Array.Empty<string>())
            .ToArray();
        var options = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: symbols);
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path), options, path);
        var errors = tree.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => new
            {
                id = d.Id,
                message = d.GetMessage(),
                line = d.Location.GetLineSpan().StartLinePosition.Line + 1,
            })
            .ToArray();
        checks.Add(
            new
            {
                configuration,
                profile = nanoFramework ? "nanoFramework" : "desktop",
                symbols,
                errors,
            }
        );
    }
    rows.Add(new { file, checks });
}
Console.WriteLine(JsonSerializer.Serialize(rows));
return 0;
