"""Original ManagedResources Main with generated typed assets, SDK build and CPU models."""
import argparse,hashlib,json,os,sys,xml.etree.ElementTree as ET
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain','feed','snapshot']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--framework-version',default='0.1.0-preview.30.samples57');p.add_argument('--sdk-root',type=Path,default=REPO);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO) or out.is_relative_to(a.snapshot.resolve()):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);os.environ['RestorePackagesPath']=str(out/'packages')
source=a.snapshot/'samples/ManagedResources';resources=source/'Resources';assets={'nano_Framework_logo_32_border_trans':resources/'nano-Framework-logo-32-border-trans.png','legacyPng':resources/'nano-Framework-logo-32-border-trans.png','favicon':resources/'favicon.ico','beep':resources/'beep.wav'}
def fnv(data):
 n=2166136261
 for b in data:n=((n^b)*16777619)&0xffffffff
 return n
checks_source=''.join('if(Hash(ManagedResources.Resources.GetBytes(ManagedResources.Resources.BinaryResources.'+name+'))!='+str(fnv(path.read_bytes()))+'u)return '+str(index+10)+';' for index,(name,path) in enumerate(assets.items()))
checks_source+='if(ManagedResources.Resources.GetString(ManagedResources.Resources.StringResources.textFile)!='+json.dumps((resources/'sample.txt').read_text(encoding='utf-8-sig'),ensure_ascii=True)+')return 7;'
wrapper=out/'Wrapper.cs';wrapper.write_text('''using System;using NilFramework.Diagnostics;
public static class ResourceProbe {
 private static uint Hash(byte[] data){uint n=2166136261;for(int i=0;i<data.Length;i++)n=unchecked((n^data[i])*16777619);return n;}
 public static int Run(){DebugLog.Clear();bool boundary=false;try{ManagedResources.Program.Main();}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")throw;boundary=true;}if(!boundary)return 1;
 if(ManagedResources.Resources.GetString(ManagedResources.Resources.StringResources.String1)!="This is string 1" || ManagedResources.Resources.GetString(ManagedResources.Resources.StringResources.String2)!="This is string 2")return 2;
 '''+checks_source+'''
 var first=ManagedResources.Resources.GetBytes(ManagedResources.Resources.BinaryResources.favicon);var second=ManagedResources.Resources.GetBytes(ManagedResources.Resources.BinaryResources.favicon);if(ReferenceEquals(first,second))return 3;first[0]=99;if(second[0]==99)return 4;
 try{ManagedResources.Resources.GetBytes((ManagedResources.Resources.BinaryResources)0);return 5;}catch(ArgumentOutOfRangeException){}
#if DEBUG
 var chars=new char[512];int n=DebugLog.Read(chars,0,512);var text=new string(chars,0,n);if(!text.Contains("WAV audio has 844 bytes") || !text.Contains("PNG image has 1071 bytes"))return 6;
#endif
 GC.Collect();return 255;
 }
}
''',encoding='utf-8')
project=out/'ResourceProbe.csproj';sdk=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(sdk,'PropertyGroup')
for k,v in {'TargetFramework':'net10.0','EnableDefaultCompileItems':'false','EnableDefaultEmbeddedResourceItems':'false','NilFrameworkPlatform':'ESP32','RestoreSources':str(a.feed.resolve()),'NuGetAudit':'false','NilFrameworkRoot':str(a.sdk_root.resolve()),'NilFrameworkPython':sys.executable,'NilFrameworkResourceRoot':str(a.snapshot.resolve())}.items():ET.SubElement(props,k).text=v
items=ET.SubElement(sdk,'ItemGroup')
for path in [source/'Program.cs',source/'Resources.Designer.cs',wrapper]:ET.SubElement(items,'Compile',Include=str(path))
ET.SubElement(items,'EmbeddedResource',Include=str(source/'Resources.resx'))
ET.SubElement(items,'NilFrameworkResource',Include=str(source/'Resources.resx'),Designer=str(source/'Resources.Designer.cs'),GeneratedName='ManagedResources')
ET.SubElement(items,'PackageReference',Include='NilFramework.Framework.ESP32',Version=a.framework_version)
ET.SubElement(sdk,'Import',Project=str(a.sdk_root.resolve()/'sdk/NilFramework.Native.targets'));ET.ElementTree(sdk).write(project,encoding='utf-8',xml_declaration=True)
a.sanitize=True;a.gc_sections=True;a.native_flags=[];checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 assembly=out/('managed/bin/ResourceProbe/'+config.lower()+'/ResourceProbe.dll');assets_file=out/'managed/obj/ResourceProbe/project.assets.json';deps=json.loads(assets_file.read_text());key=next(k for k in deps['libraries'] if k.startswith('NilFramework.Framework.'));reference=out/'packages'/deps['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll'
 manifests=list((out/'managed/obj/ResourceProbe'/config.lower()/'NilFrameworkResources').glob('*.json'));assert len(manifests)==1
 catalog=json.loads(manifests[0].read_text());assert len(catalog['resources'])==7 and catalog['runtimeReflection']==False
 for arch in ['host','arm']:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Resources.ll'
  run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'ResourceProbe.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow','--reference='+str(reference),*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
  result=model(a,folder,ir,[REPO/'tests/resources-sdk/model.c'],entry='run_resources',arch=arch,opt='0' if config=='Debug' else '2',repeat=3);result.update(configuration=config,originalMainSourcePatches=0,generatedDesignerReplacements=1,forcedGc=True,persistentEntries=3);checks.append(result);print('PASS resource SDK',config,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass-bounded-original-main-with-generated-resource-api','runtimeAbi':5,'hardwareAccessed':False,'runtimeLoader':False,'backend':'SDK typed resx generator plus actual binary framework on CPU models; original Main unchanged, legacy generated designer replaced explicitly','sourceSha256':hashlib.sha256((source/'Program.cs').read_bytes()).hexdigest(),'checks':checks},indent=2)+'\n')
