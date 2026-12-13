"""Run the C# device tool (tooling/NilFramework.Device) from development scripts.

The tool is published once per source state into the NilFramework cache: build output
inside the checkout would change the SDK identity and make existing builds stale.
"""
import hashlib,json,os,subprocess,threading
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
_lock=threading.Lock();_published=None

def cache_root():
    return Path(os.environ.get('NILFRAMEWORK_CACHE') or Path(os.environ.get('LOCALAPPDATA',Path.home()/'.cache'))/'NilFramework')

def program(dotnet='dotnet'):
    """The published tool, built when its sources changed."""
    global _published
    with _lock:
        if _published:return _published
        source=ROOT/'tooling/NilFramework.Device';digest=hashlib.sha256()
        for path in sorted(p for p in source.iterdir() if p.suffix in ('.cs','.csproj','.json')):digest.update(path.name.encode());digest.update(path.read_bytes())
        destination=cache_root()/'device-tool'/digest.hexdigest()[:20];file=destination/'nilframework-device.dll'
        if not file.is_file():
            result=subprocess.run([dotnet,'publish',str(source),'-c','Release','--nologo','-p:UseAppHost=false','--artifacts-path',str(destination)+'-build','-o',str(destination)],capture_output=True,text=True,encoding='utf-8',errors='replace')
            if result.returncode:raise ValueError('The device tool did not build: '+(result.stdout+result.stderr)[-2000:])
        _published=file;return file

def command(*arguments,dotnet='dotnet'):
    return [dotnet,str(program(dotnet)),*map(str,arguments)]

def run(*arguments,dotnet='dotnet',timeout=3600):
    """One command of the tool; its JSON result, or ValueError with the tool's message."""
    result=subprocess.run(command(*arguments,dotnet=dotnet),capture_output=True,text=True,encoding='utf-8',errors='replace',env={**os.environ,'NILFRAMEWORK_ROOT':str(ROOT)},timeout=timeout)
    try:return json.loads(result.stdout)
    except ValueError:
        try:message=json.loads(result.stderr.strip().splitlines()[-1])['message']
        except (ValueError,IndexError,KeyError):message=(result.stderr or result.stdout)[-2000:]
        raise ValueError(message)
