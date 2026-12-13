"""Build the G491 C# peripheral qualification; flash only with --execute and a serial."""
import argparse,json,re,shutil,secrets,time,xml.etree.ElementTree as ET
from pathlib import Path
from device_profiles import ROOT,canonical
from device_tool import run as device_tool

def probe(found,serial):
    """The one ST-LINK with this serial number, and its serial port."""
    rows=[d for d in found['devices'] if d['transport']=='stlink-swd' and d['match']!='mismatch' and d['serial'].lower()==serial.lower()]
    if len(rows)!=1 or len(rows[0].get('ports',[]))!=1:raise ValueError('Expected exactly one ST-LINK with serial '+serial+' and one serial port')
    return rows[0],rows[0]['ports'][0]

def console_for_build(text,token):
    marker='G491 stage=1 a=0 b='+str(token)+' '
    start=text.find(marker)
    return text[start:] if start>=0 else ''

def console_passed(text,token):
    qualified=console_for_build(text,token)
    end=qualified.find('G491 stage=99 a=255 b=0 ')
    return end>=0 and 'NilFramework C#/GC result=255 status=0' in qualified[end:]

def soak_snapshots(text,token,minimum_milliseconds=900000):
    qualified=console_for_build(text,token)
    snapshots=[{k:int(v) for k,v in re.findall(r'(\w+)=(-?\d+)',line)} for line in qualified.splitlines() if line.startswith('G491 soak ')]
    keys={'round','elapsed_ms','heap','objects','free','largest','handles','continuations','allocations','gc','failed'}
    valid=len(snapshots)>=2 and qualified.count('G491 stage=1 a=0 b='+str(token)+' ')==1
    valid=valid and all(keys<=s.keys() and all(v>=0 for v in s.values()) for s in snapshots)
    if valid:
        valid=snapshots[0]['round']==0 and snapshots[0]['elapsed_ms']==0 and snapshots[-1]['elapsed_ms']>=minimum_milliseconds
        valid=valid and all(s['failed']==0 and s['handles']==0 and s['continuations']==0 and s['largest']<=s['free'] for s in snapshots)
        valid=valid and all(all(b[k]>=a[k] for k in ['round','elapsed_ms','allocations','gc']) for a,b in zip(snapshots,snapshots[1:]))
    return snapshots,bool(valid)

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output',required=True,type=Path)
    parser.add_argument('--test',choices=['led','button','irq','uart','spi','recovery','analog','i2c','gy273','soak','coexistence','i2cfault','i2cstuck','uarterror','loader','ads1115','adsirq'],default='led')
    parser.add_argument('--duration-seconds',type=int,default=1800,help='Coexistence soak duration; 1 through 86400 seconds')
    parser.add_argument('--serial')
    parser.add_argument('--peer-port',help='COM port of the external 3.3 V USB-UART adapter wired to PA10 (uarterror only)')
    parser.add_argument('--execute',action='store_true')
    parser.add_argument('--resume',action='store_true',help='Reuse a verified build for the same test')
    args=parser.parse_args();out=args.output.resolve()
    if not 1<=args.duration_seconds<=86400:parser.error('Duration must be 1 through 86400 seconds')
    if out.is_relative_to(ROOT) or out.exists() and not args.resume:parser.error('Use a fresh external output directory, or --resume')
    if args.execute and not args.serial:parser.error('--execute requires the selected ST-LINK serial')
    if args.execute and args.test=='uarterror' and not re.fullmatch(r'COM[0-9]+',args.peer_port or ''):parser.error('uarterror requires --peer-port COMn')
    out.mkdir(parents=True,exist_ok=True);report={'result':'building','test':args.test,'hardwareAccessed':False,'runtimeAbi':5}
    if args.test=='coexistence':report['durationSeconds']=args.duration_seconds
    receipt=out/'qualification.json'
    try:
        folder=out/'project'
        if args.resume:
            previous=json.loads(receipt.read_text(encoding='utf-8'))
            if previous.get('test')!=args.test:raise ValueError('Cannot resume a different test')
            if args.test=='coexistence' and previous.get('durationSeconds')!=args.duration_seconds:raise ValueError('Cannot resume a different soak duration')
            if not previous.get('runToken'):raise ValueError('This build predates console identity checks; use a fresh output')
            report['runToken']=previous['runToken']
            result=device_tool('verify','--report',out/'build/device-build.json')['report']
        else:
            device_tool('create','--output',folder,'--name','G491Qualification','--board','nucleo-g491re')
            sample=ROOT/'samples/NucleoG491Hardware'
            shutil.copy2(sample/'trace.c',folder/'trace.c')
            source=(sample/'Program.cs').read_text(encoding='utf-8')
            if args.test=='coexistence':source=source.replace('CoexistenceSeconds = 1800','CoexistenceSeconds = '+str(args.duration_seconds))
            if source.count('Trace(1, 0, 0);')!=1:raise ValueError('Qualification boot marker changed')
            report['runToken']=secrets.randbelow(2147483646)+1
            (folder/'Program.cs').write_text(source.replace('Trace(1, 0, 0);','Trace(1, 0, '+str(report['runToken'])+');'),encoding='utf-8')
            tree=ET.parse(sample/'NucleoG491Hardware.csproj');group=tree.getroot().find('PropertyGroup')
            group.find('NilFrameworkRoot').text=str(ROOT)
            group.find('QualificationTest').text=args.test.title()
            if args.test in ['ads1115','adsirq']:
                from sample_dependencies import resolve
                dependencies=resolve(['Iot.Device.Ads1115'],ROOT/'tests/compatibility',out/'sources')
                (out/'source-dependencies.json').write_text(json.dumps(dependencies,indent=2),encoding='utf-8')
                items=ET.SubElement(tree.getroot(),'ItemGroup')
                for dependency in dependencies:
                    for source in dependency['sources']:ET.SubElement(items,'Compile',Include=source)
            tree.write(folder/'G491Qualification.csproj',encoding='utf-8',xml_declaration=True)
            result=device_tool('build','--project',folder,'--output',out/'build','--configuration','Release')
        report.update(result='built',buildReport=str(out/'build/device-build.json'),flashBytes=result['backendReport']['flashLoadBytes'],ramReservationBytesIncludingStack=result['backendReport']['ramReservationBytesIncludingStack'])
        if args.execute:
            import serial,threading
            device,com=probe(device_tool('detect','--project',folder,'--serial',args.serial),args.serial)
            lines=[];stop=threading.Event();errors=[];soak_host=[];peer_sent=[]
            def read_console(stream):
                try:
                    while not stop.is_set():
                        line=stream.readline().decode('utf-8',errors='replace')
                        if line:
                            lines.append(line)
                            live.write(line);live.flush()
                            if 'G491 soak round=0 ' in line:soak_host.append(time.monotonic())
                            if args.test=='uarterror' and report['runToken'] and console_for_build(''.join(lines),report['runToken']):
                                # Wrong-rate zeros look like framing errors/breaks at 115200; then a known pattern.
                                for marker,rate,data in [('G491 stage=210 ',9600,bytes(32)),('G491 stage=211 ',115200,bytes(range(0x30,0x50)))]:
                                    if marker in line and marker not in peer_sent:
                                        peer_sent.append(marker);time.sleep(.3)
                                        with serial.Serial(args.peer_port,rate,timeout=1,write_timeout=5) as peer:
                                            written=peer.write(data);peer.flush();time.sleep(.2)
                                            if rate==9600:peer.break_condition=True;time.sleep(1);peer.break_condition=False;time.sleep(.2)
                                        note='HOST peer '+args.peer_port+' sent '+str(written)+' bytes at '+str(rate)+' baud\n';lines.append(note);live.write(note);live.flush();print(note,end='',flush=True)
                            print(line,end='',flush=True)
                except Exception as error:errors.append(str(error))
            with (out/'console-live.txt').open('w',encoding='utf-8') as live, serial.Serial(com,115200,timeout=.1) as stream:
                stream.reset_input_buffer();thread=threading.Thread(target=read_console,args=(stream,),daemon=True);thread.start()
                try:
                    report['hardwareAccessed']=True
                    report['load']=device_tool('flash','--report',out/'build/device-build.json','--serial',args.serial,'--connection','stlink-swd','--execute')
                    print('Firmware loaded; capturing '+com,flush=True)
                    deadline=time.monotonic()+(args.duration_seconds+120 if args.test=='coexistence' else 960 if args.test=='soak' else 180 if args.test=='i2cstuck' else 90 if args.test=='uarterror' else 80 if args.test in ['button','i2cfault'] else 20)
                    while time.monotonic()<deadline:
                        captured=console_for_build(''.join(lines),report['runToken'])
                        if errors or 'NilFramework C#/GC result=' in captured:break
                        time.sleep(.1)
                finally:
                    stop.set();thread.join(2)
                    (out/'console.txt').write_text(''.join(lines),encoding='utf-8')
                    report['console']=str(out/'console.txt')
            text=''.join(lines);(out/'console.txt').write_text(text,encoding='utf-8')
            report['console']=str(out/'console.txt');report['serial']=args.serial;report['port']=com
            qualified=console_for_build(text,report['runToken'])
            report['result']='pass' if not errors and console_passed(text,report['runToken']) else 'fail'
            report['readerErrors']=errors
            report['observations']=[dict(zip(['stage','a','b','heap','objects','gc'],map(int,m))) for m in re.findall(r'G491 stage=(-?\d+) a=(-?\d+) b=(-?\d+) heap=(\d+) objects=(\d+) gc=(\d+)',qualified)]
            if args.test in ['soak','coexistence']:
                snapshots,valid=soak_snapshots(text,report['runToken'],args.duration_seconds*1000 if args.test=='coexistence' else 900000)
                if not valid:report['result']='fail'
                report['soak']={'checkpoints':snapshots,'hostObservedSeconds':time.monotonic()-soak_host[0] if soak_host else None}
        receipt.write_bytes(canonical(report));print(receipt)
        return 0 if report['result'] in ['pass','built'] else 1
    except Exception as error:
        report.update(result='fail',message=str(error));receipt.write_bytes(canonical(report));raise

if __name__=='__main__':raise SystemExit(main())
