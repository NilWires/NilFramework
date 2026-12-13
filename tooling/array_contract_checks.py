"""Reject spoofed compiler helper contracts before emitting any partial module."""
import subprocess
from interop_models import run

def check_contracts(dotnet,compiler,out):
    sources={
        'exception-base':('namespace System {public class ArrayTypeMismatchException {}} public class Probe {public static int Run(){object[] a=new object[1];a[0]=new object();return a.Length;}}','must derive from SystemException'),
        'copy-signature':('namespace NilFramework.CompilerServices {public static class ArrayCopy<T,U>{public static int Copy(T[] s,int si,U[] t,int ti,int c)=>0;}} public class Probe {public static int Run(){System.Array.Copy(new int[1],new int[1],1);return 0;}}','profile helper requires static void'),
        'convert-signature':('namespace NilFramework.CompilerServices {public static class ArrayCopy<T,U>{static object Convert(T value)=>value!;public static void Copy(T[] s,int si,U[] t,int ti,int c){_=Convert(s[si]);}}} public class Probe {public static int Run(){System.Array.Copy(new int[1],new int[1],1);return 0;}}','conversion helper contract'),
        'invalid-widening':('namespace NilFramework.CompilerServices {public static class ArrayCopy<T,U>{public static U Convert(T value)=>default!;}} public class Probe {public static int Run()=>(int)NilFramework.CompilerServices.ArrayCopy<double,float>.Convert(1.0);}','Unsupported primitive array conversion'),
    }
    checks=[]
    for name,(source,diagnostic) in sources.items():
        folder=out/name;folder.mkdir(parents=True,exist_ok=True)
        (folder/'Probe.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>')
        (folder/'Probe.cs').write_text(source)
        run([dotnet,'build',folder/'Probe.csproj','-c','Release','--nologo'],folder/'build.log')
        target=folder/'Probe.ll';target.write_text('previous successful output\n')
        result=subprocess.run(list(map(str,[dotnet,compiler,folder/'bin/Release/net10.0/Probe.dll','Probe.Run',target,'--objects=arm32'])),capture_output=True,text=True,encoding='utf-8')
        (folder/'aot.log').write_text(result.stdout+result.stderr)
        assert result.returncode==1 and diagnostic in result.stderr and target.read_text()=='previous successful output\n',(name,result.stderr)
        checks.append(name)
    return checks
