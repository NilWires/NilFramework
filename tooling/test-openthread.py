"""ESP32-C6 OpenThread production adapters + real OT headers / SDK doubles; no hardware."""
import subprocess
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model

def main():
    p=argparse.ArgumentParser(description=__doc__)
    for n in ['output','llvm-bin','arm-toolchain','esp-idf','riscv-gcc']:p.add_argument('--'+n,type=Path,required=True)
    p.add_argument('--dotnet',required=True);p.add_argument('--cases',nargs='+',default=['Lifecycle','Delivery','Queue','Errors','CloseRetry','SensorRelay']);p.add_argument('--configurations',nargs='+',default=['Debug','Release']);p.add_argument('--architectures',nargs='+',default=['host','riscv','arm']);a=p.parse_args();out=a.output.resolve()
    if out.is_relative_to(REPO):p.error('Outputs must stay outside repository')
    lock=json.loads((REPO/'tests/openthread/dependencies.lock.json').read_text())
    for directory,key in [(a.esp_idf,'espIdfCommit'),(a.esp_idf/'components/openthread/openthread','openThreadCommit')]:
        if subprocess.check_output(['git','-C',str(directory),'rev-parse','HEAD'],text=True).strip()!=lock[key]:raise RuntimeError('OpenThread dependencies must match dependencies.lock.json')
    out.mkdir(parents=True,exist_ok=True);sdk=out/'sdk';(sdk/'driver').mkdir(parents=True,exist_ok=True)
    for h in ['driver/gpio.h','driver/spi_master.h','driver/i2c_master.h','esp_rom_sys.h','esp_timer.h']:(sdk/h).write_text('#include "sdk_model.h"\n')
    includes=[REPO/'tests/openthread/sdk',sdk,REPO/'tests/ports',REPO/'framework/native',a.esp_idf/'components/openthread/openthread/include']
    a.native_flags=['-DNILFRAMEWORK_ESP32=1','-Wno-misleading-indentation',*['-I'+str(i)for i in includes]];a.sanitize=True
    run([a.dotnet,'build',REPO/'compiler/NilFramework.Compiler','-c','Release','--nologo'],out/'compiler.log')
    compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll';checks=[]
    for config in a.configurations:
        run([a.dotnet,'build',REPO/'tests/openthread/Tests.csproj','-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
        for case in a.cases:
            for arch in a.architectures:
                folder=out/(case+'-'+arch+'-'+config);folder.mkdir(exist_ok=True);ir=folder/'OpenThread.ll'
                command=[a.dotnet,compiler,out/('managed/bin/Tests/'+config.lower()+'/Tests.dll'),'NilFramework.Tests.OpenThread.Cases.'+case,ir,'--objects='+('host64'if arch=='host'else'arm32')]
                if config=='Release':command+=['--optimize']
                run(command,folder/'aot.log')
                native=[REPO/n for n in ['platforms/esp32/openthread.c','framework/native/openthread_bridge.c','tests/openthread/sdk_model.c','tests/openthread/start.c','platforms/esp32/devices.c','framework/native/port_devices.c','tests/ports/sdk_model.c']]
                check=model(a,folder,ir,native,entry='run_openthread',arch=arch,opt='0'if config=='Debug'else'2')
                check.update(case=case,configuration=config);checks.append(check);print('PASS',case,arch,config,flush=True)
    (out/'report.json').write_text(json.dumps({'result':'pass','hardwareValidated':False,'radioMeshSimulated':False,'sdkModels':True,'realOpenThreadHeaders':True,'managedEntriesPerCheck':6,'checks':checks},indent=2)+'\n')
if __name__=='__main__':main()
