"""Real portable TLS client/server handshake and AEAD on CPU models, no network."""
import argparse,datetime,hashlib,json
from pathlib import Path
from interop_models import REPO,run,model
from bearssl_tls import archive,DEFINES
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin','arm-toolchain','bearssl']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm']);p.add_argument('--archives',type=Path,required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external output')
out.mkdir(parents=True,exist_ok=True);generator=out/'generator';generator.mkdir(exist_ok=True)
(generator/'Generator.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/tls/FixtureGenerator.cs')+'"/></ItemGroup></Project>')
run([a.dotnet,'build',generator/'Generator.csproj','-c','Release','--nologo'],out/'generator-build.log');run([a.dotnet,generator/'bin/Release/net10.0/Generator.dll',out/'fixtures'],out/'generator.log')
def ticks(year):return (datetime.datetime(year,11,19)-datetime.datetime(1,1,1)).days*864000000000
header='#include <stdint.h>\n#define FIXTURE_UTC_TICKS INT64_C('+str(ticks(2026))+')\n#define FIXTURE_EXPIRED_TICKS INT64_C('+str(ticks(2031))+')\n'
for name in ['root','leaf','leaf-key','leaf-client-only','leaf-critical']:
 data=(out/'fixtures'/(name+'.der')).read_bytes();header+='static const uint8_t fixture_'+name.replace('-','_')+'_der[]={'+','.join(str(x) for x in data)+'};\n'
(out/'fixtures.h').write_text(header);a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000;checks=[]
for arch in a.architectures:
 library,flags=archive(a,Path(str(a.archives)+'-'+arch),arch);a.native_libraries=[library];a.native_flags=[*flags,'-I'+str(out),'-I'+str(REPO/'framework/native'),*['-D'+d for d in DEFINES if arch=='host' or not d.startswith('__STDC__=')]]
 for opt in ['0','2']:
  folder=out/(arch+'-'+opt);folder.mkdir(exist_ok=True);ir=folder/'Tls.ll';ir.write_text('source_filename = "real-tls-cpu-tests"\n');result=model(a,folder,ir,[REPO/'framework/native/sockets.c',REPO/'framework/native/tls.c',REPO/'framework/native/entropy.c',REPO/'framework/native/system.c',REPO/'tests/tls/crypto_model.c'],entry='run_real_tls',arch=arch,opt=opt,repeat=1);checks.append(result);print('PASS real TLS crypto',arch,opt,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'externalNetworkAccess':False,'crypto':'actual pinned BearSSL TLS1.2 ECDHE-RSA AES128-GCM client/server engines; SHA256 ECDSA CA verifies RSA DNS leaf','fixtures':'ephemeral desktop-generated CA/key, deterministic model entropy and explicit UTC/monotonic fixtures; never production credentials or RNG','scope':'three repeated authenticated sessions, fragmented encrypted records, real server-decrypted application payload, clean close, hostname/expiry/entropy/clock failures, ciphertext tamper/BAD_MAC, no plaintext fallback, zeroed client pool','fixtureHashes':{x.name:hashlib.sha256(x.read_bytes()).hexdigest() for x in (out/'fixtures').glob('*.der')},'checks':checks},indent=2)+'\n')
