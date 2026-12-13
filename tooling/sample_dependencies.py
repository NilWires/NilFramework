"""Explicit source substitutions for Samples dependencies, never NuGet/MSBuild execution.

These are compatibility probes against pinned driver revisions, not a claim of
binary compatibility with the versions named in the original nfproj.
"""
import json
import hashlib
from pathlib import Path
from pinned_sources import materialize

def prepare_sources(assembly,sources,output):
    """Explicit qualification repair in an external copy, never in locked inputs.

    TestFramework 3.0.80 predates nanoFramework.System.IO. Its two System.Console
    expressions otherwise bind to that namespace when compiled against a modern
    complete reference surface. Keep both actual core type identities and log
    the exact two syntax-only repairs; no assertion body is replaced.
    """
    if assembly=='NilFramework.Net.Http':
        from http_sources import prepare
        return prepare(sources,output)
    if assembly=='nanoFramework.Json':
        from json_sources import prepare
        return prepare(sources,output,Path(__file__).resolve().parents[1])
    result=[];adjustments=[]
    for source in sources:
        source=Path(source)
        if assembly=='nanoFramework.TestFramework' and source.name=='OutputHelper.cs':
            original=source.read_bytes();text=original.decode('utf-8-sig')
            if text.count('System.Console.')!=2 or 'global::System.Console.' in text:
                raise ValueError('Unexpected locked TestFramework OutputHelper contract')
            target=Path(output)/'OutputHelper.cs';target.parent.mkdir(parents=True,exist_ok=True)
            target.write_text(text.replace('System.Console.','global::System.Console.'),encoding='utf-8')
            adjustments.append({'original':str(source),'compiled':str(target),'originalSha256':hashlib.sha256(original).hexdigest(),'compiledSha256':hashlib.sha256(target.read_bytes()).hexdigest(),'replacements':2,'change':'qualify global::System.Console; original input untouched, assertion logic unchanged'})
            result.append(str(target))
        else:result.append(str(source))
    return result,adjustments

MODULES = {
    'nanoFramework.Json': ('nanoframework-json.lock.json','nanoFramework.Json/'),
    'System.Net.Http': ('nanoframework-http-client.lock.json','nanoFramework.System.Net.Http/Http/'),
    'nanoFramework.Logging': ('nanoframework-logging.lock.json','nanoFramework.Logging/'),
    'nanoFramework.Logging.Serial': ('nanoframework-logging.lock.json','nanoFramework.Logging.Serial/'),
    'nanoFramework.Logging.Stream': ('nanoframework-logging.lock.json','nanoFramework.Logging.Stream/'),
    'NF.AwesomeLib': ('samples-interop.lock.json', 'samples/Interop/awesome-library/'),
    'nanoFramework.TestFramework': ('nanoframework-testframework.lock.json', ['source/TestFramework/','source/TestFrameworkShared/']),
    'Iot.Device.Button': ('nanoframework-events.lock.json', 'devices/Button/'),
    'Iot.Device.ServoMotor': ('nanoframework-rtc-servo.lock.json', 'devices/ServoMotor/'),
    'Iot.Device.At24cxx': ('nanoframework-audit.lock.json', 'devices/At24cxx/'),
    'Iot.Device.Mcp3xxx': ('nanoframework-audit.lock.json', 'devices/Mcp3xxx/'),
    'Iot.Device.Relay4': ('nanoframework-audit.lock.json', 'devices/Relay4/'),
    'Iot.Device.Buzzer': ('nanoframework-buzzer-am2320.lock.json', 'devices/Buzzer/'),
    'Iot.Device.Am2320': ('nanoframework-buzzer-am2320.lock.json', 'devices/Am2320/'),
    'System.Device.Model': ('nanoframework-hcsr04.lock.json', 'devices/System.Device.Model/'),
    'nanoFramework.UnitsNet.Frequency': ('nanoframework-buzzer-am2320.lock.json', ['nanoFramework.UnitsNet/GeneratedCode/Quantities/Frequency.g.cs','nanoFramework.UnitsNet/GeneratedCode/Units/FrequencyUnit.g.cs']),
    'nanoFramework.UnitsNet.Temperature': ('nanoframework-bmp280.lock.json', ['nanoFramework.UnitsNet/GeneratedCode/Quantities/Temperature.g.cs','nanoFramework.UnitsNet/GeneratedCode/Units/TemperatureUnit.g.cs']),
    'nanoFramework.UnitsNet.RelativeHumidity': ('nanoframework-bmp280.lock.json', ['nanoFramework.UnitsNet/GeneratedCode/Quantities/RelativeHumidity.g.cs','nanoFramework.UnitsNet/GeneratedCode/Units/RelativeHumidityUnit.g.cs']),
    'Iot.Device.Hcsr04': ('nanoframework-hcsr04.lock.json', 'devices/Hcsr04/'),
    'Iot.Device.Multiplexing': ('nanoframework-shiftregister.lock.json', 'devices/Multiplexing/'),
    'Iot.Device.ShiftRegister': ('nanoframework-shiftregister.lock.json', 'devices/ShiftRegister/'),
    'Iot.Device.Sn74hc595': ('nanoframework-shiftregister.lock.json', 'devices/Sn74hc595/'),
    'Iot.Device.Ssd13xx': ('nanoframework-ssd1306.lock.json', 'devices/Ssd13xx/'),
    'Iot.Device.Bmxx80': ('nanoframework-bmp280.lock.json', 'devices/Bmxx80/'),
    'Iot.Device.WeatherHelper': ('nanoframework-bmp280.lock.json', 'devices/WeatherHelper/'),
    'Iot.Device.Ads1115': ('nanoframework-events.lock.json', 'devices/Ads1115/'),
    'Iot.Device.Bh1750fvi': ('nanoframework-events.lock.json', 'devices/Bh1750fvi/'),
    'Iot.Device.Rtc': ('nanoframework-rtc-servo.lock.json', ['devices/Rtc/','devices/NumberHelper/NumberHelper.cs']),
}
for quantity,lock in [('Duration','nanoframework-bmp280.lock.json'),('ElectricResistance','nanoframework-bmp280.lock.json'),('Length','nanoframework-hcsr04.lock.json'),('Pressure','nanoframework-bmp280.lock.json'),('ElectricPotential','nanoframework-events.lock.json'),('Illuminance','nanoframework-events.lock.json')]:
    MODULES['nanoFramework.UnitsNet.'+quantity]=(lock,['nanoFramework.UnitsNet/GeneratedCode/Quantities/'+quantity+'.g.cs','nanoFramework.UnitsNet/GeneratedCode/Units/'+quantity+'Unit.g.cs'])
