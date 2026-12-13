"""Account for every C#-blocked configuration using full logs, not truncated diagnostics.

Triage never changes a compile/model result. Multiple independent causes can
coexist in one project; a package reference is evidence, not a supported API.
"""
import argparse,collections,csv,json,re
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
for key in ['baseline','current','output']:p.add_argument('--'+key,type=Path,required=True)
a=p.parse_args();out=a.output.resolve();repo=Path(__file__).resolve().parents[1]
if out.is_relative_to(repo):p.error('Use external output')
before=json.loads(a.baseline.read_text());after=json.loads(a.current.read_text())
if before['result']!='complete' or after['result']!='complete':p.error('Completed reports required')
if before['commit']!=after['commit']:p.error('Snapshot mismatch')
models={m['project']:m for m in after['projects']};current={(r['project'],r['configuration']):r for r in after['checks']}
rules=[
 ('network-stack',r'Networking|Wifi|Sockets|Http|WebServer|WebSockets|Mqtt|M2Mqtt|Azure|NetworkInterface|IPAddress|X509|SslStream','Implement transport/TLS/provider contracts and protocol models; no simulated connection success.'),
 ('graphics-ui',r'Presentation|UI\b|Bitmap|Font|Window|Dispatcher|Drawing|Touch','Resolve pinned graphics sources and actual rendering/input backend; snapshot-test pixels/events.'),
 ('bluetooth',r'Bluetooth|Gatt|Advertisement','Add BLE/GATT backend contracts and deterministic peer/event models.'),
 ('platform-routing',r'Hardware|Esp32|Stm32|STM32|RP2040|RP2350','Select matching target/profile; implement validated routing/capability API, never no-op pinmux.'),
 ('managed-threading',r"Thread.*(?:constructor|Start|Join|CurrentThread|Priority|Suspend|Resume)|ResetEvent|ExecutionConstraint",'Requires an explicit threading design beyond the current single-context profile; do not replace Thread.Start with synchronous execution.'),
 ('legacy-netmf',r"namespace name 'Windows'|Windows\.Devices|Microsoft\.SPOT",'Legacy Archive API requires a separate compatibility facade and behavior tests.'),
 ('external-library',r"namespace name '(?:Iot|Json|Extensions|Logging|UnitTest|Events)'|ILogger|IHostBuilder|BackgroundService|UnitsNet",'Resolve exact pinned source dependency closure into separate assemblies; then recompile and test reachable behavior.'),
 ('native-contract-metadata',r'AssemblyNativeVersion|InternalCall','Inspect original native contract; implement explicit AOT linkage/validation or retain an unsupported diagnostic.'),
 ('peripheral-api',r'SpiBusInfo|GetBusInfo|Serial|Adc|Pwm|OneWire|USB|Usb|Storage|FileSystem','Implement provider-backed API and lifecycle/error models on the appropriate target.'),
]
rows=[]
for old in before['checks']:
 if old['status']!='blocked-csharp':continue
 key=(old['project'],old['configuration']);now=current.get(key)
 if now is None:raise ValueError('Configuration disappeared: '+str(key))
 cleared=now['status'] in ['arm-object-pass','aot-pass','blocked-aot','blocked-llvm','csharp-pass-no-entry','csharp-pass','entry-inspection-failed']
 model=models[old['project']];log=Path(model['directory'])/old['configuration']/'csharp.log'
 if not log.is_file():raise ValueError('Missing full C# log: '+str(log))
 text=log.read_text(encoding='utf-8');diagnostics=list(dict.fromkeys((code,msg.split(' [')[0]) for code,msg in re.findall(r'error (CS\d+): ([^\r\n]+)',text)))
 causes=[]
 for category,pattern,action in rules:
  hits=[{'code':code,'message':msg} for code,msg in diagnostics if re.search(pattern,msg)]
  if hits:causes.append({'category':category,'action':action,'diagnostics':hits})
 if diagnostics and not causes:causes=[{'category':'remaining-bcl-or-language','action':'Reduce to a specific compiler/BCL contract and compare with a desktop oracle before implementation.','diagnostics':[{'code':c,'message':m} for c,m in diagnostics]}]
 rows.append({'platform':model.get('platform',after.get('platform')),'project':key[0],'configuration':key[1],'baselineStatus':old['status'],'status':now['status'],'resolvedCsharp':cleared,'currentStageLog':now.get('log'),'currentStageDiagnostics':now.get('diagnostics',[]),'execution':now.get('execution','not-run'),'declaredDependencies':model.get('declaredDependencies',[]),'sourceDependencies':model.get('sourceDependencies',[]),'fullLog':str(log),'diagnostics':[{'code':c,'message':m} for c,m in diagnostics],'causes':causes,'closure':'C# cleared; execution must be checked separately' if cleared else 'open'})
assert len(rows)==sum(r['status']=='blocked-csharp' for r in before['checks'])
out.mkdir(parents=True,exist_ok=True)
summary={'baselineBlockedConfigurations':len(rows),'reviewedConfigurations':len(rows),'currentStatuses':dict(collections.Counter(r['status'] for r in rows)),'causeCountsOverlapping':dict(collections.Counter(c['category'] for r in rows for c in r['causes']))}
(out/'report.json').write_text(json.dumps({'result':'all-baseline-blockers-accounted-for; compatibility-incomplete','snapshot':before['commit'],'baselinePlatform':before.get('platform'),'currentPlatform':after.get('platform'),'projectPlatformOverrides':after.get('projectPlatforms',{}),'platformRetargeted':before.get('platform')!=after.get('platform'),'runtimeAbi':5,'hardwareAccessed':False,'summary':summary,'rows':rows},indent=2)+'\n',encoding='utf-8')
with (out/'blockers.csv').open('w',newline='',encoding='utf-8-sig') as f:
 w=csv.writer(f);w.writerow(['project','configuration','status','causes','dependencies','full log'])
 for r in rows:w.writerow([r['project'],r['configuration'],r['status'],'; '.join(c['category'] for c in r['causes']),'; '.join(d for d in r['declaredDependencies'] if d),r['fullLog']])
(out/'summary.md').write_text('# Complete C# blocker review\n\nEvery baseline blocked configuration is retained below. Triage is not implementation or a model pass.\n\n'+json.dumps(summary,indent=2)+'\n\n'+''.join('- `'+r['project']+'` '+r['configuration']+': '+r['status']+'; '+', '.join(c['category'] for c in r['causes'])+'\n' for r in rows),encoding='utf-8')
print(json.dumps(summary))
