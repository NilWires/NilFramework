import copy,json,sys,unittest,subprocess
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2];sys.path.insert(0,str(ROOT/'tooling'))
import board_source,device_profiles,device_pinout,peripheral_boards
from board_profiles import load,validate

class PinoutTests(unittest.TestCase):
    def setUp(self):self.p=device_profiles.select('nucleo-g491re')
    def test_one_source_and_unchanged_hardware(self):
        self.assertEqual(self.p,board_source.profile())
        self.assertEqual(self.p['hardware'],peripheral_boards.selected('nucleo-g491re'))
        self.assertEqual(self.p['hardware'],device_profiles.select('nucleo-g491re','1.0.0')['hardware'])
        p,chip,_=validate(load(ROOT/'boards/nucleo-g491re.json'))
        self.assertEqual(p['gpio'],['PA4','PA5','PC13'])
        self.assertEqual(chip['i2c']['I2C1']['timings']['100000'],self.p['hardware']['i2c']['timing'])
    def test_rejects_incomplete_duplicate_and_unbonded(self):
        for change in [lambda p:p['headers'][0]['signals'].pop(),lambda p:p['headers'].append(p['headers'][0]),lambda p:p['headers'][0]['signals'].__setitem__(0,'PD3'),lambda p:p['headers'][0]['signals'].__setitem__(0,'PA99'),lambda p:p['headers'][2]['labels'].pop(),lambda p:p['sources'][0].update(url='javascript:bad')]:
            p=copy.deepcopy(self.p);change(p['pinout'])
            with self.assertRaises(ValueError):device_profiles.check(p)
    def test_generated_snapshot_check(self):
        subprocess.run([sys.executable,ROOT/'tooling/sync-board-profiles.py'],check=True,stdout=subprocess.PIPE)

if __name__=='__main__':unittest.main()
