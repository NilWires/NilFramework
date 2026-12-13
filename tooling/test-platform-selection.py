"""Verify selected source files, public API identity and native bindings. No hardware."""
import argparse, json, subprocess
from pathlib import Path

p = argparse.ArgumentParser(description=__doc__)
p.add_argument('--output', type=Path, required=True)
p.add_argument('--dotnet', required=True)
p.add_argument('--clang', type=Path)
a = p.parse_args()
repo = Path(__file__).resolve().parents[1]
out = a.output.resolve()
assert not out.is_relative_to(repo)
out.mkdir(parents=True, exist_ok=True)
source = '''using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
class Probe {
 static void Main(string[] args) {
  if(nanoFramework.Runtime.Native.SystemInfo.Platform!=args[1])throw new Exception("Incorrect compiled platform identity");
  var asm = typeof(System.Device.Gpio.GpioController).Assembly;
  if(typeof(System.Device.Spi.SpiDevice).GetMethod("Open",BindingFlags.NonPublic|BindingFlags.Static).GetCustomAttribute<DllImportAttribute>()?.EntryPoint!="hex_spi_open") throw new Exception("SPI native binding missing");
  if(typeof(System.Device.I2c.I2cDevice).GetMethod("NativeTransfer",BindingFlags.NonPublic|BindingFlags.Static).GetCustomAttribute<DllImportAttribute>()?.EntryPoint!="hex_i2c_transfer") throw new Exception("I2C native binding missing");
  if((asm.GetType("nanoFramework.Hardware.Esp32.Configuration")!=null)!=(args[1]=="ESP32"))throw new Exception("Incorrect ESP32-only API selection");
  var pins=asm.GetType("NilFramework.Hardware.Pins")??throw new Exception("Missing Pins");
  if(pins.TypeInitializer!=null || pins.GetFields().Any(f=>!f.IsLiteral || f.FieldType!=typeof(int)))throw new Exception("Pins must be integer constants without initialization");
  if(asm.GetType("NilFramework.Hardware.BoardPins")!=null || asm.GetType("NilFramework.Hardware.AppPins")!=null)throw new Exception("Unexpected pin alias API");
  var lines=new System.Collections.Generic.List<string>();
  foreach(var t in asm.GetExportedTypes().Where(t=>!t.FullName.StartsWith("nanoFramework.Hardware.") && t.FullName!="NilFramework.Hardware.Pins").OrderBy(t=>t.FullName)) {
   lines.Add(t.FullName);
   foreach(var m in t.GetMembers(BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static|BindingFlags.DeclaredOnly).OrderBy(m=>m.ToString())) lines.Add(m.ToString());
  }
  var hostFile=Assembly.Load("System.Private.CoreLib").GetType("System.IO.File")!;
  hostFile.GetMethod("WriteAllLines",new[]{typeof(string),typeof(string[])})!.Invoke(null,new object[]{args[0],lines.ToArray()});

 }
}
'''
fingerprint = None
results = []
for platform in ('RP2354','ESP32','STM32','NRF54L15'):
 for backend in ('Native','Model'):
  folder = out / (platform+'-'+backend)
  folder.mkdir(exist_ok=True)
  (folder/'Probe.cs').write_text(source, encoding='utf-8')
  (folder/'Probe.csproj').write_text(f'''<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><NilFrameworkPlatform>{platform}</NilFrameworkPlatform><NilFrameworkBackend>{backend}</NilFrameworkBackend><NoWarn>0436</NoWarn></PropertyGroup><Import Project="{(repo/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props').as_posix()}"/><Target Name="RecordSources" BeforeTargets="CoreCompile"><WriteLinesToFile File="selected.txt" Lines="@(Compile)" Overwrite="true"/></Target></Project>''', encoding='utf-8')
  r = subprocess.run([a.dotnet,'build','-c','Release','--nologo'],cwd=folder,capture_output=True,text=True)
  (folder/'build.log').write_text(r.stdout+r.stderr,encoding='utf-8')
  assert r.returncode==0, r.stdout[-3000:]
  selected=(folder/'selected.txt').read_text(encoding='utf-8-sig')
  assert 'platforms/NativeBindings.cs' in selected.replace('\\','/')
  assert ('platforms/'+platform+'/PlatformGuard.cs') in selected.replace('\\','/')
  assert ('platforms/'+platform+'/Pins.cs') in selected.replace('\\','/')
  assert ('platforms/ESP32/Configuration.cs' in selected.replace('\\','/'))==(platform=='ESP32')
  assert ('platforms/ESP32/Gpio.cs' in selected.replace('\\','/'))==(platform=='ESP32')
  inventory=folder/'api.txt'
  r=subprocess.run([a.dotnet,folder/'bin/Release/net10.0/Probe.dll',inventory,platform],capture_output=True,text=True)
  assert r.returncode==0,r.stderr
  actual=inventory.read_text(encoding='utf-8-sig');assert 'System.Device.Spi.SpiDevice' in actual,'Empty API inventory'
  if fingerprint is None: fingerprint=actual
  assert fingerprint==actual, 'Common public API changed across platforms'
  results.append({'platform':platform,'backend':backend,'passed':True})
  print('PASS',platform,backend)
folder=out/'RP2354-Native'
for prop in ('NilFrameworkPlatform=Unknown','NilFrameworkBackend=Unknown','DefineConstants=NILFRAMEWORK_STM32'):
 r=subprocess.run([a.dotnet,'build','--nologo','-p:'+prop],cwd=folder,capture_output=True,text=True)
 assert r.returncode!=0, 'Invalid selection accepted: '+prop
from board_profiles import generate
generate('generic-rp2354a',out/'board')
project=folder/'Probe.csproj'
original=project.read_text(encoding='utf-8')
project.write_text(original.replace('<Import Project=', '<Import Project="'+(out/'board/Board.props').as_posix()+'"/><Import Project=',1),encoding='utf-8')
r=subprocess.run([a.dotnet,'build','--nologo','-p:NilFrameworkPlatform=ESP32'],cwd=folder,capture_output=True,text=True)
project.write_text(original,encoding='utf-8')
assert r.returncode!=0 and 'conflicts with NilFrameworkPlatform' in r.stdout,'Board/platform conflict accepted'
cguards=0
if a.clang:
 probe=out/'platform.c'
 for header in ('framework/native/nilframework_platform.h','platforms/rp2354/devices/include/nilframework_rp2354_devices.h'):
  probe.write_text('#include "'+(repo/header).as_posix()+'"\n',encoding='utf-8')
  for symbols in ([],['RP2354'],['ESP32'],['STM32'],['RP2354','ESP32']):
   r=subprocess.run([str(a.clang),'-fsyntax-only','-I'+str(repo/'framework/native'),*['-DNILFRAMEWORK_'+s+'=1' for s in symbols],str(probe)],capture_output=True,text=True)
   expected=(len(symbols)==1) if header.startswith('framework') else (symbols in ([],['RP2354']))
   assert (r.returncode==0)==expected,(header,symbols,r.stderr)
   cguards+=1
(out/'report.json').write_text(json.dumps({'selections':results,'invalidSelectionsRejected':3,'boardPlatformConflictRejected':True,'cPlatformGuards':cguards,'commonPublicApiEqual':True,'platformSpecificApisChecked':True,'hardwareValidated':False},indent=2),encoding='utf-8')
print('PASS source selection, API identity, native API and invalid selections; no hardware')
