"""Check real model ELF budgets and reject stale, failed and out-of-scope evidence."""
import argparse
import importlib.util
import json
from pathlib import Path
from interop_models import REPO


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--core-report',required=True,type=Path); p.add_argument('--lookup-report',required=True,type=Path)
    p.add_argument('--output',required=True,type=Path); a = p.parse_args(); out = a.output.resolve()
    if out.is_relative_to(REPO): p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True)
    spec = importlib.util.spec_from_file_location('resource_gate',REPO/'tooling/check-resources.py')
    module = importlib.util.module_from_spec(spec); spec.loader.exec_module(module)
    checks = []
    for name,report in [('core-collections',a.core_report),('collection-lookup',a.lookup_report)]:
        budget = REPO/('tests/resources/'+name+'-arm.json')
        result = module.check(report,budget); assert result['result'] == 'pass', result
        assert not any(s['name'].startswith('.debug') for s in result['allocatedSections'])
        checks.append(result)
    original_report = json.loads(a.lookup_report.read_text()); original_budget = json.loads((REPO/'tests/resources/collection-lookup-arm.json').read_text())
    bad_budget = dict(original_budget); bad_budget['maximum'] = {key:0 for key in original_budget['maximum']}
    path = out/'over-budget.json'; path.write_text(json.dumps(bad_budget))
    assert module.check(a.lookup_report,path)['result'] == 'fail'
    rejected = []
    for key,value in [('result','fail'),('configuration','Debug'),('artifactSha256','0'*64),('modelExecution',{'status':1,'result':255,'expected':255})]:
        changed = dict(original_report); changed[key] = value
        path = out/('invalid-'+key+'.json'); path.write_text(json.dumps(changed))
        try: module.check(path,REPO/'tests/resources/collection-lookup-arm.json')
        except ValueError: rejected.append(key)
        else: raise AssertionError('Accepted invalid evidence: '+key)
    (out/'report.json').write_text(json.dumps({'result':'pass','checks':checks,'overBudgetRejected':True,'invalidEvidenceRejected':rejected,'hardwareValidated':False},indent=2)+'\n')
    print('PASS measured ELF gates, over-budget failure, stale artifact and failed/out-of-scope evidence rejection')


if __name__ == '__main__': main()
