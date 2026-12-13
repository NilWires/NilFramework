"""Unchanged, pinned nanoFramework BME680 collection + UnitsNet on CPU models.

Only the heater-profile container is tested: no sensor/SDK/hardware claim.
"""
import argparse
import hashlib
import json
import sys
from pathlib import Path
import xml.etree.ElementTree as ET
from interop_models import REPO, run, model


def project(folder, sources, profile, executable=False):
    folder.mkdir(parents=True, exist_ok=True)
    root = ET.Element('Project', Sdk='Microsoft.NET.Sdk')
    props = ET.SubElement(root, 'PropertyGroup')
    for key, value in {'TargetFramework':'net10.0', 'EnableDefaultCompileItems':'false', 'DebugType':'portable',
                       'Nullable':'disable', 'NoWarn':'CS0436;CS8632', 'OutputType':'Exe' if executable else 'Library'}.items():
        ET.SubElement(props, key).text = value
    items = ET.SubElement(root, 'ItemGroup')
    for source in sources:
        ET.SubElement(items, 'Compile', Include=str(source))
    if profile:
        ET.SubElement(items, 'Compile', Include=str(REPO/'framework/compatibility/nanoframework/Text.cs'))
        ET.SubElement(root, 'Import', Project=str(REPO/'framework/collections/NilFramework.Collections.props'))
    path = folder/'Probe.csproj'
    ET.ElementTree(root).write(path, encoding='unicode')
    return path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ['output', 'llvm-bin', 'arm-toolchain', 'riscv-gcc']:
        parser.add_argument('--'+name, required=True, type=Path)
    parser.add_argument('--dotnet', required=True)
    parser.add_argument('--sources', type=Path)
    parser.add_argument('--configurations', nargs='+', default=['Debug', 'Release'])
    parser.add_argument('--architectures', nargs='+', choices=['host','arm','riscv'], default=['host','arm','riscv'])
    parser.add_argument('--resolver',choices=['shadow','dotnet'])
    parser.add_argument('--resolver-plugin',type=Path)
    args = parser.parse_args()
    resolver_flags=(['--resolver='+args.resolver] if args.resolver else [])+(['--resolver-plugin='+str(args.resolver_plugin.resolve())] if args.resolver_plugin else [])
    out = args.output.resolve()
    if out.is_relative_to(REPO): parser.error('Outputs must stay outside checkout')
    out.mkdir(parents=True, exist_ok=True)
    upstream = (args.sources or out/'upstream').resolve()
    lock_path = REPO/'tests/compatibility/nanoframework-collections.lock.json'
    run([sys.executable, REPO/'tooling/prepare-compatibility-libraries.py', '--output', upstream, '--manifest', lock_path], out/'sources.log')
    lock = json.loads(lock_path.read_text(encoding='utf-8'))
    sources = [upstream/r['id']/f['path'] for r in lock['repositories'] for f in r['files'] if f['path'].endswith('.cs')]
    sources.append(REPO/'tests/compatibility/NfCollectionCases.cs')
    oracle_source = out/'Oracle.cs'
    oracle_source.write_text('''using System; using System.Text.Json; using NilFramework.Compatibility.Collections;
int[] seeds = { 0, 1, -1, 17, 255, 32767 };
int[][] results = { new int[6], new int[6] };
for(int i=0;i<6;i++) { results[0][i]=Cases.Profile(seeds[i]); results[1][i]=Cases.UpstreamRanges(seeds[i]); }
Console.WriteLine(JsonSerializer.Serialize(new { seeds, results }));
''', encoding='utf-8')
    oracles = []
    for profile in [False, True]:
        folder = out/('source-oracle' if profile else 'oracle')
        csproj = project(folder, [*sources, oracle_source], profile, True)
        run([args.dotnet, 'build', csproj, '-c', 'Release', '--nologo'], folder/'build.log')
        oracles.append(json.loads(run([args.dotnet, folder/'bin/Release/net10.0/Probe.dll'], folder/'results.json')))
    assert oracles[0] == oracles[1], 'Framework differs from real .NET oracle using identical upstream code'
    oracle = oracles[0]
    assert oracle['results'][1] == [111]*6, 'Pinned upstream defect changed: reassess known range limitation'
    run([args.dotnet, 'build', REPO/'compiler/NilFramework.Compiler', '-c', 'Release', '--nologo'], out/'compiler.log')
    compiler = REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    csproj = project(out/'managed', sources, True)
    checks = []; args.sanitize = True
    for config in args.configurations:
        run([args.dotnet, 'build', csproj, '-c', config, '--nologo'], out/(config+'-build.log'))
        for test, case in enumerate(['Profile', 'UpstreamRanges']):
            for arch in args.architectures:
                folder = out/(case+'-'+arch+'-'+config); folder.mkdir(exist_ok=True)
                (folder/'oracle.h').write_text('static const int32_t seeds[6] = {'+','.join(map(str, oracle['seeds']))+'};\nstatic const int32_t expected[6] = {'+','.join(map(str, oracle['results'][test]))+'};\n', encoding='utf-8')
                ir = folder/'Probe.ll'
                command = [args.dotnet, compiler, out/('managed/bin/'+config+'/net10.0/Probe.dll'), 'NilFramework.Compatibility.Collections.Cases.'+case, ir, '--objects='+('host64' if arch=='host' else 'arm32')]
                if config == 'Release': command.append('--optimize')
                run(command+resolver_flags, folder/'aot.log')
                check = model(args, folder, ir, [REPO/'tests/collections/model.c'], entry='run_collections', arch=arch, opt='0' if config=='Debug' else '2')
                check.update(case=case, configuration=config, entriesPerRun=24, unchangedUpstream=True, dotnetOracle=True)
                checks.append(check); print('PASS', case, arch, config, flush=True)
    report = {'result':'pass', 'scope':lock['scope'], 'lockSha256':hashlib.sha256(lock_path.read_bytes()).hexdigest(),
              'knownUpstreamDefects':['GetRange and CopyTo with nonzero source index use i < count rather than i < index + count', 'Contains compares object hash codes, not object equality'],
              'hardwareValidated':False, 'sensorDriverValidated':False, 'checks':checks}
    (out/'report.json').write_text(json.dumps(report, indent=2)+'\n', encoding='utf-8')


if __name__ == '__main__': main()