REQUIRES = {
    'nanoFramework.Logging.Serial':['nanoFramework.Logging'],
    'nanoFramework.Logging.Stream':['nanoFramework.Logging'],
    'Iot.Device.Buzzer': ['System.Device.Model'],
    'Iot.Device.Am2320': ['System.Device.Model','nanoFramework.UnitsNet.Temperature','nanoFramework.UnitsNet.RelativeHumidity'],
    'Iot.Device.Hcsr04': ['System.Device.Model','nanoFramework.UnitsNet.Length'],
    'Iot.Device.ShiftRegister': ['Iot.Device.Multiplexing'],
    'Iot.Device.Sn74hc595': ['Iot.Device.ShiftRegister'],
    'Iot.Device.Bmxx80': ['System.Device.Model','Iot.Device.WeatherHelper',*['nanoFramework.UnitsNet.'+q for q in ['Temperature','Pressure','RelativeHumidity','ElectricResistance','Duration','Length']]],
    'Iot.Device.WeatherHelper': ['nanoFramework.UnitsNet.Temperature','nanoFramework.UnitsNet.Pressure','nanoFramework.UnitsNet.RelativeHumidity','nanoFramework.UnitsNet.Length'],
    'Iot.Device.Ads1115': ['System.Device.Model','nanoFramework.UnitsNet.ElectricPotential'],
    'Iot.Device.Bh1750fvi': ['System.Device.Model','nanoFramework.UnitsNet.Illuminance'],
    'Iot.Device.Rtc': ['System.Device.Model','nanoFramework.UnitsNet.Temperature'],
}


def resolve(references, locks, cache, offline=False):
    result = []
    selected={r.split(',')[0].strip() for r in references if r}
    pending=list(selected)
    while pending:
        for dependency in REQUIRES.get(pending.pop(),[]):
            if dependency not in selected:selected.add(dependency);pending.append(dependency)
    for assembly in sorted(selected):
        if assembly not in MODULES:
            continue
        filename, prefix = MODULES[assembly]
        prefixes=[prefix] if isinstance(prefix,str) else prefix
        lock = json.loads((locks / filename).read_text(encoding='utf-8'))
        repos = []
        for repo in lock['repositories']:
            files = [f for f in repo['files'] if
                     (any(f['path'].startswith(p) for p in prefixes) and f['path'].endswith('.cs')) or
                     f['path'] == repo.get('licensePath')]
            if any(f['path'].endswith('.cs') for f in files):
                repos.append({**repo, 'files': files})
        if not repos:
            raise ValueError('Missing locked dependency sources: ' + assembly)
        sources = materialize({'repositories': repos}, cache, offline)
        if assembly=='NF.AwesomeLib':
            # Preserve its native version metadata; generic dependency probes omit AssemblyInfo.
            sources += [(cache/repo['id']/f['path']).resolve() for repo in repos for f in repo['files'] if f['path'].endswith('/Properties/AssemblyInfo.cs')]
        result.append({'assembly': 'NilFramework.Net.Http' if assembly=='System.Net.Http' else assembly, 'sourceReference':assembly,'referenceProvider':assembly=='System.Net.Http', 'lock': filename, 'repositories': repos,
                       'requires': REQUIRES.get(assembly,[]),
                       'sources': [str(p) for p in sources],
                       'substitution': 'pinned source revision; original package binary not used'})
    return result
