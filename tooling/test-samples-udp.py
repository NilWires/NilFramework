"""Bounded unmodified UDP echo source against deterministic peers; no hardware."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,RUNTIME,run
from arm_machine import ArmMachine,LINKER_SCRIPT
from unicorn import UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_C1_C0_2
import struct
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True)
p.add_argument('--feed',type=Path,required=True)
p.add_argument('--framework-version',default='0.1.0-preview.30.samples53')
p.add_argument('--snapshot',type=Path,required=True)
p.add_argument('--compiler',type=Path,required=True)
p.add_argument('--quote',action='store_true')
p.add_argument('--ssdp',action='store_true')


a=p.parse_args();out=a.output.resolve()
if a.quote and a.ssdp:p.error('Choose a single protocol fixture')
fixture='quote' if a.quote else 'ssdp' if a.ssdp else 'udp'
wrapper='QuoteWrapper' if a.quote else 'SsdpWrapper' if a.ssdp else 'UdpWrapper'
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
os.environ['RestorePackagesPath']=str(out/'packages')
source=a.snapshot/('samples/UdpClient/'+('QOTDClient' if a.quote else 'DumpSSDPRequests' if a.ssdp else 'UdpEchoServer')+'/Program.cs')
project=out/'Client.csproj'
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/><Compile Include="'+str(REPO/('tests/samples-network/'+wrapper+'.cs'))+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>')
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/Client/'+config.lower()+'/Client.dll')
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Client/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
  references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in ['Run']:
  for arch in ['arm']:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Netif.ll'
   run([a.dotnet,a.compiler,assembly,wrapper+'.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=['-I'+str(REPO/'framework/native')]
   native=[REPO/'framework/native/netif.c',REPO/'framework/native/dns.c',REPO/'framework/native/sockets.c',REPO/('tests/samples-network/'+fixture+'_model.c')]
   objects=[]
   for i,source in enumerate([ir,*RUNTIME,*native]):
    obj=folder/(str(i)+'.o');objects.append(obj)
    flags=['-Wno-override-module'] if source.suffix=='.ll' else ['-std=c11','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-Wall','-Wextra','-Werror','-fsanitize=undefined','-fsanitize-trap=undefined','-I'+str(REPO/'runtime/include'),*a.native_flags]
    run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16','-O'+('0' if config=='Debug' else '2'),'-g','-ffunction-sections','-fdata-sections',*flags,'-c',source,'-o',obj],folder/(str(i)+'.log'))
   script=folder/'model.ld';script.write_text(LINKER_SCRIPT);elf=folder/'Udp.elf'
   run([a.llvm_bin/'ld.lld.exe','-T',script,'--entry='+('run_'+fixture),'--gc-sections','-o',elf,*objects,a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'],folder/'link.log')
   machine=ArmMachine(a.llvm_bin,elf);machine.instruction_limit=100000000;machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000);observed=[False];throws=[]
   boundary=machine.symbols['udp_peer_boundary']&~1
   def stop(cpu,address,size,data):observed[0]=True;cpu.emu_stop()
   machine.cpu.hook_add(UC_HOOK_CODE,stop,begin=boundary,end=boundary)
   for name in ['ha_exception_raise','ha_exception_throw']:
    if name in machine.symbols:
     address=machine.symbols[name]&~1
     def raised(cpu,address,size,data):throws.append(address)
     machine.cpu.hook_add(UC_HOOK_CODE,raised,begin=address,end=address)
   try:machine.call('run_'+fixture)
   except AssertionError:
    if not observed[0]:raise
   def read(name):return struct.unpack('<i',machine.cpu.mem_read(machine.symbols[name],4))[0]
   assert observed[0] and not throws and read('udp_peer_packets')==3 and read('udp_peer_errors')==0 and read('udp_peer_finished')==0 and read('udp_peer_exception')==0
   checks.append({'configuration':config,'architecture':'arm','fixture':fixture,'protocolCycles':3,'managedThrows':0,'forcedGc':True,'sourcePatches':0,'result':'pass-bounded-original-loop'});print('PASS',config,'three original UDP cycles',flush=True)
import hashlib
(out/'report.json').write_text(json.dumps({'result':'pass-bounded-original-loop','runtimeAbi':5,'hardwareAccessed':False,'sourcePatches':0,'sourceSha256':hashlib.sha256(source.read_bytes()).hexdigest(),'backend':'production managed APIs and native cores with deterministic UDP/Ethernet peer; no MCU SDK or live network','boundary':'CPU stops after three original UDP sends; active UDP socket and CTS remain live in infinite Main; no cleanup or normal completion claim','checks':checks},indent=2)+'\n')
