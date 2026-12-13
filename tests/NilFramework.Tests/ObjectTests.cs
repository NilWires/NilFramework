extern alias bringup;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using NilFramework.Compiler;
using bringup::NilFramework.Samples;

internal static class ObjectTests
{
    public static void Run(string tools, string output)
    {
        bool optimizeManaged=Environment.GetEnvironmentVariable("NILFRAMEWORK_TEST_OPTIMIZE")=="1";
        int count = 0;
        var vectors = new List<object>();
        int[] edges = [0, 1, -1, 15, 16, int.MinValue, int.MaxValue];
        string assembly = typeof(ObjectCases).Assembly.Location;
        using (var scalarCompiler = new AotCompiler(assembly))
        {
            try { scalarCompiler.Compile("NilFramework.Samples.ObjectCases.Chain"); throw new Exception("Object profile was enabled implicitly"); }
            catch (CompilationException) { Console.WriteLine("PASS object profile requires explicit opt-in"); }
        }
        string[] objectNames = ["Chain", "NestedArguments", "Cycle", "ReturnedReferences", "NullBranch", "InstanceCall"];
        string[] sequenceNames = ["CovariantStore", "InitializedArrays", "IntArray", "SmallArrays", "ReferenceArray", "JaggedArray", "ArrayCycle", "ArrayArguments", "Utf16Literal", "StringRepeat", "StringFromArray", "StringConcat", "StringSlice", "StringEquality", "StringArray", "StringIdentity", "CharRoundtrip"];
        string[] exceptionNames = ["BasicCatch", "CatchOrder", "EarlyReturn", "NestedFinally", "LoopLeave", "Rethrow", "FinallyReplaces", "FinallyPreserves", "InnerException", "ThrowNull", "CatchBounds", "CatchNull", "Checked", "CheckedMultiply", "CatchStringRange", "CatchOOM", "CatchAll", "TemporaryRoots", "DefaultMessages", "ArgumentNames", "ArgumentInner", "NullMessages", "TemporaryMessage", "ConstructorThrows", "BoundedOOM", "NativeBoundary"];
        string[] languageNames = ["InheritedFields", "VirtualDispatch", "InterfaceDispatch", "UserException", "UserExceptionBase", "StaticInitialization", "StaticFailure", "ByRefLocal", "ByRefField", "ByRefArray", "ByRefReference", "FilterOrder", "FilterThrows", "Casts", "UsingCleanup", "InterfaceCasts", "NewVirtualSlot", "StaticByRef", "DefaultUserException"];
        string[] structNames = ["ValueCopy", "StructByRef", "StructReferences", "NestedStructReferences", "StaticStructReferences"];
        string[] genericNames = ["GenericIntegers", "GenericReferences", "GenericStruct", "GenericClasses", "GenericStatics", "GenericVirtual", "GenericReferenceStruct"];
        string[] compatibilityNames = ["GpioLifecycle", "GpioErrorCleanup", "NativeBuffer"];
        string[] frameNames=["RecursiveFrames","NestedFilterUnwind","FrameOrder","FrameFilterError","CapturedLocal","ReplacedDuringUnwind","StaticFrameFilter"];
        string[] returnNames=["LocalRefReturn","HeapRefReturn","ArrayRefReturn","FinallyRefReturn","GenericRefReturn"];
        string[] boxNames=["BoxedInterface","BoxedDisposable","ValueTypeTest","BoxInteger","BoxPrimitiveTypes","BoxStruct","BoxStructReferences","BoxReferenceIdentity","UnboxNull","StructArray","StructArrayReferences","StructArrayRefReturn","EmptyStructArray"];
        string[] serialNames=["SpanSlices","SpanOverlap","SpanBounds","SpiBytes","SpiWords","SpiCleanup","SpiPinConflict","I2cAtomic","I2cStatuses","I2cBytes","I2cCleanup"];
        string[] serialContracts=serialNames.Where(n => !n.StartsWith("Span")).ToArray();
        foreach (string name in serialNames.Concat(boxNames).Concat(returnNames).Concat(frameNames).Concat(objectNames).Concat(sequenceNames).Concat(exceptionNames).Concat(languageNames).Concat(structNames).Concat(genericNames).Concat(compatibilityNames))
        {
            Type owner = serialNames.Contains(name) ? typeof(SerialCases) : boxNames.Contains(name) ? typeof(BoxArrayCases) : returnNames.Contains(name) ? typeof(ReferenceReturnCases) : frameNames.Contains(name) ? typeof(FrameFilterCases) : compatibilityNames.Contains(name) ? typeof(CompatibilityCases) : genericNames.Contains(name) ? typeof(GenericCases) : structNames.Contains(name) ? typeof(StructCases) : languageNames.Contains(name) ? typeof(LanguageCases) : name == "NativeBoundary" ? typeof(NativeExceptionCases) : objectNames.Contains(name) ? typeof(ObjectCases) : sequenceNames.Contains(name) ? typeof(SequenceCases) : typeof(ExceptionCases);
            string qualified = owner.FullName + "." + name;
            Func<int,int,int> oracle = name switch {
                "SpiBytes" => (a,b) => 500036+((byte)a^0xa5)+((byte)b^0xa5),
                "SpiWords" => (a,b) => ((ushort)a^0xa55a)+((ushort)b^0xa55a),
                "SpiCleanup" => (a,b) => unchecked(148+b),
                "SpiPinConflict" => (a,b) => unchecked(10+b),
                "I2cAtomic" => (a,b) => 4133+(byte)((byte)a+(byte)b+0x20+(a&7))+(byte)((byte)a+(byte)b+0x21+(a&7)),
                "I2cStatuses" => (a,b) => (a&3)==0 ? 400 : (a&3)==1 ? 200 : (a&3)==2 ? 303 : 0,
                "I2cBytes" => (a,b) => unchecked(49+b),
                "I2cCleanup" => (a,b) => unchecked(48+a+b),
                "GpioLifecycle" => (a,b) => unchecked(11+b),
                "GpioErrorCleanup" => (a,b) => unchecked(100+(a&7)+b),
                "NativeBuffer" => (a,b) => unchecked((byte)a+(byte)b+255+(byte)(a+1)+(byte)(b+1)),
                "BoundedOOM" => (a,b) => unchecked(a+b+101),
                "NativeBoundary" => (a,b) => unchecked(((a & 1) == 0 ? b-a : a+b)+10),
                _ => owner.GetMethod(name)!.CreateDelegate<Func<int, int, int>>()
            };
            foreach (string optimization in new[] { "0", "2" })
            {
                string stem = Path.Combine(output, "objects-" + name + optimization);
                using (var compiler = new AotCompiler(assembly, true, 64,optimizeManaged)) File.WriteAllText(stem + ".host.ll", compiler.Compile(qualified));
                using (var compiler = new AotCompiler(assembly, true, 32,optimizeManaged)) File.WriteAllText(stem + ".arm.ll", compiler.Compile(qualified));
                Exec("clang.exe", "--target=x86_64-pc-windows-msvc", "-Wno-override-module", "-O" + optimization, "-c", stem + ".host.ll", "-o", stem + ".obj");
                Exec("clang.exe", "--target=arm-none-eabi", "-mcpu=cortex-m33", "-mthumb", "-mfloat-abi=softfp", "-Wno-override-module", "-O" + optimization, "-c", stem + ".arm.ll", "-o", stem + ".arm.o");
                string dll = stem + ".dll";
                var nativeObjects = new[] { "heap", "strings", "exceptions", "handles", "statics", "unwind", "memory", "arm_memory", "root_bridge", "device_simulator" }.Select(n => Path.Combine(output, n + optimization + ".obj"));
                Exec("lld-link.exe", new[] { "/dll", "/noentry", "/export:ha_entry", "/export:test_context", "/export:test_finish", "/out:" + dll, stem + ".obj" }.Concat(nativeObjects).ToArray());
                nint library = NativeLibrary.Load(dll);
                try
                {
                    var boot = Marshal.GetDelegateForFunctionPointer<Boot>(NativeLibrary.GetExport(library, "test_context"));
                    var finish = Marshal.GetDelegateForFunctionPointer<Finish>(NativeLibrary.GetExport(library, "test_finish"));
                    var actual = Marshal.GetDelegateForFunctionPointer<Entry>(NativeLibrary.GetExport(library, "ha_entry"));
                    foreach (int a in edges)
                        foreach (int b in edges)
                        {
                            nint context = boot();
                            if (context == 0) throw new Exception("Runtime boot failed");
                            int expected = oracle(a, b), value = actual(context, a, b);
                            if (expected != value) throw new Exception($"{qualified} O{optimization}({a},{b}): {value} != {expected}");
                            if (finish(context) != 0) throw new Exception($"{name}: leaked roots or live objects after return");
                            vectors.Add(new { Name = name, Optimization = optimization, A = a, B = b, Expected = expected, Oracle = (serialContracts.Contains(name) || name is "BoundedOOM" or "NativeBoundary" or "GpioLifecycle" or "GpioErrorCleanup" or "NativeBuffer") ? "bounded/native contract" : ".NET" });
                            ++count;
                        }
                }
                finally { NativeLibrary.Free(library); }
            }
            Console.WriteLine((serialContracts.Contains(name) || name is "BoundedOOM" or "NativeBoundary" or "GpioLifecycle" or "GpioErrorCleanup" or "NativeBuffer") ? $"PASS {name}: bounded/native contract, O0/O2, ARM emission" : $"PASS C# {name}: stress GC, native O0/O2 vs .NET, ARM emission");
        }
        File.WriteAllText(Path.Combine(output, "object-vectors.json"), JsonSerializer.Serialize(vectors));
        Console.WriteLine($"PASS {count} object comparisons; roots and unreachable objects released after every invocation");
        foreach (string name in new[] { "Null", "Oom", "ArrayNegative", "ArrayBounds", "ArrayUpper", "StringBounds", "StringNull", "SubstringBounds", "ArrayHuge", "StringHuge", "CharSliceBounds" })
            foreach (string optimization in new[] { "0", "2" })
            {
                string stem = Path.Combine(output, "fault-" + name + optimization);
                using var compiler = new AotCompiler(assembly, true, 32,optimizeManaged);
                File.WriteAllText(stem + ".ll", compiler.Compile("NilFramework.Samples." + (name is "Null" or "Oom" ? "ObjectFaults." : "SequenceFaults.") + name));
                Exec("clang.exe", "--target=arm-none-eabi", "-mcpu=cortex-m33", "-mthumb", "-mfloat-abi=softfp", "-Wno-override-module", "-O" + optimization, "-c", stem + ".ll", "-o", stem + ".arm.o");
            }
        string mismatch = Path.Combine(output, "wrong-width.arm.o");
        Exec("clang.exe", "--target=arm-none-eabi", "-mcpu=cortex-m33", "-mthumb", "-mfloat-abi=softfp", "-Wno-override-module", "-O2", "-c", Path.Combine(output, "objects-Chain2.host.ll"), "-o", mismatch);
        var wrongLink = new ProcessStartInfo(Path.Combine(tools, "ld.lld.exe")) { UseShellExecute = false, RedirectStandardError = true };
        foreach (string arg in new[] { "--entry=ha_entry", "-o", Path.Combine(output, "wrong-width.elf"), mismatch }.Concat(new[] { "heap", "strings", "exceptions", "handles", "statics", "unwind", "memory", "arm_memory" }.Select(n => Path.Combine(output, n + "2.arm.o")))) wrongLink.ArgumentList.Add(arg);
        using (var process = Process.Start(wrongLink)!)
        {
            string error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode == 0 || !error.Contains("ha_runtime_abi_5_ptr64")) throw new Exception("Pointer-width mismatch did not fail at ABI anchor: " + error);
        }
        Console.WriteLine("PASS pointer-width ABI mismatch rejected by linker");
        foreach (var rejected in new[] { ("Finalizer", "finalizers") })
        {
            using var compiler = new AotCompiler(assembly, true, 32,optimizeManaged);
            try { compiler.Compile("NilFramework.Samples.ObjectRejected." + rejected.Item1); throw new Exception("Accepted unsupported object semantics: " + rejected.Item1); }
            catch (CompilationException ex)
            {
                if (!ex.Message.Contains(rejected.Item2, StringComparison.OrdinalIgnoreCase)) throw;
                Console.WriteLine($"PASS rejects object {rejected.Item1}: {ex.Message}");
            }
        }
        foreach (var (name,diagnostic) in new[] { ("GenericExpansion","budget exceeded"), ("ExceptionOverride","built-in exception properties"), ("ByRefExport","Native entry") })
        {
            using var compiler = new AotCompiler(assembly,true,32,optimizeManaged);
            try { compiler.Compile("NilFramework.Samples.LanguageRejected."+name); throw new Exception("Accepted unsupported semantics: "+name); }
            catch (CompilationException ex) {
                if (!ex.Message.Contains(diagnostic,StringComparison.OrdinalIgnoreCase)) throw;
                Console.WriteLine($"PASS rejects {name}: {ex.Message}");
            }
        }
        void Exec(string tool, params string[] arguments)
        {
            var start = new ProcessStartInfo(Path.Combine(tools, tool)) { UseShellExecute = false };
            foreach (string arg in arguments) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            if (!process.WaitForExit(30000)) { process.Kill(); throw new Exception(tool + " timed out"); }
            if (process.ExitCode != 0) throw new Exception(tool + " failed");
        }
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate nint Boot();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Finish(nint context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Entry(nint context, int a, int b);
}
