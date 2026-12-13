"""Compile real message codecs; extract only the protocol enum from the client."""
import hashlib
from pathlib import Path

def prepare(sources,output):
 output=Path(output);output.mkdir(parents=True,exist_ok=True);result=[];records=[]
 for source in map(Path,sources):
  if source.name!='MqttClient.cs':result.append(source);continue
  raw=source.read_bytes();text=raw.decode('utf-8-sig').replace('\r\n','\n')
  needle='    public enum MqttProtocolVersion';start=text.index(needle);brace=text.index('{',start);end=text.index('\n    }',brace)+6
  if text.count(needle)!=1 or text[end:].strip()!='}':raise ValueError('Unexpected pinned protocol enum shape')
  header=text[:text.index('*/')+2];target=output/'MqttProtocolVersion.cs';target.write_text(header+'\nnamespace nanoFramework.M2Mqtt {\n'+text[start:end]+'\n}\n',encoding='utf-8')
  records.append({'original':str(source),'originalSha256':hashlib.sha256(raw).hexdigest(),'compiled':str(target),'compiledSha256':hashlib.sha256(target.read_bytes()).hexdigest(),'change':'Only the unchanged protocol enum and original license notice; threaded client is not compiled'})
  result.append(target)
 if len(records)!=1:raise ValueError('Missing pinned client protocol enum')
 return result,records
