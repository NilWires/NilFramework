"""Invariant decimal Parse/TryParse: desktop oracle plus forced-GC CPU execution and pinned Samples tables."""
import argparse,json,subprocess
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','snapshot']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--arm-toolchain',type=Path);p.add_argument('--dotnet',required=True)
p.add_argument('--checked',action='store_true',help='Also compile imported framework sources in a checked arithmetic project')
p.add_argument('--model-instruction-limit',type=int,default=1000000000,help='Per-call ARM budget; pinned floating tables with forced GC exceed the shared 500M default')
p.add_argument('--entries',nargs='+',default=['Comparisons','Byte','SByte','Int16','UInt16','Int32','UInt32','Int64','UInt64',*['Pinned'+n+'Run' for n in ['Byte','SByte','Int16','UInt16','Int32','UInt32','Int64','UInt64','Float','Double']]])
p.add_argument('--architectures',nargs='+',choices=['host','arm'],default=['host','arm'])
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO) or out.is_relative_to(a.snapshot.resolve()):p.error('Use outputs outside checkout and upstream snapshot')
if not 1<=a.model_instruction_limit<=2000000000:p.error('Use an explicit ARM instruction budget in 1..2000000000')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
if subprocess.check_output(['git','-C',str(a.snapshot),'rev-parse','HEAD'],text=True).strip()!='33488311b6c09aa7e019eba41822c57ef0939925':p.error('Wrong Samples snapshot')
if subprocess.check_output(['git','-C',str(a.snapshot),'status','--porcelain'],text=True).strip():p.error('Use clean pinned snapshot')
out.mkdir(parents=True,exist_ok=True)
types={'Byte':'byte','SByte':'sbyte','Int16':'short','UInt16':'ushort','Int32':'int','UInt32':'uint','Int64':'long','UInt64':'ulong'}
texts=[None,'',' ','0','-0','+0','1','-1','+123',' 42\t','01','0xFF','1.0','1,000','1e2','--1','+ 1','١','\u00a01','1\u00a0','1\0','1\0\0','1\0 ','1 \0','\t\r\n-12 \v\f','99999999999999999999999999999999999x','99999999999999999999999999999999999','-99999999999999999999999999999999999']
for bits in [7,8,15,16,31,32,63,64]:
    for n in [(1<<bits)-1,1<<bits,(1<<bits)+1,-(1<<bits),-(1<<bits)-1]:
        if str(n) not in texts:texts.append(str(n))
literal=lambda text:'null' if text is None else json.dumps(text,ensure_ascii=True)
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/integer-parsing/Comparisons.cs')+'"/></ItemGroup></Project>')
body='using System;using System.Globalization;CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;\n'
for name,ty in types.items():
    for index,text in enumerate(texts):
        body+='{int error=0;ulong bits=0;try{bits=unchecked((ulong)'+ty+'.Parse('+literal(text)+'));}catch(ArgumentNullException){error=3;}catch(FormatException){error=1;}catch(OverflowException){error=2;}Console.WriteLine("'+name+'|'+str(index)+'|"+error+"|"+bits);}\n'
