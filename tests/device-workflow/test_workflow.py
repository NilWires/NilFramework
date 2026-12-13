import copy,json,os,sys,tempfile,unittest,uuid,hashlib,zipfile,subprocess,struct
from pathlib import Path
from unittest.mock import patch
ROOT=Path(__file__).resolve().parents[2];sys.path.insert(0,str(ROOT/'tooling'))
import device_profiles as profiles

class WorkflowTests(unittest.TestCase):
    def setUp(self):
        self.root=Path(os.environ.get('RUNNER_TEMP') or tempfile.gettempdir())/'nilframework-workflow-tests'/uuid.uuid4().hex;self.root.mkdir(parents=True)
        self.env=patch.dict(os.environ,{'NILFRAMEWORK_CACHE':str(self.root/'cache')});self.env.start()
    def tearDown(self):self.env.stop()
    def test_all_builtin_profiles(self):
        # The public copy of the repository lacks the profiles that tooling/public-export.json hides.
        rules=Path(__file__).resolve().parents[2]/'tooling/public-export.json'
        hidden=set(json.loads(rules.read_text(encoding='utf-8'))['hiddenBoards']) if rules.is_file() else set()
        rows=profiles.index()['profiles'];self.assertEqual(len({row['id'] for row in rows}-hidden),10)
        self.assertIn('stm32h743-dev',{row['id'] for row in rows})
        for row in rows:self.assertEqual(profiles.sha(profiles.select(row['id'],row['version'],row['revision'])),row['sha256'])
    def test_public_board_selection(self):
        rows=profiles.selectable()
        self.assertEqual({r['id'] for r in rows},{'nucleo-g491re','olimex-rp2350-pico2-xl','raspberry-pi-pico-2','esp32-c6-devkitc-1-n8'})
        self.assertEqual(len(rows),4)
        self.assertEqual(next(r['version'] for r in rows if r['id']=='esp32-c6-devkitc-1-n8'),'1.1.0')
        self.assertEqual(next(r['version'] for r in rows if r['id']=='nucleo-g491re'),'1.1.0')
        pico=profiles.select('raspberry-pi-pico-2')
        self.assertEqual(pico['memory']['flashBytes'],4194304)
        self.assertEqual(pico['hardware']['package'],'A')

    def test_legacy_catalog_does_not_reintroduce_development_boards(self):
        catalog=self.root/'catalog';catalog.mkdir()
        data=profiles.index();data.pop('selectable')
        (catalog/'index.json').write_bytes(profiles.canonical(data))
        self.assertEqual({r['id'] for r in profiles.selectable(catalog)},{r['id'] for r in profiles.selectable()})
        data['selectable']=['esp32-c6-devkitc-1-n8']
        (catalog/'index.json').write_bytes(profiles.canonical(data))
        self.assertEqual([r['id'] for r in profiles.selectable(catalog)],['esp32-c6-devkitc-1-n8'])
        data['selectable']=[{}]
        (catalog/'index.json').write_bytes(profiles.canonical(data))
        with self.assertRaises(ValueError):profiles.selectable(catalog)

    def test_registry_rejects_windows_escape_paths(self):
        catalog=self.root/'malicious';catalog.mkdir()
        row=dict(profiles.index()['profiles'][0])
        for path in ['D:dir/profile.json','/profile.json','../profile.json','profiles/../profile.json','profiles/x.json:stream','profiles/con.json','profiles/x./profile.json','profiles/x\\profile.json']:
            with self.subTest(path=path):
                row['path']=path
                (catalog/'index.json').write_bytes(profiles.canonical({'format':1,'profiles':[row]}))
                with self.assertRaisesRegex(ValueError,'Unsafe profile path'):profiles.index(catalog)

    def test_backend_code_in_profile_rejected(self):
        p=profiles.select('nucleo-g491re');p['hardware']['spi']['instance']='SPI1); system("bad")'
        with self.assertRaises(ValueError):profiles.check(p)
if __name__=='__main__':unittest.main()
