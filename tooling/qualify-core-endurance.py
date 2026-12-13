"""Build/optionally run USB-only G491 core endurance; no external wiring required."""
import argparse
import json
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import threading
import time
import xml.etree.ElementTree as ET
import os
import datetime
ROOT=Path(__file__).resolve().parents[1]

def device_duration(seconds):
    # Independent MCU/host clocks need runtime margin, not a relaxed pass gate.
    return seconds+max(2,(seconds+49)//50)

def host_duration_passed(seconds,baseline,finished):
    return len(baseline)==1 and len(finished)==1 and finished[0]-baseline[0]>=seconds

def checkpoints(text,token,seconds):
    start=f'CORE_START token={token} seconds={seconds} '
    if text.count(start)!=1:return [],False
    text=text[text.index(start):]
    rows=[{k:int(v) for k,v in re.findall(r'(\w+)=(-?\d+)',line)}
          for line in text.splitlines() if line.startswith(f'CORE token={token} ')]
    keys={'token','round','elapsed_ms','heap','objects','free','largest','handles','pending',
          'allocations','gc','sampled_occupied_peak','stack_upper','gc_max_cycles','cpu_hz','failed','done'}
    valid=len(rows)>=2 and all(keys<=r.keys() and all(v>=0 for v in r.values()) for r in rows)
    if valid:
        valid=rows[0]['round']==0 and rows[0]['elapsed_ms']==0 and rows[-1]['done']==1 and rows[-1]['elapsed_ms']>=seconds*1000
        valid=valid and all(not r['failed'] and not r['handles'] and not r['pending'] and 0<r['stack_upper']<=16384 and r['cpu_hz']==rows[0]['cpu_hz'] and r['cpu_hz']>0 and r['largest']<=r['free'] for r in rows)
        valid=valid and all(r['heap']<=rows[0]['heap']+256 and r['objects']<=rows[0]['objects']+2 and r['largest']+512>=rows[0]['largest'] for r in rows)
        valid=valid and all(all(b[k]>=a[k] for k in ['round','elapsed_ms','allocations','gc','stack_upper','gc_max_cycles']) for a,b in zip(rows,rows[1:]))
    return rows,bool(valid)

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--sdk',required=True,type=Path);p.add_argument('--dotnet',required=True)
    p.add_argument('--output',required=True,type=Path);p.add_argument('--seconds',type=int,default=7200)
    p.add_argument('--execute',action='store_true');p.add_argument('--serial')
    a=p.parse_args();out=a.output.resolve()
    if out.exists() or out.is_relative_to(ROOT):p.error('Choose a fresh external output directory')
    if not 10<=a.seconds<=86400:p.error('--seconds must be 10..86400')
    if a.execute and not a.serial:p.error('--execute requires --serial')
    out.mkdir(parents=True)
    token=secrets.randbelow(2147483646)+1
    firmware_seconds=device_duration(a.seconds)
    report={'result':'building','seconds':a.seconds,'runToken':token,'hardwareAccessed':False,
            'externalPeripheralsExercised':False,'runtimeAbi':5,'pid':os.getpid(),
            'deviceSeconds':firmware_seconds,'startedUtc':datetime.datetime.now(datetime.timezone.utc).isoformat()}
    receipt=out/'report.json'
    def save():receipt.write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    save()
    tool=[a.dotnet,str(a.sdk.resolve()/'tools/device-tool/nilframework-device.dll')]
    def command(args,name):
        result=subprocess.run([*tool,*map(str,args)],capture_output=True,timeout=600)
        (out/(name+'.stdout')).write_bytes(result.stdout);(out/(name+'.stderr')).write_bytes(result.stderr)
        if result.returncode:raise RuntimeError(name+' failed; see saved logs')
        return json.loads(result.stdout)
    power=None
    try:
        if a.execute and os.name=='nt':
            import ctypes
            power=ctypes.WinDLL('kernel32.dll')
            power.SetThreadExecutionState.argtypes=[ctypes.c_uint32]
            power.SetThreadExecutionState.restype=ctypes.c_uint32
            if not power.SetThreadExecutionState(0x80000001):raise RuntimeError('Cannot keep the host awake during capture')
        project=out/'project'
        command(['create','--board','nucleo-g491re','--name','CoreEndurance','--output',project],'create')
        source=(ROOT/'samples/CoreEndurance/Program.cs').read_text(encoding='utf-8')
        source=source.replace('DurationSeconds = 7200','DurationSeconds = '+str(firmware_seconds)).replace('RunToken = 1;','RunToken = '+str(token)+';')
        (project/'Program.cs').write_text(source,encoding='utf-8')
        shutil.copyfile(ROOT/'samples/CoreEndurance/probe.c',project/'probe.c')
        file=project/'CoreEndurance.csproj';tree=ET.parse(file);group=tree.getroot().find('PropertyGroup')
        values={'NilFrameworkExpectedResult':'255','NilFrameworkStressGc':'true','NilFrameworkMaxMethods':'512',
                'NilFrameworkHeapBytes':'32768','NilFrameworkStackBytes':'16384'}
        for key,value in values.items():
            node=group.find(key)
            if node is None:node=ET.SubElement(group,key)
            node.text=value
        items=ET.SubElement(tree.getroot(),'ItemGroup');ET.SubElement(items,'NilFrameworkNativeSource',Include='probe.c')
        tree.write(file,encoding='utf-8',xml_declaration=True)
        built=command(['build','--project',project,'--configuration','Release','--output',out/'build'],'build')
        report.update(result='built',buildReport=str(out/'build/device-build.json'),backend=built['backendReport']);save()
        if not a.execute:return
        found=command(['detect','--project',project,'--serial',a.serial,'--verify','--connection','stlink-swd'],'detect')
        devices=[d for d in found['devices'] if d['transport']=='stlink-swd' and d['serial']==a.serial and d['mcuVerification']['status']=='compatible']
        if len(devices)!=1 or len(devices[0]['ports'])!=1:raise RuntimeError('Expected exactly one compatible ST-LINK and console')
        port=devices[0]['ports'][0]
        import serial
        lines=[];errors=[];stop=threading.Event();started=[];baseline=[];finished=[]
        with (out/'console.txt').open('w',encoding='utf-8') as log,(out/'console-timestamps.jsonl').open('w',encoding='utf-8') as timing,serial.Serial(port,115200,timeout=.1) as stream:
            stream.reset_input_buffer()
            def read():
                try:
                    while not stop.is_set():
                        line=stream.readline().decode('utf-8',errors='replace')
                        if line:
                            now=time.monotonic()
                            lines.append(line);log.write(line);log.flush()
                            timing.write(json.dumps({'monotonic':now,'utc':datetime.datetime.now(datetime.timezone.utc).isoformat(),'text':line})+'\n');timing.flush()
                            if line.startswith(f'CORE_START token={token} '):started.append(now)
                            if line.startswith(f'CORE token={token} '):
                                fields=dict(re.findall(r'(\w+)=(-?\d+)',line))
                                if fields.get('round')=='0' and fields.get('elapsed_ms')=='0':baseline.append(now)
                                if fields.get('done')=='1':finished.append(now)
                except Exception as error:errors.append(str(error))
            thread=threading.Thread(target=read,daemon=True);thread.start()
            try:
                report['hardwareAccessed']=True
                report['load']=command(['flash','--report',out/'build/device-build.json','--serial',a.serial,'--connection','stlink-swd','--execute'],'flash')
                report.update(result='running',port=port);save()
                deadline=time.monotonic()+firmware_seconds+180;next_report=0
                while time.monotonic()<deadline:
                    text=''.join(lines)
                    marker=f'CORE_START token={token} seconds={firmware_seconds} '
                    qualified=text[text.index(marker):] if marker in text else ''
                    if errors or 'NilFramework C#/GC result=' in qualified:break
                    if started and time.monotonic()>=next_report:
                        report['latestCheckpoint']=next((line.strip() for line in reversed(lines) if line.startswith(f'CORE token={token} ')),None)
                        report['liveObservedSeconds']=time.monotonic()-baseline[0] if len(baseline)==1 else None
                        save();next_report=time.monotonic()+10
                    time.sleep(.2)
            finally:
                stop.set();thread.join(2)
        text=''.join(lines);rows,valid=checkpoints(text,token,firmware_seconds)
        wall=finished[0]-baseline[0] if len(baseline)==1 and len(finished)==1 else 0
        marker=f'CORE_START token={token} seconds={firmware_seconds} '
        qualified=text[text.index(marker):] if marker in text else ''
        firmware_passed='NilFramework C#/GC result=255 status=0' in qualified
        duration_passed=host_duration_passed(a.seconds,baseline,finished)
        success=valid and not errors and firmware_passed and duration_passed
        report.update(result='pass' if success else 'fail',checkpoints=rows,readerErrors=errors,observedSeconds=wall,
                      validation={'deviceCheckpoints':valid,'firmwareResult':firmware_passed,'hostDuration':duration_passed})
        save()
        if not success:raise RuntimeError('Physical endurance did not satisfy completion/resource or duration checks')
    except Exception as error:
        report.update(result='fail',error=str(error));save();raise
    finally:
        if power is not None:power.SetThreadExecutionState(0x80000000)

if __name__=='__main__':main()
