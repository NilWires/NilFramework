"""Explicit scheduler port of the pinned nanoFramework MQTT client.

This is a source module, not a Thread implementation. Compile it only with the
owned cooperative helpers and test its protocol/lifecycle before registering it
as a Samples dependency.
"""
import hashlib,json,subprocess
from pathlib import Path

def prepare(snapshot,output,dotnet,layout_tool):
 snapshot=Path(snapshot);output=Path(output);output.mkdir(parents=True,exist_ok=True)
 expected='c57e33f0f3bed333a2b1e09d8301bd4648f1ebd1'
 if subprocess.check_output(['git','-C',str(snapshot),'rev-parse','HEAD'],text=True).strip()!=expected or subprocess.check_output(['git','-C',str(snapshot),'status','--porcelain'],text=True).strip():raise ValueError('Use the clean pinned MQTT snapshot')
 sources=[];records=[]
 for root in ['M2Mqtt','nanoFramework.M2Mqtt.Core']:
  for path in sorted((snapshot/root).rglob('*.cs')):
   if any(x in path.parts for x in ['obj','bin','Properties']):continue
   raw=path.read_bytes();text=raw.decode('utf-8-sig').replace('\r\n','\n');original=text
   if path.name in ['MqttClient.cs','MqttNetworkChannel.cs']:
    layout=json.loads(subprocess.check_output([dotnet,str(layout_tool),'layout',str(path)],text=True))
    cls=next(x for x in layout['classes'] if x['name']==path.stem)
    edits=[]
    def body(name,replace):
     candidates=[m for m in cls['methods'] if m['name']==name]
     if len(candidates)!=1:raise ValueError('Unexpected method '+name)
     m=candidates[0];span=m['body'];old=text[span['start']:span['end']];edits.append((span['start'],span['end'],replace(old,m)))
    if path.name=='MqttClient.cs':
     for name,wait in [('DispatchEventThread','_receiveEventWaitHandle.WaitOne();'),('ProcessInflightThread','_inflightWaitHandle.WaitOne((int)timeout, false);')]:
      def finite(old,m,wait=wait):
       loops=[w for w in m['loops'] if text[w['condition']['start']:w['condition']['end']]=='_isRunning']
       if len(loops)!=1 or loops[0]['continues']:raise ValueError('Unexpected outer worker loop')
       w=loops[0];offset=w['span']['start']-m['body']['start'];old=old[:offset]+old[offset:].replace('while (_isRunning)','if (_isRunning)',1)
       if old.count(wait)!=1:raise ValueError('Unexpected worker wait')
       return old.replace(wait,'return;' if name=='DispatchEventThread' else '')
      body(name,finite)
     body('JoinWorker',lambda old,m:'{ worker?.Stop(); }')
     body('KeepAliveThread',lambda old,m:'''{
 if(!_isRunning || _keepAlivePeriod==0)return;
 long now=NilFramework.Scheduling.Scheduler.NowTicks/global::System.TimeSpan.TicksPerMillisecond;
 if(_awaitingPing){if(now-_pingStarted>=_keepAlivePeriod)OnConnectionClosing();return;}
 if(now-_lastCommTime>=_keepAlivePeriod){_awaitingPing=true;_pingStarted=now;Send(new MqttMsgPingReq());}
}''')
     body('ReceiveThread',lambda old,m:old.replace('while (_isRunning)','if (_isRunning)',1).replace('readBytes = _channel.Receive(fixedHeaderFirstByte);','var frameChannel=new NilFrameworkMqttPacketChannel(packet); fixedHeaderFirstByte[0]=packet[0]; readBytes=1;').replace(', _channel)',', frameChannel)').replace('case MqttMessageType.PingResponse:','case MqttMessageType.PingResponse: _awaitingPing=false;'))
    else:
     body('Send',lambda old,m:'''{
 if(buffer==null)throw new ArgumentNullException(nameof(buffer));
 if(_secure)throw new NotSupportedException("Cooperative MQTT TLS is not available in this profile.");
 int offset=0;while(offset<buffer.Length){int sent=_socket.Send(buffer,offset,buffer.Length-offset,SocketFlags.None);if(sent<=0 || sent>buffer.Length-offset)throw new global::System.IO.IOException("MQTT send made no progress.");offset+=sent;}return offset;
}''')
     body('Connect',lambda old,m:old.replace('{','{ if(_secure)throw new NotSupportedException("Cooperative MQTT TLS is not available in this profile.");',1))
     body('Close',lambda old,m:old.replace('{','{ _frames?.Dispose();_frames=null;',1))
    for start,end,new in sorted(edits,reverse=True):text=text[:start]+new+text[end:]
    if path.name=='MqttClient.cs':
     text=text.replace('public class MqttClient','public partial class MqttClient')
     text=text.replace('private Thread ','private NilFramework.Networking.CooperativeMqttWorker ')
     text=text.replace('JoinWorker(Thread worker)','JoinWorker(NilFramework.Networking.CooperativeMqttWorker worker)')
     text=text.replace('private void ReceiveThread()','private void ReceiveFrame(byte[] packet)')
     text=text.replace('Environment.TickCount64','(NilFramework.Scheduling.Scheduler.NowTicks/global::System.TimeSpan.TicksPerMillisecond)')
     text=text.replace('_receiveThread = new Thread(ReceiveThread);\n            _receiveThread.Start();','++_connectionEpoch;')
     for name in ['KeepAliveThread','DispatchEventThread','ProcessInflightThread']:
      text=text.replace('new Thread('+name+')','CreateWorker('+name+')')
     text=text.replace('_processInflightThread.Join(1000);','_processInflightThread.Stop();').replace('Thread.Sleep(200);','').replace('_keepAliveEventEnd.WaitOne(1000, true);','_keepAliveThread?.Stop();')
     text=text.replace('// wait for answer from broker','if(!IsConnected)ReceiveHandshake(timeout);\n            // wait for answer from broker')
     text=text.replace('_processInflightThread.Start();','_processInflightThread.Start();\n                        StartReceiveLoop();')
     if 'new Thread(' in text or 'private void ReceiveThread()' in text:raise ValueError('Unported threaded worker')
    else:
     text=text.replace('public class MqttNetworkChannel','public partial class MqttNetworkChannel').replace('= System.Threading.Timeout.Infinite;','= 1000;')
   if text!=original:
    target=output/path.relative_to(snapshot);target.parent.mkdir(parents=True,exist_ok=True);target.write_text(text,encoding='utf-8');sources.append(target)
    records.append({'original':str(path),'originalSha256':hashlib.sha256(raw).hexdigest(),'compiled':str(target),'compiledSha256':hashlib.sha256(target.read_bytes()).hexdigest(),'change':'Explicit serialized MQTT worker/channel source port; no runtime Thread emulation'})
   else:sources.append(path)
 return sources,records
