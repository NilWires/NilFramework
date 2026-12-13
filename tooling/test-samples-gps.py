"""Unchanged GPS driver over production RP adapter and register SDK doubles; no hardware."""
import argparse,json,hashlib,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','compiler','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--snapshot',type=Path,required=True);p.add_argument('--feed',type=Path,required=True);p.add_argument('--version',default='0.1.0-preview.30.samples107');p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
lock=json.loads((REPO/'tests/compatibility/samples-gps.lock.json').read_text());source=a.snapshot/lock['path'];assert hashlib.sha256(source.read_bytes()).hexdigest()==lock['sha256'];os.environ['RestorePackagesPath']=str(out/'packages')
project=out/'Gps.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>RP2354</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/><Compile Include="'+str(REPO/'tests/samples-gps/Cases.cs')+'"/><PackageReference Include="NilFramework.Framework.RP2354" Version="'+a.version+'"/></ItemGroup></Project>')
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DNUM_BANK0_GPIOS=48',*['-I'+str(REPO/path) for path in ['tests/pico_devices/sdk','platforms/rp2354/devices/include','framework/native']]];a.native_source_flags={str(REPO/'platforms/rp2354/devices/devices.c'):['-Dhex_i2c_open=model_real_i2c_open']};checks=[]
native=[REPO/path for path in ['tests/samples-gps/model.c','platforms/rp2354/devices/devices.c','platforms/rp2354/devices/async.c','platforms/rp2354/devices/async_managed.c','tests/pico_devices/dma_model.c']]
for configuration in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(configuration+'-build.log'))
 assets=json.loads((out/'managed/obj/Gps/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for arch in ['host','arm']:
  folder=out/(configuration+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Gps.ll'
  run([a.dotnet,a.compiler,out/('managed/bin/Gps/'+configuration.lower()+'/Gps.dll'),'GpsCases.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log')
  assert all(row['agreement'] for row in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
  result=model(a,folder,ir,native,entry='run_gps',arch=arch,opt='0' if configuration=='Debug' else '2');result.update(configuration=configuration);checks.append(result);print('PASS GPS',configuration,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'SDK':'actual RP adapter, GPS register SDK doubles','upstreamDriverModified':False,'driverSource':lock,'lifecycle':'upstream driver has no Dispose; fixture explicitly closes captured native token after proving deinit is busy','originalMainExecuted':False,'upstreamCaveats':['driver has no Dispose','GetSingleRegister ignores NACK transfer status; zero-initialized byte is returned','hour 24 passes source guard and is rejected by DateTime constructor'],'checks':checks},indent=2)+'\n')
