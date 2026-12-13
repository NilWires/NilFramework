"""Check compiler-host scalar fold classes against .NET ordinal case semantics."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run
p=argparse.ArgumentParser(description=__doc__)
p.add_argument('--output',type=Path,required=True);p.add_argument('--dotnet',required=True)
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
(out/'report.json').write_text('{"result":"running","hardwareValidated":false}')
compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
(out/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Reference Include="NilFramework.Compiler"><HintPath>'+str(compiler)+'</HintPath></Reference></ItemGroup></Project>')
(out/'Program.cs').write_text('''using System.Reflection;
using System.Text;
using System.Text.Json;
var method=typeof(NilFramework.Compiler.AotCompiler).GetMethod("BuildOrdinalScalarFolds",BindingFlags.NonPublic|BindingFlags.Static)!;
var folds=(Dictionary<int,int>)method.Invoke(null,null)!;
int Fold(int scalar)=>folds.GetValueOrDefault(scalar,scalar);
int scalars=0,comparisons=0;
for(int scalar=0;scalar<=0x10ffff;scalar++){
    if(!Rune.IsValid(scalar))continue;
    var rune=new Rune(scalar);scalars++;
    foreach(var other in new[]{new Rune(Fold(scalar)),Rune.ToUpperInvariant(rune),Rune.ToLowerInvariant(rune)}){
        bool expected=string.Equals(rune.ToString(),other.ToString(),StringComparison.OrdinalIgnoreCase);
        if(expected!=(Fold(scalar)==Fold(other.Value)))throw new Exception($"Ordinal fold mismatch U+{scalar:X}/U+{other.Value:X}");
        comparisons++;
    }
}
foreach(var pair in new[]{("I","ı"),("I","İ"),("S","ſ"),("K","K"),("ß","ẞ")}){
    if(string.Equals(pair.Item1,pair.Item2,StringComparison.OrdinalIgnoreCase) || Fold(char.ConvertToUtf32(pair.Item1,0))==Fold(char.ConvertToUtf32(pair.Item2,0)))throw new Exception("Unexpected ordinal equivalence");
}
Console.WriteLine(JsonSerializer.Serialize(new{result="pass",runtimeVersion=Environment.Version.ToString(),scalars,comparisons,foldMappings=folds.Count,hardwareValidated=false}));
''',encoding='utf-8')
run([a.dotnet,'build',out/'Oracle.csproj','-c','Release','--nologo'],out/'build.log')
data=json.loads(run([a.dotnet,out/'bin/Release/net10.0/Oracle.dll'],out/'result.log'))
assert data['result']=='pass' and data['scalars']==0x110000-0x800
(out/'report.json').write_text(json.dumps(data,indent=2)+'\n');print('PASS Unicode scalar oracle',data['comparisons'])
