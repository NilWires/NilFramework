"""Actual pinned portable DER/key decoder, original certificate sample, CPU models only."""
import argparse,json,re,os,hashlib,importlib.util
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','arm-toolchain','bearssl','sample']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm']);p.add_argument('--riscv-gcc',type=Path);p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples82');p.add_argument('--entries',nargs='+',default=['Parse','Copies','Errors','Unavailable','Original']);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('RISC-V requires --riscv-gcc')
out.mkdir(parents=True,exist_ok=True)
commit=run(['git','-C',a.bearssl,'rev-parse','HEAD'],out/'decoder-commit.log').strip()
if commit!='7bea48e5e850ab4cafbe68d3765cdaba13a86d6f':p.error('BearSSL checkout must match the explicitly pinned decoder commit')
decoder_lock=json.loads((REPO/'tests/compatibility/bearssl-decoders.lock.json').read_text())
for item in decoder_lock['files']:
 file=a.bearssl/item['path'];content=file.read_bytes()
 if len(content)!=item['bytes'] or hashlib.sha256(content).hexdigest()!=item['sha256']:raise ValueError('Modified decoder input: '+item['path'])
original=a.sample/'Program.cs';text=original.read_text(encoding='utf-8-sig');values={}
for name,key in [('x509RsaPem2048bytesCertificate','Rsa'),('clientRsaSha256Crt','Client'),('clientRsaKey','Key')]:
 match=re.search(r'^\s*static string '+name+r'\s*=\s*@"(.*?)";',text,re.S|re.M)
 if not match:raise ValueError('Missing original fixture '+name)
 values[key]=match[1].replace('""','"')
root=a.sample/'resources/digicertglobalrootca.cer'
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
for name in ['Rsa','Client']:(oracle/(name+'.pem')).write_text(values[name],encoding='utf-8')
(oracle/'Root.cer').write_bytes(root.read_bytes())
(oracle/'Program.cs').write_text('using System;using System.IO;using System.Security.Cryptography.X509Certificates;class Oracle {static void Main(){foreach(string name in new[]{"Rsa","Client","Root"}){using var c=X509CertificateLoader.LoadCertificateFromFile(Path.Combine(AppContext.BaseDirectory,name=="Root"?"Root.cer":name+".pem"));Console.WriteLine(name+":"+c.NotBefore.ToUniversalTime().Ticks+":"+c.NotAfter.ToUniversalTime().Ticks);}}}')
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><None Include="*.pem;*.cer" CopyToOutputDirectory="Always"/></ItemGroup></Project>')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo','-p:ArtifactsPath='+str(out/'oracle-managed')],out/'oracle-build.log');dates=run([a.dotnet,out/'oracle-managed/bin/Oracle/release/Oracle.dll'],out/'oracle-result.log');fields=[]
for line in dates.splitlines():
 name,before,after=line.split(':');fields+=['public const long '+name+'Before='+before+'L,'+name+'After='+after+'L;']
data=out/'Data.cs';data.write_text('namespace CertificateTests;public static class Data {'+''.join('public const string '+name+'='+json.dumps(value)+';' for name,value in values.items())+''.join(fields)+'public static byte[] Root()=>new byte[]{'+','.join(str(x) for x in root.read_bytes())+'};}')
spec=importlib.util.spec_from_file_location('resources',REPO/'tooling/compile-resources.py');resources=importlib.util.module_from_spec(spec);spec.loader.exec_module(resources);code,resource_info=resources.generate(a.sample/'Resources.resx',a.sample/'Resources.Designer.cs',a.sample);resource_source=out/'Resources.cs';resource_source.write_text(code)
properties='<TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn><DefineConstants>ORIGINAL_CERTIFICATE_SAMPLE</DefineConstants>';items=''.join('<Compile Include="'+str(x)+'"/>' for x in [REPO/'tests/x509/Cases.cs',data,original,resource_source]);imports='<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
if a.feed:os.environ['RestorePackagesPath']=str(out/'packages');properties+='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>';items+='<PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/>';imports=''
project=out/'Certificates.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'</PropertyGroup><ItemGroup>'+items+'</ItemGroup>'+imports+'</Project>');a.sanitize=True;a.gc_sections=True;checks=[]
for configuration in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(configuration+'-build.log'));assembly=out/('managed/bin/Certificates/'+configuration.lower()+'/Certificates.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Certificates/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in a.entries:
  for arch in a.architectures:
   folder=out/(configuration+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Certificates.ll';run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'CertificateTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=['-I'+str(REPO/'framework/native'),'-DEVENT_STRESS_GC='+('0' if entry=='Original' else '1'),*(['-DX509_MODEL_UNAVAILABLE=1'] if entry=='Unavailable' else [])];vendor=[a.bearssl/'src/x509/x509_decoder.c',a.bearssl/'src/x509/skey_decoder.c'];native=[REPO/'framework/native/native_events.c',REPO/'framework/native/x509.c',REPO/'framework/native/x509_bearssl.c',REPO/'tests/x509/model.c',*vendor];a.native_source_flags={str(x):['-I'+str(a.bearssl/'inc'),'-I'+str(a.bearssl/'src'),'-isystem',str((a.riscv_gcc.parent.parent/'riscv32-esp-elf/include') if arch=='riscv' else (a.arm_toolchain/'arm-none-eabi/include')),*(['-D__STDC__=1'] if arch=='host' else [])] for x in [REPO/'framework/native/x509_bearssl.c',*vendor]};a.native_source_flags[str(REPO/'framework/native/x509.c')]=['-Dhex_x509_validate=x509_model_core_validate'];result=model(a,folder,ir,native,entry='run_x509',arch=arch,opt='0' if configuration=='Debug' else '2');result.update(entry=entry,configuration=configuration,forcedGc=entry!='Original',persistentEntries=3);checks.append(result);print('PASS X509',configuration,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'decoder':{'repository':'https://www.bearssl.org/git/BearSSL','commit':commit,'opaqueContextsAccessed':False,'signatureOrTrustValidation':False},'sample':{'path':str(original),'sha256':hashlib.sha256(original.read_bytes()).hexdigest(),'patched':False,'scope':'all three certificate constructors and private-key decoding before the exact infinite-sleep boundary; upstream array GetHashCode raw-data comparisons are not content checks'},'resource':resource_info,'checks':checks},indent=2)+'\n')
