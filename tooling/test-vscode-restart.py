"""Install a released VSIX and check two normal editor starts without UI input."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import time

ROOT=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--vsix',type=Path,required=True);p.add_argument('--code',type=Path,required=True)
p.add_argument('--sdk',type=Path,required=True);p.add_argument('--project',type=Path,required=True)
p.add_argument('--output',type=Path,required=True);p.add_argument('--python',required=True)
a=p.parse_args();out=a.output.resolve()
if out.exists() or out.is_relative_to(ROOT):p.error('Choose a fresh external output folder')
out.mkdir(parents=True)
profile=out/'profile';extensions=out/'extensions'
env=dict(os.environ);env.pop('ELECTRON_RUN_AS_NODE',None);env.pop('MSYSTEM',None)
cli=list(a.code.parent.glob('resources/app/out/cli.js'))+list(a.code.parent.glob('*/resources/app/out/cli.js'))
if len(cli)!=1:raise RuntimeError('Cannot identify the VS Code CLI entry point')
subprocess.run([a.code,cli[0],
                '--user-data-dir='+str(profile),'--extensions-dir='+str(extensions),
                '--install-extension',a.vsix,'--force'],
               env={**env,'ELECTRON_RUN_AS_NODE':'1'},check=True,timeout=120)
fixture=out/'catalog';shutil.copytree(a.sdk/'boards/registry',fixture/'boards/registry')
for command in [['git','init',fixture],['git','-C',fixture,'add','boards'],
                ['git','-C',fixture,'-c','user.name=Acceptance','-c','user.email=acceptance@example.invalid',
                 'commit','-m','Catalog fixture']]:
    subprocess.run(command,stdout=subprocess.DEVNULL,stderr=subprocess.PIPE,check=True)
driver=out/'driver';driver.mkdir()
(driver/'package.json').write_text(json.dumps({'name':'nil-restart-acceptance','publisher':'acceptance',
    'version':'1.0.0','engines':{'vscode':'^1.90.0'},'activationEvents':['onStartupFinished'],'main':'./extension.js'}))
shutil.copyfile(ROOT/'tests/debugger/vscode.restart.driver.js',driver/'extension.js')
settings=profile/'User/settings.json';settings.parent.mkdir(parents=True,exist_ok=True)
settings.write_text(json.dumps({'security.workspace.trust.enabled':False,
    'nilframework.pythonPath':a.python,'nilframework.outputDirectory':str(out/'build'),
    'update.mode':'none','telemetry.telemetryLevel':'off'}))
url='https://catalog.invalid/NilFramework.git'
reports=[]
for phase in [1,2]:
    report=out/f'phase-{phase}.json';config=out/'config.json'
    config.write_text(json.dumps({'phase':phase,'url':url,'report':str(report),'output':str(out/'build')}))
    environment={**env,'NILFRAMEWORK_RESTART_CONFIG':str(config),'GIT_TERMINAL_PROMPT':'0',
        'GCM_INTERACTIVE':'Never','GIT_CONFIG_COUNT':'1',
        'GIT_CONFIG_KEY_0':('url.'+fixture.as_uri()+'/.insteadOf') if phase==1 else 'protocol.https.allow',
        'GIT_CONFIG_VALUE_0':url if phase==1 else 'never'}
    with (out/f'phase-{phase}.log').open('wb') as log:
        process=subprocess.Popen([a.code,'--user-data-dir='+str(profile),'--extensions-dir='+str(extensions),
            '--extensionDevelopmentPath='+str(driver),'--disable-workspace-trust','--disable-gpu',
            '--skip-welcome','--skip-release-notes','--new-window',a.project],env=environment,stdout=log,stderr=subprocess.STDOUT)
        try:process.wait(timeout=600)
        except subprocess.TimeoutExpired:
            process.terminate();raise RuntimeError('Isolated editor startup timed out')
    if not report.exists():raise RuntimeError('Editor produced no acceptance report')
    result=json.loads(report.read_text());reports.append(result)
    if result['result']!='pass':raise RuntimeError(result.get('error'))
    time.sleep(2)
(out/'report.json').write_text(json.dumps({'result':'pass','normalRestarts':2,'phases':reports},indent=2)+'\n')
print('PASS installed VSIX: normal restart, persistent catalog/settings, Debug/Release models and pinout')
