"""Pinned source-to-source API inventory. Declarations are candidates, not execution proof."""
import argparse,collections,functools,hashlib,json,subprocess,xml.etree.ElementTree as ET
from pathlib import Path
from interop_models import REPO,run
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--vendor-root',type=Path,required=True);p.add_argument('--output',type=Path,required=True);p.add_argument('--dotnet',required=True)
p.add_argument('--prepare-sources',action='store_true',help='Clone missing locked snapshots outside the checkout; never switch or clean existing repositories')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
specs=[('CoreLibrary','nf-corelibrary-67','nanoFramework.CoreLibrary/CoreLibrary.nfproj')]
for name in ['System.Device.Gpio','System.Device.Spi','System.Device.I2c','System.Device.Adc','System.Device.Pwm','System.IO.Ports']:
 specs.append((name,'nf-audit89-'+name.lower().replace('.','-'),None))
for name,folder in [('I2S','nf-i2s84'),('DAC','nf-dac-57'),('CAN','nf-can-61'),('OneWire','nf-onewire-60'),('ESP32','nf-esp-hardware-61'),('STM32','nf-stm-hardware-62'),('RMT','nf-rmt85'),('Windows.GPIO','nf-windows-gpio-65'),('Windows.SPI','nf-windows-spi-65'),('Windows.I2C','nf-windows-i2c-65'),('Windows.PWM','nf-windows-pwm-66'),('Windows.Serial','nf-windows.devices.serialcommunication-66')]:
 specs.append((name,folder,None))
expected_path=REPO/'tests/compatibility/nanoframework-api-sources.lock.json'
if a.prepare_sources:
 if a.vendor_root.resolve().is_relative_to(REPO):p.error('Prepared source snapshots must stay outside the project checkout')
 expected=json.loads(expected_path.read_text())
 pins={repository['label']:repository for repository in expected['repositories']}
 for label,folder,_ in specs:
  root=(a.vendor_root/folder).resolve();pin=pins[label]
  if root.exists():
   # Existing snapshots are audited below, never reset, cleaned or overwritten.
   if not (root/'.git').exists():raise ValueError('Existing source directory is not a Git snapshot: '+str(root))
   continue
  root.parent.mkdir(parents=True,exist_ok=True)
  run(['git','clone','--filter=blob:none','--no-checkout','--',pin['repository'],root],out/(folder+'-clone.log'))
  run(['git','-C',root,'checkout','--detach',pin['commit']],out/(folder+'-checkout.log'))
  print('PREPARED',label,pin['commit'],flush=True)
inputs=[];locked=[];unresolved=[]
for name,folder,project in specs:
 root=(a.vendor_root/folder).resolve()
 if not root.is_dir():raise FileNotFoundError(root)
 def git(*args):return subprocess.check_output(['git','-C',str(root),*args],text=True).strip()
 if git('status','--porcelain','--untracked-files=all'):raise ValueError('Use a clean pinned snapshot: '+str(root))
 projects=[root/project] if project else [f for f in root.rglob('*.nfproj') if not any(x in str(f.relative_to(root)).lower() for x in ['test','sample','benchmark'])]
 files=set();project_rows=[]
 for proj in sorted(projects):
  tree=ET.parse(proj);project_rows.append(proj.relative_to(root).as_posix())
  for item in tree.getroot().iter():
   if item.tag.split('}')[-1]!='Compile' or not item.get('Include'):continue
   include=item.get('Include').replace('\\','/')
   if '$(' in include or '*' in include:
    unresolved.append({'library':name,'project':str(proj),'include':include,'reason':'Requires explicit source item expansion'});continue
   source=(proj.parent/include).resolve()
   if not source.is_relative_to(root) or not source.exists():
    unresolved.append({'library':name,'project':str(proj),'include':include,'reason':'Linked source missing or outside pinned repository'});continue
   if source.name!='AssemblyInfo.cs':files.add(source)
 if not files:raise ValueError('No declared source inputs for '+name)
 locked.append({'label':name,'repository':git('remote','get-url','origin'),'commit':git('rev-parse','HEAD'),'projects':project_rows,'files':[{'path':f.relative_to(root).as_posix(),'sha256':hashlib.sha256(f.read_bytes()).hexdigest(),'bytes':f.stat().st_size} for f in sorted(files)]})
 inputs.append({'Label':'nanoFramework/'+name,'Files':list(map(str,sorted(files))),'Symbols':['NANOCLR_REFLECTION'] if name=='CoreLibrary' else []})
