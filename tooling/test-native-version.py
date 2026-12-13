"""Native version metadata is not an implicit nanoCLR InternalCall binding."""
import argparse,json,subprocess
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
source=out/'Cases.cs';source.write_text('''using System;using System.Reflection;using System.Runtime.CompilerServices;
[assembly:AssemblyNativeVersion("1.0.0.0")]
[AssemblyNativeVersion("2.3.4.5")] public static class Cases {
 public static int Run(){GC.Collect();return 255;}
 [MethodImpl(MethodImplOptions.InternalCall)] public static extern int Missing();
 public static int ReachMissing()=>Missing();
}''')
project=out/'Version.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup></Project>')
(oracle/'Program.cs').write_text('using System;using System.Reflection;var a=Assembly.LoadFrom(args[0]);foreach(var target in new System.Reflection.ICustomAttributeProvider[]{a,a.GetType("Cases")!}){var attrs=target.GetCustomAttributes(false);bool seen=false;foreach(var obj in attrs){if(obj.GetType().FullName!="System.Reflection.AssemblyNativeVersionAttribute")continue;seen=true;var version=(string)obj.GetType().GetProperty("NativeVersion")!.GetValue(obj)!;if(version!=(target is Assembly?"1.0.0.0":"2.3.4.5"))throw new Exception(version);}if(!seen)throw new Exception("Missing version");}')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DHA_APP_STRESS_GC=1'];checks=[]
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Version/'+config.lower()+'/Version.dll')
 run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll',assembly],out/(config+'-metadata.log'))
 for arch in ['host','arm']:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Version.ll'
  run([a.dotnet,compiler,assembly,'Cases.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_version(void){return hex_app_run_once()==255&&hex_app_status==0?0:1;}')
  checks.append(model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_version',arch=arch,opt='0' if config=='Debug' else '2'))
 negative=out/(config+'-negative.ll')
 result=subprocess.run(list(map(str,[a.dotnet,compiler,assembly,'Cases.ReachMissing',negative,'--objects=arm32'])),capture_output=True,text=True)
 (out/(config+'-negative.log')).write_text(result.stdout+result.stderr)
 assert result.returncode!=0 and 'supply an explicit DllImport adapter' in result.stderr+result.stdout and not negative.exists()
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'metadata-only managed CPU models; no implicit nanoCLR native implementation','rejectedUnboundInternalCalls':2,'checks':checks},indent=2)+'\n')
