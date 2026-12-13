"""Execute unchanged pinned drivers on protocol models, host and Thumb, O0/O2.

Uses the source cache populated by audit-nanoframework-libraries.py --fetch.
No original project scripts, peripheral SDK or physical hardware are executed.
"""
import argparse
import ctypes
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET

REPO = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(REPO / 'tests'))
from arm_machine import ArmMachine, link


def run(args, log):
    result = subprocess.run(list(map(str, args)), stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            encoding='utf-8', errors='replace')
    log.write_text(result.stdout, encoding='utf-8')
    if result.returncode:
        raise RuntimeError(f'{args[0]} failed; see {log}:\n{result.stdout[-2500:]}')


def golden(name, a, b, fault):
    trace = []
    def i2c(op, write, read=(), status=1, transferred=None):
        trace.extend([3, op, len(write), len(read), *write, *read, status,
                      len(write) + len(read) if transferred is None else transferred])
    if name.startswith('At24'):
        trace.extend([1, 0, 0x50, 0])
        if name == 'At24Bulk':
            address = 0x120 + (a & 7); data = [a & 255, b & 255, 42]
            i2c(0, [address >> 8, address & 255, *data]); i2c(2, [address >> 8, address & 255], data)
            expected = 3000 + sum(data)
        elif name == 'At24Rollover':
            i2c(0, [15, 255, a & 255]); i2c(2, [15, 255], [a & 255]); i2c(1, [], [b & 255])
            expected = 1000 + (a & 255) + (b & 255)
        elif name == 'At24Short':
            i2c(0, [1, 0x23, a & 255], status=4 if fault == 1 else 3, transferred=0 if fault == 1 else 1)
            expected = -2 if fault == 1 else -1
        else:
            expected = 111
        trace.append(2)
    elif name in ('RelaySet', 'RelayModify', 'ModuleSet'):
        trace.extend([1, 0, 0x26, 0])
        if name == 'RelaySet':
            i2c(0, [0x11, 255 if a & 1 else 0]); expected = a
        elif name == 'RelayModify':
            i2c(0, [0x11]); i2c(1, [], [b & 255])
            value = (b & 255) & ~(1 << (a & 3)) if b & 1 else (b & 255) | (1 << (a & 3))
            i2c(0, [0x11, value]); i2c(0, [0x10, 1]); i2c(0, [0x10]); i2c(1, [], [1]); expected = 1
        else:
            i2c(0, [0x10]); i2c(1, [], [b & 255]); i2c(0, [0x10, (b & 0xf0) | (15 if a & 1 else 0)])
            expected = a
        trace.append(2)
    elif name in ('McpRead', 'McpInvalid', 'McpBadData'):
        trace.extend([4, 0, 17, 500000, 0, 0, 8, 0, 0])
        if name == 'McpInvalid':
            expected = 8
        else:
            channel = a & 7; value = (b + channel * 137) & 1023
            trace.extend([6, 2, 8, 3, 3, 1, 0x80 | (channel << 4), 0,
                          0xa5, 0xf8 | (value >> 8) | (4 if fault else 0), value & 255])
            expected = 12 if name == 'McpBadData' else value
        trace.append(5)
    elif name in ('RelayNull', 'McpNull'):
        expected = 7
    elif name == 'Copies':
        expected = 44321
    elif name == 'CopyErrors':
        expected = 1111111
    elif name == 'WideMask':
        expected = (((1 << (a & 63)) - 1) ^ (b >> (a & 63))) & 0xffffffff
    elif name in ('UnsignedDivide', 'UnsignedRemainder'):
        expected = 11 if b == 0 else ((a & 0xffffffff) // (b & 0xffffffff) if name == 'UnsignedDivide' else (a & 0xffffffff) % (b & 0xffffffff))
    elif name in ('Divide', 'Remainder'):
        if b == 0: expected = 11
        elif a == -2147483648 and b == -1: expected = 9
        else:
            q = (abs(a) // abs(b)) * (-1 if (a < 0) != (b < 0) else 1)
            expected = q if name == 'Divide' else a - q * b
    elif name == 'Text':
        value = 'value=' + str(a); expected = len(value) * 1000 + ord(value[6]) + ord(value[-1])
    elif name == 'Switch':
        expected = b + (a + 1) * 10 if 0 <= a <= 4 else b - 1
    else:
        raise ValueError(name)
    return expected & 0xffffffff, trace


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', required=True, type=Path)
    parser.add_argument('--upstream', required=True, type=Path)
    parser.add_argument('--llvm-bin', required=True, type=Path)
    parser.add_argument('--dotnet', default='dotnet')
    parser.add_argument('--numeric', action='store_true')
    parser.add_argument('--libgcc', type=Path, default=Path.home()/'.pico-sdk/toolchain/14_2_Rel1/lib/gcc/arm-none-eabi/14.2.1/thumb/v8-m.main/nofp/libgcc.a')
    parser.add_argument('--resolver',choices=['shadow','dotnet'])
    parser.add_argument('--resolver-plugin',type=Path)
    args = parser.parse_args()
    resolver_flags=(['--resolver='+args.resolver] if args.resolver else [])+(['--resolver-plugin='+str(args.resolver_plugin.resolve())] if args.resolver_plugin else [])
    out = args.output.resolve()
    if out.is_relative_to(REPO): parser.error('Build output must be outside checkout')
    out.mkdir(parents=True, exist_ok=True)
    tools = args.llvm_bin
    lock = json.loads((REPO / 'tests/compatibility/nanoframework-audit.lock.json').read_text())
    source = next(r for r in lock['repositories'] if r['id'] == 'iot')
    hashes = {f['path']: f for f in source['files']}
    fixtures = json.loads((REPO / 'tests/compatibility/nanoframework-probes.json').read_text())
    paths = [] if args.numeric else sorted({p for f in fixtures if f['id'] in ('nf-at24-byte', 'nf-mcp3008', 'nf-relay4') for p in f['sources']})
    for path in paths:
        data = (args.upstream / path).read_bytes(); expected = hashes[path]
        if len(data) != expected['bytes'] or hashlib.sha256(data).hexdigest() != expected['sha256']:
            raise ValueError(f'Pinned upstream input mismatch: {path}')
    project = ET.Element('Project', Sdk='Microsoft.NET.Sdk'); props = ET.SubElement(project, 'PropertyGroup')
    for k, v in {'TargetFramework':'net10.0', 'EnableDefaultCompileItems':'false', 'ImplicitUsings':'disable', 'Nullable':'enable', 'Optimize':'false'}.items():
        ET.SubElement(props, k).text = v
    items = ET.SubElement(project, 'ItemGroup')
    caseType='NumericCases' if args.numeric else 'Cases'
    caseSource=REPO / ('tests/compatibility/NumericCases.cs' if args.numeric else 'tests/compatibility/DriverModelCases.cs')
    for path in [args.upstream / p for p in paths] + [caseSource]:
        ET.SubElement(items, 'Compile', Include=str(path.resolve()))
    ET.SubElement(project, 'Import', Project=str(REPO / 'framework/compatibility/nanoframework/NilFramework.nanoFramework.props'))
    ET.ElementTree(project).write(out / 'Models.csproj', encoding='utf-8', xml_declaration=True)
    run([args.dotnet, 'build', out / 'Models.csproj', '-c', 'Release', '--nologo'], out / 'csharp.log')
    run([args.dotnet, 'build', REPO / 'compiler/NilFramework.Compiler', '-c', 'Release', '--nologo'], out / 'compiler.log')
    compiler = REPO / 'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    cases = ['At24Bulk','At24Rollover','At24Bounds','At24Short','RelayNull','RelaySet','RelayModify','ModuleSet',
             'McpRead','McpInvalid','McpBadData','McpNull','Copies','CopyErrors','WideMask','Divide','Remainder','UnsignedDivide','UnsignedRemainder','Text','Switch']
    if args.numeric:
        import re
        cases=re.findall(r'public static int (\w+)\(int a,int b\)',caseSource.read_text(encoding='utf-8'))
    # Validate language/BCL expectations against .NET, without invoking device calls.
    oracle = out / 'oracle'; oracle.mkdir(exist_ok=True)
    oracle_project = ET.Element('Project', Sdk='Microsoft.NET.Sdk')
    props = ET.SubElement(oracle_project, 'PropertyGroup')
    for key,value in {'TargetFramework':'net10.0','OutputType':'Exe','ImplicitUsings':'enable'}.items():
        ET.SubElement(props,key).text=value
    if args.numeric:
        ET.SubElement(props,'DefineConstants').text='NILFRAMEWORK_ORACLE'
        ET.SubElement(ET.SubElement(oracle_project,'ItemGroup'),'Compile',Include=str(caseSource))
        ET.SubElement(oracle_project,'Import',Project=str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props'))
    else:
        ET.SubElement(ET.SubElement(oracle_project,'ItemGroup'),'ProjectReference',Include=str(out/'Models.csproj'),Aliases='drivers')
    ET.ElementTree(oracle_project).write(oracle/'Oracle.csproj',encoding='utf-8',xml_declaration=True)
    pure = ['RelayNull','McpNull','Copies','CopyErrors','WideMask','Divide','Remainder','UnsignedDivide','UnsignedRemainder','Text','Switch']
    if args.numeric: pure=cases
    av = [0,1,2,3,4,-1,7,8,31,32,63,64,-2147483648,2147483647]
    if args.numeric: av += [0x7ff00000,0x7ff80000,-1048576,0x3fe00000,0x40000000,0x43e00000,0x43f00000,-1008730112,-1074266112,0x41e00000,-1042284544,-2147483520,0x36900000,0x36a00000]
    bv = [0,1,-1,123,-2147483648,2147483647]
    oracle_imports=('using System.Text.Json; using NilFramework.Compatibility.Models;\n' if args.numeric else
                    'extern alias drivers;\nusing System.Text.Json; using Cases = drivers::NilFramework.Compatibility.Models.Cases;\n')
    (oracle/'Program.cs').write_text(oracle_imports+
        'var rows=new List<object>();\n'
        'foreach(string name in new string[] {'+','.join(json.dumps(n) for n in pure)+'})\n'
        'foreach(int a in new int[] {'+','.join(map(str,av))+'})\n'
        'foreach(int b in new int[] {'+','.join(map(str,bv))+'})\n'
        '{ int value=(int)typeof('+caseType+').GetMethod(name)!.Invoke(null,new object[] {a,b})!; rows.Add(new {name,a,b,value}); }\n'
        'Console.WriteLine(JsonSerializer.Serialize(rows));\n',encoding='utf-8')
    run([args.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
    run([args.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'values.json')
    rows=json.loads((oracle/'values.json').read_text())
    numericOracle={(r['name'],r['a'],r['b']):r['value'] & 0xffffffff for r in rows}
    for row in ([] if args.numeric else rows):
        expected,_=golden(row['name'],row['a'],row['b'],0)
        if row['value'] & 0xffffffff != expected: raise AssertionError(f'.NET oracle mismatch: {row}, expected {expected}')
    print(f'PASS {len(rows)} .NET language/BCL oracle comparisons',flush=True)
    exports = ['ha_entry','test_context','test_finish','test_pending_kind','model_configure','model_count','model_trace']
    runtime = [REPO / 'runtime/src' / (n + '.c') for n in ['heap','strings','exceptions','handles','statics','unwind','memory','arm_memory']]
    if args.numeric: runtime += [REPO/'runtime/src/delegates.c', REPO/'runtime/src/numeric.c', REPO/'tests/compatibility/numeric_bridge.c']
    runtime += [REPO / 'tests/runtime/root_bridge.c', REPO / 'tests/compatibility/device_models.c']
    report = {'libgccSha256':hashlib.sha256(args.libgcc.read_bytes()).hexdigest() if args.numeric else None, 'profile':'numeric' if args.numeric else 'drivers', 'sourceCommit': None if args.numeric else source['commit'], 'sourcePatches':0, 'hardwareValidated':False, 'dotnetOracleComparisons':len(rows),
              'modelLimitations':'Protocol/state models only; no electrical timing, write-cycle delay, real SDK or hardware validation.', 'results':[]}
    for arch in ('host','arm'):
        target = ['--target=x86_64-pc-windows-msvc'] if arch == 'host' else ['--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp']
        for opt in ('0','2'):
            objects = []
            for path in runtime:
                obj = out / f'{path.stem}-{arch}-{opt}.o'; objects.append(obj)
                run([tools / 'clang.exe', *target, '-I', REPO / 'runtime/include', '-std=c11', '-Wall', '-Wextra', '-Werror',
                     '-fsanitize=undefined', '-fsanitize-trap=undefined', '-fno-strict-aliasing', '-ffreestanding', '-fno-builtin',
                     '-fno-stack-protector', '-O'+opt, '-c', path, '-o', obj], out / f'{path.stem}-{arch}-{opt}.log')
            for name in cases:
                stem = f'{name}-{arch}-{opt}'; ir = out / (stem+'.ll'); obj = out / (stem+'.o')
                run([args.dotnet, compiler, out / 'bin/Release/net10.0/Models.dll', 'NilFramework.Compatibility.Models.'+caseType+'.'+name,
                     ir, '--objects='+('host64' if arch=='host' else 'arm32'), *resolver_flags], out / (stem+'.aot.log'))
                run([tools / 'clang.exe', *target, '-Wno-override-module', '-O'+opt, '-c', ir, '-o', obj], out / (stem+'.clang.log'))
                library = None
                if arch == 'host':
                    dll = out / (stem+'.dll')
                    run([tools / 'lld-link.exe','/dll','/noentry', '/out:'+str(dll), *['/export:'+e for e in exports], obj, *objects], out / (stem+'.link.log'))
                    library = ctypes.CDLL(str(dll)); library.test_context.restype = ctypes.c_void_p
                    for e in ['test_finish','test_pending_kind']: getattr(library,e).argtypes=[ctypes.c_void_p]
                    library.ha_entry.argtypes=[ctypes.c_void_p,ctypes.c_int32,ctypes.c_int32]
                    call = lambda fn, *values: getattr(library,fn)(*values)
                else:
                    machine = ArmMachine(tools, link(tools,out,stem,'ha_entry',[obj,*objects,*([args.libgcc] if args.numeric else [])])); call = machine.call
                count = 0
                for a in av:
                    if name == 'McpInvalid' and 0 <= a < 8: continue
                    for b in bv:
                        fault = (1 if (b & 1) else 2) if name == 'At24Short' else int(name == 'McpBadData')
                        mode = 0 if args.numeric else 1 if name.startswith('At24') else 2 if name.startswith(('Relay','Module')) else 3 if name.startswith('Mcp') else 0
                        context = call('test_context'); assert context, 'Context initialization failed'
                        call('model_configure',mode,b,fault)
                        actual = call('ha_entry',context,a,b) & 0xffffffff
                        expected, trace = (numericOracle[(name,a,b)],[]) if args.numeric else golden(name,a,b,fault)
                        pending = call('test_pending_kind',context)
                        actual_trace = [call('model_trace',i) for i in range(call('model_count'))]
                        if actual != expected or pending or actual_trace != trace:
                            raise AssertionError(f'{stem}({a},{b}) result={actual}, expected={expected}, pending={pending}; trace={actual_trace}, expected trace={trace}')
                        finish = call('test_finish',context)
                        if finish: raise AssertionError(f'{stem}: roots/handles/devices/heap not clean: {finish}')
                        count += 1
                report['results'].append({'case':name,'architecture':arch,'optimization':opt,'vectors':count,'result':'pass','stressGc':True,'exactProtocolTrace':True,'cleanupVerified':True})
                print(f'PASS {stem}: {count} vectors; exact trace, stress GC and cleanup',flush=True)
                if library:
                    import _ctypes
                    _ctypes.FreeLibrary(library._handle)
    report['comparisons'] = sum(r['vectors'] for r in report['results'])
    (out/'model-report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print(f"PASS {report['comparisons']} model comparisons; no hardware",flush=True)


if __name__ == '__main__': main()
