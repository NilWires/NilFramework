"""Pin constants in binary/reference assemblies and C# GPIO CPU models; no hardware."""
import argparse,importlib.util,json
from pathlib import Path
from interop_models import REPO,run,model

p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--arm-toolchain',type=Path)
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output directories')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain is required for ARM models')
out.mkdir(parents=True,exist_ok=True)
spec=importlib.util.spec_from_file_location('pin_generator',REPO/'tooling/generate-pins.py');generator=importlib.util.module_from_spec(spec);spec.loader.exec_module(generator);generator.generate()
variants=[('STM32','esp32c3','PA5',5,'GPIO25'),('RP2354','esp32c3','GPIO25',25,'PA5'),('ESP32','esp32c3','GPIO8',8,'GPIO22'),('ESP32','esp32c6','GPIO8',8,'PA5'),('NRF54L15','esp32c3','P2_09',73,'PA5')]
checks=[];compiler=REPO/'tools/compiler/NilFramework.Compiler.dll' if (REPO/'tools/compiler/NilFramework.Compiler.dll').is_file() else REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
for platform,esp,name,value,foreign in variants:
    folder=out/(platform+'-'+esp if platform=='ESP32' else platform);folder.mkdir(exist_ok=True)
    props=['-p:NilFrameworkPlatform='+platform,'-p:NilFrameworkEspTarget='+esp]
    probe=folder/'Probe.cs';project=folder/'Probe.csproj'
    project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><Compile Include="Probe.cs"/><ProjectReference Include="'+(REPO/'framework/NilFramework.Framework/NilFramework.Framework.csproj').as_posix()+'" Aliases="NF"/></ItemGroup></Project>')
    fields=generator.fields(platform,esp=='esp32c6');expected=','.join('{"'+n+'",'+str(v)+'}' for n,v in fields)
    source='''extern alias NF;
using Pins=NF::NilFramework.Hardware.Pins;
using System.Reflection;
class Probe {
 static void Main() {
  var type=typeof(Pins);var fields=type.GetFields(BindingFlags.Public|BindingFlags.Static|BindingFlags.DeclaredOnly);
  var expected=new Dictionary<string,int>{EXPECTED};
  if(fields.Length!=expected.Count || type.TypeInitializer!=null)throw new Exception("Unexpected pin surface or static initializer");
  foreach(var field in fields)if(!field.IsLiteral || field.FieldType!=typeof(int) || (int)field.GetRawConstantValue()! != expected[field.Name])throw new Exception("Incorrect pin constant");
  foreach(var alias in new[]{"BoardPins","AppPins"})if(type.Assembly.GetType("NilFramework.Hardware."+alias)!=null)throw new Exception("Unexpected alias class");
  if(!typeof(Probe).GetMethod("Named")!.GetMethodBody()!.GetILAsByteArray()!.SequenceEqual(typeof(Probe).GetMethod("Literal")!.GetMethodBody()!.GetILAsByteArray()!))throw new Exception("Constant use changed IL");
 }
 public static int Named()=>Pins.NAME;
 public static int Literal()=>VALUE;
}
'''.replace('EXPECTED',expected).replace('NAME',name).replace('VALUE',str(value))
    probe.write_text(source);artifacts=folder/'probe-artifacts'
    command=[a.dotnet,'build',project,'-c','Release','--nologo','-p:ArtifactsPath='+str(artifacts),*props]
    run(command,folder/'probe-build.log');run([a.dotnet,artifacts/'bin/Probe/release/Probe.dll'],folder/'probe-run.log')
    for case,expression in [('foreign','Pins.'+foreign),('board','NF::NilFramework.Hardware.BoardPins.Led'),('application','NF::NilFramework.Hardware.AppPins.SensorReady')]:
        probe.write_text('extern alias NF;using Pins=NF::NilFramework.Hardware.Pins;class Probe{static int Main()=>'+expression+';}')
        try:run(command,folder/(case+'-negative.log'))
        except RuntimeError as error:
            if 'CS0117' not in str(error) and 'CS0234' not in str(error):raise
        else:raise AssertionError('Unexpected alias/foreign pin compiled: '+case)
    probe.write_text(source)
    for configuration in ['Debug','Release']:
        managed=folder/'managed'
        run([a.dotnet,'build',REPO/'samples/PinNames','-c',configuration,'--nologo','-p:ArtifactsPath='+str(managed),*props],folder/(configuration+'-build.log'))
        assembly=managed/('bin/PinNames/'+configuration.lower()+'/PinNames.dll')
        for arch in a.architectures:
            target=folder/(configuration+'-'+arch);target.mkdir(exist_ok=True);ir=target/'Pins.ll'
            run([a.dotnet,compiler,assembly,'NilFramework.Samples.PinNames.Program.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),*(['--optimize'] if configuration=='Release' else [])],target/'aot.log')
            a.native_flags=['-DEXPECTED_PIN='+str(value)]
            result=model(a,target,ir,[REPO/'tests/pins/model.c'],entry='run_pins',arch=arch,opt='0' if configuration=='Debug' else '2')
            checks.append(dict(platform=platform,espTarget=esp if platform=='ESP32' else None,configuration=configuration,**result))
            print('PASS',platform,esp if platform=='ESP32' else '',configuration,arch,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'binaryReferenceAssembliesChecked':5,'negativeCompilationsRejected':15,'namedAndLiteralIlEqual':True,'modelScope':'C# GPIO API, permission-denial test double, stress GC; no vendor SDK or electrical validation','checks':checks},indent=2)+'\n')
