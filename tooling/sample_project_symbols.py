"""Static symbol translation only: never evaluate MSBuild functions or imports.

NF defaults verified against nf-Visual-Studio-extension commit
3e493f066982eaea3dc81c963d0dfbf8fcd42af7, VS2022 Targets.
"""
import re
import xml.etree.ElementTree as ET

def local(tag):return tag.rsplit('}',1)[-1]

def condition(text,configuration):
    if not text.strip():return True
    value=text.replace('$(Configuration)',configuration).replace('$(Platform)','AnyCPU')
    match=re.fullmatch(r"\s*(['\"])(.*?)\1\s*(==|!=)\s*(['\"])(.*?)\4\s*",value)
    if not match or '$(' in value or '%(' in value:raise ValueError('Unsupported symbol condition: '+text)
    equal=match[2].casefold()==match[5].casefold()
    return equal if match[3]=='==' else not equal

def project_symbols(path,configuration):
    symbols=['DEBUG','TRACE'] if configuration=='Debug' else ['TRACE']
    root=ET.parse(path).getroot()
    for group in root:
        if local(group.tag)!='PropertyGroup' or not any(local(n.tag)=='DefineConstants' for n in group):continue
        if not condition(group.get('Condition',''),configuration):continue
        for item in group:
            if local(item.tag)!='DefineConstants' or not condition(item.get('Condition',''),configuration):continue
            raw=(item.text or '').replace('$(DefineConstants)',';'.join(symbols))
            values=[v.strip() for v in re.split('[;,]',raw) if v.strip()]
            if any(not re.fullmatch('[A-Za-z_][A-Za-z0-9_]*',v) for v in values):raise ValueError('Unsupported preprocessor symbol expression: '+raw)
            symbols=values
    if path.suffix.lower()=='.nfproj':symbols.append('NANOFRAMEWORK_1_0')
    return list(dict.fromkeys(symbols))
