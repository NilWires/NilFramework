"""Stress temporary receiver/byref/array owners and GPIO safety with managed optimization."""
import argparse,ctypes,json,subprocess,sys
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
for n in ('output','llvm-bin','runtime-objects'):p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--no-optimize',action='store_true');a=p.parse_args();repo=Path(__file__).resolve().parents[1];out=a.output.resolve();assert not out.is_relative_to(repo);out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tests'));from arm_machine import ArmMachine,link
def run(args):
 r=subprocess.run(list(map(str,args)),capture_output=True,text=True);assert r.returncode==0,r.stdout+r.stderr;return r.stdout
project=f'''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><Nullable>enable</Nullable><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="{(repo/'tests/optimization/Cases.cs').as_posix()}" /></ItemGroup><Import Project="{(repo/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props').as_posix()}" /></Project>'''
(out/'Optimization.csproj').write_text(project,encoding='utf-8');run([a.dotnet,'build',out/'Optimization.csproj','-c','Release','--nologo'])
bridge=(repo/'tests/runtime/root_bridge.c').read_text()+'''\nstatic int collect_calls;
int opt_collect_count(void) { return collect_calls; }
int opt_collect(void) { ++collect_calls; if(ha_collect(&context)!=HA_OK) return -1; for(int i=0;i<8;i++) { Leaf *p=(Leaf *)ha_alloc(&context,&leaf_type); if(!p) return -2; p->value=0x12345678; } return 0; }\n'''
(out/'bridge.c').write_text(bridge,encoding='utf-8')
sim=(repo/'tests/runtime/device_simulator.c').read_text();sim='static int fail_write; void opt_fail_write(int value) { fail_write=value; }\n'+sim
sim=sim.replace('../../framework/native/nilframework_devices.h',(repo/'framework/native/nilframework_devices.h').as_posix())
sim=sim.replace('int32_t hex_gpio_write(int32_t pin,int32_t value) {','int32_t hex_gpio_write(int32_t pin,int32_t value) { if(fail_write) return -42;')
(out/'device.c').write_text(sim,encoding='utf-8');results=[]
# Use Windows' actual stack-probe implementation for the large O0 fixture.
(out/'ntdll.def').write_text('LIBRARY ntdll.dll\nEXPORTS\n__chkstk\n',encoding='ascii')
run([a.llvm_bin/'llvm-dlltool.exe','-m','i386:x86-64','-d',out/'ntdll.def','-l',out/'ntdll.lib'])
for arch in ('host','arm'):
 target=['--target=x86_64-pc-windows-msvc'] if arch=='host' else ['--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp']
 for opt in ('0','2'):
  ir=out/f'probe-{arch}-{opt}.ll'
  run([a.dotnet,repo/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',out/'bin/Release/net10.0/Optimization.dll','NilFramework.OptimizationTests.Cases.Main',ir,'--objects='+('host64' if arch=='host' else 'arm32'),*([] if a.no_optimize else ['--optimize'])])
  if not a.no_optimize:
   linked=ir.with_name(ir.stem+'.linked.ll');run([sys.executable,repo/'tooling/inline-runtime.py','--input',ir,'--output',linked,'--llvm-bin',a.llvm_bin,'--profile','host64' if arch=='host' else 'arm32']);ir=linked
  objects=[]
  for src in (ir,out/'bridge.c',out/'device.c'):
   obj=out/(src.stem+f'-{arch}-{opt}.o');run([a.llvm_bin/'clang.exe',*target,'-O'+opt,'-ffreestanding','-fno-builtin','-Wno-override-module','-I',repo/'runtime/include','-c',src,'-o',obj]);objects.append(obj)
  parts=['heap','strings','exceptions','handles','statics','unwind','memory','arm_memory']
  objects += [a.runtime_objects/(n+opt+('.obj' if arch=='host' else '.arm.o')) for n in parts]
  seeds=[0,1,-1,7,12345,2147483647,-2147483648]*4
  if arch=='host':
   dll=out/f'probe-{opt}.dll';run([a.llvm_bin/'lld-link.exe','/dll','/noentry','/export:ha_entry','/export:test_context','/export:test_finish','/export:native_raise','/export:test_fault_finish','/export:opt_collect_count','/out:'+str(dll),*objects,out/'ntdll.lib']);lib=ctypes.CDLL(str(dll));lib.test_context.restype=ctypes.c_void_p;lib.ha_entry.argtypes=[ctypes.c_void_p,ctypes.c_int32];lib.test_finish.argtypes=[ctypes.c_void_p];lib.test_fault_finish.argtypes=[ctypes.c_void_p]
   for seed in seeds:
    ctx=lib.test_context();assert lib.ha_entry(ctx,seed)==255,(arch,opt,seed);assert lib.test_finish(ctx)==0
   ctx=lib.test_context();calls=lib.opt_collect_count();lib.native_raise(0)
   assert lib.ha_entry(ctx,7)==0 and lib.opt_collect_count()==calls,'Pending native entry executed managed body'
   assert lib.test_fault_finish(ctx)==0
  else:
   machine=ArmMachine(a.llvm_bin,link(a.llvm_bin,out,'probe-arm-'+opt,'ha_entry',objects))
   for seed in seeds:
    ctx=machine.call('test_context');assert machine.call('ha_entry',ctx,seed)==255,(arch,opt,seed);assert machine.call('test_finish',ctx)==0
   ctx=machine.call('test_context');calls=machine.call('opt_collect_count');machine.call('native_raise',0)
   assert machine.call('ha_entry',ctx,7)==0 and machine.call('opt_collect_count')==calls,'Pending native entry executed managed body'
   assert machine.call('test_fault_finish',ctx)==0
  results.append({'arch':arch,'optimization':opt,'managedOptimizations':not a.no_optimize,'executions':len(seeds),'pendingNativeEntryChecks':1,'checks':255,'stressGc':True,'result':'PASS'})
(out/'report.json').write_text(json.dumps(results,indent=2)+'\n',encoding='utf-8');print('PASS temporary roots, native exception-before-store and GPIO safety:',results)
