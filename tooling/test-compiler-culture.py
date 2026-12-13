"""Compiler output must not depend on the host culture; IR is compared and executed on a host model."""
import argparse,json,sys
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True)
p.add_argument('--cultures',nargs='+',default=['sv-SE','nb-NO','fi-FI','de-DE','ar-SA'])
p.add_argument('--entry',default='CultureNumerics')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use outputs outside checkout')
out.mkdir(parents=True,exist_ok=True);a.sanitize=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536']
run([a.dotnet,'build',REPO/'tests/framework-backlog/Backlog.csproj','-c','Release','--nologo','-p:ArtifactsPath='+str(out/'managed')],out/'managed.log')
assembly=out/'managed/bin/Backlog/release/Backlog.dll'
probe=out/'probe';probe.mkdir(exist_ok=True)
(probe/'Probe.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><ProjectReference Include="'+str(REPO/'compiler/NilFramework.Compiler/NilFramework.Compiler.csproj')+'" /></ItemGroup></Project>',encoding='utf-8')
# The probe only selects the thread culture; compilation is the production AotCompiler.
(probe/'Program.cs').write_text('''using System.Globalization;
using NilFramework.Compiler;
foreach(string name in args.Skip(3)){
    var culture=name=="invariant"?CultureInfo.InvariantCulture:CultureInfo.GetCultureInfo(name);
    CultureInfo.CurrentCulture=culture;CultureInfo.CurrentUICulture=culture;
    using var compiler=new AotCompiler(args[0],true,64);
    File.WriteAllText(Path.Combine(args[2],name+".ll"),compiler.Compile(args[1]));
    Console.WriteLine(name+" negative sign U+"+((int)culture.NumberFormat.NegativeSign[0]).ToString("X4",CultureInfo.InvariantCulture));
}
''',encoding='utf-8')
run([a.dotnet,'build',probe/'Probe.csproj','-c','Release','--nologo','-p:ArtifactsPath='+str(out/'probe-build')],out/'probe-build.log')
modules=out/'ir';modules.mkdir(exist_ok=True)
signs=run([a.dotnet,out/'probe-build/bin/Probe/release/Probe.dll',assembly,'FrameworkBacklog.Cases.'+a.entry,modules,'invariant',*a.cultures],out/'probe.log')
reference=(modules/'invariant.ll').read_bytes();checks=[]
assert any('U+2212' in line for line in signs.splitlines()),'No selected culture uses U+2212; the test would not exercise the defect'
for culture in a.cultures:
    data=(modules/(culture+'.ll')).read_bytes()
    assert '\u2212'.encode() not in data and data.isascii(),(culture,'culture-specific characters in LLVM IR')
    assert data==reference,(culture,'LLVM IR differs from the invariant-culture module')
    folder=out/('model-'+culture);folder.mkdir(exist_ok=True);ir=folder/'Backlog.ll';ir.write_bytes(data)
    wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_backlog(void){return hex_app_run_once()==255 && hex_app_status==0?0:1;}\n')
    result=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_backlog',arch='host',opt='0')
    result.update(culture=culture,identicalToInvariant=True);checks.append(result);print('PASS culture',culture,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'entry':a.entry,'checks':checks},indent=2)+'\n')
