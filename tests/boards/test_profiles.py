import copy,json,subprocess,sys,tempfile,unittest,uuid
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'tooling'))
from board_profiles import REPO,ProfileError,generate,load,validate
OUT=Path(tempfile.gettempdir())/'nilframework-board-validation'/uuid.uuid4().hex;OUT.mkdir(parents=True,exist_ok=True)
class Profiles(unittest.TestCase):
    def profile(self):return load(REPO/'boards/example-rp2354a.json')
    def rejects(self,change):
        p=self.profile();change(p)
        with self.assertRaises(ProfileError):validate(p)
    def test_builtin_profiles(self):
        for path in [*(REPO/'boards').glob('*.json'),*(REPO/'boards/development').glob('*.json')]:
            value=load(path)
            if 'schemaVersion' in value:validate(value)
    def test_pico2_sdk_flash(self):
        manifest=generate('raspberry-pi-pico-2',OUT/'pico2')
        self.assertEqual(manifest['profile']['package'],'A')
        self.assertEqual(manifest['profile']['flashBytes'],4*1024*1024)
        self.assertFalse(manifest['hardwareValidated'])
        header=(OUT/'pico2/nilframework_generated.h').read_text()
        self.assertIn('PICO_FLASH_SPI_CLKDIV 2',header)
        self.assertIn('PICO_BOOT_STAGE2_CHOOSE_W25Q080 1',header)

    def test_olimex_xl(self):
        import hashlib
        out=OUT/'olimex-xl';manifest=generate('olimex-rp2350-pico2-xl',out)
        p,chip,claims=validate(manifest['profile'])
        self.assertEqual((p['chip'],p['package'],p['flashBytes'],p['crystalHz']),('RP2350','B',2097152,12000000))
        self.assertEqual(chip['packages']['B']['gpioCount'],48)
        self.assertEqual(claims,{25:'gpio.Led',6:'spi.Loopback.sck',7:'spi.Loopback.mosi',4:'spi.Loopback.miso'});self.assertEqual(p['exposed'],[4,5,6,7,25]);self.assertFalse(manifest['hardwareValidated'])
        self.assertEqual(manifest['chipSha256'],hashlib.sha256((REPO/'boards/chips/rp2350.json').read_bytes()).hexdigest())
        header=(out/'nilframework_generated.h').read_text()
        self.assertIn('PICO_BOOT_STAGE2_CHOOSE_W25Q080 1',header)
        self.assertIn('PICO_FLASH_SPI_CLKDIV 4',header)
        self.assertIn('XOSC_HZ 12000000',header)
        self.assertIn('olimex-rp2350-pico2-xl',(out/'board.cmake').read_text())
        self.assertIn('UINT64_C(33554672)',(out/'board_config.c').read_text())
        for value in (None,'unknown',[],True):
            invalid=copy.deepcopy(p);invalid['flashPart']=value
            with self.subTest(flashPart=value), self.assertRaises(ProfileError):validate(invalid)
        invalid=copy.deepcopy(p);invalid.pop('flashPart')
        with self.assertRaises(ProfileError):validate(invalid)
    def test_unknown_chip(self):self.rejects(lambda p:p.update(chip='../rp2350'))
    def test_package_limits(self):
        self.rejects(lambda p:p['exposed'].append(30));p=self.profile();p['package']='B';p['exposed'].append(47);p['gpio']['Button']=47;validate(p)
    def test_gpio_conflict(self):self.rejects(lambda p:p['gpio'].update(Other=2))
    def test_bus_gpio_conflict(self):self.rejects(lambda p:p['gpio'].update(Other=18))
    def test_signal_overlap(self):self.rejects(lambda p:p['spi'][0].update(mosi=18))
    def test_pinmux_controller(self):self.rejects(lambda p:p['spi'][0].update(controller=1))
    def test_pinmux_function(self):self.rejects(lambda p:p['spi'][0].update(sck=16))
    def test_i2c_pinmux(self):self.rejects(lambda p:p['i2c'][0].update(sda=5,scl=4))
    def test_not_exposed(self):self.rejects(lambda p:p['exposed'].remove(18))
    def test_reserved(self):self.rejects(lambda p:p['reserved'].update({'GPIO18':'SDK'}))
    def test_reserved_removed_from_mask(self):
        p=self.profile();p['reserved']['20']='SDK';path=OUT/'reserved.json';path.write_text(json.dumps(p));generate(str(path),OUT/'reserved')
        text=(OUT/'reserved/board_config.c').read_text();self.assertIn('UINT64_C(983092)',text)
    def test_duplicate_controller(self):self.rejects(lambda p:p['spi'].append(copy.deepcopy(p['spi'][0])))
    def test_duplicate_address(self):self.rejects(lambda p:p['i2c'][0]['devices'].append({'name':'Other','address':48}))
    def test_shared_buses(self):
        p=self.profile();p['spi'][0]['devices'].append({'name':'Memory','cs':20,'clockHz':2000000,'mode':3,'bits':16});p['i2c'][0]['devices'].append({'name':'Rtc','address':104});validate(p)
    def test_cs_conflict(self):self.rejects(lambda p:p['spi'][0]['devices'].append({'name':'Memory','cs':17,'clockHz':1000000,'mode':0,'bits':8}))
    def test_no_cs_shared(self):self.rejects(lambda p:(p['spi'][0]['devices'][0].update(cs=-1),p['spi'][0]['devices'].append({'name':'Other','cs':20,'clockHz':1000000,'mode':0,'bits':8})))
    def test_simplex(self):
        p=self.profile();p['spi'][0]['miso']=None;validate(p)
    def test_aliases(self):
        p=self.profile();p['aliases']['HeaderClock']='spi.Display.sck';validate(p)
        self.rejects(lambda p:p['aliases'].update(Chain='StatusLed'))
    def test_bool_is_not_pin(self):self.rejects(lambda p:p['gpio'].update(Led=True))
    def test_unsupported_clock_flash(self):
        self.rejects(lambda p:p.update(crystalHz=16000000));self.rejects(lambda p:p.update(flashBytes=4194304))
    def test_names(self):
        for name in ['class','Led','LED','Pins','bad-name']:
            with self.subTest(name=name):self.rejects(lambda p:p['aliases'].update({name:'Led'}))
        self.rejects(lambda p:p['spi'][0].update(name='Spi'))
        self.rejects(lambda p:p['spi'][0]['devices'][0].update(name='Display'))
        self.rejects(lambda p:p['spi'][0]['devices'][0].update(name='Mode'))
        self.rejects(lambda p:p['spi'][0].update(name='BusId'))
    def test_unknown_and_missing(self):
        self.rejects(lambda p:p.update(extra=1));self.rejects(lambda p:p.pop('gpio'));self.rejects(lambda p:p['spi'][0].update(extra=1))
    def test_duplicate_json_key(self):
        path=OUT/'duplicate.json';path.write_text('{"gpio":{},"gpio":{}}')
        with self.assertRaises(ProfileError):load(path)
    def test_bad_input_writes_nothing(self):
        p=self.profile();p['gpio']['Led']=18;path=OUT/'bad.json';path.write_text(json.dumps(p));out=OUT/('reject-'+uuid.uuid4().hex)
        with self.assertRaises(ProfileError):generate(str(path),out)
        self.assertFalse(out.exists())
    def test_build_guards(self):
        directory=OUT/'guard';generate('example-rp2354a',directory)
        command=['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',str(REPO/'tooling/build-runtime-smoke.ps1'),'-BoardProfileDir',str(directory)]
        mismatch=subprocess.run([*command,'-Package','B'],stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True)
        self.assertNotEqual(mismatch.returncode,0);self.assertIn('Package disagree',mismatch.stdout)
        path=directory/'board_config.h';path.write_text(path.read_text()+'// modified',encoding='utf-8')
        changed=subprocess.run([*command,'-Package','A'],stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True)
        self.assertNotEqual(changed.returncode,0);self.assertIn('Generated board file changed',changed.stdout)
    def test_no_public_board_types(self):
        out=OUT/'no-board';generate('example-rp2354a',out)
        self.assertFalse((out/'Board.cs').exists())
        self.assertNotIn('<Compile', (out/'Board.props').read_text())
    def test_legacy_generated_file_migration(self):
        import hashlib
        out=OUT/'migration';out.mkdir();legacy=out/'Board.cs';legacy.write_bytes(b'// legacy generated\n')
        manifest={'files':{'Board.cs':hashlib.sha256(legacy.read_bytes()).hexdigest()}}
        (out/'board.manifest.json').write_text(json.dumps(manifest))
        generate('example-rp2354a',out);self.assertFalse(legacy.exists())
        legacy.write_bytes(b'// user changed\n')
        with self.assertRaises(ProfileError):generate('example-rp2354a',out)
        self.assertEqual(legacy.read_bytes(),b'// user changed\n')
    def test_deterministic_generation(self):
        out=OUT/'deterministic';generate('example-rp2354a',out);before={p.name:(p.read_bytes(),p.stat().st_mtime_ns) for p in out.iterdir()};generate('example-rp2354a',out)
        self.assertEqual(before,{p.name:(p.read_bytes(),p.stat().st_mtime_ns) for p in out.iterdir()})
if __name__=='__main__':unittest.main()
