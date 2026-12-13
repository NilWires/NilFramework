"""Pinned source audit and optional compile probes; never executes vendor code.

Lexical signals are navigation aids, not semantic compatibility results. Sources,
logs and build products stay outside the checkout. No fake dependency stubs.
"""
import argparse
import concurrent.futures
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import subprocess
import urllib.request
import xml.etree.ElementTree as ET

REPO = Path(__file__).resolve().parents[1]
LOCK = REPO / 'tests/compatibility/nanoframework-audit.lock.json'
SIGNALS = {
    'wide-integers': r'\b(?:long|ulong|Int64|UInt64)\b|\b(?:0x[0-9a-fA-F]+|\d+)[uU]?[lL]\b',
    'floating-point': r'\b(?:double|float|Double|Single|Math)\b',
    'time-threading': r'\b(?:DateTime|TimeSpan|Stopwatch|Thread|Timer|CancellationToken|Monitor)\b',
    'events-delegates': r'\b(?:event|delegate|RegisterCallbackForPinValueChangedEvent)\b',
    'array-copy': r'\bArray\.Copy\b|\.CopyTo\(',
    'reflection': r'\b(?:Activator|Reflection|GetProperties|GetFields)\b',
    'synchronization': r'MethodImplOptions\.Synchronized|\b(?:AutoResetEvent|ManualResetEvent|lock)\b',
}


def prepare(source, item, root, fetch):
    path = PurePosixPath(item['path'])
    if path.is_absolute() or '..' in path.parts or ':' in str(path) or '\\' in str(path):
        raise ValueError('Unsafe manifest path')
    target = (root / source['id'] / str(path)).resolve()
    if not target.is_relative_to(root):
        raise ValueError('Path escaped cache')
    if target.exists():
        data = target.read_bytes()
    elif fetch:
        url = f"https://raw.githubusercontent.com/{source['repository']}/{source['commit']}/{path}"
        with urllib.request.urlopen(url, timeout=45) as response:
            data = response.read()
    else:
        raise FileNotFoundError(f'{target}: use --fetch for missing inputs')
    if len(data) != item['bytes'] or hashlib.sha256(data).hexdigest() != item['sha256']:
        raise ValueError(f'Hash/length mismatch; file left intact: {target}')
    if not target.exists():
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)


def scan(root, groups, allowed):
    result = []
    for group in groups:
        folder = root / 'devices' / group
        if not folder.is_dir():
            raise FileNotFoundError(folder)
        packages = {}
        evidence = {name: [] for name in SIGNALS}
        sources = sorted(p for p in folder.rglob('*.cs') if p.relative_to(root).as_posix() in allowed)
        for path in folder.rglob('packages.config'):
            if path.relative_to(root).as_posix() not in allowed:
                continue
            for package in ET.parse(path).getroot():
                if package.attrib.get('developmentDependency', '').lower() != 'true':
                    packages.setdefault(package.attrib['id'], set()).add(package.attrib['version'])
        for path in sources:
            for number, line in enumerate(path.read_text(encoding='utf-8-sig').splitlines(), 1):
                for name, pattern in SIGNALS.items():
                    if re.search(pattern, line):
                        evidence[name].append(f'{path.relative_to(root).as_posix()}:{number}')
        result.append({'group': group, 'inspectedCsFiles': len(sources),
                       'packages': {k: sorted(v) for k, v in sorted(packages.items())},
                       'lexicalSignals': {k: v for k, v in evidence.items() if v}})
    return result


def run(argv, log):
    completed = subprocess.run([str(a) for a in argv], stdout=subprocess.PIPE,
                               stderr=subprocess.STDOUT, encoding='utf-8', errors='replace')
    log.write_text(completed.stdout, encoding='utf-8')
    return completed.returncode, completed.stdout


