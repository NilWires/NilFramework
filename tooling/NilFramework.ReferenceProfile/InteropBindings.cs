using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mono.Cecil;

internal static class InteropBindings
{
    public static void Bind(string input, string manifest, string output)
    {
        input = Path.GetFullPath(input);
        output = Path.GetFullPath(output);
        if (string.Equals(input, output, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Adapter output must differ from its input.");
        if (
            !string.Equals(Path.GetExtension(output), ".dll", StringComparison.OrdinalIgnoreCase)
            || File.Exists(output)
            || File.Exists(Path.ChangeExtension(output, ".pdb"))
            || File.Exists(output + ".bindings.json")
        )
            throw new InvalidOperationException("Use a new DLL output; existing files are never replaced.");
        using var policy = JsonDocument.Parse(File.ReadAllText(manifest));
        var root = policy.RootElement;
        if (
            root.EnumerateObject()
                .Select(p => p.Name)
                .Except(new[] { "format", "inputSha256", "nativeVersion", "bindings" })
                .Any()
            || root.GetProperty("format").GetInt32() != 1
        )
            throw new InvalidOperationException("Unsupported binding manifest.");
        string originalHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(input)));
        if (root.GetProperty("inputSha256").GetString() != originalHash)
            throw new InvalidOperationException("InternalCall adapter input hash mismatch.");
        bool symbols = File.Exists(Path.ChangeExtension(input, ".pdb"));
        string? inputPdbHash = symbols
            ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.ChangeExtension(input, ".pdb"))))
            : null;
        using var image = AssemblyDefinition.ReadAssembly(input, new ReaderParameters { ReadSymbols = symbols });
        if (
            image.Name.HasPublicKey
            || image.Modules.Count != 1
            || (image.MainModule.Attributes & ModuleAttributes.ILOnly) == 0
            || image.CustomAttributes.Any(a =>
                a.AttributeType.FullName == "System.Runtime.CompilerServices.ReferenceAssemblyAttribute"
            )
        )
            throw new InvalidOperationException("Supply an unsigned single-module managed implementation assembly.");
        var versions = image
            .CustomAttributes.Where(a =>
                a.AttributeType.FullName == "System.Reflection.AssemblyNativeVersionAttribute"
                || a.AttributeType.FullName == "nanoFramework.Runtime.Native.AssemblyNativeVersionAttribute"
            )
            .ToArray();
        string expected = root.GetProperty("nativeVersion").GetString() ?? "";
        if (
            versions.Length != 1
            || versions[0].ConstructorArguments.Count != 1
            || versions[0].ConstructorArguments[0].Value as string != expected
        )
            throw new InvalidOperationException("Native version metadata mismatch.");
        var methods = image
            .MainModule.GetTypes()
            .SelectMany(t => t.Methods)
            .Where(m => m.IsInternalCall)
            .ToDictionary(m => m.FullName, StringComparer.Ordinal);
        var rows = root.GetProperty("bindings").EnumerateArray().ToArray();
        if (methods.Count == 0 || rows.Length != methods.Count)
            throw new InvalidOperationException("Every InternalCall must have an explicit nonempty binding set.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var module = new ModuleReference("nilframework");
        image.MainModule.ModuleReferences.Add(module);
        string[] numeric =
        {
            "System.Boolean",
            "System.Byte",
            "System.SByte",
            "System.Int16",
            "System.UInt16",
            "System.Char",
            "System.Int32",
            "System.UInt32",
            "System.Int64",
            "System.UInt64",
            "System.Single",
            "System.Double",
            "System.IntPtr",
            "System.UIntPtr",
        };
        bool Scalar(TypeReference t) => numeric.Contains(t.FullName);
        bool Argument(TypeReference t) =>
            Scalar(t)
            || t is ArrayType a && a.IsVector && Scalar(a.ElementType)
            || t is ByReferenceType b && Scalar(b.ElementType);
        foreach (var row in rows)
        {
            if (row.EnumerateObject().Select(p => p.Name).Except(new[] { "method", "symbol" }).Any())
                throw new InvalidOperationException("Unsupported binding row.");
            string name = row.GetProperty("method").GetString() ?? "",
                symbol = row.GetProperty("symbol").GetString() ?? "";
            if (!seen.Add(name) || !methods.TryGetValue(name, out var method))
                throw new InvalidOperationException("Missing/duplicate InternalCall binding: " + name);
            if (
                !Regex.IsMatch(symbol, @"^[A-Za-z_][A-Za-z0-9_]*$")
                || symbol.StartsWith("ha_", StringComparison.Ordinal)
            )
                throw new InvalidOperationException("Invalid/reserved native symbol.");
            if (
                !method.IsStatic
                || method.IsConstructor
                || method.CallingConvention != MethodCallingConvention.Default
                || method.HasGenericParameters
                || method.DeclaringType.HasGenericParameters
                || method.IsPInvokeImpl
                || method.HasBody
                || (method.ReturnType.FullName != "System.Void" && !Scalar(method.ReturnType))
                || method.Parameters.Any(p => !Argument(p.ParameterType))
            )
                throw new InvalidOperationException(
                    "InternalCall adapter requires an explicit static scalar/primitive buffer C ABI: " + name
                );
            method.IsInternalCall = false;
            method.IsPInvokeImpl = true;
            method.IsPreserveSig = true;
            method.PInvokeInfo = new PInvokeInfo(PInvokeAttributes.CallConvCdecl, symbol, module);
        }
        if (seen.Count != methods.Count)
            throw new InvalidOperationException("Every InternalCall must have an explicit binding.");
        using var bytes = new MemoryStream();
        using var pdb = new MemoryStream();
        image.Write(
            bytes,
            new WriterParameters
            {
                WriteSymbols = symbols,
                SymbolStream = symbols ? pdb : null,
                SymbolWriterProvider = symbols ? new Mono.Cecil.Cil.PortablePdbWriterProvider() : null,
            }
        );
        if (
            Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(input))) != originalHash
            || (
                symbols
                && Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.ChangeExtension(input, ".pdb"))))
                    != inputPdbHash
            )
        )
            throw new InvalidOperationException("Input changed during adaptation.");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllBytes(output, bytes.ToArray());
        if (symbols)
            File.WriteAllBytes(Path.ChangeExtension(output, ".pdb"), pdb.ToArray());
        File.WriteAllText(
            output + ".bindings.json",
            JsonSerializer.Serialize(
                new
                {
                    format = 1,
                    runtimeAbi = 5,
                    input,
                    inputSha256 = originalHash,
                    inputPdbSha256 = inputPdbHash,
                    output,
                    outputPdbSha256 = symbols ? Convert.ToHexStringLower(SHA256.HashData(pdb.ToArray())) : null,
                    outputSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes.ToArray())),
                    nativeVersion = expected,
                    bindings = rows,
                    originalModified = false,
                    scope = "Explicit C ABI adapter; nanoCLR native assembly binaries are not loaded.",
                },
                new JsonSerializerOptions { WriteIndented = true }
            )
        );
    }
}
