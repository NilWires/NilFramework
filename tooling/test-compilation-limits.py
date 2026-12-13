"""Validate bounded compiler options, diagnostics, counts and atomic rejection; no hardware."""
import argparse
import json
from pathlib import Path
import subprocess
from interop_models import REPO, run


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--output', type=Path, required=True); p.add_argument('--dotnet', required=True)
    a = p.parse_args(); out = a.output.resolve()
    if out.is_relative_to(REPO): p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True, exist_ok=True)
    lib = out/'library'; lib.mkdir(exist_ok=True)
    (lib/'Library.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>')
    (lib/'Helper.cs').write_text('public static class Helper { public static int Double(int value) => value * 2; }')
    app = out/'application'; app.mkdir(exist_ok=True)
    (app/'App.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><ProjectReference Include="../library/Library.csproj" /></ItemGroup></Project>')
    (app/'Cases.cs').write_text('public static class Cases { public static int Entry(int value) => Helper.Double(value); }')
    (app/'Traits.cs').write_text('''namespace NilFramework.CompilerServices {
internal static class TypeTraits {
 internal static bool Implements<T,TI>() => false;
 internal static bool Implements<T,TI>(int value) => false;
}}
public interface ICheck { }
public class Checked : ICheck { }
public static class TraitCases {
 public static int Valid() => NilFramework.CompilerServices.TypeTraits.Implements<Checked,ICheck>() ? 1 : 0;
 public static int InvalidType() => NilFramework.CompilerServices.TypeTraits.Implements<int,int>() ? 1 : 0;
 public static int InvalidSignature() => NilFramework.CompilerServices.TypeTraits.Implements<int,ICheck>(1) ? 1 : 0;
}''')
    run([a.dotnet, 'build', app/'App.csproj', '-c', 'Release', '--nologo'], out/'app.log')
    run([a.dotnet, 'build', REPO/'compiler/NilFramework.Compiler', '-c', 'Release', '--nologo'], out/'compiler.log')
    compiler = REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
    assembly = app/'bin/Release/net10.0/App.dll'; reference = app/'bin/Release/net10.0/Library.dll'
    output = out/'budget.ll'; checks = []
    base = [a.dotnet, compiler, assembly, 'Cases.Entry', output, '--reference='+str(reference), '--link-dir='+str(out/'linked')]
    for flags, expected, diagnostic in [
        (['--max-methods=1'],1,'Reachable method instance budget'),
        (['--max-assemblies=1'],1,'Managed library budget'),
        (['--max-methods=0'],1,'between 1 and 4096'),
        (['--max-methods=4097'],1,'between 1 and 4096'),
        (['--max-generic-types=0'],1,'between 1 and 2048'),
        (['--max-generic-types=2049'],1,'between 1 and 2048'),
        (['--max-assemblies=257'],1,'between 1 and 256'),
        (['--max-methods=oops'],1,'positive integer'),
        (['--max-methods='],1,'positive integer'),
        (['--max-methods=2','--max-methods=3'],2,'Usage:'),
    ]:
        sentinel = b'; previous successful module\n'; output.write_bytes(sentinel)
        result = subprocess.run(list(map(str, [*base,*flags])), cwd=REPO, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding='utf-8')
        assert result.returncode == expected and diagnostic in result.stdout, (flags,result.stdout)
        assert output.read_bytes() == sentinel, 'Rejected compilation overwrote previous module'
        checks.append({'flags':flags, 'result':'rejected', 'previousModulePreserved':True})
    run([*base,'--max-methods=2','--max-assemblies=2'], out/'exact-budget.log')
    info = json.loads(output.with_suffix('.nilframework.json').read_text())['compilation']
    assert info['reachableMethods'] == 2 and info['limits']['MaxMethods'] == 2 and info['limits']['MaxAssemblies'] == 2
    run(base, out/'default-budget.log')
    defaults = json.loads(output.with_suffix('.nilframework.json').read_text())['compilation']['limits']
    assert defaults == {'MaxMethods':256, 'MaxGenericTypes':128, 'MaxAssemblies':32}
    run([a.dotnet, 'build', REPO/'tests/collections/Collections.csproj', '-c', 'Release', '--nologo', '-p:ArtifactsPath='+str(out/'generic')], out/'generic-build.log')
    command = [a.dotnet,compiler,out/'generic/bin/Collections/release/Collections.dll','NilFramework.Tests.Collections.Cases.Equality',out/'generic.ll','--objects=arm32','--max-generic-types=1']
    result = subprocess.run(list(map(str,command)),cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8')
    assert result.returncode == 1 and 'Generic type instance budget exceeded (1)' in result.stdout, result.stdout
    assert not (out/'generic.ll').exists()
    checks.append({'flag':'--max-generic-types=1','result':'rejected','partialModuleCreated':False})
    for name,diagnostic in [('InvalidType','requires a local interface'),('InvalidSignature','intrinsic signature')]:
        path = out/(name+'.ll')
        result = subprocess.run(list(map(str,[a.dotnet,compiler,assembly,'TraitCases.'+name,path,'--objects=arm32'])),cwd=REPO,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True,encoding='utf-8')
        assert result.returncode == 1 and diagnostic in result.stdout, result.stdout
        assert not path.exists()
        checks.append({'intrinsic':name,'result':'rejected','partialModuleCreated':False})
    path = out/'ValidTrait.ll'
    run([a.dotnet,compiler,assembly,'TraitCases.Valid',path,'--objects=arm32'],out/'valid-trait.log')
    metadata = json.loads(path.with_suffix('.nilframework.json').read_text())
    assert len(metadata['methods']) == 1 and not any('TypeTraits' in value for value in metadata['methods'].values())
    (out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'exactBudget':info,'defaults':defaults,'hardwareValidated':False},indent=2)+'\n')
    print('PASS compiler budget validation, exact boundaries, defaults, atomic rejection')


if __name__ == '__main__': main()
