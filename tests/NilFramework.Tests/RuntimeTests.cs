using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class RuntimeTests
{
    public static void Run(string tools, string output, string? sourceRoot=null)
    {
        // Locate the repository from the test binary, independent of current directory.
        var directory = new DirectoryInfo(sourceRoot==null ? AppContext.BaseDirectory : Path.GetFullPath(sourceRoot));
        if(sourceRoot!=null && !File.Exists(Path.Combine(directory.FullName,"NilFramework.slnx")))
            throw new Exception("Explicit repository source root must contain NilFramework.slnx");
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "NilFramework.slnx"))) directory = directory.Parent;
        if (directory == null) throw new Exception("Cannot locate runtime test sources");
        string repo = directory.FullName;
        string include = "-I" + Path.Combine(repo, "runtime", "include");
        foreach (string optimization in new[] { "0", "2" })
        {
            var sources = new[] { Path.Combine(repo, "runtime", "src", "heap.c"), Path.Combine(repo, "runtime", "src", "strings.c"), Path.Combine(repo, "runtime", "src", "exceptions.c"), Path.Combine(repo, "runtime", "src", "handles.c"), Path.Combine(repo, "runtime", "src", "statics.c"), Path.Combine(repo, "runtime", "src", "unwind.c"), Path.Combine(repo, "runtime", "src", "memory.c"), Path.Combine(repo, "runtime", "src", "arm_memory.c"), Path.Combine(repo, "tests", "runtime", "heap_tests.c"), Path.Combine(repo, "tests", "runtime", "sequence_tests.c"), Path.Combine(repo, "tests", "runtime", "exception_tests.c"), Path.Combine(repo, "tests", "runtime", "handle_tests.c"), Path.Combine(repo, "tests", "runtime", "unwind_tests.c"), Path.Combine(repo, "tests", "runtime", "value_tests.c"), Path.Combine(repo, "tests", "runtime", "root_bridge.c"), Path.Combine(repo, "tests", "runtime", "device_simulator.c") };
            var hostObjects = new List<string>();
            foreach (string source in sources)
            {
                string name = Path.GetFileNameWithoutExtension(source) + optimization;
                string hostObject = Path.Combine(output, name + ".obj");
                hostObjects.Add(hostObject);
                var flags = new[] { "-std=c11", "-Wall", "-Wextra", "-Werror", "-ffreestanding", "-fno-builtin", "-fno-strict-aliasing", "-fsanitize=undefined", "-fsanitize-trap=undefined", "-O" + optimization, include, "-c", source, "-o" };
                Exec("clang.exe", new[] { "--target=x86_64-pc-windows-msvc" }.Concat(flags).Append(hostObject).ToArray());
                Exec("clang.exe", new[] { "--target=arm-none-eabi", "-mcpu=cortex-m33", "-mthumb", "-mfloat-abi=softfp" }.Concat(flags).Append(Path.Combine(output, name + ".arm.o")).ToArray());
            }
            string dll = Path.Combine(output, "runtime" + optimization + ".dll");
            Exec("lld-link.exe", new[] { "/dll", "/noentry", "/export:run_heap_tests", "/out:" + dll }.Concat(hostObjects).ToArray());
            nint library = NativeLibrary.Load(dll);
            try
            {
                var tests = Marshal.GetDelegateForFunctionPointer<RunTests>(NativeLibrary.GetExport(library, "run_heap_tests"));
                int result = tests();
                if (result != 0) throw new Exception($"Runtime O{optimization} failed at {(result >= 50000 ? "value_tests.c:" + (result - 50000) : result >= 40000 ? "unwind_tests.c:" + (result - 40000) : result >= 30000 ? "handle_tests.c:" + (result - 30000) : result >= 20000 ? "exception_tests.c:" + (result - 20000) : result >= 10000 ? "sequence_tests.c:" + (result - 10000) : "heap_tests.c:" + result)}");
            }
            finally { NativeLibrary.Free(library); }
            Console.WriteLine($"PASS runtime O{optimization}: graph, roots, OOM, fragmentation, arrays/UTF16, memory support; UBSan traps enabled; ARM emission");
            string hostIr = Path.Combine(output, "roots-host.ll"), armIr = Path.Combine(output, "roots-arm.ll");
            File.WriteAllText(hostIr, RootProtocolIr.Create(false));
            File.WriteAllText(armIr, RootProtocolIr.Create(true));
            string hostRoots = Path.Combine(output, "roots" + optimization + ".obj");
            Exec("clang.exe", ["--target=x86_64-pc-windows-msvc", "-Wno-override-module", "-O" + optimization, "-c", hostIr, "-o", hostRoots]);
            Exec("clang.exe", ["--target=arm-none-eabi", "-mcpu=cortex-m33", "-mthumb", "-mfloat-abi=softfp", "-Wno-override-module", "-O" + optimization, "-c", armIr, "-o", Path.Combine(output, "roots" + optimization + ".arm.o")]);
            string rootsDll = Path.Combine(output, "roots" + optimization + ".dll");
            Exec("lld-link.exe", new[] { "/dll", "/noentry", "/export:root_protocol", "/out:" + rootsDll, hostRoots }.Concat(hostObjects).ToArray());
            library = NativeLibrary.Load(rootsDll);
            try
            {
                var rootTest = Marshal.GetDelegateForFunctionPointer<RunTests>(NativeLibrary.GetExport(library, "root_protocol"));
                int result = rootTest();
                if (result != 0) throw new Exception($"LLVM root protocol O{optimization} failed: {result}");
            }
            finally { NativeLibrary.Free(library); }
            Console.WriteLine($"PASS LLVM root publication O{optimization}: ABI anchor, live references, collection, cleanup");
        }

        void Exec(string tool, string[] arguments)
        {
            var start = new ProcessStartInfo(Path.Combine(tools, tool)) { UseShellExecute = false };
            foreach (string arg in arguments) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            if (!process.WaitForExit(30000)) { process.Kill(); throw new Exception(tool + " timed out"); }
            if (process.ExitCode != 0) throw new Exception(tool + " failed");
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int RunTests();
}
