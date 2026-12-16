using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Host-only opt-in projection. Never changes runtime headers or installs a loader.
// The generated facade has distinct type identities; it is not full reflection.
internal static class ClosedAttributes
{
    static string Hash(string p) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p)));

    static string Q(string s) => JsonSerializer.Serialize(s);

    static string T(TypeReference t) => "global::" + t.FullName.Replace('/', '.');

    static string Value(CustomAttributeArgument a, int depth = 0)
    {
        if (depth > 8)
            throw new InvalidOperationException("Attribute nesting exceeds 8.");
        if (a.Value == null)
            return "null";
        if (a.Value is CustomAttributeArgument boxed)
            return Value(boxed, depth + 1);
        if (a.Value is CustomAttributeArgument[] bounded && bounded.Length > 256)
            throw new InvalidOperationException("Attribute array exceeds 256 elements.");
        if (a.Value is CustomAttributeArgument[] array)
            return "new "
                + T(((ArrayType)a.Type).ElementType)
                + "[]{"
                + string.Join(",", array.Select(x => Value(x, depth + 1)))
                + "}";
        if (a.Value is string text)
        {
            if (text.Length > 4096)
                throw new InvalidOperationException("Attribute string exceeds 4096 characters.");
            return Q(text);
        }
        if (a.Value is bool b)
            return b ? "true" : "false";
        if (a.Value is char c)
            return "(char)" + ((int)c).ToString(CultureInfo.InvariantCulture);
        if (a.Value is TypeReference)
            throw new InvalidOperationException("Type-valued attributes require an explicit extension.");
        string literal = Convert.ToString(a.Value, CultureInfo.InvariantCulture)!;
        string suffix = a.Type.FullName switch
        {
            "System.UInt32" => "u",
            "System.Int64" => "L",
            "System.UInt64" => "UL",
            "System.Single" => "f",
            "System.Double" => "d",
            _ => "",
        };
        if (a.Type.FullName is "System.Single" or "System.Double" && !double.IsFinite(Convert.ToDouble(a.Value)))
            throw new InvalidOperationException("Nonfinite attribute constants need explicit encoding.");
        return "(" + T(a.Type) + ")(" + literal + suffix + ")";
    }

    static string Argument(CustomAttributeArgument a, int depth = 0)
    {
        if (a.Value is CustomAttributeArgument[] bounded && bounded.Length > 256)
            throw new InvalidOperationException("Attribute argument array exceeds 256 elements.");
        if (depth > 8)
            throw new InvalidOperationException("Attribute argument nesting exceeds 8.");
        if (a.Value is CustomAttributeArgument boxed)
            return Argument(boxed, depth + 1);
        string value = a.Value is CustomAttributeArgument[] array
            ? "new Argument[]{" + string.Join(",", array.Select(x => Argument(x, depth + 1))) + "}"
            : Value(a, depth);
        return "new Argument(typeof(" + T(a.Type) + ")," + value + ")";
    }

    public static void Generate(string input, string policyPath, string output)
    {
        if (
            new[] { output, output + ".json" }.Any(File.Exists)
            || StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(input), Path.GetFullPath(output))
        )
            throw new InvalidOperationException("Use new generated outputs.");
        using var policy = JsonDocument.Parse(File.ReadAllText(policyPath));
        var spec = policy.RootElement;
        if (
            spec.EnumerateObject().Select(p => p.Name).Distinct().Count() != spec.EnumerateObject().Count()
            || spec.EnumerateObject().Select(p => p.Name).Except(new[] { "format", "inputSha256", "types" }).Any()
            || spec.GetProperty("format").GetInt32() != 1
            || spec.GetProperty("inputSha256").GetString() != Hash(input)
        )
            throw new InvalidOperationException("Closed attribute input hash/schema mismatch.");
        using var image = AssemblyDefinition.ReadAssembly(input);
        var roots = spec.GetProperty("types").EnumerateArray().Select(x => x.GetString()!).ToArray();
        if (roots.Any(string.IsNullOrWhiteSpace))
            throw new InvalidOperationException("Closed roots must have names.");
        if (roots.Length == 0 || roots.Length > 32 || roots.Distinct().Count() != roots.Length)
            throw new InvalidOperationException("Specify 1..32 unique closed roots.");
        var members = new List<(string Name, CustomAttribute[] Attributes, string Display)>();
        var selections = new List<(TypeDefinition Type, int Id, int[] Methods, int[] Fields)>();
        int Add(string name, IEnumerable<CustomAttribute> attrs, string? display = null)
        {
            var attributes = attrs.ToArray();
            if (members.Count >= 512 || attributes.Length > 32)
                throw new InvalidOperationException("Closed metadata exceeds 512 members or 32 attributes per member.");
            int id = members.Count;
            members.Add((name, attributes, display ?? name));
            return id;
        }
        foreach (string name in roots)
        {
            var type = image.MainModule.GetTypes().SingleOrDefault(t => t.FullName == name)
                ?? throw new InvalidOperationException("Unknown closed root: " + name);
            if (!type.IsPublic || type.HasGenericParameters || type.BaseType?.FullName != "System.Object")
                throw new InvalidOperationException("Closed root must be a public direct Object subclass.");
            int id = Add(type.Name, type.CustomAttributes);
            if (type.Methods.Any(m => m.IsPublic && m.IsVirtual))
                throw new InvalidOperationException("Virtual override reflection requires an explicit extension.");
            int[] methods = type
                .Methods.Where(m => m.IsPublic && !m.IsConstructor)
                .Select(m => Add(m.Name, m.CustomAttributes))
                .Concat(
                    new[] { "GetType", "ToString", "GetHashCode", "Equals" }
                        .Where(n => !type.Methods.Any(m => m.IsPublic && m.Name == n))
                        .Select(n => Add(n, Array.Empty<CustomAttribute>()))
                )
                .ToArray();
            int[] fields = type
                .Fields.Where(f => f.IsPublic)
                .Select(f => Add(f.Name, f.CustomAttributes, f.FieldType.Name + " " + f.Name))
                .ToArray();
            selections.Add((type, id, methods, fields));
        }
        string source =
            "using System;[assembly:NilFramework.ClosedReflection.InputHashAttribute("
            + Q(Hash(input))
            + ")]namespace NilFramework.ClosedReflection {public sealed class InputHashAttribute:Attribute {public InputHashAttribute(string hash){}}public class AttributeBase {}public class Member {internal readonly int Id;public string Name {get;}public Member(int id,string name){Id=id;Name=name;}public override string ToString()=>Metadata.Display(this);}public sealed class Method:Member {public Method(int id,string name):base(id,name){}}public sealed class Field:Member {public Field(int id,string name):base(id,name){}}public struct Argument {public Type ArgumentType {get;}public object Value {get;}public Argument(Type type,object value){ArgumentType=type;Value=value;}}public sealed class Data {public Type AttributeType {get;}public global::System.Collections.Generic.IList<Argument> ConstructorArguments {get;}public Data(Type type,Argument[] args){AttributeType=type;ConstructorArguments=args;}}public static class Metadata {";
        source +=
            "public static string Display(object value){if(value==null)throw new NullReferenceException();var m=value as Member;if(m==null)return value.ToString();switch(m.Id){";
        for (int i = 0; i < members.Count; i++)
            source += "case " + i + ":return " + Q(members[i].Display) + ";";
        source += "default:throw new ArgumentException();}}";
        source +=
            "public static bool Same(object left,object right)=>object.ReferenceEquals(left,right);public static bool Different(object left,object right)=>!object.ReferenceEquals(left,right);";
        source +=
            "public static string Name(object value){if(value==null)throw new NullReferenceException();var m=value as Member;return m!=null?m.Name:((Type)value).Name;}";
        source +=
            "public static object[] Attributes(object value,bool inherit){if(value==null)throw new NullReferenceException();var m=value as Member;if(m!=null)return ById(m.Id);var t=(Type)value;";
        foreach (var root in selections)
            source += "if(t==typeof(" + T(root.Type) + "))return ById(" + root.Id + ");";
        source += "throw new NotSupportedException(\"Type is outside closed attribute metadata.\");}";
        source += "public static Method[] Methods(Type t){if(t==null)throw new NullReferenceException();";
        foreach (var root in selections)
        {
            source +=
                "if(t==typeof("
                + T(root.Type)
                + "))return new Method[]{"
                + string.Join(",", root.Methods.Select(id => "new Method(" + id + "," + Q(members[id].Name) + ")"))
                + "};";
        }
        source += "throw new NotSupportedException(\"Type is outside closed member metadata.\");}";
        source += "public static Field[] Fields(Type t){if(t==null)throw new NullReferenceException();";
        foreach (var root in selections)
            source +=
                "if(t==typeof("
                + T(root.Type)
                + "))return new Field[]{"
                + string.Join(",", root.Fields.Select(id => "new Field(" + id + "," + Q(members[id].Name) + ")"))
                + "};";
        source += "throw new NotSupportedException(\"Type is outside closed field metadata.\");}";
        source +=
            "public static global::System.Collections.Generic.IList<Data> AttributeData(object value){if(value==null)throw new NullReferenceException();var m=value as Member;if(m==null)throw new NotSupportedException(\"Only closed members have attribute data.\");switch(m.Id){";
        for (int i = 0; i < members.Count; i++)
            source +=
                "case "
                + i
                + ":return new Data[]{"
                + string.Join(
                    ",",
                    members[i]
                        .Attributes.Select(a =>
                            "new Data(typeof("
                            + T(a.AttributeType)
                            + "),new Argument[]{"
                            + string.Join(",", a.ConstructorArguments.Select(x => Argument(x)))
                            + "})"
                        )
                )
                + "};";
        source += "default:throw new ArgumentException();}}";
        source +=
            "public static Field FindField(Type t,string name){if(t==null)throw new NullReferenceException();if(name==null)throw new ArgumentNullException(\"name\");";
        foreach (var root in selections)
        {
            source += "if(t==typeof(" + T(root.Type) + ")){";
            foreach (int id in root.Fields)
                source +=
                    "if(name==" + Q(members[id].Name) + ")return new Field(" + id + "," + Q(members[id].Name) + ");";
            source += "return null;}";
        }
        source += "throw new NotSupportedException(\"Type is outside closed field metadata.\");}";
        source += "static object[] ById(int id){switch(id){";
        for (int i = 0; i < members.Count; i++)
        {
            var attrs = members[i].Attributes;
            foreach (var attr in attrs)
                if (
                    attr.HasFields
                    || attr.HasProperties
                    || attr.Constructor.DeclaringType.Scope != image.MainModule
                        && !image.MainModule.GetTypes().Any(t => t.FullName == attr.AttributeType.FullName)
                )
                    throw new InvalidOperationException(
                        "Attribute constructor/named arguments outside selected metadata: "
                            + attr.AttributeType.FullName
                    );
            source +=
                "case "
                + i
                + ":return new object[]{"
                + string.Join(
                    ",",
                    attrs.Select(a =>
                        "new "
                        + T(a.AttributeType)
                        + "("
                        + string.Join(",", a.ConstructorArguments.Select(x => Value(x)))
                        + ")"
                    )
                )
                + "};";
        }
        source += "default:throw new ArgumentException(\"Unknown member metadata.\");}}}}";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output, source);
        File.WriteAllText(
            output + ".json",
            JsonSerializer.Serialize(
                new
                {
                    input,
                    inputSha256 = Hash(input),
                    roots,
                    members = members.Select(m => new
                    {
                        m.Name,
                        attributes = m.Attributes.Select(a => a.AttributeType.FullName),
                    }),
                },
                new JsonSerializerOptions { WriteIndented = true }
            )
        );
    }

    public static void Lower(string input, string helper, string output)
    {
        if (
            StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(input), Path.GetFullPath(output))
            || StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(helper), Path.GetFullPath(output))
            || new[] { output, Path.ChangeExtension(output, ".pdb"), output + ".reflection.json" }.Any(File.Exists)
        )
            throw new InvalidOperationException("Use a new output image.");
        string inputHash = Hash(input),
            helperHash = Hash(helper);
        bool symbols = File.Exists(Path.ChangeExtension(input, ".pdb"));
        using var image = AssemblyDefinition.ReadAssembly(input, new ReaderParameters { ReadSymbols = symbols });
        using var support = AssemblyDefinition.ReadAssembly(helper);
        if (
            image.Name.HasPublicKey
            || !image.MainModule.Attributes.HasFlag(ModuleAttributes.ILOnly)
            || image.Modules.Count != 1
        )
            throw new InvalidOperationException("Closed lowering requires an unsigned single-module IL image.");
        var provenance = support
            .CustomAttributes.Where(a => a.AttributeType.FullName == "NilFramework.ClosedReflection.InputHashAttribute")
            .ToArray();
        if (
            provenance.Length != 1
            || provenance[0].ConstructorArguments.Count != 1
            || provenance[0].ConstructorArguments[0].Value as string != Hash(input)
        )
            throw new InvalidOperationException("Closed metadata helper input hash mismatch.");
        var module = image.MainModule;
        var api = support.MainModule.GetType("NilFramework.ClosedReflection.Metadata");
        TypeDefinition Find(string n) => support.MainModule.GetType("NilFramework.ClosedReflection." + n);
        var types = new Dictionary<string, TypeDefinition>
        {
            { "System.Reflection.MemberInfo", Find("Member") },
            { "System.Reflection.MethodInfo", Find("Method") },
            { "System.Reflection.FieldInfo", Find("Field") },
            { "System.Attribute", Find("AttributeBase") },
            { "System.Reflection.CustomAttributeData", Find("Data") },
            { "System.Reflection.CustomAttributeTypedArgument", Find("Argument") },
        };
        TypeReference Map(TypeReference t)
        {
            if (t is GenericInstanceType g)
            {
                var mapped = new GenericInstanceType(Map(g.ElementType));
                foreach (var arg in g.GenericArguments)
                    mapped.GenericArguments.Add(Map(arg));
                return mapped;
            }
            if (t is ArrayType a)
                return new ArrayType(Map(a.ElementType), a.Rank);
            return types.TryGetValue(t.FullName, out var target) ? module.ImportReference(target) : t;
        }
        int changes = 0;
        foreach (var type in module.GetTypes())
        {
            if (type.BaseType != null)
                type.BaseType = Map(type.BaseType);
            foreach (var f in type.Fields)
                f.FieldType = Map(f.FieldType);
            foreach (var method in type.Methods)
            {
                method.ReturnType = Map(method.ReturnType);
                foreach (var p in method.Parameters)
                    p.ParameterType = Map(p.ParameterType);
                if (!method.HasBody)
                    continue;
                foreach (var v in method.Body.Variables)
                    v.VariableType = Map(v.VariableType);
                foreach (var ins in method.Body.Instructions)
                {
                    if (ins.Operand is MethodReference call)
                    {
                        if (call is GenericInstanceMethod generic)
                        {
                            var mapped = new GenericInstanceMethod(generic.ElementMethod);
                            foreach (var arg in generic.GenericArguments)
                                mapped.GenericArguments.Add(Map(arg));
                            ins.Operand = call = mapped;
                        }
                        if (call.DeclaringType.FullName == "System.Attribute" && call.Name == ".ctor")
                        {
                            ins.Operand = module.ImportReference(
                                Find("AttributeBase").Methods.Single(m => m.IsConstructor)
                            );
                            changes++;
                            continue;
                        }
                        if (
                            call.DeclaringType.FullName
                            is "System.Reflection.CustomAttributeData"
                                or "System.Reflection.CustomAttributeTypedArgument"
                        )
                        {
                            string target =
                                call.DeclaringType.FullName == "System.Reflection.CustomAttributeData"
                                    ? "Data"
                                    : "Argument";
                            if (
                                call.Name
                                    is not (
                                        "get_AttributeType"
                                        or "get_ConstructorArguments"
                                        or "get_ArgumentType"
                                        or "get_Value"
                                    )
                                || call.Parameters.Count != 0
                            )
                                throw new InvalidOperationException(
                                    "Unsupported closed attribute data member: " + call.FullName
                                );
                            ins.Operand = module.ImportReference(Find(target).Methods.Single(m => m.Name == call.Name));
                            changes++;
                            continue;
                        }
                        string? name = call.DeclaringType.FullName
                            is "System.Type"
                                or "System.Reflection.MemberInfo"
                                or "System.Reflection.MethodInfo"
                                or "System.Reflection.FieldInfo"
                            ? call.Name switch
                            {
                                "ToString" when call.Parameters.Count == 0 => "Display",
                                "op_Equality" => "Same",
                                "op_Inequality" => "Different",
                                "get_Name" => "Name",
                                "GetCustomAttributes"
                                    when call.Parameters.Count == 1
                                        && call.Parameters[0].ParameterType.FullName == "System.Boolean" =>
                                    "Attributes",
                                "GetMethods" when call.Parameters.Count == 0 => "Methods",
                                "GetFields" when call.Parameters.Count == 0 => "Fields",
                                "GetCustomAttributesData" when call.Parameters.Count == 0 => "AttributeData",
                                "GetField"
                                    when call.Parameters.Count == 1
                                        && call.Parameters[0].ParameterType.FullName == "System.String" => "FindField",
                                _ => null,
                            }
                            : null;
                        if (name != null)
                        {
                            ins.OpCode = OpCodes.Call;
                            ins.Operand = module.ImportReference(api.Methods.Single(m => m.Name == name));
                            changes++;
                        }
                        else if (call.DeclaringType is GenericInstanceType)
                        {
                            var mapped = new MethodReference(call.Name, Map(call.ReturnType), Map(call.DeclaringType))
                            {
                                HasThis = call.HasThis,
                                ExplicitThis = call.ExplicitThis,
                                CallingConvention = call.CallingConvention,
                            };
                            foreach (var parameter in call.Parameters)
                                mapped.Parameters.Add(new ParameterDefinition(Map(parameter.ParameterType)));
                            foreach (var parameter in call.GenericParameters)
                                mapped.GenericParameters.Add(new GenericParameter(parameter.Name, mapped));
                            ins.Operand = mapped;
                        }
                    }
                    else if (ins.Operand is TypeReference token)
                        ins.Operand = Map(token);
                }
            }
        }
        var bridges = module
            .GetTypes()
            .SelectMany(t => t.Methods)
            .Where(m => m.CustomAttributes.Any(a => a.AttributeType.Name == "ClosedOriginalEntryAttribute"))
            .ToArray();
        if (bridges.Length > 0)
        {
            var entries = module
                .GetTypes()
                .SelectMany(t => t.Methods)
                .Where(m => m.Name == "Main" && m.IsStatic)
                .ToArray();
            if (entries.Length != 1)
                throw new InvalidOperationException("Entry bridge requires one static Main.");
            var main = entries[0];
            if (
                main.ReturnType.FullName != "System.Void"
                || main.Parameters.Count > 1
                || main.Parameters.Count == 1 && main.Parameters[0].ParameterType.FullName != "System.String[]"
            )
                throw new InvalidOperationException("Unsupported Main bridge signature.");
            var export = new MethodDefinition(
                "__NilFrameworkClosedEntry",
                MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
                module.TypeSystem.Void
            );
            main.DeclaringType.Methods.Add(export);
            var code = export.Body.GetILProcessor();
            if (main.Parameters.Count == 1)
            {
                code.Emit(OpCodes.Ldc_I4_0);
                code.Emit(OpCodes.Newarr, module.TypeSystem.String);
            }
            code.Emit(OpCodes.Call, main);
            code.Emit(OpCodes.Ret);
            foreach (var bridge in bridges)
            {
                if (!bridge.IsStatic || bridge.Parameters.Count != 0 || bridge.ReturnType.FullName != "System.Void")
                    throw new InvalidOperationException("Invalid entry bridge marker.");
                bridge.Body = new MethodBody(bridge);
                var il = bridge.Body.GetILProcessor();
                il.Emit(OpCodes.Call, export);
                il.Emit(OpCodes.Ret);
            }
        }
        if (changes == 0)
            throw new InvalidOperationException("No closed reflection operations found.");
        if (Hash(input) != inputHash || Hash(helper) != helperHash)
            throw new InvalidOperationException("Reflection inputs changed during lowering.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        using var pdb = new MemoryStream();
        using var data = new MemoryStream();
        image.Write(
            data,
            new WriterParameters
            {
                WriteSymbols = symbols,
                SymbolStream = symbols ? pdb : null,
                SymbolWriterProvider = symbols ? new Mono.Cecil.Cil.PortablePdbWriterProvider() : null,
            }
        );
        File.WriteAllBytes(output, data.ToArray());
        if (symbols)
            File.WriteAllBytes(Path.ChangeExtension(output, ".pdb"), pdb.ToArray());
        File.WriteAllText(
            output + ".reflection.json",
            JsonSerializer.Serialize(
                new
                {
                    input,
                    inputSha256 = inputHash,
                    inputPdbSha256 = symbols ? Hash(Path.ChangeExtension(input, ".pdb")) : null,
                    helper,
                    helperSha256 = helperHash,
                    output,
                    outputSha256 = Hash(output),
                    outputPdbSha256 = symbols ? Hash(Path.ChangeExtension(output, ".pdb")) : null,
                    changes,
                    runtimeAbi = 5,
                    scope = "explicit closed metadata lowering, no runtime loader",
                }
            )
        );
    }
}
