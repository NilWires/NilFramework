"""Create locked projects, execute CPU models and optionally link all real SDKs; never flash."""
import argparse,concurrent.futures,json,os,subprocess,sys
from pathlib import Path
from device_profiles import ROOT,index,canonical
import device_tool
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--boards',nargs='+');p.add_argument('--configurations',nargs='+',default=['Debug','Release']);p.add_argument('--sdk-builds',action='store_true');p.add_argument('--jobs',type=int,choices=[1,2,3],default=2);p.add_argument('--tools',type=Path)
for key in ['dotnet','llvm-bin','arm-toolchain','riscv-gcc']:p.add_argument('--'+key)
p.add_argument('--resume',action='store_true',help='Verify and reuse completed checks; retry failed or incomplete builds')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(ROOT) or out.exists() and not a.resume:p.error('Use a new external acceptance directory, or --resume')
out.mkdir(parents=True,exist_ok=True);settings=json.loads(a.tools.read_text()) if a.tools else {}
for key in ['dotnet','llvm-bin','arm-toolchain','riscv-gcc']:
 value=getattr(a,key.replace('-','_'))
 if value:settings[key]=value
settings.setdefault('python',sys.executable);tools=out/'tools.json';tools.write_bytes(canonical(settings));boards=a.boards or [r['id'] for r in index()['profiles']]
for board in boards:
 if not (out/'projects'/board/'nilframework.project.json').exists():device_tool.run('create','--output',out/'projects'/board,'--name','DeviceApp','--board',board)
(out/'report.json').write_bytes(canonical({'result':'running','hardwareAccessed':False}))
def check(board):
    rows=[]
    for config in a.configurations:
        modes=[True,False] if a.sdk_builds else [True]
        for model in modes:
            name=board+'-'+config+('-model' if model else '-sdk');build=out/'builds'/name;command=device_tool.command('build','--project',str(out/'projects'/board),'--output',str(build),'--configuration',config,'--tools',str(tools))
            if model:command+=['--model']
            def ready():
                try:
                    report=device_tool.run('verify','--report',build/'device-build.json','--tools',tools)['report'];mapping=json.loads(Path(report['artifact']).with_suffix('.nilframework.json').read_text())
                    return report['model']==model and report['configuration']==config and (config!='Debug' or not mapping.get('types') or bool(mapping.get('typeAddresses')))
                except (ValueError,KeyError,OSError):return False
            if not (a.resume and ready()):
                with (out/(name+'.log')).open('wb') as log:subprocess.run(command,cwd=ROOT,stdout=log,stderr=subprocess.STDOUT,env={**os.environ,'NILFRAMEWORK_ROOT':str(ROOT)})
            report=json.loads((build/'device-build.json').read_text()) if (build/'device-build.json').exists() else {}
            rows.append({'board':board,'configuration':config,'model':model,'result':'pass' if ready() else 'fail','report':str(build/'device-build.json')})
            print(rows[-1]['result'].upper(),name,flush=True)
    return rows
rows=[]
with concurrent.futures.ThreadPoolExecutor(max_workers=a.jobs) as pool:
 for result in pool.map(check,boards):rows.extend(result)
report={'result':'pass' if all(r['result']=='pass' for r in rows) else 'fail','runtimeAbi':5,'hardwareAccessed':False,'checks':rows};(out/'report.json').write_bytes(canonical(report));raise SystemExit(0 if report['result']=='pass' else 1)
