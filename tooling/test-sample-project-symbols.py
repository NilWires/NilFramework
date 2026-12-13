"""Safe static nfproj symbol translation, inherited values and refusal of property functions."""
import argparse,json
from pathlib import Path
from sample_project_symbols import project_symbols
from interop_models import REPO
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);checks=[]
def write(name,text):
    path=out/name;path.write_text(text);return path
plain=write('Plain.nfproj','<Project/>')
assert project_symbols(plain,'Debug')==['DEBUG','TRACE','NANOFRAMEWORK_1_0']
assert project_symbols(plain,'Release')==['TRACE','NANOFRAMEWORK_1_0'];checks.append('NF default Debug/Release and target symbol')
desktop=write('Desktop.csproj','<Project/>');assert project_symbols(desktop,'Debug')==['DEBUG','TRACE'];checks.append('No NF symbol on desktop context')
configured=write('Configured.nfproj',"""<Project><PropertyGroup><DefineConstants>$(DefineConstants);HAS_WIFI</DefineConstants></PropertyGroup><PropertyGroup Condition="'$(Configuration)|$(Platform)'=='Debug|AnyCPU'"><DefineConstants>$(DefineConstants),EXTRA</DefineConstants></PropertyGroup></Project>""")
assert project_symbols(configured,'Debug')==['DEBUG','TRACE','HAS_WIFI','EXTRA','NANOFRAMEWORK_1_0']
assert project_symbols(configured,'Release')==['TRACE','HAS_WIFI','NANOFRAMEWORK_1_0'];checks.append('Inherited constants and exact static configuration condition')
for text in ['<Project><PropertyGroup><DefineConstants>$(Unknown)</DefineConstants></PropertyGroup></Project>', '<Project><PropertyGroup><DefineConstants>$([System.IO.File]::WriteAllText(x,y))</DefineConstants></PropertyGroup></Project>', '<Project><PropertyGroup Condition="Exists(unsafe)"><DefineConstants>X</DefineConstants></PropertyGroup></Project>']:
    unsafe=write('Refused.nfproj',text)
    try:project_symbols(unsafe,'Debug');raise AssertionError('Unsafe/unknown symbol expression accepted')
    except ValueError:checks.append('Unknown expression refused without execution')
(out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'targetsExecuted':False},indent=2)+'\n');print('PASS',len(checks),'symbol translation boundaries')
