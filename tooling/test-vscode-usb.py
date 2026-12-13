"""Opt-in physical USB debugger test through the real VS Code Extension Host."""
import argparse,json,os,subprocess,sys
from pathlib import Path
import serial
REPO=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser(description=__doc__)
for name in ('output','build'):p.add_argument('--'+name,type=Path,required=True)
for name in ('code','port','gdb','llvm-bin'):p.add_argument('--'+name,required=True)
p.add_argument('--extension',type=Path,default=REPO/'editors/vscode');p.add_argument('--workspace',type=Path,default=REPO);p.add_argument('--prelaunch-task');a=p.parse_args()
assert serial.__version__=='3.5','USB tests require pyserial==3.5'
out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Test outputs must stay outside checkout')
out.mkdir(parents=True,exist_ok=True)
config={'program':str(a.build/'firmware/nilframework_runtime_smoke.elf'),'source':str(REPO/'samples/RuntimeSmoke/Program.cs'),'usbPort':a.port,'pythonPath':sys.executable,'gdbPath':a.gdb,'llvmBin':a.llvm_bin,'report':str(out/'report.json'),'transcript':str(out/'transcript.json'),'miLog':str(out/'gdb-mi.jsonl')}
if a.prelaunch_task:config['preLaunchTask']=a.prelaunch_task
(out/'config.json').write_text(json.dumps(config,indent=2)+'\n',encoding='utf-8')
env=os.environ.copy();env.pop('ELECTRON_RUN_AS_NODE',None);env['NILFRAMEWORK_USB_TEST_CONFIG']=str(out/'config.json')
command=[a.code,'--extensionDevelopmentPath='+str(a.extension.resolve()),'--extensionTestsPath='+str(REPO/'tests/debugger/vscode.usb.integration.js'),'--user-data-dir='+str(out/'profile'),'--extensions-dir='+str(out/'extensions'),'--disable-extensions','--disable-workspace-trust','--skip-welcome','--skip-release-notes','--disable-gpu','--new-window',str(a.workspace)]
startup=None
if os.name=='nt':
    startup=subprocess.STARTUPINFO();startup.dwFlags|=subprocess.STARTF_USESHOWWINDOW;startup.wShowWindow=0
with (out/'extension-host.log').open('wb') as log:
    process=subprocess.Popen(command,env=env,stdout=log,stderr=subprocess.STDOUT,startupinfo=startup)
    try:code=process.wait(timeout=200)
    except subprocess.TimeoutExpired:process.terminate();process.wait();raise RuntimeError('VS Code USB test timed out: '+str(out/'extension-host.log'))
if code:raise RuntimeError('VS Code USB test failed: '+str(out/'extension-host.log'))
report=json.loads((out/'report.json').read_text());assert report['result']=='pass' and report['hardwareValidated'];print(json.dumps(report,indent=2))
