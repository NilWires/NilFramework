"""Gate measured model ELF allocation and compiler counts against an explicit budget.

Stack/heap reservations are not peaks. SDK/startup costs are absent in model ELF.
"""
import argparse
import hashlib
import json
from pathlib import Path
import struct


def allocated_sections(artifact):
    data = Path(artifact).read_bytes()
    if data[:6] != b'\x7fELF\x01\x01': raise ValueError('Expected a 32-bit little-endian ELF')
    offset = struct.unpack_from('<I',data,32)[0]
    stride,count,names = struct.unpack_from('<HHH',data,46)
    if stride < 40 or offset + stride*count > len(data) or names >= count: raise ValueError('Invalid section table')
    rows = [struct.unpack_from('<10I',data,offset+i*stride) for i in range(count)]
    strings = rows[names]; labels = data[strings[4]:strings[4]+strings[5]]
    result = []
    for row in rows:
        name,kind,flags,address,_,size,*_ = row
        if not flags & 2 or size == 0: continue
        if name >= len(labels): raise ValueError('Invalid section name')
        label = labels[name:].split(b'\0',1)[0].decode('ascii')
        result.append({'name':label,'bytes':size,'address':address,'ram':bool(flags & 1),'stored':kind != 8})
    return result


def check(report_path,budget_path):
    report = json.loads(Path(report_path).read_text(encoding='utf-8'))
    budget = json.loads(Path(budget_path).read_text(encoding='utf-8'))
    if report.get('result') != 'pass': raise ValueError('Build did not pass')
    for key in ['target','configuration']:
        if report.get(key) != budget.get(key): raise ValueError('Budget scope mismatch: '+key)
    if report['target'] != 'model-arm': raise ValueError('This gate only measures the standalone ARM CPU-model layout')
    execution = report.get('modelExecution')
    if not execution or execution.get('status') != 0 or execution.get('result') != execution.get('expected'):
        raise ValueError('Require successful execution of this model binary')
    artifact = Path(report['artifact'])
    if hashlib.sha256(artifact.read_bytes()).hexdigest() != report['artifactSha256']: raise ValueError('Artifact changed after validation')
    sections = allocated_sections(artifact)
    compilation = report['compilation']
    measurements = {'storedImageBytes':sum(s['bytes'] for s in sections if s['stored']),
                    'staticRamBytes':sum(s['bytes'] for s in sections if s['ram']),
                    'reachableMethods':compilation['reachableMethods'],
                    'constructedGenericTypes':compilation['constructedGenericTypes'],
                    'heapReservationBytes':report['heapReservationBytes']}
    required = set(measurements)
    if set(budget['maximum']) != required: raise ValueError('Budget must explicitly bound all measured quantities')
    failures = []
    for key,actual in measurements.items():
        maximum = budget['maximum'][key]
        if type(maximum) is not int or maximum < 0: raise ValueError('Invalid budget: '+key)
        if actual > maximum: failures.append({'metric':key,'actual':actual,'maximum':maximum})
    return {'result':'fail' if failures else 'pass','scope':'Standalone model ARM ELF, runtime included, vendor SDK/startup excluded',
            'measurements':measurements,'maximum':budget['maximum'],'failures':failures,'allocatedSections':sections,
            'reservationsAreMeasuredPeaks':False,'hardwareValidated':False}


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--report',required=True,type=Path); p.add_argument('--budget',required=True,type=Path); p.add_argument('--output',required=True,type=Path)
    a = p.parse_args()
    result = check(a.report,a.budget)
    a.output.parent.mkdir(parents=True,exist_ok=True); a.output.write_text(json.dumps(result,indent=2)+'\n')
    print(json.dumps(result['measurements'],indent=2)); raise SystemExit(0 if result['result']=='pass' else 1)
