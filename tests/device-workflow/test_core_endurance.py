"""A short, reset, leaking or wrong-build capture cannot qualify endurance."""
import importlib.util
from pathlib import Path
import unittest

spec=importlib.util.spec_from_file_location('core_endurance',Path(__file__).resolve().parents[2]/'tooling/qualify-core-endurance.py')
module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module)

class CoreEndurance(unittest.TestCase):
    def test_device_margin(self):
        self.assertEqual(module.device_duration(20),22)
        self.assertEqual(module.device_duration(7200),7344)
    def test_original_short_wall_time_still_fails(self):
        self.assertFalse(module.host_duration_passed(7200,[100],[100+7193.8800416]))
    def test_strict_host_duration_boundary(self):
        self.assertFalse(module.host_duration_passed(7200,[100],[7299.999]))
        self.assertTrue(module.host_duration_passed(7200,[100],[7300]))
    def test_missing_or_duplicate_host_checkpoints(self):
        for baseline,finished in [([],[8000]),([0],[]),([0,1],[8000]),([0],[8000,8001])]:
            self.assertFalse(module.host_duration_passed(7200,baseline,finished))
    def text(self):
        def line(round,elapsed,done):
            return f'CORE token=123 round={round} elapsed_ms={elapsed} heap=100 objects=5 free=1000 largest=900 handles=0 pending=0 allocations={round+100} gc={round+10} sampled_occupied_peak=500 stack_upper=1200 gc_max_cycles=300 cpu_hz=170000000 failed=0 done={done}\n'
        return 'CORE_START token=123 seconds=20 cpu_hz=170000000\n'+line(0,0,0)+line(100,20000,1)
    def test_complete(self):self.assertTrue(module.checkpoints(self.text(),123,20)[1])
    def test_wrong_build(self):self.assertFalse(module.checkpoints(self.text(),124,20)[1])
    def test_short(self):self.assertFalse(module.checkpoints(self.text().replace('elapsed_ms=20000','elapsed_ms=1000'),123,20)[1])
    def test_reset(self):self.assertFalse(module.checkpoints(self.text()+self.text(),123,20)[1])
    def test_handle_leak(self):self.assertFalse(module.checkpoints(self.text().replace('handles=0','handles=1'),123,20)[1])
    def test_missing_finish(self):self.assertFalse(module.checkpoints(self.text().replace('done=1','done=0'),123,20)[1])
    def test_stack_reservation_exceeded(self):self.assertFalse(module.checkpoints(self.text().replace('stack_upper=1200','stack_upper=20000'),123,20)[1])
    def test_retained_heap_growth(self):self.assertFalse(module.checkpoints(self.text().replace('round=100 elapsed_ms=20000 heap=100','round=100 elapsed_ms=20000 heap=1000'),123,20)[1])
    def test_truncated_record(self):self.assertFalse(module.checkpoints(self.text().replace('pending=0',''),123,20)[1])

if __name__=='__main__':unittest.main()