if expected_path.exists():
 expected=json.loads(expected_path.read_text())
 if expected['repositories']!=locked or expected['unresolvedSourceItems']!=unresolved:raise ValueError('Source inventory differs from the checked-in pin; review the snapshot and lock explicitly.')
for platform in ['RP2354','ESP32','STM32']:
 data=json.loads(run([a.dotnet,'msbuild',REPO/'framework/NilFramework.Framework/NilFramework.Framework.csproj','-getItem:Compile','-getProperty:DefineConstants','-p:NilFrameworkPlatform='+platform,'-nologo'],out/(platform+'-items.json')))
 inputs.append({'Label':'NilFramework/'+platform,'Files':sorted(set(item['FullPath'] for item in data['Items']['Compile'])),'Symbols':[s for s in data['Properties']['DefineConstants'].split(';') if s]})
manifest=out/'inputs.json';manifest.write_text(json.dumps(inputs,indent=2)+'\n')
(out/'sources.lock.json').write_text(json.dumps({'schemaVersion':1,'scope':'Declared source files from pinned library projects; no upstream build targets executed','repositories':locked,'unresolvedSourceItems':unresolved},indent=2)+'\n')
run([a.dotnet,'build',REPO/'tooling/NilFramework.ApiInventory','-c','Release','--nologo','-p:ArtifactsPath='+str(out/'tools')],out/'tool-build.log')
inventory=out/'inventory.json';run([a.dotnet,out/'tools/bin/NilFramework.ApiInventory/release/NilFramework.ApiInventory.dll',manifest,inventory],out/'inventory.log')
data=json.loads(inventory.read_text());entries=data['entries']
def key(e):return (e['Owner'],e['Name'],e['Kind'],e['Arity'],tuple(e['Parameters']),e['Return'] if e['Kind']=='ConversionOperatorDeclaration' else '')
def excluded(e):
 owner=e['Owner']+'.'+e['Name']
 return owner.startswith(('System.Reflection.','System.AppDomain','System.Activator','System.RuntimeTypeHandle.GetType','System.Runtime.Remoting.'))
intrinsic_owners={'System.Object','System.String','System.Array','System.Enum','System.Boolean','System.Byte','System.SByte','System.Char','System.Int16','System.UInt16','System.Int32','System.UInt32','System.Int64','System.UInt64','System.Single','System.Double','System.Math','System.IntPtr','System.UIntPtr','System.Threading.Interlocked'}
intrinsic_owners.update('System.'+name for name in ['Exception','SystemException','NullReferenceException','IndexOutOfRangeException','OutOfMemoryException','ArgumentException','ArgumentNullException','ArgumentOutOfRangeException','OverflowException','ArithmeticException','DivideByZeroException','InvalidOperationException','NotSupportedException','ApplicationException','FormatException','TypeInitializationException','InvalidCastException','NotImplementedException','TimeoutException'])
def review_flags(source,target):
 if target is None:return []
 flags=[];left=set(source['Modifiers'].split());right=set(target['Modifiers'].split())
 if source['Return']!=target['Return']:flags.append('normalized-return-type-differs')
 if ('static' in left)!=('static' in right):flags.append('explicit-static-modifier-differs')
 if 'virtual' in left and not right.intersection({'virtual','override','abstract'}):flags.append('source-virtual-target-not-explicitly-overridable')
 if 'public' in left and 'protected' in right and 'public' not in right:flags.append('source-public-target-protected')
 if source['Defaults']!=target['Defaults']:flags.append('default-expression-differs')
 if source['Kind']=='EnumMemberDeclaration' and source['Constant']!=target['Constant']:flags.append('enum-constant-expression-differs')
 def accessors(entry):return {(a['kind'],a['modifiers']) for a in entry['Accessors']} if entry['Accessors'] is not None else {('get','')}
 if source['Kind'] in ['PropertyDeclaration','IndexerDeclaration'] and accessors(source)!=accessors(target):flags.append('accessor-shape-differs')
 return flags
