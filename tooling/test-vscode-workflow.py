"""Opt-in physical test of the editor's Load Project and Debug Project on one connected board.

Runs the real VS Code Extension Host with the extension from this checkout. The
board is named by its device id from `detect`; nothing else is contacted.
"""
import argparse,json,os,subprocess,sys
from pathlib import Path
REPO=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--output',type=Path,required=True);p.add_argument('--project',type=Path,required=True,help='Device project folder')
p.add_argument('--code',required=True,help='VS Code executable');p.add_argument('--device',required=True,help='Device id from detect, for example usb-agent:<serial>')
p.add_argument('--port',help='Serial port of the device, when it has one');p.add_argument('--breakpoint',required=True,help='Text of the C# line to stop at')
p.add_argument('--source',default='Program.cs');p.add_argument('--timeout',type=int,default=600)
p.add_argument('--source-steps',type=int,default=0,help='Assert this many C# step-over stops after the breakpoint')
p.add_argument('--extension',type=Path,default=REPO/'editors/vscode',help='Extension directory; use an installed VSIX directory to qualify a package')
p.add_argument('--expect-local',action='append',default=[],help='Assert a debugger local at the breakpoint, name=value')
p.add_argument('--expect-field',action='append',default=[],help='Assert a managed field at the breakpoint, local.field=value')
a=p.parse_args()
if not 0<=a.source_steps<=20:p.error('--source-steps must be 0..20')
if any('=' not in item for item in a.expect_local+a.expect_field):p.error('Expected variables use name=value')
out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Test outputs must stay outside checkout')
out.mkdir(parents=True,exist_ok=True)
transport,_,serial=a.device.partition(':')
if not serial:p.error('--device must be a device id such as stlink-swd:<serial>')
project=a.project.resolve()
config={'device':{'id':a.device,'serial':serial,'transport':transport,'ports':[a.port] if a.port else [],'match':'candidate'},'source':str(project/a.source),'breakpointText':a.breakpoint,'outputDirectory':str(out/'build'),'report':str(out/'report.json'),'sourceSteps':a.source_steps}
config['expectedLocals']=dict(item.split('=',1) for item in a.expect_local)
config['expectedFields']=dict(item.split('=',1) for item in a.expect_field)
(out/'config.json').write_text(json.dumps(config,indent=2)+'\n',encoding='utf-8')
# The debug adapter needs pyserial; this interpreter is the one the caller chose to run the test with.
settings=out/'profile/User/settings.json';settings.parent.mkdir(parents=True,exist_ok=True)
settings.write_text(json.dumps({'nilframework.pythonPath':sys.executable,'nilframework.outputDirectory':str(out/'build'),'security.workspace.trust.enabled':False}),encoding='utf-8')
env=os.environ.copy();env.pop('ELECTRON_RUN_AS_NODE',None);env.pop('MSYSTEM',None);env['NILFRAMEWORK_WORKFLOW_TEST_CONFIG']=str(out/'config.json')
command=[a.code,'--extensionDevelopmentPath='+str(a.extension.resolve()),'--extensionTestsPath='+str(REPO/'tests/debugger/vscode.workflow.integration.js'),'--user-data-dir='+str(out/'profile'),'--extensions-dir='+str(out/'extensions'),'--disable-workspace-trust','--skip-welcome','--skip-release-notes','--disable-gpu','--new-window',str(project)]
# The test window must be left alone: reloading or closing it ends the Extension Host before the
# test has written anything. Such a run says nothing about the board, so it is started again.
# The window has its own empty extensions folder, so no installed extension is loaded and
# VS Code shows no "extensions are disabled, reload?" prompt.
attempts=0
while True:
    attempts+=1
    with (out/('extension-host-%d.log'%attempts)).open('wb') as log:
        process=subprocess.Popen(command,env=env,stdout=log,stderr=subprocess.STDOUT)
        try:code=process.wait(timeout=a.timeout)
        except subprocess.TimeoutExpired:process.terminate();process.wait();raise SystemExit('VS Code workflow test timed out: '+str(out/('extension-host-%d.log'%attempts)))
    if (out/'report.json').exists() or attempts==3:break
report=json.loads((out/'report.json').read_text(encoding='utf-8')) if (out/'report.json').exists() else {'result':'fail','error':'no report after %d starts; see the extension-host logs in %s'%(attempts,out)}
report['extensionHostStarts']=attempts
print(json.dumps(report,indent=2))
raise SystemExit(0 if code==0 and report.get('result')=='pass' and report.get('hardwareValidated') else 1)
