"""Bounded ARM execution of every successful Samples AOT entry; no upstream build scripts or native sample code."""
import argparse,json,struct
from pathlib import Path
from interop_models import REPO,RUNTIME,run
from arm_machine import ArmMachine,LINKER_SCRIPT
from unicorn.arm_const import UC_ARM_REG_PC,UC_ARM_REG_C1_C0_2,UC_ARM_REG_R2
from unicorn import UC_HOOK_CODE
p=argparse.ArgumentParser(description=__doc__)
for key in ['report','output','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--instructions',type=int,default=2000000)
p.add_argument('--normal-gc',action='store_true',help='Normal allocation-driven GC rather than collection before every allocation')
p.add_argument('--button-model',action='store_true',help='Four explicit synthetic GPIO25 edges for the bounded ButtonNuget adaptation only')
p.add_argument('--random-cycles',type=int,default=0,help='Observe this many complete System.Random loop cycles before stopping the CPU model')
p.add_argument('--entropy-model',action='store_true',help='Explicit deterministic UUID fixture through the real entropy service; never a hardware entropy claim')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);report=json.loads(a.report.read_text());checks=[];objects=[]
if report['result']!='complete':p.error('Wait for the complete contextual probe report')
if a.button_model:
    if not report['checks'] or any(r['project']!='samples/Beginner/ButtonNuget/3-ButtonNuget.nfproj' or r.get('sourceVariant')!='bounded cooperative ButtonNuget' for r in report['checks']):p.error('Button fixture requires the explicit bounded adaptation report')
    # This explicit test fixture never affects the ordinary corpus backend.
    a.entropy_model=False
