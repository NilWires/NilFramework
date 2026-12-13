"""Hardware receipts cannot accept a previous firmware's console success."""
import importlib.util,sys,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
sys.path.insert(0,str(ROOT/'tooling'))
spec=importlib.util.spec_from_file_location('g491_qualification',ROOT/'tooling/qualify-g491.py')
qualification=importlib.util.module_from_spec(spec);spec.loader.exec_module(qualification)

class QualificationConsoleTests(unittest.TestCase):
    def success(self,token):
        return f'G491 stage=1 a=0 b={token} heap=0 objects=0 gc=0\nG491 stage=99 a=255 b=0 heap=0 objects=0 gc=1\nNilFramework C#/GC result=255 status=0\n'
    def test_matching_build(self):
        self.assertTrue(qualification.console_passed(self.success(123),123))
    def test_wrong_build_and_token_prefix(self):
        self.assertFalse(qualification.console_passed(self.success(1234),123))
    def test_old_success_before_new_failure(self):
        text=self.success(123)+'G491 stage=1 a=0 b=456 heap=0 objects=0 gc=0\nNilFramework C#/GC result=0 status=112\n'
        self.assertFalse(qualification.console_passed(text,456))
    def test_native_success_before_managed_completion_is_insufficient(self):
        text='G491 stage=1 a=0 b=123 heap=0 objects=0 gc=0\nNilFramework C#/GC result=255 status=0\nG491 stage=99 a=255 b=0 heap=0 objects=0 gc=1\n'
        self.assertFalse(qualification.console_passed(text,123))
    def test_no_native_completion(self):
        self.assertFalse(qualification.console_passed(self.success(123).split('NilFramework')[0],123))

    def soak(self,elapsed=900001):
        return 'G491 stage=1 a=0 b=123 heap=0 objects=0 gc=0\n'+self.snapshot(0,0)+self.snapshot(100,elapsed)
    def snapshot(self,round,elapsed):
        return f'G491 soak round={round} elapsed_ms={elapsed} heap=904 objects=15 free=15128 largest=14456 handles=0 continuations=0 allocations={round+100} gc={round+200} failed=0\n'
    def test_full_soak(self):
        rows,valid=qualification.soak_snapshots(self.soak(),123)
        self.assertTrue(valid);self.assertEqual(len(rows),2)
    def test_configured_coexistence_duration_is_required(self):
        self.assertFalse(qualification.soak_snapshots(self.soak(),123,1800000)[1])
        self.assertTrue(qualification.soak_snapshots(self.soak(1800001),123,1800000)[1])
    def test_short_or_missing_telemetry_fails(self):
        self.assertFalse(qualification.soak_snapshots(self.soak(60000),123)[1])
        self.assertFalse(qualification.soak_snapshots(self.success(123),123)[1])
    def test_resource_failure_fails(self):
        for old,new in [('handles=0','handles=1'),('continuations=0','continuations=1'),('failed=0','failed=1')]:
            self.assertFalse(qualification.soak_snapshots(self.soak().replace(old,new),123)[1])
    def test_reset_or_counter_rewind_fails(self):
        self.assertFalse(qualification.soak_snapshots(self.soak()+self.soak(),123)[1])
        text=self.soak()+self.snapshot(0,900002)
        self.assertFalse(qualification.soak_snapshots(text,123)[1])
    def test_truncated_checkpoint_fails(self):
        self.assertFalse(qualification.soak_snapshots(self.soak().replace('handles=0 ',''),123)[1])

if __name__=='__main__':unittest.main()
