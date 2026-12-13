"""Managed SPI duplicate/pin conflict/reopen + real RP adapter and SDK doubles; no hardware."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','compiler','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
project=out/'Spi.csproj'
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/spi-exceptions/Cases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DNUM_BANK0_GPIOS=48',*['-I'+str(REPO/path) for path in ['tests/pico_devices/sdk','platforms/rp2354/devices/include','framework/native']]];checks=[]
native=[REPO/path for path in ['tests/spi-exceptions/model.c','platforms/rp2354/devices/devices.c','platforms/rp2354/devices/async.c','platforms/rp2354/devices/async_managed.c','tests/pico_devices/dma_model.c']]
for configuration in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(configuration+'-build.log'))
 for arch in ['host','arm']:
  folder=out/(configuration+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Spi.ll'
  run([a.dotnet,a.compiler,out/('managed/bin/Spi/'+configuration.lower()+'/Spi.dll'),'SpiExceptionCases.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log')
  assert all(row['agreement'] for row in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
  result=model(a,folder,ir,native,entry='run_spi_exceptions',arch=arch,opt='0' if configuration=='Debug' else '2');result.update(configuration=configuration);checks.append(result);print('PASS SPI exceptions + trace',configuration,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'SDK':'actual RP adapter, Pico SDK doubles','checks':checks},indent=2)+'\n')
