"""Deterministic callback/list/validation contracts against the desktop CLR."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
(out/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/tasks/CancellationCases.cs')+'"/></ItemGroup></Project>')
# Clock/GC operations occur only in model-specific methods, not in these entries.
(out/'Support.cs').write_text('namespace NilFramework.Scheduling{public static class Scheduler{public static int RunOnce()=>0;public static int PendingContinuations=>0;}}namespace NilFramework.Tests.Tasks{public static partial class Cases{private static void Advance(int value)=>throw new System.NotSupportedException();private static void Collect()=>throw new System.NotSupportedException();}}')
entries=['CancellationCallbacks','CancellationFaults','CancellationLinked']
(out/'Program.cs').write_text('System.Console.WriteLine(string.Join(":",new int[]{'+','.join('NilFramework.Tests.Tasks.Cases.'+e+'()' for e in entries)+'}));')
run([a.dotnet,'build',out/'Oracle.csproj','-c','Release','--nologo'],out/'build.log')
result=run([a.dotnet,out/'bin/Release/net10.0/Oracle.dll'],out/'result.log').strip()
assert result==':'.join('255' for e in entries),result
(out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'entries':entries,'clrResult':result},indent=2)+'\n');print('PASS cancellation CLR oracle')