def probes(root, output, dotnet, llvm):
    compiler_project = REPO / 'compiler/NilFramework.Compiler/NilFramework.Compiler.csproj'
    code, _ = run([dotnet, 'build', compiler_project, '-c', 'Release', '--nologo'], output / 'compiler.log')
    if code:
        raise RuntimeError('Compiler build failed; see compiler.log')
    compiler = compiler_project.parent / 'bin/Release/net10.0/NilFramework.Compiler.dll'
    fixtures = json.loads((REPO / 'tests/compatibility/nanoframework-probes.json').read_text(encoding='utf-8'))
    results = []
    for fixture in fixtures:
        dest = output / fixture['id']
        dest.mkdir(parents=True, exist_ok=True)
        sources = [root / p for p in fixture['sources']]
        if fixture.get('harness'):
            sources.append(REPO / 'tests/compatibility' / fixture['harness'])
        project = ET.Element('Project', Sdk='Microsoft.NET.Sdk')
        props = ET.SubElement(project, 'PropertyGroup')
        for key, value in {'TargetFramework': 'net10.0', 'EnableDefaultCompileItems': 'false',
                           'ImplicitUsings': 'disable', 'Nullable': 'enable', 'Optimize': 'false'}.items():
            ET.SubElement(props, key).text = value
        items = ET.SubElement(project, 'ItemGroup')
        for source in sources:
            ET.SubElement(items, 'Compile', Include=str(source))
        ET.SubElement(project, 'Import', Project=str(REPO / 'framework/compatibility/nanoframework/NilFramework.nanoFramework.props'))
        ET.ElementTree(project).write(dest / 'Probe.csproj', encoding='utf-8', xml_declaration=True)
        code, log = run([dotnet, 'build', dest / 'Probe.csproj', '-c', 'Release', '--nologo'], dest / 'csharp.log')
        stage = 'blocked-csharp' if code else 'csharp-compile'
        diagnostics = [s.strip() for s in log.splitlines() if 'error CS' in s][:3] if code else []
        arm_object = False
        if not code and fixture.get('entry'):
            code, log = run([dotnet, compiler, dest / 'bin/Release/net10.0/Probe.dll',
                             fixture['entry'], dest / 'Probe.ll', '--objects=arm32'], dest / 'aot.log')
            stage = 'blocked-aot' if code else 'aot-compile'
            diagnostics = [s.strip() for s in log.splitlines() if 'HA0001' in s]
            if not code:
                code, _ = run([llvm / 'clang.exe', '--target=arm-none-eabi', '-mcpu=cortex-m33',
                               '-mthumb', '-mfloat-abi=softfp', '-Wno-override-module', '-O2', '-c',
                               dest / 'Probe.ll', '-o', dest / 'Probe.o'], dest / 'clang.log')
                if code:
                    raise RuntimeError(f'ARM emission failed: {dest}')
                arm_object = True
        results.append({'id': fixture['id'], 'scope': fixture['scope'], 'stage': stage,
                        'armObjectEmitted': arm_object, 'diagnostics': diagnostics,
                        'expectedGate': fixture['expectedGate'], 'sourcePatches': 0,
                        'execution': 'not-run', 'hardwareValidated': False})
        print(f"{fixture['id']}: {stage}", flush=True)
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', required=True, type=Path)
    parser.add_argument('--fetch', action='store_true')
    parser.add_argument('--probe', action='store_true')
    parser.add_argument('--dotnet', default='dotnet')
    parser.add_argument('--llvm-bin', type=Path)
    args = parser.parse_args()
    output = args.output.resolve()
    if output.is_relative_to(REPO):
        parser.error('Output must be outside the checkout')
    if args.probe and (not args.llvm_bin or not (args.llvm_bin / 'clang.exe').is_file()):
        parser.error('--probe requires --llvm-bin with clang.exe')
    lock = json.loads(LOCK.read_text(encoding='utf-8'))
    for source in lock['repositories']:
        if not re.fullmatch(r'[a-z0-9-]+', source['id']) or not re.fullmatch(r'[0-9a-f]{40}', source['commit']):
            raise ValueError('Invalid repository id/commit')
        if not re.fullmatch(r'[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+', source['repository']):
            raise ValueError('Invalid repository name')
    output.mkdir(parents=True, exist_ok=True)
    root = output / 'upstream'
    jobs = [(source, item) for source in lock['repositories'] for item in source['files']]
    with concurrent.futures.ThreadPoolExecutor(max_workers=6) as pool:
        futures = [pool.submit(prepare, source, item, root, args.fetch) for source, item in jobs]
        for future in futures:
            future.result()
    allowed = {item['path'] for source in lock['repositories'] if source['id'] == 'iot' for item in source['files']}
    report = {'schemaVersion': 1, 'auditedOn': lock['auditedOn'],
              'lockSha256': hashlib.sha256(LOCK.read_bytes()).hexdigest(),
              'verifiedFiles': len(jobs), 'scope': lock['scope'],
              'signalLimitations': 'Lexical only: comments/unreachable code may match; absent signal is not evidence of support. Package list is declared, not a resolved transitive graph.',
              'driverGroups': scan(root / 'iot', lock['driverGroups'], allowed),
              'supportGroups': scan(root / 'iot', lock['supportGroups'], allowed), 'probes': []}
    if args.probe:
        report['probes'] = probes(root / 'iot', output, args.dotnet, args.llvm_bin)
    (output / 'audit-report.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print(f'Verified {len(jobs)} pinned files; report: {output / "audit-report.json"}')
    if any(p['stage'] != p['expectedGate'] for p in report['probes']):
        raise SystemExit('Probe baseline changed; inspect logs and update evidence intentionally')


if __name__ == '__main__':
    main()
