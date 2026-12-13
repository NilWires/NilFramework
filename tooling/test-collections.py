"""Collection source profile vs real .NET, then host/Thumb/RV32 with forced GC; no hardware."""
import argparse
import hashlib
import json
from pathlib import Path
from interop_models import REPO, run, model


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ['output', 'llvm-bin']:
        parser.add_argument('--' + name, type=Path, required=True)
    for name in ['arm-toolchain', 'riscv-gcc']:
        parser.add_argument('--' + name, type=Path)
    parser.add_argument('--dotnet', required=True)
    parser.add_argument('--skip-compiler-build', action='store_true', help='Use a compiler already built by the coordinating job')
    parser.add_argument('--resolver',choices=['shadow','dotnet'])
    parser.add_argument('--resolver-plugin',type=Path)
    parser.add_argument('--cases', nargs='+', default=['List', 'Queue', 'Stack', 'Values', 'Enumerators', 'Errors', 'ConstrainedDispose', 'Interfaces', 'Ranges', 'Equality', 'EqualityEdges', 'Search', 'Dictionary', 'DictionaryValues', 'DictionaryViews', 'HashVersions', 'Sets', 'SetInterfaces', 'NullSets', 'NonGeneric', 'Initializers', 'Lifetime', 'Oom', 'HashLifetime', 'HashOom'])
    parser.add_argument('--configurations', nargs='+', default=['Debug', 'Release'])
    parser.add_argument('--architectures', nargs='+', choices=['host', 'arm', 'riscv'], default=['host', 'arm', 'riscv'])
    args = parser.parse_args()
    if 'arm' in args.architectures and args.arm_toolchain is None: parser.error('--arm-toolchain is required for ARM execution')
    if 'riscv' in args.architectures and args.riscv_gcc is None: parser.error('--riscv-gcc is required for RV32 execution')
    out = args.output.resolve()
    if out.is_relative_to(REPO):
        parser.error('Outputs must stay outside checkout')
    out.mkdir(parents=True, exist_ok=True)
    (out/'report.json').write_text(json.dumps({'result':'running','hardwareValidated':False,'checks':[]})+'\n')
    if not args.skip_compiler_build:
        run([args.dotnet, 'build', REPO/'compiler/NilFramework.Compiler', '-c', 'Release', '--nologo'], out/'compiler.log')
    compiler = REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    inputs = [compiler, *compiler.parent.glob('*.dll'), REPO/'tests/collections/Cases.cs', REPO/'tests/collections/model.c',
              *sorted((REPO/'framework/collections').glob('*.cs')), *sorted((REPO/'framework/collections').glob('*.props'))]
    hashes = {str(path):hashlib.sha256(path.read_bytes()).hexdigest() for path in inputs}
    if args.resolver_plugin:
        for path in sorted(set([args.resolver_plugin.resolve(), *args.resolver_plugin.resolve().parent.glob('*.dll'), *args.resolver_plugin.resolve().parent.glob('*.deps.json')])):
            hashes[str(path)] = hashlib.sha256(path.read_bytes()).hexdigest()
    def unchanged():
        assert all(hashlib.sha256(Path(path).read_bytes()).hexdigest() == digest for path,digest in hashes.items()), 'Validation inputs changed during this run'
    run([args.dotnet, 'build', REPO/'tests/collections/Oracle.csproj', '-c', 'Release', '--nologo', '-p:ArtifactsPath='+str(out/'oracle')], out/'oracle-build.log')
    oracle = json.loads(run([args.dotnet, out/'oracle/bin/Oracle/release/Oracle.dll'], out/'oracle.json'))
    run([args.dotnet, 'build', REPO/'tests/collections/Oracle.csproj', '-c', 'Release', '--nologo', '-p:NilFrameworkCollections=true', '-p:ArtifactsPath='+str(out/'source-oracle')], out/'source-oracle-build.log')
    source_oracle = json.loads(run([args.dotnet, out/'source-oracle/bin/Oracle/release/Oracle.dll'], out/'source-oracle.json'))
    assert source_oracle == oracle, 'Source collection semantics differ from .NET oracle'
    oracle['results'] = dict(zip(oracle['names'], oracle['valuesByCase']))
    checks = []
    args.sanitize = True
    for config in args.configurations:
        unchanged()
        run([args.dotnet, 'build', REPO/'tests/collections/Collections.csproj', '-c', config, '--nologo', '-p:ArtifactsPath='+str(out/'managed')], out/(config+'-build.log'))
        for case in args.cases:
            for arch in args.architectures:
                unchanged()
                folder = out/(case+'-'+arch+'-'+config)
                folder.mkdir(exist_ok=True)
                values = oracle['results'].get(case, oracle['seeds'])
                (folder/'oracle.h').write_text('static const int32_t seeds[6] = {'+','.join(map(str, oracle['seeds']))+'};\nstatic const int32_t expected[6] = {'+','.join(map(str, values))+'};\n', encoding='utf-8')
                ir = folder/'Collections.ll'
                command = [args.dotnet, compiler, out/('managed/bin/Collections/'+config.lower()+'/Collections.dll'), 'NilFramework.Tests.Collections.Cases.'+case, ir, '--objects='+('host64' if arch=='host' else 'arm32')]
                if config == 'Release':
                    command += ['--optimize']
                if args.resolver: command += ['--resolver='+args.resolver]
                if args.resolver_plugin: command += ['--resolver-plugin='+str(args.resolver_plugin.resolve())]
                run(command, folder/'aot.log')
                check = model(args, folder, ir, [REPO/'tests/collections/model.c'], entry='run_collections', arch=arch, opt='0' if config=='Debug' else '2')
                check.update(case=case, configuration=config, dotnetOracle=case in oracle['results'], entriesPerRun=24, forcedGc=True)
                debug = json.loads(ir.with_suffix('.nilframework.json').read_text())
                check['resolver'] = debug['resolver']['mode']
                check['bindingComparisons'] = len(debug['resolver']['checks'])
                if args.resolver == 'shadow': assert all(row['agreement'] for row in debug['resolver']['checks'])
                if args.resolver != 'shadow': assert all(debug['resolver'][key]==0 for key in ['legacyMethodBindings','legacyFieldBindings','legacyDispatchBindings'])
                checks.append(check)
                (out/'report.json').write_text(json.dumps({'result':'running','hardwareValidated':False,'checks':checks},indent=2)+'\n')
                print('PASS', case, arch, config, flush=True)
    unchanged()
    (out/'report.json').write_text(json.dumps({'result':'pass', 'hardwareValidated':False, 'sdkModels':False, 'inputSha256':hashes, 'checks':checks}, indent=2)+'\n', encoding='utf-8')


if __name__ == '__main__':
    main()
