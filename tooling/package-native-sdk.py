"""Produce a local SDK bundle. External LLVM/GCC/Pico tools are not rebuilt."""
import argparse,hashlib,json,shutil,subprocess
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
def main():
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
    if out.is_relative_to(ROOT):p.error('Package output must stay outside checkout')
    if out.exists() and any(out.iterdir()):p.error('Use a new/empty output directory; existing packages are never replaced')
    out.mkdir(parents=True,exist_ok=True)
    command=[a.dotnet,'publish',ROOT/'compiler/NilFramework.Compiler','-c','Release','--nologo','--no-self-contained','-p:UseAppHost=false','-p:DebugType=none','-p:ArtifactsPath='+str(out.parent/(out.name+'-publish-managed')),'-o',out/'tools/compiler']
    result=subprocess.run(list(map(str,command)),stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8',errors='replace');(out.parent/(out.name+'-publish.log')).write_text(result.stdout,encoding='utf-8')
    if result.returncode:raise RuntimeError(result.stdout[-4000:])
    command=[a.dotnet,'publish',ROOT/'tooling/NilFramework.ReferenceProfile','-c','Release','--nologo','--no-self-contained','-p:UseAppHost=false','-p:DebugType=none','-p:RestoreLockedMode=true','-p:ArtifactsPath='+str(out.parent/(out.name+'-publish-profile')),'-o',out/'tools/profile-tool']
    result=subprocess.run(list(map(str,command)),stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8',errors='replace');(out.parent/(out.name+'-profile-publish.log')).write_text(result.stdout,encoding='utf-8')
    if result.returncode:raise RuntimeError(result.stdout[-4000:])
    shutil.copy2(ROOT/'tooling/NilFramework.ReferenceProfile/THIRD-PARTY-NOTICES.txt',out/'tools/profile-tool/THIRD-PARTY-NOTICES.txt')
    # The device tool: everything that touches a connected board.
    command=[a.dotnet,'publish',ROOT/'tooling/NilFramework.Device','-c','Release','--nologo','--no-self-contained','-p:UseAppHost=false','-p:DebugType=none','-p:RestoreLockedMode=true','-p:ArtifactsPath='+str(out.parent/(out.name+'-publish-device')),'-o',out/'tools/device-tool']
    result=subprocess.run(list(map(str,command)),stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8',errors='replace');(out.parent/(out.name+'-device-publish.log')).write_text(result.stdout,encoding='utf-8')
    if result.returncode:raise RuntimeError(result.stdout[-4000:])
    # The logs of the three publish steps are written next to the package: they name folders of the computer that made it.
    shutil.copy2(ROOT/'LICENSE',out/'LICENSE')
    ignore=shutil.ignore_patterns('bin','obj','.git','__pycache__')
    for folder in ['sdk','runtime','framework','platforms','boards','debugger','samples/SystemCompletion','samples/RuntimeSmoke','samples/Esp32RuntimeSmoke','samples/Nrf54Peripherals','samples/PeripheralFixture','samples/GcCollection','samples/AsyncTasks','samples/ArrayClear','samples/CancellationWait','samples/TimingContracts','docs']:shutil.copytree(ROOT/folder,out/folder,ignore=ignore)
    (out/'tooling').mkdir();(out/'tests').mkdir()
    for name in ['msbuild_json.py','stm32_agent.py','device_booter.py','compile-resources.py','build-native-project.py','new-project.py','bind-debug-map.py','toolchain-lock.json','board_profiles.py','work_paths.py','board_native_profiles.py','board_stm32_g4.py','project_board.py','board.py','board_bootstrap.py','board-targets.json','build-esp32-runtime.py','build-nrf54l15.py','build-peripheral-board.py','peripheral_boards.py','peripheral_stm32.py','peripheral_esp32.py','peripheral_board_command.py','test-peripheral-boards.py','test-peripheral-profiles.py','test-h7-dma-window.py','build-peripheral-matrix.py','nrf54-sdk-lock.json','test-nrf54l15.py','interop_models.py','install-sdk.py','stm32-family-lock.json','stm32-linker-lock.json','stm32_linker_inputs.py','stm32_resource_gate.py','build-stm32-smoke.py']:shutil.copy2(ROOT/'tooling'/name,out/'tooling'/name)
    for name in ['device_profiles.py','device_pinout.py','board_source.py','sync-board-profiles.py','device-tools-lock.json','bearssl_tls.py','http_client_sources.py','http_sources.py','pinned_sources.py']:shutil.copy2(ROOT/'tooling'/name,out/'tooling'/name)
    for name in ['generate-pins.py','test-pins.py','test-installed-device-project.py']:shutil.copy2(ROOT/'tooling'/name,out/'tooling'/name)
    shutil.copytree(ROOT/'samples/PinNames',out/'samples/PinNames',ignore=ignore)
    shutil.copytree(ROOT/'tests/pins',out/'tests/pins',ignore=ignore)
    shutil.copytree(ROOT/'tests/peripheral-boards',out/'tests/peripheral-boards',ignore=ignore)
    shutil.copytree(ROOT/'tests/analog',out/'tests/analog',ignore=ignore)
    shutil.copytree(ROOT/'tests/uart',out/'tests/uart',ignore=ignore)
    shutil.copytree(ROOT/'tests/ports',out/'tests/ports',ignore=ignore)
    shutil.copy2(ROOT/'tests/riscv_machine.py',out/'tests/riscv_machine.py')
    shutil.copytree(ROOT/'tests/nrf54',out/'tests/nrf54',ignore=ignore)
    shutil.copy2(ROOT/'tests/arm_machine.py',out/'tests/arm_machine.py')
    shutil.copy2(ROOT/'tooling/trace_runtime.py',out/'tooling/trace_runtime.py')
    (out/'tests/compatibility').mkdir()
    for name in ['stacktrace-runtime.lock.json','bearssl-tls.lock.json','nanoframework-http-client.lock.json']:shutil.copy2(ROOT/'tests/compatibility'/name,out/'tests/compatibility'/name)
    shutil.copytree(ROOT/'tests/stm32-bsp',out/'tests/stm32-bsp',ignore=ignore)
    (out/'tests/resources').mkdir()
    for configuration in ['debug','release']:
        name='nucleo-g491re-peripherals-'+configuration+'.json'
        shutil.copy2(ROOT/'tests/resources'/name,out/'tests/resources'/name)
    (out/'requirements-model.txt').write_text('unicorn==2.1.4\n',encoding='ascii')
    (out/'THIRD-PARTY-NOTICES.txt').write_text('Device framework: seeded System.Random compatibility engine adapted from dotnet/runtime v10.0.0, MIT. Full license: framework/THIRD-PARTY-NOTICES.txt\nHost-only dependency: dotnet/runtime ILCompiler.TypeSystem v10.0.0, MIT.\nPinned commit 60629d14374c56f1cb51819049ad1fa529307f8d.\nFull license: tools/compiler/THIRD-PARTY-NOTICES.txt\nHost-only dependency: ILRepack.Lib 2.0.48, Apache-2.0.\nhttps://www.nuget.org/packages/ILRepack.Lib/2.0.48\nhttps://github.com/gluck/il-repack\nIncludes ILRepack embedded dependencies; refer to upstream notices.\nHost-only dependency: Mono.Cecil 0.11.6, MIT.\nFull license: tools/profile-tool/THIRD-PARTY-NOTICES.txt\nPico SDK and native toolchains remain external and retain their own licenses.\nThis is a private validation bundle, not a public licensed NilFramework release.\n',encoding='utf-8')
    commit=subprocess.check_output(['git','-C',ROOT,'rev-parse','HEAD'],text=True).strip()
    files={str(f.relative_to(out)).replace('\\','/'):hashlib.sha256(f.read_bytes()).hexdigest() for f in out.rglob('*') if f.is_file()}
    dirty=bool(subprocess.check_output(['git','-C',ROOT,'status','--porcelain','--untracked-files=all','--','compiler','runtime','framework','sdk','boards','tooling','platforms','samples/SystemCompletion','samples/RuntimeSmoke','samples/Esp32RuntimeSmoke','samples/Nrf54Peripherals','samples/PeripheralFixture','samples/GcCollection','samples/AsyncTasks','samples/ArrayClear','samples/CancellationWait','samples/TimingContracts','docs','debugger','tests/arm_machine.py','tests/stm32-bsp','tests/resources','tests/compatibility/stacktrace-runtime.lock.json','tests/compatibility/bearssl-tls.lock.json'],text=True).strip())
    (out/'sdk-manifest.json').write_text(json.dumps({'format':1,'baseCommit':commit,'containsUncommittedChanges':dirty,'files':files,'hardwareValidated':False},indent=2)+'\n',encoding='utf-8')
    print(out/'sdk-manifest.json')
if __name__=='__main__':main()
