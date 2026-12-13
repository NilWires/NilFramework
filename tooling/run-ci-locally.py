"""Run the hosted CI suites on this computer, from the workflow file itself.

The steps are read from .github/workflows/core-framework.yml, so the local run
cannot drift from the hosted one. Differences that remain: this computer is
not a clean machine (installed tools and caches can hide a missing input), the
pinned LLVM is taken from the local installation instead of being downloaded,
and nothing is uploaded.

    python tooling/run-ci-locally.py                    all suites, one after another
    python tooling/run-ci-locally.py --suite foundation
"""
import argparse,importlib.util,json,os,re,shutil,subprocess,sys,tempfile,time
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1];WORKFLOW=ROOT/'.github/workflows/core-framework.yml'
LOCAL_SETUP='Prepare pinned LLVM and CPU-model dependency'  # Replaced by the local installation.

def steps(text):
    """Named run steps of the single job: name, condition, script."""
    body=text[text.index('    steps:\n'):].splitlines()[1:];found=[];current=None;index=0
    while index<len(body):
        line=body[index];index+=1
        if line.startswith('      - '):
            current={};found.append(current);line='        '+line[8:]
        if current is None or not line.strip():continue
        match=re.fullmatch(r'        ([a-z-]+):\s*(.*)',line)
        if not match:continue  # Nested settings of an action step.
        key,value=match[1],match[2]
        if key=='run' and value=='|':
            block=[]
            while index<len(body) and (body[index].startswith('          ') or not body[index].strip()):block.append(body[index][10:]);index+=1
            # YAML takes the indentation of a block from its first line; a later line with less ends the block and breaks the file.
            first=next((line for line in block if line.strip()),'')
            if first.startswith(' '):raise ValueError('The first line of a run block must be indented by ten spaces: '+first.strip()[:60])
            value='\n'.join(block)
        current[key]=value
    rows=[row for row in found if 'run' in row]
    if not rows or any('name' not in row or row.get('shell')!='pwsh' for row in rows):raise ValueError('Unexpected workflow shape: every run step needs a name and the pwsh shell')
    # This reader is more forgiving than YAML: a plain name with ': ' or ' #' in it runs here and makes the workflow file invalid on GitHub.
    for row in found:
        name=row.get('name','')
        if name[:1] not in ('"',"'") and (': ' in name or ' #' in name or name.endswith(':')):raise ValueError('Step name is not valid plain YAML, quote it or reword it: '+name)
    return rows

def suites(text):
    match=re.search(r'suite:\s*\[([^\]]+)\]',text)
    if not match:raise ValueError('The workflow declares no suite matrix')
    return [name.strip() for name in match[1].split(',')]

def applies(condition,suite):
    """Evaluate the only condition form the workflow uses: matrix.suite == 'x' joined by ||."""
    if not condition:return True
    names=[]
    for part in condition.split('||'):
        match=re.fullmatch(r"\s*matrix\.suite == '([a-z]+)'\s*",part)
        if not match:raise ValueError('Unsupported step condition: '+condition)
        names.append(match[1])
    return suite in names

def environment(root):
    """What the hosted setup steps provide: dotnet, Python with the CPU model, pinned LLVM."""
    env=dict(os.environ);dotnet=shutil.which('dotnet');shell=shutil.which('pwsh')
    if not dotnet or not shell:raise ValueError('dotnet and PowerShell 7 (pwsh) must be on PATH')
    if importlib.util.find_spec('unicorn') is None:raise ValueError('Run this with a Python that has the CPU model package: pip install unicorn==2.1.4')
    llvm=env.get('LLVM_BIN')
    if not llvm:
        saved=Path(os.environ.get('NILFRAMEWORK_CACHE') or Path(os.environ.get('LOCALAPPDATA',Path.home()/'.cache'))/'NilFramework')/'tools.json'
        llvm=json.loads(saved.read_text(encoding='utf-8')).get('llvm-bin') if saved.is_file() else None
    if not llvm or not (Path(llvm)/'clang.exe').is_file():raise ValueError('The pinned LLVM is not installed; run: nilframework-device install-llvm --output <new folder>, or prepare-tools')
    # The steps call plain `python`; it has to be the interpreter that runs this script.
    env.update(LLVM_BIN=str(llvm),RUNNER_TEMP=str(root),DOTNET_ROOT=env.get('DOTNET_ROOT') or str(Path(dotnet).resolve().parent),PATH=str(Path(sys.executable).parent)+os.pathsep+env['PATH'])
    return env,shell

