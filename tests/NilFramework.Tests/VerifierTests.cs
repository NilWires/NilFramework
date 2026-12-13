using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using NilFramework.Compiler;

internal static class VerifierTests
{
    public static void Run(string output)
    {
        // Deliberately malformed IL cannot be expressed by ordinary C#.
        Reject("Underflow", [0x26, 0x16, 0x2a], "underflow");
        Reject("InvalidBranch", [0x2b, 0xff, 0x16, 0x2a], "branch target");
        Reject("SwitchNegativeCount", [0x16, 0x45, 0xff, 0xff, 0xff, 0xff], "switch table");
        Reject("SwitchTruncated", [0x16, 0x45, 0x02, 0, 0, 0, 0, 0, 0, 0], "switch table");
        Reject("SwitchInvalidTarget", [0x16, 0x45, 0x01, 0, 0, 0, 0xff, 0xff, 0xff, 0x7f, 0x16, 0x2a], "switch target");
        Reject("SwitchMiddleOfInstruction", [0x16, 0x45, 0x01, 0, 0, 0, 0x01, 0, 0, 0, 0x20, 0, 0, 0, 0, 0x2a], "branch target");
        Reject("FallsOff", [0x00], "outside method");
        Reject("ExtraReturnValue", [0x16, 0x17, 0x2a], "Nonempty stack");
        // Two paths reach IL_0005 with different evaluation stack heights.
        Reject("JoinMismatch", [0x16, 0x2d, 0x02, 0x17, 0x00, 0x16, 0x2a], "Stack");
        Reject("BadLocal", [0x06, 0x2a], "variable index");
        Reject("ReferenceArithmetic", [0x14, 0x16, 0x58, 0x2a], "type mismatch", true);
        Reject("StaticCallvirt", [0x6f, 0x01, 0x00, 0x00, 0x06, 0x2a], "instance");
        Reject("StaticVirtualPointer", [0x14,0xfe,0x07,1,0,0,6,0x26,0x16,0x2a], "instance method", true);
        Reject("RethrowOutsideCatch", [0xfe, 0x1a], "rethrow outside catch", true);
        Reject("EndFinallyOutsideHandler", [0xdc], "endfinally outside finally", true);
        Reject("ReadOnlyWrongOpcode", [0xfe,0x1e,0x16,0x2a], "immediately precede ldelema", true);
        // Run(int[] array): readonly array addresses cannot be used to mutate storage.
        Reject("ReadOnlyStore", [0x02,0x16,0xfe,0x1e,0x8f,1,0,0,1,0x17,0x54,0x16,0x2a], "readonly", true, true);
        // Branch to ldelema skips readonly., which would otherwise grant a writable alias.
        Reject("ReadOnlySplit", [0x02,0x16,0x2b,0x02,0xfe,0x1e,0x8f,1,0,0,1,0x26,0x16,0x2a], "split readonly", true, true);
        Reject("RecursiveValueLayout",[0x16,0x2a],"Recursive value/base type layout",true,recursiveValue:true);
        string escape=Path.Combine(output,"StackEscape.dll");
        WriteAssembly(escape,[0x0f,0x00,0x2a],true,true);
        using (var compiler=new AotCompiler(escape,true)) {
            try { compiler.Compile("Test.Run"); throw new Exception("Accepted stack byref escape"); }
            catch (CompilationException ex) { if (!ex.Message.Contains("escapes method stack")) throw; Console.WriteLine("PASS verifier rejects byref stack escape"); }
        }
        void Reject(string name, byte[] il, string expected, bool objects = false, bool arrayArgument = false, bool recursiveValue=false)
        {
            string path = Path.Combine(output, name + ".dll");
            WriteAssembly(path, il, arrayArgument:arrayArgument,recursiveValue:recursiveValue);
            using var compiler = new AotCompiler(path, objects);
            try { compiler.Compile("Test.Run"); throw new Exception("Accepted malformed IL: " + name); }
            catch (CompilationException ex)
            {
                if (!ex.Message.Contains(expected, StringComparison.OrdinalIgnoreCase)) throw;
                Console.WriteLine($"PASS verifier {name}: {ex.Message}");
            }
        }
    }

    private static void WriteAssembly(string path, byte[] il, bool byrefReturn=false, bool argument=false, bool arrayArgument=false, bool recursiveValue=false)
    {
        var metadata = new MetadataBuilder();
        metadata.AddModule(0, metadata.GetOrAddString("Verifier"), metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
        metadata.AddAssembly(metadata.GetOrAddString("Verifier"), new Version(1, 0), default, default, 0, AssemblyHashAlgorithm.None);
        TypeReferenceHandle valueBase=default;
        if(arrayArgument || recursiveValue){
            var core=metadata.AddAssemblyReference(metadata.GetOrAddString("System.Runtime"),new Version(10,0),default,default,0,default);
            valueBase=metadata.AddTypeReference(core,metadata.GetOrAddString("System"),metadata.GetOrAddString(recursiveValue?"ValueType":"Int32"));
        }
        var methods = new BlobBuilder();
        var encoder = new MethodBodyStreamEncoder(methods);
        var instructions = new BlobBuilder();
        instructions.WriteBytes(il);
        var local=recursiveValue?metadata.AddStandaloneSignature(metadata.GetOrAddBlob(new byte[]{0x07,0x01,0x11,0x0c})):default;
        int body = encoder.AddMethodBody(new InstructionEncoder(instructions), maxStack: 8,localVariablesSignature:local,attributes:MethodBodyAttributes.InitLocals);
        var signature = new BlobBuilder();
        new BlobEncoder(signature).MethodSignature().Parameters(argument || arrayArgument ? 1 : 0, ret => ret.Type(byrefReturn).Int32(), parameters => { if (argument) parameters.AddParameter().Type().Int32(); else if(arrayArgument) parameters.AddParameter().Type().SZArray().Int32(); });
        var method = metadata.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.Static,
            MethodImplAttributes.IL, metadata.GetOrAddString("Run"), metadata.GetOrAddBlob(signature), body, MetadataTokens.ParameterHandle(1));
        metadata.AddTypeDefinition(TypeAttributes.NotPublic, default, metadata.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), method);
        metadata.AddTypeDefinition(TypeAttributes.Public, default, metadata.GetOrAddString("Test"), default, MetadataTokens.FieldDefinitionHandle(1), method);
        if(recursiveValue){
            metadata.AddFieldDefinition(FieldAttributes.Public,metadata.GetOrAddString("Self"),metadata.GetOrAddBlob(new byte[]{0x06,0x11,0x0c}));
            metadata.AddTypeDefinition(TypeAttributes.Public|TypeAttributes.Sealed|TypeAttributes.SequentialLayout,default,metadata.GetOrAddString("Recursive"),valueBase,MetadataTokens.FieldDefinitionHandle(1),MetadataTokens.MethodDefinitionHandle(2));
        }
        var builder = new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.ExecutableImage | Characteristics.Dll),
            new MetadataRootBuilder(metadata), methods);
        var image = new BlobBuilder();
        builder.Serialize(image);
        File.WriteAllBytes(path, image.ToArray());
    }
}
