"""Build all purchased-board full/async fixtures with real SDKs; never flash."""
import argparse,concurrent.futures,json,subprocess,sys
from pathlib import Path
from peripheral_boards import ROOT,profiles
p=argparse.ArgumentParser(description=__doc__)
for n in ['output','vendor-root','cmsis-core','arm-toolchain','llvm-bin','linker-cache','esp-idf','idf-python','idf-tools']:p.add_argument('--'+n,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--boards',nargs='+',default=list(profiles()));p.add_argument('--workloads',nargs='+',choices=['all','async'],default=['all','async']);p.add_argument('--jobs',type=int,choices=[1,2,3],default=3);a=p.parse_args();out=a.output.resolve()
if out.exists() or out.is_relative_to(ROOT):p.error('Use a new external output')
out.mkdir(parents=True);(out/'report.json').write_text('{"result":"building","hardwareValidated":false}',encoding='utf-8')
def build(item):
 name,workload=item;row=profiles()[name];folder=out/(name+'-'+workload);command=[sys.executable,str(ROOT/'tooling/build-peripheral-board.py'),'--board',name,'--workload',workload,'--configuration','Release','--output',str(folder),'--dotnet',a.dotnet,'--llvm-bin',str(a.llvm_bin)]
 names=['vendor-root','cmsis-core','arm-toolchain','linker-cache'] if row['platform']=='STM32' else ['esp-idf','idf-python','idf-tools']
 for key in names:command+=['--'+key,str(getattr(a,key.replace('-','_')))]
 with (out/(name+'-'+workload+'.log')).open('w',encoding='utf-8') as stream:r=subprocess.run(command,cwd=ROOT,stdout=stream,stderr=subprocess.STDOUT)
 report=json.loads((folder/'report.json').read_text(encoding='utf-8')) if (folder/'report.json').is_file() else {}
 return {'board':name,'workload':workload,'passed':r.returncode==0 and report.get('result')=='pass','report':str(folder/'report.json'),'measurements':report}
rows=[]
with concurrent.futures.ThreadPoolExecutor(max_workers=a.jobs) as pool:
 for row in pool.map(build,[(name,workload) for name in a.boards for workload in a.workloads]):rows.append(row);print('PASS' if row['passed'] else 'FAIL',row['board'],row['workload'],flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass' if all(x['passed'] for x in rows) else 'fail','runtimeAbi':5,'realSdkBuilds':True,'hardwareValidated':False,'checks':rows},indent=2)+'\n',encoding='utf-8')
raise SystemExit(0 if all(x['passed'] for x in rows) else 1)
