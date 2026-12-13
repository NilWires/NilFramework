"""Owned loopback TCP <-> USB CDC RSP transport. No flashing or port discovery."""
import argparse
import json
import select
import socket
import sys
import time
import serial


def serve(port,log_path=None):
    log=open(log_path,'w',encoding='utf-8') if log_path else None
    def trace(direction,data):
        if log:log.write(json.dumps({'direction':direction,'hex':bytes(data).hex()})+'\n');log.flush()
    # One explicit COM device; ordinary 115200 baud, never the 1200 reset trigger.
    deadline=time.monotonic()+5
    while True:
        try:usb=serial.Serial(port,115200,timeout=0.01,write_timeout=2);break
        except serial.SerialException:
            if time.monotonic()>=deadline:raise
            time.sleep(.1)
    with usb, socket.socket() as server:
        usb.dtr=True
        server.bind(('127.0.0.1',0));server.listen(1)
        print(json.dumps({'port':server.getsockname()[1],'usbPort':port}),flush=True)
        with server.accept()[0] as connection:
            packet=bytearray();tail=0;prefix=bytearray();synchronized=False
            while True:
                if select.select([connection],[],[],0)[0]:
                    data=connection.recv(4096)
                    if not data:return
                    trace('gdb',data)
                    usb.write(data)
                data=usb.read(min(4096,usb.in_waiting or 1))
                if data:trace('usb',data)
                for value in data:
                    if not packet:
                        if value==ord('$'):packet.append(value)
                        elif value in (ord('+'),ord('-')):
                            if synchronized:connection.sendall(bytes([value]))
                            else:prefix.append(value)
                        else:prefix.clear()
                        # Startup/ordinary stdio lines are not RSP. Once attached,
                        # the agent encodes application output as standard O packets.
                    else:
                        packet.append(value)
                        if tail:
                            tail-=1
                            if not tail:
                                connection.sendall(prefix+packet);packet.clear();prefix.clear();synchronized=True
                        elif value==ord('#'):tail=2
                        if len(packet)>2048:raise RuntimeError('USB response exceeds bounded RSP packet size')


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__);p.add_argument('--port',required=True);p.add_argument('--log');a=p.parse_args()
    try:serve(a.port,a.log)
    except (OSError,serial.SerialException,RuntimeError) as error:
        print(str(error),file=sys.stderr);sys.exit(1)
