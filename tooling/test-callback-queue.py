"""SPSC native completion -> owned copies -> owner C# callback on ARM/x64."""
import argparse,json
from pathlib import Path
from interop_models import REPO,run,model
def main():
    p=argparse.ArgumentParser(description=__doc__)
    for n in ['output','llvm-bin','arm-toolchain']:p.add_argument('--'+n,type=Path,required=True)
    p.add_argument('--sanitize',action='store_true');p.add_argument('--dotnet',required=True);p.add_argument('--native-compiler',choices=['clang','gcc'],default='clang');a=p.parse_args();out=a.output.resolve()
    if out.is_relative_to(REPO):p.error('Outputs must stay outside checkout')
    out.mkdir(parents=True,exist_ok=True)
    run([a.dotnet,'build',REPO/'samples/QueuedCallbacks/QueuedCallbacks.csproj','-c','Debug','--nologo','-p:ArtifactsPath='+str(out/'managed')],out/'managed.log')
    compiler=REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll';checks=[]
    for arch in ['arm','host']:
        for opt in ['0','2']:
            folder=out/(arch+'-O'+opt);folder.mkdir(exist_ok=True);ir=folder/'QueuedCallbacks.ll'
            command=[a.dotnet,compiler,out/'managed/bin/QueuedCallbacks/debug/QueuedCallbacks.dll','NilFramework.Samples.QueuedCallbacks.Program.Main',ir,'--objects='+('arm32' if arch=='arm' else 'host64')]
            if opt=='2':command+=['--optimize']
            run(command,folder/'aot.log');checks.append(model(a,folder,ir,[REPO/'samples/QueuedCallbacks/native.c',REPO/'tests/interop/queue_start.c'],entry='run_queue',arch=arch,opt=opt))
            print('PASS queued callbacks',arch,'O'+opt,flush=True)
    report={'result':'pass','hardwareValidated':False,'nativeArmCompiler':a.native_compiler,'undefinedBehaviorTraps':a.sanitize,'hostThreadedEventsPerRun':1000,'checks':checks,
            'contracts':['native-only producer with deliberately unreadable context','deep-copy UTF-8/nested structs and poisoned borrowed source','owner-context delivery and GC','bounded full/oversize and recovery','unsubscribe/stale token','exception and OOM boundary with recovery','clear/cancel, busy/reentry, wrong context and pending exception','32-bit ring counter wrap, signature rejection, no leaked handles/roots/objects'],
            'limits':['one producer and one owner consumer','void-result RegisterMarshalled callbacks','stop producers before clear/deinit/context teardown','Task integration tested separately by test-tasks.py; no managed entry from IRQ']}
    (out/'report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(json.dumps(report,indent=2))
if __name__=='__main__':main()
