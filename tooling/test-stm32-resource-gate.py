"""Verify native ELF budgets and reject stale, mis-scoped or forged reports."""
import argparse,copy,json
from pathlib import Path
from stm32_resource_gate import check

p=argparse.ArgumentParser(description=__doc__);p.add_argument('--release-report',type=Path,required=True);p.add_argument('--debug-report',type=Path,required=True);p.add_argument('--output',type=Path,required=True);a=p.parse_args();root=Path(__file__).resolve().parents[1];out=a.output.resolve()
if out.is_relative_to(root) or out.exists():p.error('Use a new external directory')
out.mkdir(parents=True);checks=[]
for config,report in [('release',a.release_report),('debug',a.debug_report)]:
    budget=root/'tests/resources'/('nucleo-g491re-peripherals-'+config+'.json')
    result=check(report,budget);assert result['result']=='pass',result;checks.append(result)
original=json.loads(a.release_report.read_text());budget=json.loads((root/'tests/resources/nucleo-g491re-peripherals-release.json').read_text());bp=out/'budget.json';rp=out/'report-input.json'
bp.write_text(json.dumps(budget))
rejected=[]
for key,value in [('result','fail'),('artifactSha256','0'*64),('configuration','Debug'),('boardId','other'),('flashLoadBytes',1),('sdkStartupLinked',False)]:
    bad=copy.deepcopy(original);bad[key]=value;rp.write_text(json.dumps(bad))
    try:check(rp,bp)
    except ValueError:rejected.append(key)
    else:raise AssertionError('Accepted '+key)
rp.write_text(json.dumps(original));bad=copy.deepcopy(budget);bad['maximum']={name:0 for name in bad['maximum']};bp.write_text(json.dumps(bad));assert check(rp,bp)['result']=='fail'
bad=copy.deepcopy(budget);bad['mainRamCapacityBytes']=100;bp.write_text(json.dumps(bad))
try:check(rp,bp)
except ValueError:rejected.append('ELF outside SRAM')
else:raise AssertionError('Accepted SRAM overflow')
(out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'invalidEvidenceRejected':rejected,'overBudgetRefused':True,'hardwareValidated':False},indent=2)+'\n')
print('PASS native STM32 ELF budgets and stale/scope/capacity/report forgery refusals')
