"""Whole pinned Samples inventory and contextual Debug/Release C#/AOT probes.

Never evaluates upstream build targets or executes sample/native code. A compile
pass is not an execution pass. Every tracked file is retained in the report.
"""
import argparse,collections,concurrent.futures,glob,hashlib,json,re,subprocess,sys,time,uuid
import xml.etree.ElementTree as ET
from pathlib import Path
from sample_project_symbols import project_symbols
from sample_dependencies import resolve as resolve_dependencies

REPO=Path(__file__).resolve().parents[1]
p=argparse.ArgumentParser(description=__doc__)
for name in ['snapshot','output','feed','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--commit',default='33488311b6c09aa7e019eba41822c57ef0939925')
p.add_argument('--framework-version',default='0.1.0-preview.30');p.add_argument('--jobs',type=int,default=3)
p.add_argument('--platform',choices=['RP2354','ESP32','STM32'],default='RP2354')
p.add_argument('--reference-pack',type=Path,help='Original desktop reference pack for explicit separately owned System namespace provider modules')
p.add_argument('--closed-attributes',type=Path,help='Explicit closed member/attribute projection; not full reflection')
p.add_argument('--native-adapters',type=Path,help='Explicit pinned C ABI adapters, not a nanoCLR loader')
p.add_argument('--binding-tool',type=Path,help='ReferenceProfile host tool containing bind-internalcalls')
p.add_argument('--project-limits',type=Path,help='Explicit pinned per-project discovery budgets; default remains 256')
p.add_argument('--project-platforms',type=Path,help='Explicit JSON project-path -> platform overrides; all matching framework packages must be in --feed')
p.add_argument('--configurations',nargs='+',choices=['Debug','Release'],default=['Debug','Release'])
p.add_argument('--projects',nargs='*',help='Exact project paths; inventory/syntax still cover every tracked file')
p.add_argument('--dependency-sources',action='store_true',help='Use explicit locked IoT source substitutions in separate assemblies')
p.add_argument('--resource-sources',action='store_true',help='Generate explicit typed resx getters in place of supported nanoFramework generated designers')
p.add_argument('--compiler',type=Path,default=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll')
p.add_argument('--max-methods',type=int,default=256,help='Explicit AOT discovery budget; reports retain this value')
p.add_argument('--offline',action='store_true',help='Require dependency sources already in the output cache')
a=p.parse_args();
if not 1<=a.max_methods<=65536:p.error('--max-methods must be 1..65536')
root=a.snapshot.resolve();out=a.output.resolve()
if out.is_relative_to(REPO) or out.is_relative_to(root) or not 1<=a.jobs<=4:p.error('Use external outputs and 1..4 jobs')
out.mkdir(parents=True,exist_ok=True)

def command(args,log,timeout=180):
    try:
        r=subprocess.run(list(map(str,args)),capture_output=True,text=True,encoding='utf-8',errors='replace',timeout=timeout)
        log.parent.mkdir(parents=True,exist_ok=True);log.write_text(r.stdout+r.stderr,encoding='utf-8');return r.returncode,r.stdout+r.stderr
    except subprocess.TimeoutExpired:
        log.write_text('Probe process exceeded '+str(timeout)+' seconds\n');return 124,'probe-timeout'

def git(*args):return subprocess.check_output(['git','-C',str(root),*args],text=True).strip()
if git('rev-parse','HEAD')!=a.commit:raise ValueError('Snapshot commit mismatch')
if git('status','--porcelain','--untracked-files=all'):raise ValueError('Use a clean source snapshot')
paths=subprocess.check_output(['git','-C',str(root),'ls-files','-z']).decode().strip('\0').split('\0')
files=[]
target_map=json.loads(a.project_platforms.read_text(encoding='utf-8')) if a.project_platforms else {}
if not isinstance(target_map,dict) or any(not isinstance(k,str) or v not in ['RP2354','ESP32','STM32'] for k,v in target_map.items()):p.error('Project platforms must map exact project paths to RP2354/ESP32/STM32')
for name in paths:
    path=root/name
    if not path.resolve().is_relative_to(root) or path.is_symlink():raise ValueError('Unsafe snapshot path: '+name)
    data=path.read_bytes();suffix=path.suffix.lower()
    kind='csharp' if suffix=='.cs' else 'project' if suffix in ['.nfproj','.csproj','.shproj','.projitems'] else 'native' if suffix in ['.c','.cpp','.cc','.cxx','.h','.hpp','.s','.asm'] else 'resource' if suffix in ['.resx','.tinyfnt','.resources'] else 'documentation' if suffix in ['.md','.txt'] else 'asset-or-configuration'
    files.append({'path':name,'bytes':len(data),'sha256':hashlib.sha256(data).hexdigest(),'kind':kind,'projects':[],'execution':'not-run'})
by_path={f['path']:f for f in files};projects=sorted(f['path'] for f in files if Path(f['path']).suffix.lower() in ['.nfproj','.csproj'])
(out/'tracked-files.json').write_text(json.dumps(paths),encoding='utf-8')
tool_out=out/'audit-tool'
code,_=command([a.dotnet,'build',REPO/'tooling/NilFramework.SourceAudit','-c','Release','--nologo','-p:ArtifactsPath='+str(tool_out)],out/'audit-tool.log')
if code:raise RuntimeError('Audit tool build failed')
tool=tool_out/'bin/NilFramework.SourceAudit/release/NilFramework.SourceAudit.dll'
code,raw=command([a.dotnet,tool,'syntax',root,out/'tracked-files.json'],out/'syntax.json')
if code:raise RuntimeError('Full-file syntax pass failed')
syntax=json.loads(raw)
for row in syntax:by_path[row['file']]['syntax']=row['checks']

# Data has format/integrity checks, not an invented execution status. Native
# nanoCLR stubs are attempted against our ARM target without faking its headers.
for index,file in enumerate(files):
    path=root/file['path'];suffix=path.suffix.lower()
    file['integrity']='sha256-recorded'
    if file['kind']=='native':
        log=out/'native'/('%04d.log'%index)
        language='c++' if suffix in ['.cpp','.cc','.cxx','.hpp','.h'] else 'c' if suffix=='.c' else 'assembler-with-cpp'
        code,raw=command([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-fsyntax-only','-x',language,'-I'+str(path.parent),path],log)
        file['nativeProbe']={'status':'syntax-pass' if code==0 else 'blocked-native','exitCode':code,'log':str(log),'diagnostics':[line for line in raw.splitlines() if 'error:' in line][:8],'execution':'not-run'}
    elif suffix in ['.nfproj','.csproj','.shproj','.projitems','.resx','.config','.props','.targets','.xml']:
        try:ET.parse(path);file['formatCheck']='xml-pass'
        except (ET.ParseError,ValueError) as error:file['formatCheck']='invalid-xml';file['formatDiagnostic']=str(error)
    elif suffix=='.json':
        # JSONC configuration is not strict JSON; retain the distinction.
        try:json.loads(path.read_text(encoding='utf-8-sig'));file['formatCheck']='json-pass'
        except (ValueError,UnicodeError):file['formatCheck']='non-strict-json-or-invalid; inventory-only'
    elif file['kind']!='csharp':file['formatCheck']='inventory-only; not executable source'

def local(tag):return tag.rsplit('}',1)[-1]
def nodes(path):return ET.parse(path).getroot()
def sources(project):
    result=set();imports=[];missing=[];conditions=[];seen=set()
    def visit(path):
        if path in seen:return
        seen.add(path);tree=nodes(path)
        for node in tree.iter():
            tag=local(node.tag);include=node.get('Include','')
            if tag=='Compile' and include:
                if node.get('Condition'):conditions.append(node.get('Condition'))
                for item in include.split(';'):
                    item=item.replace('\\','/').replace('$(MSBuildThisFileDirectory)',str(path.parent)+'/').replace('$(MSBuildProjectDirectory)',str(project.parent))
                    if '$(' in item or '%(' in item:missing.append(item);continue
                    candidate=(path.parent/item).resolve()
                    if not candidate.is_relative_to(root):missing.append(item);continue
                    matches=[Path(v) for v in glob.glob(str(candidate),recursive=True)] if '*' in item or '?' in item else [candidate]
                    for file in matches:
                        if file.is_file() and file.relative_to(root).as_posix() in by_path:result.add(file)
                        else:missing.append(item)
            if tag=='Import':
                value=node.get('Project','').replace('\\','/');imports.append(value)
                value=value.replace('$(MSBuildThisFileDirectory)',str(path.parent)+'/')
                if '$(' not in value and value.endswith('.projitems'):
                    child=(path.parent/value).resolve()
                    if child.is_relative_to(root) and child.is_file():visit(child)
                    else:missing.append(value)
        if project.suffix.lower()=='.csproj' and (tree.get('Sdk') or not result):
            for file in path.parent.rglob('*.cs'):
                if file.relative_to(root).as_posix() in by_path:result.add(file)
    visit(project)
    return sorted(result),imports,missing,conditions

models={};translation=[]
if set(target_map)-set(projects):p.error('Project platform overrides contain unknown project paths')
for i,name in enumerate(projects):
    platform=target_map.get(name,a.platform)
    path=root/name;directory=out/'projects'/('%03d'%i);directory.mkdir(parents=True,exist_ok=True)
    try:
        tree=nodes(path);inputs,imports,missing,conditions=sources(path)
        output_type=next((n.text for n in tree.iter() if local(n.tag)=='OutputType'),'Library') or 'Library'
        if output_type not in ['Exe','WinExe','Library']:output_type='Library'
        refs=[n.get('Include') for n in tree.iter() if local(n.tag) in ['Reference','PackageReference','ProjectReference']]
        model={'project':name,'directory':str(directory),'sources':[f.relative_to(root).as_posix() for f in inputs],'declaredDependencies':refs,'upstreamImportsNotExecuted':imports,'missingInputs':missing,'conditionalCompileItems':conditions,'originalOutputType':output_type,'generatedName':'Project_'+('%03d'%i),'projectReferences':[n.get('Include','').replace('\\','/') for n in tree.iter() if local(n.tag)=='ProjectReference']}
        if not inputs:model['inputStatus']='no-csharp-sources'
        elif missing:model['inputStatus']='blocked-input'
        elif conditions:model['inputStatus']='requires-conditional-configuration'
        else:model['inputStatus']='ready'
        for file in model['sources']:by_path[file]['projects'].append(name)
        sdk=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(sdk,'PropertyGroup')
        model['platform']=platform
        for k,v in {'TargetFramework':'net10.0','OutputType':output_type,'EnableDefaultCompileItems':'false','Deterministic':'false','GenerateAssemblyInfo':'false','GenerateTargetFrameworkAttribute':'false','ImplicitUsings':'disable','Nullable':'disable','NoWarn':'0436','AllowUnsafeBlocks':'true','RestoreSources':str(a.feed.resolve()),'RestorePackagesPath':str(out/'packages'),'NuGetAudit':'false','NilFrameworkPlatform':platform}.items():ET.SubElement(props,k).text=v
        model['preprocessorSymbols']={config:project_symbols(path,config) for config in ['Debug','Release']}
        for config,symbols in model['preprocessorSymbols'].items():
            ET.SubElement(props,'DefineConstants',Condition="'$(Configuration)' == '"+config+"'").text=';'.join(symbols)
        if path.suffix.lower()=='.nfproj':ET.SubElement(props,'DisableImplicitFrameworkDefines').text='true'
        items=ET.SubElement(sdk,'ItemGroup')
        for file in inputs:ET.SubElement(items,'Compile',Include=str(file))
        model['generatedResources']=[];model['unsupportedResourceDesigners']=[]
        if a.resource_sources:
            import importlib.util
            spec=importlib.util.spec_from_file_location('nilframework_resource_compiler',REPO/'tooling/compile-resources.py');resource_compiler=importlib.util.module_from_spec(spec);spec.loader.exec_module(resource_compiler)
            for designer in inputs:
                if not designer.name.lower().endswith('.designer.cs'):continue
                resx=designer.with_name(designer.name[:-len('.Designer.cs')]+'.resx')
                if not resx.is_file():continue
                try:_,resource_info=resource_compiler.generate(resx,designer,root)
                except (ValueError,OSError,ET.ParseError,UnicodeError) as error:
                    model['unsupportedResourceDesigners'].append({'designer':designer.relative_to(root).as_posix(),'diagnostic':str(error)});continue
                generated_name='Resource_'+hashlib.sha256(str(designer.relative_to(root)).encode()).hexdigest()[:16]
                ET.SubElement(items,'EmbeddedResource',Include=str(resx))
                ET.SubElement(items,'NilFrameworkResource',Include=str(resx),Designer=str(designer),GeneratedName=generated_name)
                model['generatedResources'].append({'designer':designer.relative_to(root).as_posix(),'resx':resx.relative_to(root).as_posix(),'namespace':resource_info['namespace'],'class':resource_info['class'],'assets':resource_info['resources'],'replacement':'SDK typed resource API; original generated designer excluded explicitly, Main unchanged'})
            if model['generatedResources']:
                for k,v in {'NilFrameworkRoot':str(REPO),'NilFrameworkPython':sys.executable,'NilFrameworkResourceRoot':str(root)}.items():ET.SubElement(props,k).text=v
                ET.SubElement(sdk,'Import',Project=str(REPO/'sdk/NilFramework.Resources.targets'))
        ET.SubElement(items,'PackageReference',Include='NilFramework.Framework.'+platform,Version=a.framework_version)
        model['sourceDependencies']=[]
        if a.dependency_sources and (not a.projects or name in a.projects):
            dependencies=resolve_dependencies(refs,REPO/'tests/compatibility',out/'dependency-cache',a.offline)
            for dependency in dependencies:
                depname=dependency['assembly'];depdir=directory/'dependencies'/depname;depdir.mkdir(parents=True,exist_ok=True)
                dep=ET.Element('Project',Sdk='Microsoft.NET.Sdk');depgroup=ET.SubElement(dep,'PropertyGroup')
                for k,v in {'TargetFramework':'net10.0','EnableDefaultCompileItems':'false','GenerateAssemblyInfo':'false','AssemblyName':depname,'RestoreSources':str(a.feed.resolve()),'RestorePackagesPath':str(out/'packages'),'NuGetAudit':'false','DefineConstants':'NANOFRAMEWORK_1_0'}.items():ET.SubElement(depgroup,k).text=v
                depitems=ET.SubElement(dep,'ItemGroup')
                from sample_dependencies import prepare_sources
                compiled,adjustments=prepare_sources(depname,dependency['sources'],depdir/'qualified-sources')
                dependency['sourceAdjustments']=adjustments
                for source in compiled:ET.SubElement(depitems,'Compile',Include=source)
                ET.SubElement(depgroup,'NilFrameworkPlatform').text=platform
                ET.SubElement(depitems,'PackageReference',Include='NilFramework.Framework.'+platform,Version=a.framework_version)
                for required in dependency.get('requires',[]):ET.SubElement(depitems,'ProjectReference',Include=str(directory/'dependencies'/required/(required+'.csproj')))
                depproject=depdir/(depname+'.csproj');ET.ElementTree(dep).write(depproject,encoding='utf-8',xml_declaration=True)
                ET.SubElement(items,'ProjectReference',Include=str(depproject))
                model['sourceDependencies'].append(dependency)
        ET.ElementTree(sdk).write(directory/(model['generatedName']+'.csproj'),encoding='utf-8',xml_declaration=True)
        model['generatedProject']=str(directory/(model['generatedName']+'.csproj'));models[name]=model
    except (ET.ParseError,OSError,ValueError) as error:models[name]={'project':name,'inputStatus':'invalid-project','diagnostic':str(error),'sources':[]}

# Wire local managed project dependencies, retaining distinct generated identities.
for name,model in models.items():
    if 'generatedProject' not in model:continue
    project=Path(model['generatedProject']);document=ET.parse(project);items=ET.SubElement(document.getroot(),'ItemGroup')
    for relative in model.get('projectReferences',[]):
        target=(root/name).parent/relative
        try:key=target.resolve().relative_to(root).as_posix()
        except ValueError:key=''
        dependency=models.get(key)
        if dependency and dependency.get('generatedProject') and dependency.get('platform',a.platform)==model.get('platform',a.platform):ET.SubElement(items,'ProjectReference',Include=dependency['generatedProject'])
        else:model['missingInputs'].append('ProjectReference: '+relative);model['inputStatus']='blocked-input'
    document.write(project,encoding='utf-8',xml_declaration=True)

orphans=[f for f in files if f['kind']=='csharp' and not f['projects']]
for index,file in enumerate(orphans):
    name='@fragment/'+file['path'];generated='Fragment_'+('%03d'%index);directory=out/'fragments'/generated;directory.mkdir(parents=True,exist_ok=True)
    sdk=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(sdk,'PropertyGroup')
    for key,value in {'TargetFramework':'net10.0','OutputType':'Library','EnableDefaultCompileItems':'false','GenerateAssemblyInfo':'false','Deterministic':'false','NoWarn':'0436','AllowUnsafeBlocks':'true','RestoreSources':str(a.feed.resolve()),'RestorePackagesPath':str(out/'packages'),'NuGetAudit':'false'}.items():ET.SubElement(props,key).text=value
    items=ET.SubElement(sdk,'ItemGroup');ET.SubElement(items,'Compile',Include=str(root/file['path']));ET.SubElement(items,'PackageReference',Include='NilFramework.Framework.'+a.platform,Version=a.framework_version)
    project=directory/(generated+'.csproj');ET.ElementTree(sdk).write(project,encoding='utf-8',xml_declaration=True)
    models[name]={'project':name,'inputStatus':'ready','directory':str(directory),'generatedName':generated,'generatedProject':str(project),'sources':[file['path']],'contextKind':'isolated-fragment; missing neighboring types do not imply a standalone language defect'}
    file['fragmentContext']=name

report={'format':1,'repository':'nanoframework/Samples','commit':a.commit,'scope':'all tracked files including Archive; translated contextual source probes, never upstream MSBuild execution','runtimeAbi':5,'maxMethods':a.max_methods,'frameworkVersion':a.framework_version,'platform':a.platform,'hardwareAccessed':False,'upstreamSourcesModified':False,'files':files,'projects':list(models.values()),'checks':[],'result':'running'}
report['projectPlatforms']=target_map
def save():
    counts=collections.Counter(row['status'] for row in report['checks']);report['summary']={'files':len(files),'csharpFiles':len(syntax),'projects':len(projects),'fragmentContexts':len(orphans),'checks':len(report['checks']),'statuses':dict(counts),'filesWithoutProjectContext':sum(f['kind']=='csharp' and not f['projects'] for f in files)}
    (out/'report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
save()
compiler=a.compiler.resolve()
project_limits={}
if a.project_limits:
 policy=json.loads(a.project_limits.read_text())
 if set(policy)!={'format','samplesCommit','projects'} or policy['format']!=1 or policy['samplesCommit']!=a.commit:p.error('Project limits schema/snapshot mismatch')
 project_limits=policy['projects']
 if not isinstance(project_limits,dict) or set(project_limits)-set(models):p.error('Unknown project in discovery limits')
 for name,entry in project_limits.items():
  if not isinstance(entry,dict) or (not {'maxMethods','reason'}<=set(entry) or bool(set(entry)-{'maxMethods','maxGenericTypes','reason'})) or type(entry['maxMethods'])!=int or not 1<=entry['maxMethods']<=65536 or type(entry.get('maxGenericTypes',128))!=int or not 1<=entry.get('maxGenericTypes',128)<=65536 or not isinstance(entry['reason'],str) or not entry['reason'].strip():p.error('Invalid explicit discovery limit: '+name)
 report['projectMethodLimits']=project_limits
 save()

reference_provider_projects={name for name,m in models.items() if any(d.get('referenceProvider') for d in m.get('sourceDependencies',[]))}
if reference_provider_projects and (not a.reference_pack or not a.reference_pack.is_dir() or not a.binding_tool or not a.binding_tool.is_file()):p.error('Separate System namespace modules require --reference-pack and --binding-tool')
native_adapters={}
if a.native_adapters:
 adapters=json.loads(a.native_adapters.read_text())
 if set(adapters)!={'format','samplesCommit','assemblies'} or adapters['format']!=1 or adapters['samplesCommit']!=a.commit or not isinstance(adapters['assemblies'],dict):p.error('Native adapter policy schema/snapshot mismatch')
 if not a.binding_tool or not a.binding_tool.is_file():p.error('Explicit native adapters require --binding-tool')
 native_adapters=adapters['assemblies']
 known={d['assembly'] for m in models.values() for d in m.get('sourceDependencies',[])}
 if set(native_adapters)-known:p.error('Native adapter does not match a selected source dependency')
 for key,value in native_adapters.items():
  if not isinstance(value,dict) or set(value)!={'nativeVersion','bindings'}:p.error('Invalid native adapter policy: '+key)
 report['nativeAdapters']=native_adapters;save()
elif a.binding_tool and not a.closed_attributes and not reference_provider_projects:p.error('--binding-tool requires an explicit adapter policy')
closed_attributes={}
if a.closed_attributes:
 policy=json.loads(a.closed_attributes.read_text())
 if set(policy)!={'format','samplesCommit','projects'} or policy['format']!=1 or policy['samplesCommit']!=a.commit:p.error('Closed attributes policy schema/snapshot mismatch')
 closed_attributes=policy['projects']
 if not isinstance(closed_attributes,dict) or set(closed_attributes)-set(models):p.error('Unknown closed attributes project')
 if not a.binding_tool or not a.binding_tool.is_file():p.error('Closed attributes require --binding-tool')
 for name,types in closed_attributes.items():
  if not isinstance(types,list) or not 1<=len(types)<=32 or any(not isinstance(t,str) or not t for t in types) or len(set(types))!=len(types):p.error('Invalid closed roots: '+name)
 report['closedAttributePolicy']=closed_attributes;save()

def probe(name,config):
    m=models[name];method_budget=project_limits.get(name,{}).get('maxMethods',a.max_methods);row={'project':name,'configuration':config,'platform':m.get('platform',a.platform),'status':m['inputStatus'],'execution':'not-run','sourcePatches':len(m.get('generatedResources',[])),'sourceVariant':('SDK typed resx generated API; original Main unchanged' if m.get('generatedResources') else 'upstream-unmodified')}
    row['maxMethods']=method_budget;generic_budget=project_limits.get(name,{}).get('maxGenericTypes',128);row['maxGenericTypes']=generic_budget
    if row['status']!='ready':
        if 'diagnostic' in m:row['diagnostic']=m['diagnostic']
        return row
    directory=Path(m['directory']);logdir=directory/config;logdir.mkdir(exist_ok=True)
    if name in reference_provider_projects:
        provider_refs=[]
        for dependency in m['sourceDependencies']:
            if not dependency.get('referenceProvider'):continue
            depname=dependency['assembly'];project=directory/'dependencies'/depname/(depname+'.csproj')
            code,output=command([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(directory/'managed')],logdir/(depname+'-provider.log'))
            if code:row.update(status='blocked-csharp',diagnostic=output[-4000:],log=str(logdir/(depname+'-provider.log')));return row
            provider_refs.append(directory/('managed/obj/'+depname+'/'+config.lower()+'/ref/'+depname+'.dll'))
        provider_name=next(d['assembly'] for d in m['sourceDependencies'] if d.get('referenceProvider'))
        assets=json.loads((directory/('managed/obj/'+provider_name+'/project.assets.json')).read_text())
        framework_key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));framework_ref=out/'packages'/assets['libraries'][framework_key]['path']/'ref/net10.0/NilFramework.Framework.dll'
        manifest=logdir/'reference-providers.json';manifest.write_text(json.dumps({'format':1,'assemblies':[{'path':str(path),'sha256':hashlib.sha256(path.read_bytes()).hexdigest()} for path in provider_refs]}))
        overlay=logdir/('reference-profile-'+uuid.uuid4().hex)
        code,output=command([a.dotnet,a.binding_tool,'with-providers',framework_ref,a.reference_pack,overlay,manifest],logdir/'reference-profile.log')
        if code:row.update(status='blocked-reference-provider',diagnostic=output[-4000:]);return row
        row['referenceProviders']=json.loads((overlay/'profile.json').read_text())['providers']
        document=ET.parse(m['generatedProject']);props=document.getroot().find('PropertyGroup');condition="'$(Configuration)' == '"+config+"'"
        field=next((item for item in props if item.tag=='NilFrameworkReferenceProfileDirectory' and item.get('Condition')==condition),None)
        if field is None:field=ET.SubElement(props,'NilFrameworkReferenceProfileDirectory',Condition=condition)
        field.text=str(overlay);document.write(m['generatedProject'],encoding='utf-8',xml_declaration=True)
    code,output=command([a.dotnet,'build',m['generatedProject'],'-c',config,'--nologo','-p:ArtifactsPath='+str(directory/'managed')],logdir/'csharp.log')
    row['status']='blocked-csharp' if code else 'csharp-pass';row['csharpExitCode']=code;row['log']=str(logdir/'csharp.log')
    if code:
        row['diagnostics']=list(dict.fromkeys(re.findall(r'error (CS\d+): ([^\r\n]+)',output)))[:15];return row
    assembly=directory/('managed/bin/'+m['generatedName']+'/'+config.lower()+'/'+m['generatedName']+'.dll')
    code,entry=command([a.dotnet,tool,'entry',assembly],logdir/'entry.json')
    if code:row['status']='entry-inspection-failed';return row
    entry=json.loads(entry)['entry'];row['entry']=entry
    if not entry:row['status']='csharp-pass-no-entry';return row
    assets=json.loads((directory/('managed/obj/'+m['generatedName']+'/project.assets.json')).read_text());package=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'))
    framework=out/'packages'/assets['libraries'][package]['path']/'lib/net10.0/NilFramework.Framework.dll'
    # Use the copy next to the application: SDK artifact paths can normalize names.
    dependencies=[assembly.parent/(d['assembly']+'.dll') for d in m.get('sourceDependencies',[])]
    row['nativeAdapters']=[]
    for i,dependency in enumerate(m.get('sourceDependencies',[])):
        policy=native_adapters.get(dependency['assembly'])
        if not policy:continue
        original=dependencies[i];input_hash=hashlib.sha256(original.read_bytes()).hexdigest();policy_hash=hashlib.sha256(json.dumps(policy,sort_keys=True).encode()).hexdigest();tool_hash=hashlib.sha256(a.binding_tool.read_bytes()).hexdigest()
        input_pdb=original.with_suffix('.pdb');input_pdb_hash=hashlib.sha256(input_pdb.read_bytes()).hexdigest() if input_pdb.exists() else None;identity_hash=hashlib.sha256((input_hash+str(input_pdb_hash)).encode()).hexdigest()
        binding_dir=logdir/'native-adapters'/dependency['assembly']/('-'.join(h[:16] for h in [identity_hash,policy_hash,tool_hash]));binding_dir.mkdir(parents=True,exist_ok=True)
        manifest=binding_dir/'manifest.json';manifest.write_text(json.dumps({'format':1,'inputSha256':input_hash,**policy}))
        bound=binding_dir/original.name;record_path=Path(str(bound)+'.bindings.json');cached=False
        if bound.exists() and record_path.exists():
            existing=json.loads(record_path.read_text())
            cached=existing.get('inputPdbSha256')==input_pdb_hash and (not input_pdb_hash or bound.with_suffix('.pdb').exists() and existing.get('outputPdbSha256')==hashlib.sha256(bound.with_suffix('.pdb').read_bytes()).hexdigest()) and existing.get('inputSha256')==input_hash and existing.get('nativeVersion')==policy['nativeVersion'] and existing.get('bindings')==policy['bindings'] and existing.get('outputSha256')==hashlib.sha256(bound.read_bytes()).hexdigest()
        if not cached:
            code,output=command([a.dotnet,a.binding_tool,'bind-internalcalls',original,manifest,bound],binding_dir/'bind.log')
            if code:row.update(status='blocked-native-adapter',log=str(binding_dir/'bind.log'),diagnostic=output[-4000:]);return row
        dependencies[i]=bound;row['nativeAdapters'].append(dict(json.loads(record_path.read_text()),cached=cached))
    if name in closed_attributes:
        original=assembly;input_hash=hashlib.sha256(original.read_bytes()).hexdigest()
        projection=logdir/('closed-attributes-'+uuid.uuid4().hex);projection.mkdir(exist_ok=True)
        manifest=projection/'policy.json';manifest.write_text(json.dumps({'format':1,'inputSha256':input_hash,'types':closed_attributes[name]}))
        generated=projection/'Generated.cs'
        code,output=command([a.dotnet,a.binding_tool,'generate-closed-attributes',original,manifest,generated],projection/'generate.log')
        if code:row.update(status='blocked-closed-attributes',diagnostic=output[-4000:]);return row
        helper_project=projection/'ClosedMetadata.csproj'
        sdk=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(sdk,'PropertyGroup')
        for key,value in {'TargetFramework':'net10.0','EnableDefaultCompileItems':'false','RestoreSources':str(a.feed.resolve()),'RestorePackagesPath':str(out/'packages'),'NuGetAudit':'false','NilFrameworkPlatform':m.get('platform',a.platform)}.items():ET.SubElement(props,key).text=value
        items=ET.SubElement(sdk,'ItemGroup');ET.SubElement(items,'Compile',Include=str(generated))
        reference=ET.SubElement(items,'Reference',Include=m['generatedName']);ET.SubElement(reference,'HintPath').text=str(original)
        ET.SubElement(items,'PackageReference',Include='NilFramework.Framework.'+m.get('platform',a.platform),Version=a.framework_version)
        ET.ElementTree(sdk).write(helper_project,encoding='utf-8',xml_declaration=True)
        code,output=command([a.dotnet,'build',helper_project,'-c',config,'--nologo','-p:ArtifactsPath='+str(projection/'managed')],projection/'build.log')
        if code:row.update(status='blocked-closed-attributes',diagnostic=output[-4000:]);return row
        helper=projection/('managed/bin/ClosedMetadata/'+config.lower()+'/ClosedMetadata.dll')
        # Each probe writes a fresh image; never overwrites a previous lowered DLL.
        assembly=projection/('lowered-'+uuid.uuid4().hex)/original.name
        code,output=command([a.dotnet,a.binding_tool,'lower-closed-attributes',original,helper,assembly],projection/'lower.log')
        if code:row.update(status='blocked-closed-attributes',diagnostic=output[-4000:]);return row
        dependencies.append(helper)
        row['closedAttributeProjection']=json.loads(Path(str(assembly)+'.reflection.json').read_text())
        row['closedAttributeProjection']['roots']=closed_attributes[name]
    ir=logdir/'Probe.ll';code,output=command([a.dotnet,compiler,assembly,entry,ir,'--objects=arm32','--max-methods='+str(method_budget),'--max-generic-types='+str(generic_budget),'--reference='+str(framework),*['--reference='+str(d) for d in dependencies],*(['--optimize'] if config=='Release' else [])],logdir/'aot.log')
    row.update(status='blocked-aot' if code else 'aot-pass',aotExitCode=code,log=str(logdir/'aot.log'))
    if code:row['diagnostics']=[line for line in output.splitlines() if 'HA0001' in line];return row
    row['reachableMethods']=json.loads(ir.with_suffix('.nilframework.json').read_text())['compilation']['reachableMethods']
    code,output=command([a.llvm_bin/'clang.exe','--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp','-Wno-override-module','-O2','-c',ir,'-o',logdir/'Probe.o'],logdir/'llvm.log')
    row.update(status='blocked-llvm' if code else 'arm-object-pass',llvmExitCode=code,log=str(logdir/'llvm.log'))
    return row

selected=a.projects or list(models)
if any(name not in models for name in selected):p.error('Unknown selected project')
# Each project is serial across configurations: MSBuild obj/assets are shared.
def group(name):return [probe(name,c) for c in a.configurations]
with concurrent.futures.ThreadPoolExecutor(max_workers=a.jobs) as pool:
    pending={pool.submit(group,name):name for name in selected}
    for future in concurrent.futures.as_completed(pending):
        name=pending[future]
        try:rows=future.result()
        except Exception as error:rows=[{'project':name,'configuration':'probe','status':'probe-error','diagnostic':str(error),'execution':'not-run'}]
        report['checks'].extend(rows);save();print('PROBE',name,','.join(r['status'] for r in rows),flush=True)
report['result']='complete';save();print(json.dumps(report['summary']),flush=True)
