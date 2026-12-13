"""Explicit hardware opt-in: exercise USB agent rejection/recovery, never flash."""
import argparse,json,time
from pathlib import Path
import serial

p=argparse.ArgumentParser(description=__doc__);p.add_argument('--port',required=True);p.add_argument('--map',type=Path,required=True);p.add_argument('--output',type=Path,required=True);a=p.parse_args()
repo=Path(__file__).resolve().parents[1];out=a.output.resolve()
if out.is_relative_to(repo):p.error('Evidence must stay outside checkout')
out.mkdir(parents=True,exist_ok=True);mapping=json.loads(a.map.read_text());assert mapping.get('usbDebug')
transcript=[]
with serial.Serial(a.port,115200,timeout=.1,write_timeout=2) as port:
    def frame(text):
        b=text.encode('ascii');return b'$'+b+b'#'+f'{sum(b)&255:02x}'.encode()
    def response():
        deadline=time.monotonic()+8
        while time.monotonic()<deadline:
            if port.read(1)!=b'$':continue
            data=bytearray()
            while True:
                ch=port.read(1)
                if not ch:raise AssertionError('Partial packet')
                if ch==b'#':break
                data+=ch;assert len(data)<=1024
            crc=port.read(2);assert len(crc)==2 and int(crc,16)==sum(data)&255
            return data.decode('ascii')
        raise AssertionError('No USB response')
    def query(text):
        port.write(frame(text));reply=response();transcript.append({'request':text,'response':reply});return reply
    assert 'PacketSize=400' in query('qSupported')
    assert len(query('g'))==400
    before=query('m20000000,4');assert len(before)==8
    for text in ('m0,4','m40000000,4','mfffffffc,8','m20081fff,2','m20000000,201','m20000000,4junk','p100'):
        assert query(text)=='E01',text
    for text in ('M20000000,4:deadbeef','X20000000,4:abcd','P0=00000000','G00000000'):
        assert query(text)=='E22',text
    assert query('m20000000,4')==before
    assert query('qRcmd,'+b'reset'.hex())=='E01'
    assert query('cXYZ')==''
    addresses=[pt['address'] for pt in mapping['usbPoints'][:33]]
    for address in addresses[:32]:assert query(f'Z0,{address:x},2')=='OK'
    assert query(f'Z0,{addresses[32]:x},2')=='E22'
    for address in addresses[:32]:assert query(f'z0,{address:x},2')=='OK'
    port.write(b'$m20000000,4#00');assert port.read(1)==b'-'
    port.write(frame('a'*1100));assert port.read(1)==b'-';assert query('qC')=='QC1'
    packet=frame('m20000000,4');port.write(packet[:5]);time.sleep(.05);port.write(packet[5:]);assert response()==before
    assert query('D')=='OK'
(out/'transcript.json').write_text(json.dumps(transcript,indent=2)+'\n')
report={'result':'PASS','hardwareValidated':True,'transport':'USB CDC','memoryAndRegisterWritesRejected':True,'mmioAndInvalidRangesRejected':True,'unknownMonitorRejected':True,'breakpointLimit':32,'badChecksumRejected':True,'oversizedPacketRejected':True,'fragmentedPacketAccepted':True,'parserResynchronized':True,'readOnlyRamUnchanged':True,'detachAccepted':True}
(out/'report.json').write_text(json.dumps(report,indent=2)+'\n');print(json.dumps(report,indent=2))
