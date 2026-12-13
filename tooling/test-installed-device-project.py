"""Accept a standalone SDK by creating and executing a new locked C#/GC/Pins project.

Only files, compiler processes and CPU models are used. No device is enumerated.
"""
import argparse
import importlib.util
import json
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--sdk', required=True, type=Path)
    parser.add_argument('--output', required=True, type=Path)
    parser.add_argument('--board', default='nucleo-g491re')
    parser.add_argument('--dotnet', required=True)
    parser.add_argument('--llvm-bin', required=True)
    parser.add_argument('--arm-toolchain')
    parser.add_argument('--compile-only', action='store_true', help='Managed package/IntelliSense contract without a CPU toolchain')
    args = parser.parse_args()
    root = Path(__file__).resolve().parents[1]
    output = args.output.resolve()
    if output.is_relative_to(root) or output.exists():
        parser.error('Use a fresh output directory outside the SDK checkout')
    output.mkdir(parents=True)
    receipt = output / 'report.json'
    report = {'result': 'running', 'hardwareAccessed': False, 'flashed': False, 'checks': []}
    receipt.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')

    def run(command, name):
        with (output / (name + '.log')).open('wb') as log:
            result = subprocess.run(list(map(str, command)), cwd=output, stdout=log, stderr=subprocess.STDOUT)
        if result.returncode:
            raise ValueError(name + ' failed; see ' + str(output / (name + '.log')))

    try:
        spec = importlib.util.spec_from_file_location('sdk_installer', root / 'tooling/install-sdk.py')
        installer = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(installer)
        sdk = output / 'installed SDK'
        installer.install(args.sdk.resolve(), sdk)
        device_tool = [args.dotnet, sdk / 'tools/device-tool/nilframework-device.dll']
        run([*device_tool, 'create', '--output', output / 'user project',
             '--name', 'AcceptanceApp', '--board', args.board], 'create')
        project = output / 'user project'
        lock = json.loads((project / 'nilframework.device.json').read_text(encoding='utf-8'))
        # Determine the compile-time pin vocabulary from the generated project, not the host CPU.
        tree = ET.parse(project / 'AcceptanceApp.csproj')
        platform = tree.findtext('.//NilFrameworkPlatform')
        expressions = {'STM32': 'Pins.PA9 == 9 && Pins.PA10 == 10',
                       'RP2354': 'Pins.GPIO0 == 0 && Pins.GPIO1 == 1',
                       'ESP32': 'Pins.GPIO0 == 0 && Pins.GPIO1 == 1',
                       'NRF54L15': 'Pins.P0_00 == 0 && Pins.P1_00 == 32'}
        expression = expressions[platform]
        program = project / 'Program.cs'
        program.write_text(program.read_text(encoding='utf-8').replace(
            'return cell.Value;', 'return (' + expression + ') ? cell.Value : -1;'), encoding='utf-8')
        local = project / 'nilframework.local.props'
        binding = ET.parse(local)
        ET.SubElement(binding.getroot().find('PropertyGroup'), 'ArtifactsPath').text = str(output / 'managed artifacts')
        binding.write(local, encoding='utf-8', xml_declaration=True)
        # The build backends are Python programs; they run in the interpreter of this test.
        tools = {'dotnet': args.dotnet, 'llvm-bin': args.llvm_bin, 'python': sys.executable}
        if args.arm_toolchain:
            tools['arm-toolchain'] = args.arm_toolchain
        toolfile = output / 'tools.json'
        toolfile.write_text(json.dumps(tools), encoding='utf-8')
        for config in ['Debug', 'Release']:
            destination = output / config
            if args.compile_only:
                run([args.dotnet, 'build', project / 'AcceptanceApp.csproj', '--nologo', '-c', config,
                     '-p:NilFrameworkSkipNativeBuild=true'], config)
                report['checks'].append({'configuration': config, 'board': lock['profile']['id'],
                                         'pins': expression, 'level': 'managed-compile'})
                continue
            run([*device_tool, 'build', '--project', project,
                 '--output', destination, '--configuration', config, '--model', '--tools', toolfile], config)
            result = json.loads((destination / 'device-build.json').read_text(encoding='utf-8'))
            if result['result'] != 'pass' or not result['model'] or result['flashed']:
                raise ValueError('Installed SDK acceptance returned an invalid result')
            report['checks'].append({'configuration': config, 'board': lock['profile']['id'],
                                     'pins': expression, 'level': 'cpu-model', 'report': str(destination / 'device-build.json')})
        report['result'] = 'pass'
    except Exception as error:
        report.update(result='fail', message=str(error))
        raise
    finally:
        receipt.write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    print('PASS standalone SDK: new project, early local paths and Pins; ' +
          ('Debug/Release managed compilation' if args.compile_only else 'C#/GC Debug/Release CPU execution'))


if __name__ == '__main__':
    main()