entropy_sources=[REPO/'framework/native/entropy.c',REPO/'tests/guid/entropy_model.c'] if a.entropy_model else []
for index,source in enumerate([*RUNTIME,REPO/'tests/samples-repository/model.c',*entropy_sources]):
    obj=out/(str(index)+'.o');objects.append(obj)
    run([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16','-std=c11','-ffreestanding','-fno-builtin','-O2','-g','-ffunction-sections','-fdata-sections','-Wall','-Wextra','-Werror','-DSAMPLE_STRESS_GC='+('0' if a.normal_gc else '1'),*(['-DSAMPLE_ENTROPY_MODEL=1'] if a.entropy_model else []),*(['-DSAMPLE_BUTTON_MODEL=1'] if a.button_model else []),'-I'+str(REPO/'runtime/include'),'-I'+str(REPO/'framework/native'),'-c',source,'-o',obj],out/(str(index)+'.log'))
library=a.arm_toolchain/'lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a'
for index,row in enumerate(report['checks']):
    if row['status']!='arm-object-pass':continue
    folder=out/('%03d'%index);folder.mkdir(exist_ok=True)
    check={'project':row['project'],'configuration':row['configuration'],'sourcePatches':row.get('sourcePatches',0),'sourceVariant':row.get('sourceVariant','upstream-unmodified'),'backend':'synthetic logical GPIO/time; no incoming IRQ; no MCU SDK','instructionLimit':a.instructions}
    if a.button_model:check['backend']='synthetic logical GPIO/time; four GPIO25 IRQ edges; no MCU SDK'
    check['entropyProvider']='deterministic model fixture, not hardware entropy' if a.entropy_model else 'not configured'
    try:
        probe=Path(row['log']).parent/'Probe.o'
        script=folder/'model.ld';script.write_text(LINKER_SCRIPT);elf=folder/'Sample.arm.elf'
        run([a.llvm_bin/'ld.lld.exe','-T',script,'--entry=run_sample','--gc-sections','-o',elf,probe,*objects,library],folder/'link.log')
        machine=ArmMachine(a.llvm_bin,elf);machine.instruction_limit=a.instructions
        machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000)
        parsed_tables=[];random_calls={'Next100':0,'Next999999':0,'NextDouble':0,'NextBytes':0};observation_stopped=[False];guid_calls=[]
        if row['project']=='samples/Collections/Collections/Collections.nfproj' and a.entropy_model:
            metadata=json.loads((Path(row['log']).parent/'Probe.nilframework.json').read_text())
            for symbol,name in metadata['methods'].items():
                if name=='System.Guid.NewGuid' and symbol in machine.symbols:
                    address=machine.symbols[symbol]&~1
                    def guid_hook(cpu,address,size,data):guid_calls.append(1)
                    machine.cpu.hook_add(UC_HOOK_CODE,guid_hook,begin=address,end=address)
        if row['project']=='samples/NumberParser/NumberParserTest/NumberParserTest.nfproj':
            metadata=json.loads((Path(row['log']).parent/'Probe.nilframework.json').read_text())
            entries={machine.symbols[symbol]&~1:name for symbol,name in metadata['methods'].items() if name=='NumberParserTestShared.PerformTestBase.RunTest' and symbol in machine.symbols}
            def hook(cpu,address,size,data):
                if address in entries:parsed_tables.append(entries[address])
            for address in entries:
                machine.cpu.hook_add(UC_HOOK_CODE,hook,begin=address,end=address)
        if row['project']=='samples/System.Random/System.Random.nfproj' and a.random_cycles:
            metadata=json.loads((Path(row['log']).parent/'Probe.nilframework.json').read_text())
            members={machine.symbols[symbol]&~1:name for symbol,name in metadata['methods'].items() if name in ['System.Random.Next','System.Random.NextDouble','System.Random.NextBytes'] and symbol in machine.symbols}
            def random_hook(cpu,address,size,data):
                name=members[address].split('.')[-1]
                if name=='Next':
                    bound=cpu.reg_read(UC_ARM_REG_R2)
                    key='Next100' if bound==100 else 'Next999999' if bound==999999 else 'unexpectedNext'
                else:key=name
                random_calls[key]=random_calls.get(key,0)+1
            for address in members:machine.cpu.hook_add(UC_HOOK_CODE,random_hook,begin=address,end=address)
            def observation(cpu,address,size,data):
                sleeps=struct.unpack('<i',cpu.mem_read(machine.symbols['sample_sleeps'],4))[0]
                if sleeps>=a.random_cycles:observation_stopped[0]=True;cpu.emu_stop()
            boundary=machine.symbols['sample_observation_boundary']&~1
            machine.cpu.hook_add(UC_HOOK_CODE,observation,begin=boundary,end=boundary)
        stopped=False
        try:machine.call('run_sample')
        except AssertionError as error:
            if 'instruction limit exceeded' not in str(error):raise
            stopped=True
        def read(name):return struct.unpack('<i',machine.cpu.mem_read(machine.symbols[name],4))[0]
        finished=read('sample_finished');exception=read('sample_exception')
        # Optimized unused trace symbols may be removed from non-GPIO programs.
        def trace(name):return list(struct.unpack('<16i',machine.cpu.mem_read(machine.symbols[name],64))) if name in machine.symbols else []
        check.update(status='managed-exception' if exception else 'observation-boundary' if observation_stopped[0] else 'instruction-budget-stop' if stopped else 'returned',finished=finished,exceptionKind=exception,programCounter=machine.cpu.reg_read(UC_ARM_REG_PC))
        check.update(gcMode='normal' if a.normal_gc else 'forced',parserTablesEntered=len(parsed_tables))
        if row['project']=='samples/Collections/Collections/Collections.nfproj' and a.entropy_model:
            assert finished==1 and exception==13 and len(guid_calls)==5,(finished,exception,len(guid_calls))
            check.update(guidCalls=5,behaviorOracle='Five UUIDs, ArrayList and Hashtable checks reached terminal Sleep(Infinite); deterministic provider is model-only, parking remains unsupported')
        if row['project']=='samples/NumberParser/NumberParserTest/NumberParserTest.nfproj' and finished==1 and exception==13 and len(parsed_tables)==10:
            check['behaviorOracle']='All ten original RunTest calls entered; terminal Sleep(Infinite) remains unsupported. Table values require separate desktop-oracle checks.'
        for name in ['sample_writes','sample_sleeps']:
            check[name]=read(name) if name in machine.symbols else 0
        check['gpioPins']=trace('sample_trace_pins');check['gpioValues']=trace('sample_trace_values');check['sleepMs']=trace('sample_trace_delays')
        if a.button_model:
            assert read('sample_open_pins')==0,'GPIO handles remain open'
            assert finished==1 and exception==0 and check['sample_writes']==4 and check['gpioPins'][:4]==[2]*4 and check['gpioValues'][:4]==[1,0,1,0] and check['sample_sleeps']==4,check
            check.update(status='pass-bounded-adapted-source',behaviorOracle='Four synthetic GPIO25 edges dispatched through pinned Button callbacks; GPIO2 alternates, subscriptions disposed; finite cooperative adaptation')
        if row['project']=='samples/System.Random/System.Random.nfproj' and a.random_cycles:
            cycles=a.random_cycles
            if row['configuration']=='Release' and check['sourcePatches']==0 and stopped and not observation_stopped[0] and check['sample_sleeps']==0 and random_calls.get('Next100')==10 and random_calls.get('Next999999')==10 and random_calls.get('NextBytes')==1 and random_calls.get('NextDouble',0)>100:
                check.update(status='verified-upstream-release-defect',randomCalls=random_calls,behaviorOracle='counter++ inside Conditional Debug.WriteLine argument is erased in Release; final byte-output loop never advances')
                checks.append(check)
                (out/'report.json').write_text(json.dumps({'result':'running','hardwareAccessed':False,'runtimeAbi':5,'checks':checks},indent=2)+'\n')
                print(check['status'],row['configuration'],row['project'],flush=True)
                continue
            assert observation_stopped[0] and exception==0 and random_calls=={'Next100':10*cycles,'Next999999':10*cycles,'NextDouble':20*cycles,'NextBytes':cycles},random_calls
            assert check['sleepMs'][:min(cycles,16)]==[500]*min(cycles,16)
            check.update(randomCalls=random_calls,behaviorOracle=f'pass: {cycles} original loop cycles, both integer ranges, doubles, byte buffers and 500ms synthetic sleeps; infinite Main observed, not completed')
        # Verify an actual behavioral oracle, not just "didn't crash".
        if row['project']=='samples/Beginner/BlinkLed/1-BlinkLed.nfproj':
            assert stopped and check['sample_writes']>=16 and check['gpioPins']==[2]*16 and check['gpioValues']==[1,0]*8 and check['sleepMs']==[500]*16,check
            check['behaviorOracle']='pass: 16 alternating GPIO2 writes with 500ms synthetic delays; infinite entry bounded'
    except Exception as error:check.update(status='blocked-model',diagnostic=str(error))
    checks.append(check)
    (out/'report.json').write_text(json.dumps({'result':'complete' if index==len(report['checks'])-1 else 'running','hardwareAccessed':False,'runtimeAbi':5,'checks':checks},indent=2)+'\n')
    print(check['status'],row['configuration'],row['project'],flush=True)
(out/'report.json').write_text(json.dumps({'result':'complete','hardwareAccessed':False,'runtimeAbi':5,'checks':checks},indent=2)+'\n')
