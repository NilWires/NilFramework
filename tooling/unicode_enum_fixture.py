"""Give an enum astral field names that Roslyn cannot express in source."""
from interop_models import run

def prepare(a, out):
    folder=out/'unicode-patcher';folder.mkdir(exist_ok=True)
    (folder/'Patch.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><PackageReference Include="Mono.Cecil" Version="0.11.6"/></ItemGroup></Project>')
    (folder/'Program.cs').write_text('''using Mono.Cecil;
bool symbols=File.Exists(Path.ChangeExtension(args[0],".pdb"));
using var image=AssemblyDefinition.ReadAssembly(args[0],new ReaderParameters{ReadSymbols=symbols});
var type=image.MainModule.GetTypes().Single(t=>t.FullName=="TypeMetadataTests.AstralState");
var names=new Dictionary<string,string>{["MetadataDeseret"]="\\U00010400",["MetadataOsage"]="\\U000104b0",["MetadataAdlam"]="\\U0001e900",["MetadataWarang"]="\\U000118a0",["MetadataHungarian"]="\\U00010c80",["MetadataVithkuqi"]="\\U00010570"};
foreach(var item in names)type.Fields.Single(f=>f.Name==item.Key).Name=item.Value;
image.Write(args[1],new WriterParameters{WriteSymbols=symbols});
''')
    run([a.dotnet,'build',folder/'Patch.csproj','-c','Release','--nologo'],folder/'build.log')
    tool=folder/'bin/Release/net10.0/Patch.dll'
    def patch(path):
        output=path.with_name(path.stem+'.unicode.dll')
        run([a.dotnet,tool,path,output],output.with_suffix('.patch.log'))
        # Preserve the entry/deps identity: a renamed executable can resolve its
        # own types from the original assembly named by its deps.json instead.
        path.write_bytes(output.read_bytes())
        if output.with_suffix('.pdb').exists():path.with_suffix('.pdb').write_bytes(output.with_suffix('.pdb').read_bytes())
        return path
    return patch
