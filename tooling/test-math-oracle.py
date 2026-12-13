"""Run the identical numeric edge contract against the desktop CLR."""
import argparse,xml.etree.ElementTree as ET
from pathlib import Path
from interop_models import REPO,run
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);(out/'Program.cs').write_text('public static class Program { public static int Main()=> MathTests.Cases.Basic()==255 && MathTests.Cases.Edges()==255 ? 0 : 1; }')
root=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(root,'PropertyGroup')
for k,v in {'TargetFramework':'net10.0','OutputType':'Exe','EnableDefaultCompileItems':'false'}.items():ET.SubElement(props,k).text=v
items=ET.SubElement(root,'ItemGroup')
for f in [out/'Program.cs',REPO/'tests/math-transcendentals/Cases.cs']:ET.SubElement(items,'Compile',Include=str(f))
ET.ElementTree(root).write(out/'Oracle.csproj',encoding='utf-8',xml_declaration=True)
run([a.dotnet,'build',out/'Oracle.csproj','-c','Release','--nologo'],out/'build.log');run([a.dotnet,out/'bin/Release/net10.0/Oracle.dll'],out/'run.log');print('PASS CLR oracle: basic/transcendental IEEE edge contracts')
