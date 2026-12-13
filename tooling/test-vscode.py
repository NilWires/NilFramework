"""Run installed VS Code's actual extension host with an isolated test profile."""
import argparse,json,os,subprocess
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser(description=__doc__); p.add_argument('--output',required=True,type=Path); p.add_argument('--code',required=True); p.add_argument('--debugger-build',required=True,type=Path); p.add_argument('--gdb',required=True); p.add_argument('--llvm-bin',required=True); p.add_argument('--extension',type=Path,default=REPO/'editors/vscode'); p.add_argument('--test-module',type=Path,default=REPO/'tests/debugger/vscode.integration.js'); args=p.parse_args()
out=args.output.resolve(); out.mkdir(parents=True,exist_ok=True)
if out.is_relative_to(REPO): p.error('Test profiles must stay outside checkout')
config={'program':str(args.debugger_build/'Debuggee.arm.elf'),'debugMap':str(args.debugger_build/'Debuggee.arm.nilframework.json'),'source':str(REPO/'tests/debugger/Debuggee.cs'),'pythonPath':os.sys.executable,'gdbPath':args.gdb,'llvmBin':args.llvm_bin,'report':str(out/'vscode-report.json'),'transcript':str(out/'vscode-dap-transcript.json'),'miLog':str(out/'gdb-mi.jsonl'),'managedProgram':str(args.debugger_build/'ManagedDebuggee.arm.elf'),'managedSource':str(REPO/'tests/debugger/ManagedDebuggee.cs'),'exceptionProgram':str(args.debugger_build/'Exceptions.arm.elf')}
(out/'config.json').write_text(json.dumps(config),encoding='utf-8'); env=os.environ.copy(); env.pop('ELECTRON_RUN_AS_NODE',None); env['NILFRAMEWORK_VSCODE_TEST_CONFIG']=str(out/'config.json')
command=[args.code,'--extensionDevelopmentPath='+str(args.extension.resolve()),'--extensionTestsPath='+str(args.test_module.resolve()),'--user-data-dir='+str(out/'profile'),'--extensions-dir='+str(out/'extensions'),'--disable-extensions','--disable-workspace-trust','--skip-welcome','--skip-release-notes','--disable-gpu','--new-window',str(REPO)]
startup=None
if os.name=='nt':
    startup=subprocess.STARTUPINFO(); startup.dwFlags|=subprocess.STARTF_USESHOWWINDOW; startup.wShowWindow=0
with (out/'extension-host.log').open('wb') as log:
    process=subprocess.Popen(command,env=env,stdout=log,stderr=subprocess.STDOUT,startupinfo=startup)
    try: code=process.wait(timeout=120)
    except subprocess.TimeoutExpired: process.terminate(); process.wait(); raise RuntimeError('Extension host test timed out; see '+str(out/'extension-host.log'))
if code: raise RuntimeError('VS Code extension host failed; see '+str(out/'extension-host.log'))
report=json.loads((out/'vscode-report.json').read_text()); assert report['result']=='pass'; print('PASS actual VS Code extension host '+report['vscodeVersion']+': '+', '.join(report['checks']))
