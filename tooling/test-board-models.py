"""Generated C/C# -> actual adapter SDK doubles -> host/Thumb execution."""
import argparse,ctypes,importlib.util,json,subprocess,sys
from pathlib import Path
REPO=Path(__file__).resolve().parents[1];sys.path.insert(0,str(REPO/'tooling'));sys.path.insert(0,str(REPO/'tests'))
from board_profiles import generate,load
from arm_machine import ArmMachine,link
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',required=True,type=Path);p.add_argument('--dotnet',required=True);p.add_argument('--llvm-bin',required=True,type=Path);a=p.parse_args();out=a.output.resolve();assert not out.is_relative_to(REPO);out.mkdir(parents=True,exist_ok=True)
def run(args,log):
 x=subprocess.run(list(map(str,args)),stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True);log.write_text(x.stdout,encoding='utf-8')
 if x.returncode:raise RuntimeError(x.stdout[-2500:])
run([a.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],out/'compiler.log');compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
custom=load(REPO/'boards/example-rp2354b.json');custom.update(id='model-rerouted-b',exposed=[6,7,8,9,10,11,12,46,47],reserved={'46':'SDK owner'},gpio={'Led':47});custom['spi'][0].update(controller=1,sck=10,mosi=11,miso=8);custom['spi'][0]['devices'][0].update(cs=9);custom['spi'][0]['devices'].append({'name':'Memory','cs':12,'clockHz':2000000,'mode':1,'bits':16});custom['i2c'][0].update(controller=1,sda=6,scl=7);custom['i2c'][0]['devices'][0]['address']=72;custom['i2c'][0]['devices'].append({'name':'Rtc','address':104});(out/'rerouted.json').write_text(json.dumps(custom),encoding='utf-8')
results=[]
for board in ['example-rp2354a',str(out/'rerouted.json'),'generic-rp2354a','generic-rp2354b','raspberry-pi-pico-2']:
 folder=out/(Path(board).stem);folder.mkdir(exist_ok=True);m=generate(board,folder/'board');v=m['profile'];pins=30 if v['package']=='A' else 48;is_demo=bool(v['spi'] and v['i2c'])
 expected=pins+(v['gpio']['Led']+v['spi'][0]['devices'][0]['cs']+v['spi'][0]['controller']+v['i2c'][0]['devices'][0]['address'] if is_demo else 0)
 (folder/'Probe.cs').write_text('public static class Probe { public static int Main() => '+str(expected)+'; }',encoding='utf-8')
 project='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include="Probe.cs" /></ItemGroup><Import Project="board/Board.props" /></Project>'
 (folder/'Probe.csproj').write_text(project,encoding='utf-8');run([a.dotnet,'build',folder/'Probe.csproj','-c','Release','--nologo'],folder/'csharp.log');run([a.dotnet,compiler,folder/'bin/Release/net10.0/Probe.dll','Probe.Main',folder/'Probe.ll'],folder/'aot.log')
 body='''#include "ADAPTER_TESTS"
#include "board_config.h"
int run_board_test(void) {
 int before=mutations; CHECK(hex_rp2354_devices_init(&hex_board_devices_config)==0 && mutations==before);
 CHECK(hex_gpio_count()==HEX_BOARD_GPIO_COUNT);
 CHECK(hex_gpio_open(0,3)<0);
 BODY
 CHECK(hex_rp2354_devices_deinit()==0); return 0;
}
'''.replace('ADAPTER_TESTS',(REPO/'tests/pico_devices/adapter_tests.c').as_posix())
 if 0 in v['exposed']:body=body.replace('CHECK(hex_gpio_open(0,3)<0);','')
 checks=[]
 if v['gpio'] and not is_demo:
  checks+=['CHECK(hex_gpio_open(HEX_BOARD_PIN_Led,3)==0);','CHECK(hex_gpio_write(HEX_BOARD_PIN_Led,1)==0 && hex_gpio_read(HEX_BOARD_PIN_Led)==1);','CHECK(hex_gpio_close(HEX_BOARD_PIN_Led)==0);']
 if is_demo:
  checks+=['CHECK(hex_gpio_open(HEX_BOARD_PIN_Led,3)==0);','CHECK(hex_gpio_write(HEX_BOARD_PIN_Led,1)==0 && hex_gpio_read(HEX_BOARD_PIN_Led)==1);','CHECK(hex_gpio_close(HEX_BOARD_PIN_Led)==0);']
  for i,d in enumerate(v['spi'][0]['devices']):
   bus=v['spi'][0];checks.append(f'int s{i}=hex_spi_open({bus["controller"]},{d["cs"]},{d["clockHz"]},{d["mode"]},0,{d["bits"]},0,0); CHECK(s{i}>0);')
  for i in range(len(v['spi'][0]['devices'])):checks.append(f'CHECK(hex_spi_close(s{i})==0);')
  for i,d in enumerate(v['i2c'][0]['devices']):checks.append(f'int i{i}=hex_i2c_open({v["i2c"][0]["controller"]},{d["address"]},1); CHECK(i{i}>0);')
  for i in range(len(v['i2c'][0]['devices'])):checks.append(f'CHECK(hex_i2c_close(i{i})==0);')
  if '46' in v['reserved']:checks.append('CHECK(hex_gpio_open(46,3)<0);')
 body=body.replace(' BODY','\n'.join(checks));(folder/'bridge.c').write_text(body,encoding='utf-8')
 expected=pins+(v['gpio']['Led']+v['spi'][0]['devices'][0]['cs']+v['spi'][0]['controller']+v['i2c'][0]['devices'][0]['address'] if is_demo else 0)
 sources=[folder/'bridge.c',folder/'board/board_config.c']+[REPO/x for x in ['platforms/rp2354/devices/devices.c','platforms/rp2354/devices/async.c','platforms/rp2354/devices/async_managed.c','tests/pico_devices/dma_model.c','runtime/src/heap.c','runtime/src/strings.c','runtime/src/exceptions.c','runtime/src/handles.c','runtime/src/statics.c','runtime/src/unwind.c','runtime/src/memory.c','runtime/src/arm_memory.c']]
 for arch in ['host','arm']:
  target=['--target=x86_64-pc-windows-msvc'] if arch=='host' else ['--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp']
  for opt in ['0','2']:
   objects=[]
   for source in [*sources,folder/'Probe.ll']:
    obj=folder/(source.stem+'-'+arch+opt+'.o');objects.append(obj);flags=['-Wno-override-module'] if source.suffix=='.ll' else ['-std=c11','-Wall','-Wextra','-Werror','-ffreestanding','-fno-builtin','-fno-strict-aliasing','-fsanitize=undefined','-fsanitize-trap=undefined','-DNUM_BANK0_GPIOS='+str(pins),*sum((['-I',str(x)] for x in [folder/'board',REPO/'tests/pico_devices/sdk',REPO/'platforms/rp2354/devices/include',REPO/'framework/native',REPO/'runtime/include']),[])]
    run([a.llvm_bin/'clang.exe',*target,'-O'+opt,*flags,'-c',source,'-o',obj],folder/(source.stem+'-'+arch+opt+'.log'))
   if arch=='host':
    dll=folder/('profile-'+opt+'.dll');run([a.llvm_bin/'lld-link.exe','/dll','/noentry','/export:run_board_test','/export:ha_entry','/out:'+str(dll),*objects],folder/('link-'+arch+opt+'.log'));library=ctypes.CDLL(str(dll));result=library.run_board_test();value=library.ha_entry()
   else:
    elf=link(a.llvm_bin,folder,'profile-'+opt,'run_board_test',objects);machine=ArmMachine(a.llvm_bin,elf);result=machine.call('run_board_test');value=machine.call('ha_entry')
   assert result==0,(board,arch,opt,result);assert value==expected,(value,expected)
   results.append({'board':v['id'],'architecture':arch,'optimization':opt,'generatedNativeAdapter':'pass','applicationAot':'pass','expected':expected});print('PASS '+v['id']+' '+arch+' O'+opt,flush=True)
(out/'board-model-report.json').write_text(json.dumps({'hardwareValidated':False,'configurations':len(results),'results':results},indent=2),encoding='utf-8')
