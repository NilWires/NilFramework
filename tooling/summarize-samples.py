"""Join all-file inventory, contextual probes and bounded execution without conflating their results."""
import argparse,collections,csv,json
from pathlib import Path
from interop_models import REPO
p=argparse.ArgumentParser(description=__doc__)
for key in ['report','execution','output']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--baseline',type=Path)
p.add_argument('--supplemental-models',nargs='*',type=Path,default=[])
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
r=json.loads(a.report.read_text());execution=json.loads(a.execution.read_text())
assert r['result']=='complete' and execution['result']=='complete'
checks=collections.defaultdict(list)
for check in r['checks']:checks[check['project']].append(check)
models={(x['project'],x['configuration']):x for x in execution['checks']}
supplemental=collections.defaultdict(list)
for path in a.supplemental_models:
    provider_report=json.loads(path.read_text())
    for row in provider_report['checks']:
        supplemental[(row['project'],row['configuration'])].append({'report':str(path),**row,'result':row.get('result',provider_report['result'])})
files=[]
for file in r['files']:
    contexts=file['projects']+([file['fragmentContext']] if 'fragmentContext' in file else [])
    context_checks=[c for name in contexts for c in checks[name]]
    errors=sum(len(s['errors']) for s in file.get('syntax',[]))
    files.append({'path':file['path'],'kind':file['kind'],'sha256':file['sha256'],'bytes':file['bytes'],'integrity':file['integrity'],
        'syntax':('errors:'+str(errors) if errors else 'pass') if file['kind']=='csharp' else 'not-csharp',
        'contexts':contexts,'contextualChecks':[{'project':c['project'],'configuration':c['configuration'],'status':c['status'],'model':models.get((c['project'],c['configuration']),{}).get('status','not-run'),'additionalModels':supplemental.get((c['project'],c['configuration']),[])} for c in context_checks],
        'nativeProbe':file.get('nativeProbe'),'formatCheck':file.get('formatCheck'),
        'meaning':'Context failure is not a claim that this individual source file is defective; assets are not runtime tested.'})
assert len(files)==1392 and sum(f['kind']=='csharp' for f in files)==505
assert all(f['contexts'] for f in files if f['kind']=='csharp')
groups=collections.Counter()
for check in r['checks']:
    if check['configuration']!='Release':continue
    text=str(check.get('diagnostics',''))
    group='managed-thread-contract' if "'Thread'" in text else 'unresolved-dependency-or-namespace' if any(x in text for x in ['CS0234','CS0246','CS7069']) else 'remaining-api-or-language' if check['status'].startswith('blocked-') else check['status']
    groups[group]+=1
changes=[];diagnostic_changes=[]
if a.baseline:
    before={(c['project'],c['configuration']):c for c in json.loads(a.baseline.read_text())['checks']}
    changes=[{'project':c['project'],'configuration':c['configuration'],'before':before.get((c['project'],c['configuration']),{}).get('status'),'after':c['status']} for c in r['checks'] if before.get((c['project'],c['configuration']),{}).get('status')!=c['status']]
    diagnostic_changes=[{'project':c['project'],'configuration':c['configuration'],'before':before[(c['project'],c['configuration'])].get('diagnostics'),'after':c.get('diagnostics')} for c in r['checks'] if c['status']=='blocked-aot' and (c['project'],c['configuration']) in before and before[(c['project'],c['configuration'])].get('diagnostics')!=c.get('diagnostics')]
summary={'result':'complete-audit; compatibility-incomplete','commit':r['commit'],'runtimeAbi':r['runtimeAbi'],'frameworkVersion':r['frameworkVersion'],'hardwareAccessed':False,'upstreamSourcesModified':False,'inventory':r['summary'],'filesWithContext':sum(bool(f['contexts']) for f in files if f['kind']=='csharp'),'modelStatuses':dict(collections.Counter(c['status'] for c in execution['checks'])),'supplementalModels':[row for rows in supplemental.values() for row in rows],'releaseBlockerGroups':dict(groups),'changes':changes,'diagnosticChanges':diagnostic_changes,'files':files}
(out/'report.json').write_text(json.dumps(summary,indent=2)+'\n')
with (out/'files.csv').open('w',newline='',encoding='utf-8-sig') as stream:
    writer=csv.writer(stream);writer.writerow(['path','kind','bytes','sha256','syntax','contexts','contextual results','native','format'])
    for f in files:writer.writerow([f['path'],f['kind'],f['bytes'],f['sha256'],f['syntax'],'; '.join(f['contexts']),'; '.join(c['configuration']+':'+c['status']+'/'+c['model']+'; additional: '+','.join(row['result'] for row in c['additionalModels']) for c in f['contextualChecks']),str(f['nativeProbe'] or ''),f['formatCheck'] or ''])
lines=['# Whole nanoFramework Samples audit','',f"Pinned commit: `{r['commit']}`. All 1,392 tracked files, including Archive.",'','Compatibility remains incomplete. Syntax, C# compilation, AOT/object generation and bounded CPU execution are separate results. Original targets/imports, external packages and native nanoCLR code were not executed. Missing package closures are not automatically compiler bugs.','', '## Contextual compilation','',json.dumps(r['summary'],indent=2),'','## Bounded synthetic ARM models','',json.dumps(summary['modelStatuses'],indent=2),'','No MCU SDK or real IRQ/DMA acceptance is claimed by these synthetic models. No incoming GPIO IRQ is injected. An instruction-budget stop is not successful completion. A returned exception is a failure/blocker.','', '## Changes against baseline','']
for c in changes:lines.append(f"- {c['configuration']} `{c['project']}`: {c['before']} → {c['after']}")
if summary['supplementalModels']:
    lines+=['','## Additional provider checks','']
    for row in summary['supplementalModels']:lines.append(f"- {row['configuration']} `{row['project']}`: {row['result']}. Backend: {row['backend']}.")
lines+=['','`files.csv` and `report.json` retain every file, hash, project context and status. See original C#/AOT/model logs for exact diagnostics.','']
(out/'summary.md').write_text('\n'.join(lines),encoding='utf-8')
print(json.dumps({k:v for k,v in summary.items() if k not in ['files','changes']},indent=2))
