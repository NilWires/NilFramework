"""Original NF interop sources via explicit hash/signature-checked C ABI adaptation."""
import argparse,hashlib,json,os,subprocess
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','snapshot','feed','llvm-bin','arm-toolchain','binding-tool']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--version',default='0.1.0-preview.30.samples108')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
lock=json.loads((REPO/'tests/compatibility/samples-interop.lock.json').read_text());sources=[a.snapshot/f['path'] for f in lock['files']]
assert all(hashlib.sha256(source.read_bytes()).hexdigest()==f['sha256'] for source,f in zip(sources,lock['files']))
props='<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><GenerateAssemblyInfo>false</GenerateAssemblyInfo><NilFrameworkPlatform>RP2354</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>'
package='<PackageReference Include="NilFramework.Framework.RP2354" Version="'+a.version+'"/>'
lib=out/'Library.csproj';lib.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+props+'<AssemblyName>NF.AwesomeLib</AssemblyName></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(s)+'"/>' for s in sources[1:])+package+'</ItemGroup></Project>')
app=out/'App.csproj';app.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+props+'</PropertyGroup><ItemGroup><Compile Include="'+str(sources[0])+'"/><Compile Include="'+str(REPO/'tests/samples-interop/Wrapper.cs')+'"/><ProjectReference Include="'+str(lib)+'"/>'+package+'</ItemGroup></Project>')
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',app,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assets=json.loads((out/'managed/obj/App/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));framework=out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'
 original=out/('managed/bin/Library/'+config.lower()+'/NF.AwesomeLib.dll');policy={'format':1,'inputSha256':hashlib.sha256(original.read_bytes()).hexdigest(),'nativeVersion':'1.0.0.0','bindings':[{'method':'System.Double NF.AwesomeLib.Math::NativeSuperComplicatedCalculation(System.Double)','symbol':'hex_sample_calculate'},{'method':'System.Void NF.AwesomeLib.Utilities::NativeGetHardwareSerial(System.Byte[])','symbol':'hex_sample_serial'}]}
 manifest=out/(config+'-bindings.json');manifest.write_text(json.dumps(policy));bound=out/config/'NF.AwesomeLib.dll';run([a.dotnet,a.binding_tool,'bind-internalcalls',original,manifest,bound],out/(config+'-binding.log'))
 # A mismatched image hash must not produce an adapted assembly.
 bad=out/(config+'-bad-bindings.json');bad.write_text(json.dumps(dict(policy,inputSha256='0'*64)));bad_output=out/config/'Refused.dll';rejected=subprocess.run([a.dotnet,str(a.binding_tool),'bind-internalcalls',str(original),str(bad),str(bad_output)],stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True);(out/(config+'-rejected.log')).write_text(rejected.stdout);assert rejected.returncode and 'input hash mismatch' in rejected.stdout and not bad_output.exists()
 assembly=out/('managed/bin/App/'+config.lower()+'/App.dll')
 for arch in ['host','arm']:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Interop.ll'
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'InteropSampleWrapper.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--reference='+str(framework),'--reference='+str(bound),'--resolver=shadow',*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  result=model(a,folder,ir,[REPO/'tests/samples-interop/model.c'],entry='run_interop_sample',arch=arch,opt='0' if config=='Debug' else '2');result.update(configuration=config);checks.append(result);print('PASS interop sample',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass-bounded-original-main-with-explicit-native-adapter','runtimeAbi':5,'hardwareAccessed':False,'originalSourcesModified':False,'source':lock,'nativeImplementation':'explicit model-only UID bytes A0..AB and calculation value*value+42; original native implementation is not supplied by Samples','adaptation':'bound DLL copy; exact input hash/native version/static method signatures, primitive C ABI; no nanoCLR native binary loader','checks':checks},indent=2)+'\n')