def run_suite(suite,rows,output,keep_going,runner=subprocess.run):
    root=output/suite
    def writable(function,path,error):
        # Git marks pack files read-only, which stops their removal on Windows.
        os.chmod(path,0o700);function(path)
    if root.exists():shutil.rmtree(root,onexc=writable)
    (root/'logs').mkdir(parents=True);env,shell=environment(root);results=[]
    for number,row in enumerate(row for row in rows if applies(row.get('if'),suite) and row['name']!=LOCAL_SETUP):
        script=root/'logs'/('%02d.ps1'%number);log=script.with_suffix('.log');script.write_text(row['run']+'\nexit $LASTEXITCODE\n',encoding='utf-8');began=time.monotonic()
        with log.open('w',encoding='utf-8') as stream:code=runner([shell,'-NoProfile','-NonInteractive','-File',str(script)],cwd=ROOT,env=env,stdout=stream,stderr=subprocess.STDOUT).returncode
        results.append({'step':row['name'],'result':'pass' if code==0 else 'fail','seconds':round(time.monotonic()-began,1),'log':str(log)})
        print('%-4s %7.1fs  %s / %s'%('ok' if code==0 else 'FAIL',results[-1]['seconds'],suite,row['name']),flush=True)
        if code and not keep_going:break
    return results

def main():
    parser=argparse.ArgumentParser(description=__doc__,formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--suite',action='append',help='Suite to run; repeat for several. Default: all.')
    parser.add_argument('--output',type=Path,default=Path(tempfile.gettempdir())/'nilframework-ci',help='Work directory; each suite directory is emptied first.')
    parser.add_argument('--keep-going',action='store_true',help='Continue a suite after a failed step.')
    parser.add_argument('--list',action='store_true',help='Print the steps of each suite and run nothing.')
    a=parser.parse_args();text=WORKFLOW.read_text(encoding='utf-8');rows=steps(text);known=suites(text);chosen=a.suite or known
    for name in chosen:
        if name not in known:parser.error('Unknown suite '+name+'; the workflow has '+', '.join(known))
    if a.list:
        for name in chosen:print(name+':\n'+''.join('  '+row['name']+'\n' for row in rows if applies(row.get('if'),name) and row['name']!=LOCAL_SETUP),end='')
        return 0
    output=a.output.resolve()
    if output.is_relative_to(ROOT):parser.error('Use a work directory outside the repository')
    head=subprocess.run(['git','rev-parse','HEAD'],cwd=ROOT,capture_output=True,text=True).stdout.strip()
    dirty=bool(subprocess.run(['git','status','--porcelain'],cwd=ROOT,capture_output=True,text=True).stdout.strip())
    report={'format':1,'commit':head,'uncommittedChanges':dirty,'machine':'local, not clean','suites':{}}
    for name in chosen:report['suites'][name]=run_suite(name,rows,output,a.keep_going)
    failed=[name for name,results in report['suites'].items() if any(row['result']!='pass' for row in results)]
    report['result']='fail' if failed else 'pass';(output/'report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    print(('FAILED: '+', '.join(failed) if failed else 'All selected suites passed')+' at '+head[:7]+(' with uncommitted changes' if dirty else '')+'; report: '+str(output/'report.json'))
    return 1 if failed else 0

if __name__=='__main__':
    try:raise SystemExit(main())
    except ValueError as error:raise SystemExit(str(error))
