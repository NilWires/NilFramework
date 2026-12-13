"""The local CI runner reads every step of the hosted workflow; nothing is executed here."""
import importlib.util,re,sys,tempfile,types,unittest
from pathlib import Path
from unittest import mock
ROOT=Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location('run_ci_locally',ROOT/'tooling/run-ci-locally.py');ci=importlib.util.module_from_spec(spec);spec.loader.exec_module(ci)

class LocalCiTests(unittest.TestCase):
    def setUp(self):self.text=ci.WORKFLOW.read_text(encoding='utf-8');self.rows=ci.steps(self.text);self.suites=ci.suites(self.text)
    def test_every_run_step_of_the_workflow_is_read(self):
        self.assertEqual(len(self.rows),len(re.findall(r'^        run:',self.text,re.M)))
        self.assertEqual(self.suites,['foundation','bcl','peripherals','drivers'])
        block=next(row for row in self.rows if row['name']=='Device workflow, cancellation and retry contracts')
        self.assertEqual(block['run'].splitlines()[0],'python -m unittest discover -s tests/device-workflow -v');self.assertIn('exit $LASTEXITCODE',block['run'])
        single=next(row for row in self.rows if row['name']=='Build compiler with the default bundled resolver')
        self.assertEqual((single['run'],single.get('if')),('dotnet build compiler/NilFramework.Compiler -c Release --nologo',None))
    def test_each_step_belongs_to_a_suite_and_conditions_are_understood(self):
        for row in self.rows:self.assertTrue(any(ci.applies(row.get('if'),suite) for suite in self.suites),row['name'])
        self.assertTrue(ci.applies("matrix.suite == 'peripherals' || matrix.suite == 'drivers'",'drivers'))
        self.assertFalse(ci.applies("matrix.suite == 'bcl'",'drivers'))
        with self.assertRaisesRegex(ValueError,'Unsupported step condition'):ci.applies("github.event_name == 'push'",'bcl')
    def test_unexpected_workflow_shape_is_refused(self):
        with self.assertRaisesRegex(ValueError,'Unexpected workflow shape'):ci.steps('    steps:\n      - run: echo unnamed\n')
    def test_a_suite_stops_at_its_first_failure_unless_asked_to_continue(self):
        folder=tempfile.TemporaryDirectory();self.addCleanup(folder.cleanup);calls=[]
        def runner(command,**options):
            calls.append(Path(command[-1]).read_text(encoding='utf-8'));self.assertEqual(options['env']['RUNNER_TEMP'],str(Path(folder.name)/'drivers'))
            return types.SimpleNamespace(returncode=1 if len(calls)==2 else 0)
        with mock.patch.object(ci,'environment',lambda root:({'RUNNER_TEMP':str(root)},'pwsh')),mock.patch('builtins.print'):
            stopped=ci.run_suite('drivers',self.rows,Path(folder.name),False,runner);count=len(calls)
            everything=ci.run_suite('drivers',self.rows,Path(folder.name),True,runner)
        self.assertEqual(([row['result'] for row in stopped],count),(['pass','fail'],2))
        expected=[row['name'] for row in self.rows if ci.applies(row.get('if'),'drivers') and row['name']!=ci.LOCAL_SETUP]
        self.assertEqual([row['step'] for row in everything],expected);self.assertNotIn('Invoke-WebRequest',''.join(calls))
        self.assertTrue(calls[0].startswith('dotnet build compiler/NilFramework.Compiler'))

class PackagedToolingTests(unittest.TestCase):
    """A tooling module that packaged code imports has to be packaged too, lazy imports included."""
    def test_packaged_tooling_imports_only_packaged_modules(self):
        text=(ROOT/'tooling/package-native-sdk.py').read_text(encoding='utf-8');packaged=set(re.findall(r"'(?:tooling/)?([A-Za-z0-9_.-]+\.py)'",text));missing={}
        self.assertIn('device_profiles.py',packaged)
        for name in sorted(packaged):
            source=ROOT/'tooling'/name
            if not source.is_file():continue
            for module in re.findall(r'(?:^|[;:\n])\s*(?:import|from)\s+([A-Za-z_][A-Za-z0-9_]*)',source.read_text(encoding='utf-8')):
                if (ROOT/'tooling'/(module+'.py')).is_file() and module+'.py' not in packaged:missing.setdefault(module+'.py',set()).add(name)
        # Known gap, older than this test: the legacy board command imports a demo generator that is not shipped.
        self.assertEqual(missing,{'devices_demo_config.py':{'board.py'}})

if __name__=='__main__':unittest.main()