body+='if(IntegerParseTests.ComparisonCases.Run()!=255)throw new Exception("Primitive comparison oracle failed");'
(oracle/'Program.cs').write_text(body,encoding='utf-8')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
rows=[line.split('|') for line in run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').splitlines()]
source='using System;using NumberParserTestShared;namespace IntegerParseTests;public static class Cases {public static int Comparisons()=>ComparisonCases.Run();\n'
for name,ty in types.items():
    source+='static bool Check'+name+'(string s,int error,ulong bits){'+ty+' v=('+ty+')99;bool ok='+ty+'.TryParse(s,out v);if(ok!=(error==0)||unchecked((ulong)v)!=(error==0?bits:0UL))return false;try{v='+ty+'.Parse(s);return error==0&&unchecked((ulong)v)==bits;}catch(ArgumentNullException){return error==3;}catch(FormatException){return error==1;}catch(OverflowException){return error==2;}}\n'
    source+='public static int '+name+'(){\n'
    for n,index,error,bits in rows:
        if n==name:source+='if(!Check'+name+'('+literal(texts[int(index)])+','+error+','+bits+'UL))return '+str(int(index)+1)+';\n'
    source+='return 255;}\n'
shared=a.snapshot/'samples/NumberParser/NumberParserTestShared'
pinned=out/'pinned-oracle';pinned.mkdir(exist_ok=True)
all_types={**types,'Float':'float','Double':'double'}
files=[shared/'PerformTestBase.cs',shared/'TestBase.cs',*[shared/('Test'+n+'.cs') for n in all_types]]
(pinned/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup><ItemGroup>'+''.join('<Compile Include="'+str(f)+'"/>' for f in files)+'</ItemGroup></Project>')
program='using System;using System.Globalization;using NumberParserTestShared;CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;'
for name,ty in all_types.items():
    bits='unchecked((ulong)BitConverter.DoubleToInt64Bits((double)value))' if ty=='double' else 'unchecked((uint)BitConverter.SingleToInt32Bits((float)value))' if ty=='float' else 'unchecked((ulong)('+ty+')value)'
    program+='{var owner=new Test'+name+'();int index=0;foreach(var test in PerformTestBase.tests){bool ok=owner.PerformParse(test.InputString,out object value);bool equal=owner.PerformCompare(value,test.Result);Console.WriteLine("'+name+'|"+index+"|"+(ok?1:0)+"|"+'+bits+'+"|"+(equal?1:0));index++;}}'
(pinned/'Program.cs').write_text(program)
run([a.dotnet,'build',pinned/'Oracle.csproj','-c','Release','--nologo'],pinned/'build.log')
pinned_rows=[line.split('|') for line in run([a.dotnet,pinned/'bin/Release/net10.0/Oracle.dll'],pinned/'result.log').splitlines()]
for name,ty in all_types.items():
    rows_for_type=[r for r in pinned_rows if r[0]==name]
    bits='unchecked((ulong)BitConverter.DoubleToInt64Bits((double)value))' if ty=='double' else 'unchecked((uint)BitConverter.SingleToInt32Bits((float)value))' if ty=='float' else 'unchecked((ulong)('+ty+')value)'
    source+='static bool Pinned'+name+'(){var owner=new Test'+name+'();int[] parsed=new int[]{'+','.join(r[2] for r in rows_for_type)+'};ulong[] bits=new ulong[]{'+','.join(r[3]+'UL' for r in rows_for_type)+'};int[] equal=new int[]{'+','.join(r[4] for r in rows_for_type)+'};int i=0;foreach(var test in PerformTestBase.tests){bool ok=owner.PerformParse(test.InputString,out object value);if(ok!=(parsed[i]!=0)||'+bits+'!=bits[i]||owner.PerformCompare(value,test.Result)!=(equal[i]!=0))return false;i++;}return i==bits.Length;}\n'
source+=''.join('public static int Pinned'+n+'Run(){return Pinned'+n+'()?255:1;}\n' for n in all_types)
source+='public static int PinnedTables(){'+''.join('if(!Pinned'+n+'())return '+str(i+1)+';' for i,n in enumerate(types))+'return 255;}\n'
source+='public static int PinnedFloating(){if(!PinnedFloat())return 1;if(!PinnedDouble())return 2;return 255;}\n}\n'
(out/'Cases.cs').write_text(source,encoding='utf-8')
shared=a.snapshot/'samples/NumberParser/NumberParserTestShared'
project=out/'IntegerParsing.csproj'
items=''.join('<Compile Include="'+str(f)+'"/>' for f in [out/'Cases.cs',REPO/'tests/integer-parsing/Comparisons.cs',*files])
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup>'+items+'</ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>')
a.sanitize=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=65536'];checks=[]
for configuration in ['Debug','Release']:
    run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed'),'-p:CheckForOverflowUnderflow='+str(a.checked).lower()],out/(configuration+'-build.log'))
    assembly=out/('managed/bin/IntegerParsing/'+configuration.lower()+'/IntegerParsing.dll')
    for name in a.entries:
        for arch in a.architectures:
            folder=out/(configuration+'-'+arch+'-'+name);folder.mkdir(exist_ok=True);ir=folder/'Parsing.ll'
            run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'IntegerParseTests.Cases.'+name,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log')
            assert all(row['agreement'] for row in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
            wrapper=folder/'model.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_integer_parse(void){int r=hex_app_run_once();return hex_app_status?1000+hex_app_status:r==255?0:r;}\n')
            check=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_integer_parse',arch=arch,opt='0' if configuration=='Debug' else '2')
            check.update(configuration=configuration,entry=name);checks.append(check);print('PASS',configuration,arch,name,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'checkedArithmetic':a.checked,'modelInstructionLimit':a.model_instruction_limit,'oracleVectors':len(rows),'pinnedSourcesModified':False,'pinnedOracleVectors':len(pinned_rows),'upstreamExpectedValueMismatches':[r for r in pinned_rows if r[4]=='0'],'checks':checks},indent=2)+'\n')
