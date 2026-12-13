extern alias bringup;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using NilFramework.Compiler;
using bringup::NilFramework.Samples;

if (args.Length is not (2 or 3))
{
    Console.Error.WriteLine("Usage: tests <LLVM bin directory> <output directory> [repository sources]");
    return 2;
}
string tools = Path.GetFullPath(args[0]);
string output = Path.GetFullPath(args[1]);
Directory.CreateDirectory(output);
string assembly = typeof(Cases).Assembly.Location;
int count = 0;
var vectors = new List<object>();
var random = new Random(8162354);
int[] edges = [0, 1, -1, 31, 32, 33, -32, int.MinValue, int.MaxValue];
foreach (string name in new[] { "Arithmetic", "Branch", "Shifts", "UnsignedShift", "UnsignedCompare", "Calls", "Loop", "Negate", "Constants" })
{
    string ir = Path.Combine(output, name + ".ll");
    using (var compiler = new AotCompiler(assembly)) File.WriteAllText(ir, compiler.Compile("NilFramework.Samples.Cases." + name));
    var oracle = typeof(Cases).GetMethod(name)!.CreateDelegate<Func<int, int, int>>();
    foreach (string optimize in new[] { "0", "2" })
    {
        string obj = Path.Combine(output, name + optimize + ".obj");
        string dll = Path.Combine(output, name + optimize + ".dll");
        Run("clang.exe", "--target=x86_64-pc-windows-msvc", "-Wno-override-module", "-O" + optimize, "-c", ir, "-o", obj);
        Run("lld-link.exe", "/dll", "/noentry", "/export:ha_entry", "/out:" + dll, obj);
        nint library = NativeLibrary.Load(dll);
        try
        {
            var actual = Marshal.GetDelegateForFunctionPointer<NativeBinary>(NativeLibrary.GetExport(library, "ha_entry"));
            foreach (int a in edges)
                foreach (int b in edges) Compare(a, b);
            for (int i = 0; i < 200; i++) Compare((int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1), (int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1));
            void Compare(int a, int b)
            {
                int expected = oracle(a, b), result = actual(a, b);
                if (expected != result) throw new Exception($"{name} O{optimize}({a},{b}): {result} != {expected}");
                vectors.Add(new { Name = name, Optimization = optimize, A = a, B = b, Expected = expected });
                count++;
            }
        }
        finally { NativeLibrary.Free(library); }
        Run("clang.exe", "--target=arm-none-eabi", "-mcpu=cortex-m33", "-mthumb", "-mfloat-abi=soft", "-Wno-override-module", "-O" + optimize, "-c", ir, "-o", Path.Combine(output, name + optimize + ".arm.o"));
    }
    Console.WriteLine($"PASS {name}: native O0/O2 vs .NET, ARM emission");
}
foreach (string name in new[] { "Checked", "Wide", "Array", "Exception" })
{
    using var compiler = new AotCompiler(assembly);
    try { compiler.Compile("NilFramework.Samples.Cases." + name); throw new Exception("Accepted unsupported case " + name); }
    catch (CompilationException ex) { Console.WriteLine($"PASS rejects {name}: {ex.Message}"); }
}
// Native imports are exercised by linking a real C implementation, not only inspected as text.
string bringupIr = Path.Combine(output, "BringUp.ll");
using (var compiler = new AotCompiler(assembly)) File.WriteAllText(bringupIr, compiler.Compile("NilFramework.Samples.BringUp.Main"));
string shim = Path.Combine(output, "shim.c");
File.WriteAllText(shim, "int reported; int board_transform(int x) { return x*3+7; } void board_report(int x) { reported=x; } int get_reported(void) { return reported; }");
Run("clang.exe", "--target=x86_64-pc-windows-msvc", "-Wno-override-module", "-O0", "-c", bringupIr, "-o", Path.Combine(output, "bringup.obj"));
Run("clang.exe", "--target=x86_64-pc-windows-msvc", "-c", shim, "-o", Path.Combine(output, "shim.obj"));
string nativeDll = Path.Combine(output, "bringup.dll");
Run("lld-link.exe", "/dll", "/noentry", "/export:ha_entry", "/export:get_reported", "/out:" + nativeDll, Path.Combine(output, "bringup.obj"), Path.Combine(output, "shim.obj"));
nint nativeLibrary = NativeLibrary.Load(nativeDll);
try
{
    var entry = Marshal.GetDelegateForFunctionPointer<NativeNullary>(NativeLibrary.GetExport(nativeLibrary, "ha_entry"));
    var reported = Marshal.GetDelegateForFunctionPointer<NativeNullary>(NativeLibrary.GetExport(nativeLibrary, "get_reported"));
    if (entry() != 3682 || reported() != 3682) throw new Exception("Native interop failed");
}
finally { NativeLibrary.Free(nativeLibrary); }
Console.WriteLine($"PASS native imports; {count} differential comparisons total");
File.WriteAllText(Path.Combine(output, "vectors.json"), System.Text.Json.JsonSerializer.Serialize(vectors));
VerifierTests.Run(output);
RuntimeTests.Run(tools, output, args.Length==3 ? args[2] : null);
ObjectTests.Run(tools, output);
return 0;

void Run(string tool, params string[] arguments)
{
    var start = new ProcessStartInfo(Path.Combine(tools, tool)) { UseShellExecute = false };
    foreach (string argument in arguments) start.ArgumentList.Add(argument);
    using var process = Process.Start(start)!;
    process.WaitForExit();
    if (process.ExitCode != 0) throw new Exception($"{tool} failed: {process.ExitCode}");
}

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
delegate int NativeBinary(int a, int b);
[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
delegate int NativeNullary();
