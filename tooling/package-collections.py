"""Build a private, deterministic source-profile NuGet package; never publish."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]


def source_files():
    """Close the explicit repository-owned Import/Compile graph without MSBuild execution."""
    framework = (ROOT/'framework').resolve()
    pending = [framework/'collections/NilFramework.Collections.props']
    selected = set()
    while pending:
        source = pending.pop().resolve()
        if not source.is_relative_to(framework) or not source.is_file():
            raise ValueError('Source package dependency is missing or outside framework: '+str(source))
        if source in selected:
            continue
        selected.add(source)
        if source.suffix != '.props':
            continue
        tree = ET.parse(source)
        for element in tree.iter():
            value = element.get('Project') if element.tag == 'Import' else element.get('Include') if element.tag == 'Compile' else None
            if not value:
                continue
            for item in value.split(';'):
                expanded = item.replace('$(MSBuildThisFileDirectory)',str(source.parent)+'/')
                if '$(' in expanded or any(char in expanded for char in '*?'):
                    raise ValueError('Source package requires an explicit static dependency: '+item)
                dependency = Path(expanded)
                pending.append(dependency if dependency.is_absolute() else source.parent/dependency)
    return sorted(selected)


def package(output, version='0.1.0-preview.1'):
    if not re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+(?:-[a-z0-9.-]+)?', version):
        raise ValueError('Use an explicit NuGet version')
    output = Path(output).resolve()
    if output.is_relative_to(ROOT): raise ValueError('Package output must stay outside checkout')
    output.mkdir(parents=True, exist_ok=True)
    destination = output/('NilFramework.Collections.'+version+'.nupkg')
    if destination.exists(): raise ValueError('Existing package is never replaced; use a new version/output')
    entries = {}
    sources = source_files()
    for source in sources:
        entries['contentFiles/cs/any/'+source.relative_to(ROOT/'framework').as_posix()] = source.read_bytes()
    # The record of the collections travels with the package where the checkout has the development records.
    record = ROOT/'docs'/'history'/'core-collections.md'
    if record.is_file(): entries[record.relative_to(ROOT).as_posix()] = record.read_bytes()
    entries['buildTransitive/NilFramework.Collections.props'] = b'''<Project>
  <Import Project="$(MSBuildThisFileDirectory)../contentFiles/cs/any/collections/NilFramework.Collections.props" Condition="'$(NilFrameworkCollectionsSourcesImported)' != 'true'" />
</Project>
'''
    root = ET.Element('package'); metadata = ET.SubElement(root,'metadata')
    for key,value in {'id':'NilFramework.Collections','version':version,'authors':'NilFramework contributors',
                      'description':'Private validation source profile for NilFramework collections. Includes source types, not desktop BCL or binary nanoFramework compatibility.',
                      'requireLicenseAcceptance':'false','developmentDependency':'true'}.items():
        ET.SubElement(metadata,key).text = value
    ET.SubElement(metadata,'license',type='expression').text = 'MIT'
    # Explicit imports select compiler inputs; NuGet must not also auto-include contentFiles.
    content = ET.SubElement(metadata,'contentFiles')
    ET.SubElement(content,'files',include='**/*',buildAction='None',copyToOutput='false',flatten='false')
    entries['NilFramework.Collections.nuspec'] = ET.tostring(root,encoding='utf-8',xml_declaration=True)
    entries['[Content_Types].xml'] = b'''<?xml version="1.0"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="props" ContentType="application/octet-stream"/><Default Extension="cs" ContentType="text/plain"/><Default Extension="md" ContentType="text/plain"/><Default Extension="json" ContentType="application/json"/><Default Extension="nuspec" ContentType="application/octet-stream"/></Types>'''
    commit = subprocess.check_output(['git','-C',str(ROOT),'rev-parse','HEAD'],text=True).strip()
    dirty = bool(subprocess.check_output(['git','-C',str(ROOT),'status','--porcelain','--',*[str(source.relative_to(ROOT)) for source in sources],*([str(record.relative_to(ROOT))] if record.is_file() else []),'tooling/package-collections.py'],text=True).strip())
    manifest = {'format':1,'id':'NilFramework.Collections','version':version,'baseCommit':commit,'containsUncommittedChanges':dirty,
                'privateValidationOnly':True,'hardwareValidated':False,
                'files':{name:hashlib.sha256(data).hexdigest() for name,data in sorted(entries.items())}}
    entries['nilframework-package.json'] = (json.dumps(manifest,indent=2)+'\n').encode()
    with zipfile.ZipFile(destination,'x',compression=zipfile.ZIP_DEFLATED) as archive:
        for name,data in sorted(entries.items()):
            info = zipfile.ZipInfo(name,date_time=(2020,1,1,0,0,0)); info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o100644 << 16; archive.writestr(info,data)
    return destination


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output',required=True,type=Path); parser.add_argument('--version',default='0.1.0-preview.1')
    args = parser.parse_args(); print(package(args.output,args.version))
