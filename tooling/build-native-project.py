"""Build a C# project and its C/C++/assembler sources; models or RP2350, never flash."""
import argparse,ctypes,hashlib,json,os,re,shutil,struct,subprocess,sys,time
from pathlib import Path
from msbuild_json import parse_msbuild_json
ROOT=Path(__file__).resolve().parents[1]
BUILD_OUTPUT=None
def digest(path):return hashlib.sha256(Path(path).read_bytes()).hexdigest()
def checked(command,log,cwd=None):
    result=subprocess.run(list(map(str,command)),cwd=cwd or ROOT,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8',errors='replace')
    Path(log).parent.mkdir(parents=True,exist_ok=True);Path(log).write_text(result.stdout,encoding='utf-8')
    if result.returncode:raise RuntimeError(str(log)+': '+result.stdout[-6000:])
    return result.stdout
def changed(path,text):
    if not path.exists() or path.read_text(encoding='utf-8')!=text:path.write_text(text,encoding='utf-8')

def native_callback_operations(ir):
    # Numeric/aggregate managed delegates also emit an unused internal native
    # registration helper. Ignore only that known helper when it has no call
    # sites; ordinary delegate invocation itself needs no native registry.
    calls=set(re.findall(r'\bcall\s+[^\n]*?@([A-Za-z0-9_.$]+)\(',ir))
    helper=r'^define[^\n]*@(?P<name>ha_m?cb_[0-9]+_register)\([^\n]*\)[^\n]*\{\n.*?^}'
    used=re.sub(helper,lambda m:m[0] if m['name'] in calls else '',ir,flags=re.M|re.S)
    return bool(re.search(r'\bcall\s+[^\n]*@ha_callbacks?_[A-Za-z0-9_]+\(',used))
def sections(path):
    image=path.read_bytes()
    if image[:6]!=b'\x7fELF\x01\x01':return {}
    offset=struct.unpack_from('<I',image,32)[0];stride,count,names=struct.unpack_from('<HHH',image,46)
    rows=[struct.unpack_from('<10I',image,offset+i*stride) for i in range(count)];strings=rows[names];data=image[strings[4]:strings[4]+strings[5]]
    return {data[r[0]:].split(b'\0',1)[0].decode('ascii','replace'):r[5] for r in rows if r[0]}
def dependencies(path):
    text=path.read_text(encoding='utf-8').replace('\\\n',' ');text=text.split(': ',1)[1]
    return [Path(re.sub(r'\\([ #\\])',r'\1',s).replace('$$','$')) for s in re.split(r'(?<!\\)\s+',text.strip()) if s]
def cmake_value(value):
    value=str(value).replace('\\','/')
    if ';' in value or '\n' in value or '\r' in value or ']==]' in value:raise RuntimeError('CMake input contains an unsupported separator')
    return '[==['+value+']==]'
def main():
    global BUILD_OUTPUT
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--project',type=Path,required=True);p.add_argument('--output',type=Path,required=True)
    p.add_argument('--configuration',choices=['Debug','Release'],default='Debug');p.add_argument('--target',choices=['model-arm','model-host','model-riscv','rp2350'])
    p.add_argument('--riscv-gcc',type=Path)
    p.add_argument('--dotnet',default=os.environ.get('DOTNET_HOST_PATH') or shutil.which('dotnet') or str(Path.home()/'.dotnet/dotnet.exe'))
    p.add_argument('--llvm-bin',default=os.environ.get('NILFRAMEWORK_LLVM_BIN'));p.add_argument('--arm-toolchain',default=os.environ.get('PICO_TOOLCHAIN_PATH'))
    p.add_argument('--pico-sdk',default=os.environ.get('PICO_SDK_PATH'));p.add_argument('--picotool-dir',default=os.environ.get('picotool_DIR'))
    p.add_argument('--ninja',default=os.environ.get('CMAKE_MAKE_PROGRAM') or shutil.which('ninja'));p.add_argument('--cmake',default=shutil.which('cmake'))
    p.add_argument('--compiler',type=Path);p.add_argument('--artifacts-path');p.add_argument('--skip-managed',action='store_true');p.add_argument('--run-model',action='store_true')
    p.add_argument('--emit-only',action='store_true',help='Emit verified IL/LLVM inputs for a vendor SDK backend; never link or execute')
    p.add_argument('--board-console',action='store_true',help='The board firmware provides hex_console_write, so Console and Debug text goes to its serial console')
    p.add_argument('--debug-agent',action='store_true',help='Instrument Debug code with safe points for the cooperative debug agent (vendor backends other than RP2350 opt in explicitly)')
    p.add_argument('--device-identity',type=Path)
    p.add_argument('--pinned-sources',type=Path,help='Folder that keeps downloaded pinned sources (the HTTP client); default: the NilFramework cache of the user')
    p.add_argument('--resolver',choices=['shadow','dotnet']);p.add_argument('--resolver-plugin',type=Path)
    p.add_argument('--board',help='Validated board ID or JSON path; configuration only, never flash')
    a=p.parse_args();project=a.project.resolve();out=a.output.resolve()
    if out.is_relative_to(project.parent) or out.is_relative_to(ROOT):p.error('Choose an output directory outside the project/SDK checkout')
    out.mkdir(parents=True,exist_ok=True);BUILD_OUTPUT=out
    (out/'build-report.json').write_text(json.dumps({'result':'building','hardwareValidated':False,'flashed':False}),encoding='utf-8')
    start=time.perf_counter();lock=json.loads((ROOT/'tooling/toolchain-lock.json').read_text(encoding='utf-8-sig'))
    if not a.llvm_bin:raise RuntimeError('Set NILFRAMEWORK_LLVM_BIN or --llvm-bin to the pinned LLVM bin directory')
    llvm=Path(a.llvm_bin).resolve();version=checked([llvm/'clang.exe','--version'],out/'clang-version.log')
    if 'clang version '+lock['llvm']['version'] not in version:raise RuntimeError('Expected LLVM '+lock['llvm']['version'])
    compiler=a.compiler or (ROOT/'tools/compiler/NilFramework.Compiler.dll' if (ROOT/'tools/compiler/NilFramework.Compiler.dll').exists() else ROOT/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll')
    if not compiler.exists():raise RuntimeError('Build/publish the NilFramework compiler first, or pass --compiler')
    artifacts=Path(a.artifacts_path).resolve() if a.artifacts_path else (None if a.skip_managed else out/'managed')
    props=['-p:Configuration='+a.configuration,'-p:NilFrameworkSkipNativeBuild=true','-p:CopyLocalLockFileAssemblies=true','-p:NilFrameworkPython='+sys.executable]
    if artifacts:props+=['-p:ArtifactsPath='+str(artifacts)]
    if a.target:props+=['-p:NilFrameworkTarget='+a.target]
    if a.board_console:props+=['-p:NilFrameworkBoardConsole=true']
    board=None
    board_raw=checked([a.dotnet,'msbuild',project,'-nologo',*props,'-getProperty:NilFrameworkBoard,NilFrameworkBoardDirectory,NilFrameworkPlatform,NilFrameworkHttp,NilFrameworkHttpSources'],out/'board-evaluation.json')
    board_properties=parse_msbuild_json(board_raw)['Properties']
    http_report=None
    if (board_properties.get('NilFrameworkHttp') or '').lower()=='true' and not a.skip_managed:
        from http_client_sources import provide
        http_report=provide(ROOT,board_properties['NilFrameworkHttpSources'],a.pinned_sources)
    selected=a.board or board_properties.get('NilFrameworkBoard')
    directory=board_properties.get('NilFrameworkBoardDirectory')
    if selected:
        from board_profiles import generate
        selected_path=Path(selected)
        if not selected_path.is_absolute() and (project.parent/selected_path).is_file():selected=str((project.parent/selected_path).resolve())
        directory=out/'board';generate(selected,directory)
        # Keep the managed board-preparation target aligned with a CLI override.
        props+=['-p:NilFrameworkBoard='+str(selected)]
    elif directory:
        directory=Path(directory);directory=directory if directory.is_absolute() else project.parent/directory
    if directory:
        from project_board import validated_directory
        board=validated_directory(directory)
        if board['platform']!='RP2354':raise RuntimeError('This native project backend applies RP2354 BSPs only; use the STM32 board build workflow for this profile')
        configured_platform=board_properties.get('NilFrameworkPlatform')
        if configured_platform and configured_platform!=board['platform']:raise RuntimeError('Board platform conflicts with NilFrameworkPlatform')
        props+=['-p:NilFrameworkBoardDirectory='+board['directory'],'-p:NilFrameworkPlatform='+board['platform']]
    if not a.skip_managed:checked([a.dotnet,'build',project,'--nologo',*props],out/'managed-build.log')
    names='TargetPath,AssemblyName,TargetFramework,NilFrameworkEntryPoint,NilFrameworkOutputName,NilFrameworkTarget,NilFrameworkExpectedResult,NilFrameworkHeapBytes,NilFrameworkStackBytes,NilFrameworkStressGc,NilFrameworkPicoBoard,NilFrameworkBoardDirectory,NilFrameworkMaxMethods,NilFrameworkMaxGenericTypes,NilFrameworkMaxAssemblies,NilFrameworkResolver,NilFrameworkResolverPlugin,NilFrameworkUsbDiagnostics,NilFrameworkNativeCallbacks,NilFrameworkUsbDebug,NilFrameworkParkOnInfiniteSleep'
    raw=checked([a.dotnet,'msbuild',project,'-nologo','-t:ResolveReferences',*props,'-getProperty:'+names,'-getItem:ReferenceCopyLocalPaths,NilFrameworkNativeSource,NilFrameworkNativeInclude,NilFrameworkNativeDefine,NilFrameworkNativeLibrary,NilFrameworkNativeArchive'],out/'project-evaluation.json')
    data=parse_msbuild_json(raw);properties=data['Properties'];items=data['Items']
    entry=properties['NilFrameworkEntryPoint'];target=a.target or properties['NilFrameworkTarget'] or 'model-arm'
    # The project property is the user's switch; --debug-agent only states that this vendor backend can host the agent.
    usb_debug=properties['NilFrameworkUsbDebug'].lower()=='true' and (target=='rp2350' or a.debug_agent) and (a.configuration=='Debug' or target=='rp2350')
    if usb_debug and a.configuration!='Debug':raise RuntimeError('USB agent is allowed only in Debug firmware')
    if not entry or target not in ['model-arm','model-host','model-riscv','rp2350']:raise RuntimeError('Set NilFrameworkEntryPoint and a supported NilFrameworkTarget')
    if properties['TargetFramework']!='net10.0':raise RuntimeError('Initial native project SDK requires profile-compatible net10.0 assemblies')
    stem=properties['NilFrameworkOutputName'] or properties['AssemblyName']
    if not re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*',stem):raise RuntimeError('NilFrameworkOutputName must be a C identifier')
    def paths(name):return [Path(x['FullPath']).resolve() for x in items.get(name,[])]
    sources=paths('NilFrameworkNativeSource');includes=paths('NilFrameworkNativeInclude');system_includes=[Path(x['FullPath']).resolve() for x in items.get('NilFrameworkNativeInclude',[]) if x.get('System','').lower()=='true'];includes=[x for x in includes if x not in system_includes];defines=[x['Identity'] for x in items.get('NilFrameworkNativeDefine',[])]
    archives=paths('NilFrameworkNativeArchive')
    if len(archives)>16 or len(set(archives))!=len(archives) or any(x.suffix.lower() not in ['.a','.lib'] or not x.is_file() for x in archives):raise RuntimeError('Native archives must be unique existing .a/.lib files (max 16)')
    if any(d.split('=',1)[0]=='HA_APP_NATIVE_CALLBACKS' for d in defines):raise RuntimeError('Use NilFrameworkNativeCallbacks instead of overriding HA_APP_NATIVE_CALLBACKS')
    if len(sources)>256 or len(set(sources))!=len(sources) or any(s.suffix not in ['.c','.cpp','.cc','.cxx','.S'] or not s.is_file() for s in sources):raise RuntimeError('Native sources must be unique existing .c/.cpp/.cc/.cxx/.S files (max 256)')
    if any('\n' in d or '\r' in d or not re.match(r'^[A-Za-z_][A-Za-z0-9_]*(?:=|$)',d) for d in defines):raise RuntimeError('Invalid native define')
    assembly=Path(properties['TargetPath']);refs=sorted({x for x in paths('ReferenceCopyLocalPaths') if x.suffix.lower()=='.dll'})
    opt='2' if a.configuration=='Release' else '0';host=target=='model-host';ir=out/(stem+'.ll');mapping=ir.with_suffix('.nilframework.json');header=ir.with_suffix('.interop.h')
    input_files=[assembly,*refs,*[x.with_suffix('.pdb') for x in [assembly,*refs] if x.with_suffix('.pdb').exists()],compiler,*compiler.parent.glob('*.dll'),*compiler.parent.glob('*.deps.json')]
    resolver=a.resolver or properties['NilFrameworkResolver'] or 'dotnet'
    plugin=a.resolver_plugin or (Path(properties['NilFrameworkResolverPlugin']) if properties['NilFrameworkResolverPlugin'] else None)
    if resolver not in ['shadow','dotnet']:raise RuntimeError('Choose dotnet or shadow; legacy is only available through shadow comparisons')
    if plugin:
        plugin=(plugin if plugin.is_absolute() else project.parent/plugin).resolve()
        if not plugin.is_file():raise RuntimeError('Resolver plugin does not exist: '+str(plugin))
        input_files += [plugin,*plugin.parent.glob('*.dll'),*plugin.parent.glob('*.deps.json')]
    limits={key:properties[prop] for key,prop in [('max-methods','NilFrameworkMaxMethods'),('max-generic-types','NilFrameworkMaxGenericTypes'),('max-assemblies','NilFrameworkMaxAssemblies')] if properties[prop]}
    aot_key=digest_bytes(json.dumps({'inputs':{str(x):digest(x) for x in input_files},'entry':entry,'host':host,'opt':opt,'limits':limits,'resolver':resolver,'plugin':str(plugin) if plugin else None,'usbDebug':usb_debug,'park':properties['NilFrameworkParkOnInfiniteSleep'].lower()=='true'},sort_keys=True).encode())
    state=out/'aot-state.json';aot_cached=False
    if state.exists():
        try:
            saved=json.loads(state.read_text());aot_cached=saved['key']==aot_key and all(Path(n).exists() and digest(n)==h for n,h in saved['outputs'].items())
        except (ValueError,KeyError):pass
    if not aot_cached:
        command=[a.dotnet,compiler,assembly,entry,ir,'--objects='+('host64' if host else 'arm32'),*['--reference='+str(x) for x in refs]]
        command+=['--'+key+'='+value for key,value in limits.items()]
        if a.resolver or properties['NilFrameworkResolver'] or plugin: command+=['--resolver='+resolver]
        if plugin:command+=['--resolver-plugin='+str(plugin)]
        if opt=='2':command+=['--optimize']
        if usb_debug:command+=['--usb-debug']
        if properties['NilFrameworkParkOnInfiniteSleep'].lower()=='true':command+=['--park-infinite-sleep']
        checked(command,out/'aot.log');outputs={str(x):digest(x) for x in [ir,mapping,header] if x.exists()}
        state.write_text(json.dumps({'key':aot_key,'outputs':outputs},indent=2),encoding='utf-8')
    debug=json.loads(mapping.read_text(encoding='utf-8'));signature=debug['entryPoint']
    generated_ir=ir.read_text(encoding='utf-8')
    if '@hex_object_clone(' in generated_ir:
        clone_source=ROOT/'framework/native/object_clone.c'
        if clone_source not in sources:sources.append(clone_source)
        if ROOT/'framework/native' not in includes:includes.append(ROOT/'framework/native')
    stack_trace='@hex_stack_trace(' in generated_ir
    weak_references='@hex_weak_' in generated_ir
    diagnostic_profile=stack_trace or weak_references
    native_math=bool(re.search(r'\bcall\s+double\s+@ha_math_(?:exp|log|sqrt|pow)\(',generated_ir))
    if re.search(r'\bcall\s+i32\s+@hex_entropy_words\(',generated_ir):
        entropy_source=ROOT/'framework/native/entropy.c'
        if entropy_source not in sources:sources.append(entropy_source)
    if re.search(r'\bcall\s+i32\s+@hex_file_\w+\(',generated_ir):
        files_source=ROOT/'framework/native/files.c'
        if files_source not in sources:sources.append(files_source)
    if re.search(r'\bcall\s+i32\s+@hex_directory_\w+\(',generated_ir):
        directory_source=ROOT/'framework/native/directories.c'
        if directory_source not in sources:sources.append(directory_source)
    if re.search(r'\bcall\s+(?:i32|i64|float|double)\s+@hex_bitconverter_\w+\(',generated_ir):
        bitconverter_source=ROOT/'framework/native/bitconverter.c'
        if bitconverter_source not in sources:sources.append(bitconverter_source)
    if re.search(r'\bcall\s+i32\s+@hex_i2s_\w+\(',generated_ir):
        i2s_source=ROOT/'framework/native/i2s.c'
        if i2s_source not in sources:sources.append(i2s_source)
    if re.search(r'\bcall\s+i32\s+@hex_rmt_\w+\(',generated_ir):
        rmt_source=ROOT/'framework/native/rmt.c'
        if rmt_source not in sources:sources.append(rmt_source)
    if re.search(r'\bcall\s+i32\s+@hex_tls_\w+\(',generated_ir):
        for name in ['tls.c','sockets.c']:
            source=ROOT/'framework/native'/name
            if source not in sources:sources.append(source)
    if re.search(r'\bcall\s+i32\s+@hex_debugger_attached\(',generated_ir):
        debugger_source=ROOT/'framework/native/debugger.c'
        if debugger_source not in sources:sources.append(debugger_source)
    if re.search(r'\bcall\s+i32\s+@hex_x509_\w+\(',generated_ir):
        x509_source=ROOT/'framework/native/x509.c'
        if x509_source not in sources:sources.append(x509_source)
    if re.search(r'\bcall\s+i32\s+@hex_volume_\w+\(',generated_ir):
        volumes_source=ROOT/'framework/native/volumes.c'
        if volumes_source not in sources:sources.append(volumes_source)
    if re.search(r'\bcall\s+i32\s+@hex_sdcard_\w+\(',generated_ir):
        sdcard_source=ROOT/'framework/native/sdcard.c'
        if sdcard_source not in sources:sources.append(sdcard_source)
    if re.search(r'\bcall\s+i32\s+@hex_storage_event_\w+\(',generated_ir):
        storage_events_source=ROOT/'framework/native/storage_events.c'
        if storage_events_source not in sources:sources.append(storage_events_source)
    if re.search(r'\bcall\s+i32\s+@hex_custom_event_\w+\(',generated_ir):
        events_source=ROOT/'framework/native/native_events.c'
        if events_source not in sources:sources.append(events_source)
    if re.search(r'\bcall\s+i32\s+@hex_socket_\w+\(',generated_ir):
        sockets_source=ROOT/'framework/native/sockets.c'
        if sockets_source not in sources:sources.append(sockets_source)
    if re.search(r'\bcall\s+i32\s+@hex_dns_\w+\(',generated_ir):
        dns_source=ROOT/'framework/native/dns.c'
        if dns_source not in sources:sources.append(dns_source)
    if re.search(r'\bcall\s+i32\s+@hex_netif_\w+\(',generated_ir):
        netif_source=ROOT/'framework/native/netif.c'
        if netif_source not in sources:sources.append(netif_source)
    if re.search(r'\bcall\s+i32\s+@hex_wifi_\w+\(',generated_ir):
        wifi_source=ROOT/'framework/native/wifi.c'
        if wifi_source not in sources:sources.append(wifi_source)
    if re.search(r'\bcall\s+i32\s+@hex_dac_\w+\(',generated_ir):
        dac_source=ROOT/'framework/native/dac.c'
        if dac_source not in sources:sources.append(dac_source)
    if re.search(r'\bcall\s+i32\s+@hex_onewire_\w+\(',generated_ir):
        onewire_source=ROOT/'framework/native/onewire.c'
        if onewire_source not in sources:sources.append(onewire_source)
    if re.search(r'\bcall\s+i32\s+@hex_pulse_\w+\(',generated_ir):
        pulse_source=ROOT/'framework/native/pulse.c'
        if pulse_source not in sources:sources.append(pulse_source)
    platform_wait=bool(re.search(r'\bcall\s+i32\s+@hex_thread_sleep_ms\(',generated_ir))
    callbacks_option=properties['NilFrameworkNativeCallbacks'].lower() or 'true'
    if callbacks_option not in ['true','false']:raise RuntimeError('NilFrameworkNativeCallbacks must be true or false')
    native_callbacks=callbacks_option=='true'
    if not native_callbacks and native_callback_operations(generated_ir):raise RuntimeError('NilFrameworkNativeCallbacks=false conflicts with reachable native callback operations')
    if native_math:
        math_source=ROOT/'framework/native/math.c'
        if math_source not in sources:sources.append(math_source)
        if target!='rp2350':
            fallback=out/'math-include';fallback.mkdir(exist_ok=True)
            changed(fallback/'math.h','double exp(double); double log(double); double sqrt(double); double pow(double,double);\n')
            includes.append(fallback)
    if len(sources)>256:raise RuntimeError('Optional framework sources exceed native source budget (256)')
    device_identity=None
    if a.device_identity:
        device_identity=json.loads(a.device_identity.read_text(encoding='utf-8'))
        native_inputs={str(x):digest(x) for x in [*sources,*archives]}
        for directory in includes:
            for header_path in directory.rglob('*.h'):native_inputs[str(header_path)]=digest(header_path)
        device_identity['buildId']=digest_bytes(json.dumps({'aot':aot_key,'identity':device_identity,'native':native_inputs},sort_keys=True).encode())
        generated_identity=out/'device_identity.c';changed(generated_identity,'const char *ha_usb_device_identity(void){return '+json.dumps(json.dumps(device_identity,separators=(',',':')))+';}\n');sources.append(generated_identity)
    if signature['arguments'] or signature['returnKind'] not in ['Int32','Void']:raise RuntimeError('Native project entry must be static int/void with no arguments')
    exports=debug.get('nativeExports',[])
    heap=int(properties['NilFrameworkHeapBytes'] or 16384);stack=int(properties['NilFrameworkStackBytes'] or 16384)
    if not 1024<=heap<=1048576 or not 1024<=stack<=131072:raise RuntimeError('NilFrameworkHeapBytes must be 1024..1048576 and NilFrameworkStackBytes 1024..131072; what a board can hold is decided when its firmware is linked')
    stress=int(properties['NilFrameworkStressGc'].lower()=='true');objects=[];rebuilt=[];object_dir=out/'objects';object_dir.mkdir(exist_ok=True)
    target_flags=['--target=x86_64-pc-windows-msvc'] if host else ['--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-mfpu=fpv5-sp-d16']
    if target=='model-riscv':target_flags=['--target=riscv32-unknown-elf','-march=rv32imac_zicsr_zifencei','-mabi=ilp32']
    runtime=[ROOT/'runtime/src'/(n+'.c') for n in ['heap','strings','exceptions','handles','statics','unwind','numeric','delegates','callbacks','marshalling','marshal_callbacks','callback_queue','memory','arm_memory']]
    if diagnostic_profile:
        from trace_runtime import prepare
        trace_dir=out/'trace-runtime';overlay=prepare(ROOT,trace_dir)
        runtime=[overlay.get(source.name,source) for source in runtime]
        trace_source=ROOT/'framework/native/stacktrace.c'
        if trace_source not in sources:sources.append(trace_source)
        includes.append(ROOT/'framework/native')
    # Real Pico builds compile native sources with the SDK's own include/ABI setup.
    compile_sources=[ir] if target=='rp2350' else [ir,*runtime,ROOT/'sdk/app_main.c',*sources]
    native_defines=defines+['HA_APP_HEAP_BYTES='+str(heap),'HA_APP_STRESS_GC='+str(stress),'HA_APP_NATIVE_CALLBACKS='+str(int(native_callbacks))]
    if diagnostic_profile:native_defines.append('HA_APP_DIAGNOSTIC_HANDLES=1')
    if platform_wait:native_defines+=['HA_APP_PLATFORM_WAIT=1']
    if a.emit_only:
        report={'result':'pass','phase':'aot','debugAgent':usb_debug,'configuration':a.configuration,'platform':board_properties.get('NilFrameworkPlatform'),'artifact':str(ir),'artifactSha256':digest(ir),'debugMap':str(mapping),'interopHeader':str(header),'entryReturnKind':signature['returnKind'],'sources':list(map(str,sources)),'runtimeSources':list(map(str,runtime)),'includes':list(map(str,includes)),'defines':native_defines,'archives':list(map(str,archives)),'heapBytes':heap,'stackBytes':stack,'hardwareValidated':False,'flashed':False}
        report['compilerWorkingDirectory']=str(ROOT)
        report['inputFiles']={str(path.resolve()):digest(path) for path in set(input_files+sources+archives) if path.is_file()}
        (out/'build-report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(json.dumps(report,indent=2));return
    if signature['returnKind']=='Void':native_defines+=['HA_APP_ENTRY_VOID=1']
    for index,source in enumerate(compile_sources):
        obj=object_dir/(str(index)+'-'+source.stem+'.o');objects.append(obj);dep=obj.with_suffix('.d');cache=obj.with_suffix('.json')
        flags=['-O'+opt,'-g','-ffunction-sections','-fdata-sections']
        if source.suffix=='.ll':flags+=['-Wno-override-module']+([] if host else ['-Wa,-L'])
        else:
            flags+=['-ffreestanding','-fno-builtin','-fno-strict-aliasing','-I'+str(ROOT/'runtime/include'),'-I'+str(out),*['-I'+str(i) for i in includes],*[part for directory in system_includes for part in ['-isystem',str(directory)]],*['-D'+d for d in native_defines],'-MD' if system_includes else '-MMD','-MF',str(dep)]
            if source.suffix=='.c':flags+=['-std=c11','-Wall','-Wextra','-Werror']
            elif source.suffix!='.S':flags+=['-std=c++17','-fno-exceptions','-fno-rtti','-Wall','-Wextra','-Werror']
        command=[llvm/'clang.exe',*target_flags,*flags,'-c',source,'-o',obj];key=digest_bytes(json.dumps(list(map(str,command))).encode()+source.read_bytes()+version.encode());hit=False
        if cache.exists() and obj.exists():
            try:
                record=json.loads(cache.read_text());hit=record['key']==key and record['object']==digest(obj) and all(Path(n).exists() and digest(n)==h for n,h in record['dependencies'].items())
            except (ValueError,KeyError):pass
        if not hit:
            checked(command,object_dir/(str(index)+'.log'));deps=dependencies(dep) if source.suffix!='.ll' else []
            cache.write_text(json.dumps({'key':key,'object':digest(obj),'dependencies':{str(x):digest(x) for x in deps}},indent=2),encoding='utf-8');rebuilt.append(str(source))
    arm=Path(a.arm_toolchain).resolve() if a.arm_toolchain else None
    if not host and not arm and target!='model-riscv':raise RuntimeError('Set PICO_TOOLCHAIN_PATH or --arm-toolchain')
    if target=='rp2350':
        if not a.pico_sdk or not a.cmake:raise RuntimeError('RP2350 requires PICO_SDK_PATH and CMake')
        sdk=Path(a.pico_sdk).resolve();commit=checked(['git','-C',sdk,'rev-parse','HEAD'],out/'sdk-commit.log').strip()
        if commit!=lock['picoSdkCommit']:raise RuntimeError('Pico SDK must match pinned commit '+lock['picoSdkCommit'])
        libraries=[x['Identity'] for x in items.get('NilFrameworkNativeLibrary',[])]
        if native_math and 'm' not in libraries:libraries.append('m')
        if any(not re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*',n) for n in libraries):raise RuntimeError('Native SDK library must be a target identifier')
        values={'NILFRAMEWORK_ROOT':str(ROOT),'NILFRAMEWORK_OBJECT':str(objects[0]),'NILFRAMEWORK_GENERATED':str(out),'NILFRAMEWORK_HEAP':str(heap),'NILFRAMEWORK_STACK':str(stack),'NILFRAMEWORK_STRESS':str(stress)}
        values['NILFRAMEWORK_USB_DIAGNOSTICS']='1' if properties['NilFrameworkUsbDiagnostics'].lower()=='true' else '0'
        values['NILFRAMEWORK_USB_DEBUG']='1' if usb_debug else '0'
        if diagnostic_profile:values['NILFRAMEWORK_TRACE_RUNTIME_DIR']=str(trace_dir)
        if board:values['NILFRAMEWORK_BOARD_DIR']=board['directory']
        text='\n'.join('set('+k+' '+cmake_value(v)+')' for k,v in values.items())+'\n'
        for k,v in {'NILFRAMEWORK_SOURCES':sources,'NILFRAMEWORK_INCLUDES':includes,'NILFRAMEWORK_SYSTEM_INCLUDES':system_includes,'NILFRAMEWORK_DEFINES':native_defines,'NILFRAMEWORK_LIBRARIES':libraries,'NILFRAMEWORK_ARCHIVES':archives,'NILFRAMEWORK_EXPORTS':exports}.items():text+='set('+k+' '+' '.join(cmake_value(x) for x in v)+')\n'
        inputs=out/'native-inputs.cmake';changed(inputs,text);firmware=out/'firmware';os.environ['PICO_SDK_PATH']=str(sdk)
        command=[a.cmake,'-S',ROOT/'sdk/pico','-B',firmware,'-G','Ninja','-DNILFRAMEWORK_INPUTS='+str(inputs),'-DCMAKE_BUILD_TYPE='+a.configuration,'-DPICO_TOOLCHAIN_PATH='+str(arm),'-DPICO_BOARD='+(properties['NilFrameworkPicoBoard'] or 'pico2'),'-DPICO_STACK_SIZE='+str(stack)]
        if a.ninja:command+=['-DCMAKE_MAKE_PROGRAM='+str(a.ninja)]
        if a.picotool_dir:command+=['-Dpicotool_DIR='+str(a.picotool_dir)]
        checked(command,out/'cmake-configure.log');checked([a.cmake,'--build',firmware],out/'cmake-build.log');artifact=firmware/'nilframework_app.elf'
    elif host:
        changed(out/'ntdll.def','LIBRARY ntdll.dll\nEXPORTS\n__chkstk\n')
        checked([llvm/'llvm-dlltool.exe','-m','i386:x86-64','-d',out/'ntdll.def','-l',out/'ntdll.lib'],out/'stack-probe.log');artifact=out/(stem+'.dll')
        libraries=[]
        if native_math:
            changed(out/'ucrtbase.def','LIBRARY ucrtbase.dll\nEXPORTS\nexp\nlog\npow\nsqrt\n')
            checked([llvm/'llvm-dlltool.exe','-m','i386:x86-64','-d',out/'ucrtbase.def','-l',out/'ucrtbase.lib'],out/'ucrtbase.log');libraries=[out/'ucrtbase.lib']
        checked([llvm/'lld-link.exe','/dll','/noentry','/opt:ref','/export:hex_app_run_once','/export:hex_app_status','/out:'+str(artifact),*objects,out/'ntdll.lib',*archives,*libraries],out/'link.log')
    else:
        changed(out/'app.ld','SECTIONS { . = 0x10000; .text : { *(.text*) } .rodata : { *(.rodata*) } .ARM.exidx : { __exidx_start = .; *(.ARM.exidx*) __exidx_end = .; } . = 0x20000000; .data : { *(.data*) } .bss (NOLOAD) : { *(.bss*) *(COMMON) } }')
        libs=[] if target=='model-riscv' else list(arm.glob('lib/gcc/arm-none-eabi/*/thumb/v8-m.main/nofp/libgcc.a'))
        if target!='model-riscv' and len(libs)!=1:raise RuntimeError('Expected one Cortex-M33 softfp libgcc in toolchain')
        if native_math and target!='model-riscv':libs=['--start-group',*libs,*[checked([arm/'bin/arm-none-eabi-gcc.exe','-mcpu=cortex-m33','-mthumb','-mfloat-abi=soft','-print-file-name='+name],out/(name+'.log')).strip() for name in ['libm.a','libc.a']],'--end-group']
        if target=='model-riscv':
            if not a.riscv_gcc:raise RuntimeError('RISC-V models require --riscv-gcc')
            libs=[checked([a.riscv_gcc,'-march=rv32imac_zicsr_zifencei','-mabi=ilp32','-print-libgcc-file-name'],out/'riscv-libgcc.log').strip()]
            if native_math:libs=['--start-group',*libs,*[checked([a.riscv_gcc,'-march=rv32imac_zicsr_zifencei','-mabi=ilp32','-print-file-name='+name],out/('riscv-'+name+'.log')).strip() for name in ['libm.a','libc.a']],'--end-group']
        artifact=out/(stem+('.riscv.elf' if target=='model-riscv' else '.arm.elf'));checked([llvm/'ld.lld.exe','-T',out/'app.ld','--entry=hex_app_run_once','--gc-sections',*['--undefined='+n for n in exports],'-o',artifact,*objects,*archives,*libs],out/'link.log')
    if not host:checked([sys.executable,ROOT/'tooling/bind-debug-map.py','--map',mapping,'--elf',artifact,'--output',artifact.with_suffix('.nilframework.json')],out/'bind-map.log')
    model_result=None
    if a.run_model:
        if target=='rp2350':raise RuntimeError('--run-model is only valid for CPU model targets')
        expected=int(properties['NilFrameworkExpectedResult'] or 0)
        if host:
            library=ctypes.CDLL(str(artifact));value=library.hex_app_run_once();status=ctypes.c_int32.in_dll(library,'hex_app_status').value
        elif target=='model-riscv':
            sys.path.insert(0,str(ROOT/'tests'));from riscv_machine import RiscvMachine
            machine=RiscvMachine(llvm,artifact);value=ctypes.c_int32(machine.call('hex_app_run_once')).value;status=int.from_bytes(machine.cpu.mem_read(machine.symbols['hex_app_status'],4),'little')
        else:
            sys.path.insert(0,str(ROOT/'tests'));from arm_machine import ArmMachine
            from unicorn.arm_const import UC_ARM_REG_C1_C0_2
            machine=ArmMachine(llvm,artifact);machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000);value=ctypes.c_int32(machine.call('hex_app_run_once')).value;status=int.from_bytes(machine.cpu.mem_read(machine.symbols['hex_app_status'],4),'little')
        if value!=expected or status:raise RuntimeError('Model failed: result='+str(value)+', expected='+str(expected)+', status='+str(status))
        model_result={'result':value,'status':status,'expected':expected}
    sizes=sections(artifact)
    report={'result':'pass','target':target,'configuration':a.configuration,'artifact':str(artifact),'artifactSha256':digest(artifact),'sections':sizes,
            'heapReservationBytes':heap,'stackReservationBytes':stack if target=='rp2350' else None,'reservationsAreMeasuredPeaks':False,
            'aotCacheHit':aot_cached,'nativeObjectsRebuilt':rebuilt,'nativeSources':list(map(str,sources)),'nativeSystemIncludes':list(map(str,system_includes)),'nativeMath':native_math,'platformWait':platform_wait,'nativeCallbacks':native_callbacks,'stackTrace':stack_trace,'weakReferences':weak_references,'managedInputs':debug.get('inputAssemblies',[]),
            'reachableManagedMethods':len(debug['methods']),'compilation':debug.get('compilation'),'resolver':debug.get('resolver'),'modelExecution':model_result,'hardwareValidated':False,'flashed':False,'elapsedSeconds':round(time.perf_counter()-start,3)}
    if target=='rp2350':
        report['uf2']=str(artifact.with_suffix('.uf2'))
        if not artifact.with_suffix('.uf2').exists():raise RuntimeError('SDK did not produce the expected UF2')
        symbols={parts[-1]:int(parts[0],16) for line in checked([llvm/'llvm-nm.exe',artifact],out/'symbols.log').splitlines() if len(parts:=line.split())==3 and re.fullmatch('[0-9a-fA-F]+',parts[0])}
        report['flashImageBytes']=symbols['__flash_binary_end']-symbols['__flash_binary_start']
        report['staticRamBytes']=sum(sizes.get(n,0) for n in ['.ram_vector_table','.uninitialized_data','.data','.tdata','.tbss','.bss','.scratch_x','.scratch_y'])
        report['nativeHeapReservationBytes']=sizes.get('.heap',0)
        report['stackReservationBytes']=symbols['__StackTop']-symbols['__StackBottom']
        if report['stackReservationBytes']!=stack:raise RuntimeError('Linked stack reservation does not match project configuration')
    report['board']=board
    report['platform']=board_properties.get('NilFrameworkPlatform')
    report['deviceIdentity']=device_identity
    report['nativeArchives']=[{'path':str(x),'sha256':digest(x)} for x in archives]
    tracked=set(input_files+compile_sources+archives)
    for cache_file in object_dir.glob('*.json'):
        tracked.update(Path(name) for name in json.loads(cache_file.read_text()).get('dependencies',{}))
    report['compilerWorkingDirectory']=str(ROOT)
    report['inputFiles']={str(path.resolve()):digest(path) for path in tracked if path.is_file()}
    (out/'build-report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(json.dumps(report,indent=2))
def digest_bytes(data):return hashlib.sha256(data).hexdigest()
if __name__=='__main__':
    try:main()
    except (RuntimeError,OSError,ValueError,KeyError) as ex:
        if BUILD_OUTPUT:(BUILD_OUTPUT/'build-report.json').write_text(json.dumps({'result':'fail','message':str(ex),'hardwareValidated':False,'flashed':False},indent=2),encoding='utf-8')
        print('HEXBUILD: '+str(ex),file=sys.stderr);sys.exit(1)