rows=[]
for platform in ['RP2354','ESP32','STM32']:
 target={key(e):e for e in entries if e['Label']=='NilFramework/'+platform}
 for entry in entries:
  if not entry['Label'].startswith('nanoFramework/'):continue
  found=target.get(key(entry))
  foreign=(entry['Label'] in ['nanoFramework/ESP32','nanoFramework/RMT'] and platform!='ESP32') or (entry['Label']=='nanoFramework/STM32' and platform!='STM32')
  intrinsic=entry['Owner'] in intrinsic_owners or entry['Owner']+'.'+entry['Name'] in intrinsic_owners
  status='other-platform-specific-api' if foreign else 'declaration-candidate' if found else 'outside-selected-reflection-loader-profile' if excluded(entry) else 'requires-intrinsic-audit' if intrinsic else 'missing-declaration-candidate'
  rows.append({'platform':platform,'status':status,'source':entry,'target':found,'returnTypeAgrees':None if not found else entry['Return']==found['Return'],'contractReviewFlags':review_flags(entry,found),'execution':'not-established-by-this-audit'})
summary={platform:dict(collections.Counter(r['status'] for r in rows if r['platform']==platform)) for platform in ['RP2354','ESP32','STM32']}
(out/'comparison.json').write_text(json.dumps({'schemaVersion':1,'scope':'Syntax-based candidates; normalized type spellings can collide. No presence row establishes runtime behavior, signature identity or hardware coverage. Inherited and compiler-generated members are not expanded. Conditional upstream Compile items require review.','summary':summary,'parseDiagnostics':data['diagnostics'],'unresolvedSourceItems':unresolved,'rows':rows},indent=2)+'\n')
@functools.lru_cache(maxsize=None)
def canonical_source(path):return Path(path).resolve()
rows_by_source=collections.defaultdict(list)
for row in rows:rows_by_source[(row['source']['Label'],canonical_source(row['source']['File']))].append(row)
imports_by_source=collections.defaultdict(list)
for declaration in data['nativeImports']:imports_by_source[(declaration['Label'],canonical_source(declaration['file']))].append(declaration)
file_reviews=[]
for (label,folder,_),repository in zip(specs,locked):
 for source in repository['files']:
  path=(a.vendor_root/folder/source['path']).resolve()
  matches=rows_by_source[('nanoFramework/'+label,path)]
  imports=imports_by_source[('nanoFramework/'+label,path)]
  file_reviews.append({'library':label,'path':source['path'],'sha256':source['sha256'],
   'nativeDeclarations':imports,'platforms':{platform:{
    'statuses':dict(collections.Counter(r['status'] for r in matches if r['platform']==platform)),
    'contractReviewCandidates':[{'owner':r['source']['Owner'],'name':r['source']['Name'],'kind':r['source']['Kind'],'line':r['source']['Line'],'flags':r['contractReviewFlags']} for r in matches if r['platform']==platform and r['contractReviewFlags']]
   } for platform in ['RP2354','ESP32','STM32']},'semanticReview':'not-established-by-syntax-inventory','execution':'not-established-by-this-audit'})
(out/'per-file-review.json').write_text(json.dumps({'schemaVersion':1,'scope':'Every pinned declared source file, including files without public declarations; navigation only, not proof of semantic review or execution','files':file_reviews},indent=2)+'\n')
print(json.dumps({'summary':summary,'parseErrors':len(data['diagnostics']),'unresolvedItems':len(unresolved)},indent=2))
