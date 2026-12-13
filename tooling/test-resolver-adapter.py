"""Compare legacy/.NET method binding and execute identical target IR; no hardware."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from interop_models import REPO, run, model


def sha(path): return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for name in ['output', 'llvm-bin', 'upstream-library']:
        p.add_argument('--'+name, type=Path, required=True)
    for name in ['arm-toolchain', 'riscv-gcc']: p.add_argument('--'+name,type=Path)
    p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
    p.add_argument('--dotnet', required=True)
    a = p.parse_args(); out = a.output.resolve()
    if 'arm' in a.architectures and a.arm_toolchain is None: p.error('--arm-toolchain is required for ARM')
    if 'riscv' in a.architectures and a.riscv_gcc is None: p.error('--riscv-gcc is required for RV32')
    if out.is_relative_to(REPO): p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True, exist_ok=True)
    (out/'report.json').write_text('{"result":"running","hardwareValidated":false}\n')
    protected = [path for base in ['runtime', 'framework/native'] for path in (REPO/base).rglob('*') if path.is_file()]
    before = {str(path):sha(path) for path in protected}
    artifacts = out/'managed'
    run([a.dotnet, 'build', REPO/'compiler/NilFramework.DotNetResolver', '-c', 'Release', '--nologo',
         '-p:ArtifactsPath='+str(artifacts), '-p:UpstreamTypeSystemLibrary='+str(a.upstream_library.resolve())], out/'adapter-build.log')
    run([a.dotnet, 'build', REPO/'tests/resolver/BadResolver', '-c', 'Release', '--nologo',
         '-p:ArtifactsPath='+str(artifacts)], out/'bad-plugin-build.log')
    compiler = artifacts/'bin/NilFramework.Compiler/release/NilFramework.Compiler.dll'
    plugin = artifacts/'bin/NilFramework.DotNetResolver/release/NilFramework.DotNetResolver.dll'
    bad = artifacts/'bin/BadResolver/release/BadResolver.dll'
    checks = []; negatives = []; cache_checks = []
    tools = ['--dotnet', a.dotnet, '--llvm-bin', a.llvm_bin, '--compiler', compiler]
    if a.arm_toolchain: tools += ['--arm-toolchain',a.arm_toolchain]
    sdk_target = 'model-arm' if 'arm' in a.architectures else 'model-host'
    # The SDK normalizes all input assemblies. Each mode below reads the SAME
    # normalized PE/PDB so byte equality is stronger than a size comparison.
    normalized = None
    for config in ['Debug', 'Release']:
        sdk = out/('sdk-'+config)
        command = [sys.executable, REPO/'tooling/build-native-project.py', '--project', REPO/'tests/typesystem/Application/Application.csproj',
                   '--output', sdk, '--configuration', config, '--target', sdk_target, '--run-model', *tools,
                   '--resolver', 'shadow', '--resolver-plugin', plugin]
        run(command, out/(config+'-sdk.log'))
        report = json.loads((sdk/'build-report.json').read_text())
        assert report['modelExecution']['result'] == 255
        assert all('Resolver' not in item['Identity'] and 'Upstream.TypeSystem' not in item['Identity'] for item in report['managedInputs'])
        normalized = sdk/'Application.managed/NilFramework.Linked.dll'
        for arch in a.architectures:
            ir_hashes = []
            for mode in ['default', 'shadow', 'dotnet']:
                folder = out/(config+'-'+arch+'-'+mode); folder.mkdir(exist_ok=True)
                ir = folder/'Application.ll'
                args = [a.dotnet, compiler, normalized, 'NilFramework.Tests.TypeSystem.Entry.Run', ir,
                        '--objects='+('host64' if arch=='host' else 'arm32')]
                if config=='Release': args.append('--optimize')
                if mode!='default': args += ['--resolver='+mode]
                run(args, folder/'aot.log')
                binding = json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']
                if mode!='shadow':
                    assert binding['declarationSignatureSelections']==0
                    assert all(binding[key]==0 for key in ['legacyMethodBindings','legacyFieldBindings','legacyDispatchBindings']), binding
                else: assert binding['declarationSignatureSelections'] >= 6, binding
                if mode!='legacy':
                    assert len(binding['checks']) >= 20, binding
                    if mode=='shadow': assert all(row['agreement'] for row in binding['checks']), binding
                ir_hashes.append(sha(ir))
                wrapper = folder/'model.c'
                wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);\nextern volatile int32_t hex_app_status;\nint run_resolver(void){int r=hex_app_run_once();return r==255 && hex_app_status==0 ? 0 : 1;}\n')
                a.native_flags = ['-DHA_APP_STRESS_GC=1']; a.sanitize = True
                result = model(a, folder, ir, [REPO/'sdk/app_main.c', wrapper], entry='run_resolver', arch=arch, opt='0' if config=='Debug' else '2')
                result.update(configuration=config, mode=mode, bindingComparisons=len(binding['checks']),
                              declarationSelections=binding['declarationSignatureSelections'], irSha256=sha(ir))
                checks.append(result); print('PASS', config, arch, mode, flush=True)
            assert len(set(ir_hashes))==1, 'Resolver changed target IR/ABI'
        # Mode changes, repeat hits, and plugin dependency changes must invalidate cache.
        run(command, out/(config+'-cache-hit.log'))
        assert json.loads((sdk/'build-report.json').read_text())['aotCacheHit']
        cache_checks.append(config+' repeat hit')
    independent = []
    # The independent path must never call the legacy binder. The legacy shadow
    # path now handles this workload too: require agreement instead of preserving
    # an obsolete expectation that generic virtual dispatch must fail.
    oracle = out/'independent-oracle'; oracle.mkdir(exist_ok=True)
    (oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><ProjectReference Include="'+str(REPO/'tests/resolver/Dispatch/Dispatch.csproj')+'" /></ItemGroup></Project>')
    (oracle/'Program.cs').write_text('int result=NilFramework.Tests.Resolver.DispatchCases.Run(); System.Console.WriteLine(result); return result==255 ? 0 : 1;')
    run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo','-p:NilFrameworkSkipNativeBuild=true'],oracle/'build.log')
    assert run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip()=='255'
    for config in ['Debug','Release']:
        sdk=out/('dispatch-sdk-'+config)
        run([sys.executable,REPO/'tooling/build-native-project.py','--project',REPO/'tests/resolver/Dispatch/Dispatch.csproj',
             '--output',sdk,'--configuration',config,'--target',sdk_target,'--run-model',*tools],out/('dispatch-'+config+'.log'))
        assembly=sdk/('managed/bin/Dispatch/'+config.lower()+'/Dispatch.dll')
        for arch in a.architectures:
            folder=out/('independent-'+config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Dispatch.ll'
            command=[a.dotnet,compiler,assembly,'NilFramework.Tests.Resolver.DispatchCases.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32')]
            if config=='Release':command.append('--optimize')
            run(command,folder/'aot.log')
            binding=json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']
            assert all(binding[k]==0 for k in ['legacyMethodBindings','legacyFieldBindings','legacyDispatchBindings']),binding
            assert {r['kind'] for r in binding['checks']} >= {'method','field','dispatch','dispose','objectEquality'}
            shadow_ir=folder/'Dispatch.shadow.ll'
            shadow_command=[*command];shadow_command[shadow_command.index(ir)]=shadow_ir
            run([*shadow_command,'--resolver=shadow'],folder/'shadow-aot.log')
            shadow_binding=json.loads(shadow_ir.with_suffix('.nilframework.json').read_text())['resolver']
            assert all(shadow_binding[k]>0 for k in ['legacyMethodBindings','legacyFieldBindings','legacyDispatchBindings']),shadow_binding
            assert shadow_binding['checks'] and all(row['agreement'] for row in shadow_binding['checks']),shadow_binding
            assert sha(ir)==sha(shadow_ir),'Independent dispatch changed target IR/ABI'
            wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void); extern volatile int32_t hex_app_status;\nint run_resolver(void){return hex_app_run_once()==255 && hex_app_status==0 ? 0 : 1;}\n')
            a.native_flags=['-DHA_APP_STRESS_GC=1'];a.sanitize=True
            result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_resolver',arch=arch,opt='0' if config=='Debug' else '2')
            result.update(configuration=config,legacyBindings=0,shadowAgreement=True,identicalShadowIr=True);independent.append(result)
            print('PASS independent dispatch',config,arch,flush=True)
    assert normalized is not None
    for case, flags, env, diagnostic in [
        ('missing', ['--resolver=shadow', '--resolver-plugin='+str(out/'missing.dll')], {}, 'does not exist'),
        ('legacy-disabled', ['--resolver=legacy'], {}, 'only available through shadow'),
        ('legacy-plugin', ['--resolver=legacy', '--resolver-plugin='+str(plugin)], {}, 'only available through shadow'),
        ('method-budget', ['--resolver=shadow', '--resolver-plugin='+str(plugin), '--max-methods=1'], {}, 'budget'),
        ('generic-budget', ['--resolver=shadow', '--resolver-plugin='+str(plugin), '--max-generic-types=1'], {}, 'budget'),
        *[(fault,['--resolver=dotnet','--resolver-plugin='+str(bad)],
           {'NILFRAMEWORK_TEST_RESOLVER_FAULT':fault,'NILFRAMEWORK_TEST_REAL_RESOLVER':str(plugin)},text)
          for fault,text in [('contract','contract version'),('field-token','non-local field'),('field-owner','field owner mismatch'),
                             ('field-type','field type mismatch'),('dispatch-token','non-local method'),
                             ('dispatch-signature','dispatch signature mismatch'),('dispatch-missing','Missing dispatch implementation')]],
        *[(fault, ['--resolver=shadow', '--resolver-plugin='+str(bad)], {'NILFRAMEWORK_TEST_RESOLVER_FAULT':fault}, text)
          for fault, text in [('mismatch','HA_RESOLVER_MISMATCH'), ('throw','injected binding failure'),
                              ('external','non-local method'), ('profile','outside the target profile'), ('arity','instantiation arity')]]]:
        folder = out/('negative-'+case); folder.mkdir(exist_ok=True)
        ir = folder/'existing.ll'; mapping = ir.with_suffix('.nilframework.json'); header = ir.with_suffix('.interop.h')
        for path in [ir,mapping,header]: path.write_text('previous successful output\n')
        old = [sha(path) for path in [ir,mapping,header]]
        result = subprocess.run(list(map(str,[a.dotnet,compiler,normalized,'NilFramework.Tests.TypeSystem.Entry.Run',ir,'--objects=arm32',*flags])),
                                cwd=REPO,env={**os.environ,**env},stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8')
        (folder/'aot.log').write_text(result.stdout)
        assert result.returncode==1 and diagnostic.lower() in result.stdout.lower(), (case,result.stdout)
        assert old==[sha(path) for path in [ir,mapping,header]], 'Rejected binding damaged previous output'
        negatives.append(case)
    sdk = out/'sdk-Release'
    base = [sys.executable, REPO/'tooling/build-native-project.py', '--project', REPO/'tests/typesystem/Application/Application.csproj',
            '--output',sdk,'--configuration','Release','--target',sdk_target,*tools]
    run(base, out/'cache-mode-change.log')
    assert not json.loads((sdk/'build-report.json').read_text())['aotCacheHit']; cache_checks.append('mode invalidates')
    bundle = out/'plugin-copy'; bundle.mkdir(exist_ok=True)
    for path in plugin.parent.iterdir():
        if path.is_file(): shutil.copy2(path,bundle/path.name)
    command = [*base,'--resolver','shadow','--resolver-plugin',bundle/plugin.name]
    run(command,out/'cache-plugin-change.log')
    assert not json.loads((sdk/'build-report.json').read_text())['aotCacheHit']; cache_checks.append('plugin path invalidates')
    run(command,out/'cache-plugin-repeat.log')
    assert json.loads((sdk/'build-report.json').read_text())['aotCacheHit']; cache_checks.append('copied plugin repeat hit')
    deps = next(bundle.glob('NilFramework.DotNetResolver.deps.json')); deps.write_text(deps.read_text()+'\n')
    run(command,out/'cache-dependency-change.log')
    assert not json.loads((sdk/'build-report.json').read_text())['aotCacheHit']; cache_checks.append('plugin dependency invalidates')
    assert all(sha(path)==digest for path,digest in before.items()), 'Runtime/native ABI inputs changed'
    report = {'result':'pass','hardwareValidated':False,'runtimeAbiChanged':False,'runtimeInputSha256':before,
              'hostPluginSha256':sha(plugin),'upstreamLibrarySha256':sha(a.upstream_library),'checks':checks,
              'independentDispatchModels':independent,'negativeChecks':negatives,'cacheChecks':cache_checks,'identicalIrAcrossResolvers':True,
              'scope':'Independent .NET method/field/virtual/interface resolution after normalization; target layout and ABI remain existing backend'}
    (out/'report.json').write_text(json.dumps(report,indent=2)+'\n')
    print('PASS resolver adapter, identical IR, models, rejection and cache gates')


if __name__=='__main__': main()
