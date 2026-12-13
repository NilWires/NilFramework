"""Explicit, recorded adaptations of the pinned HTTP client to the compact profile."""
import hashlib
from pathlib import Path

def prepare(sources,output):
 result=[];changes=[];output=Path(output);output.mkdir(parents=True,exist_ok=True)
 for source in map(Path,sources):
  text=source.read_text(encoding='utf-8-sig');original=text;reasons=[]
  if source.name=='System.Net._InputNetworkStreamWrapper.cs':
   needle='Thread th = new Thread(new ThreadStart(ReleaseThread));\n            th.Start();'
   if text.count(needle)!=1:raise ValueError('Unexpected HTTP release worker')
   text=text.replace(needle,'global::NilFramework.Scheduling.Scheduler.Post(ReleaseThread);');reasons.append('queue release worker; serialized scheduler pump required, no managed threads')
   if text.count('[MethodImpl(MethodImplOptions.Synchronized)]')!=1 or text.count('            return m_dataEnd;\n        }')!=1:raise ValueError('Unexpected HTTP synchronized refill')
   text=text.replace('[MethodImpl(MethodImplOptions.Synchronized)]','// Compact profile: explicit monitor below.').replace('private int RefillInternalBuffer()\n        {','private int RefillInternalBuffer()\n        {\n            lock(this) {').replace('            return m_dataEnd;\n        }','            return m_dataEnd;\n            }\n        }');reasons.append('lower Synchronized to explicit reentrant lock(this)')
  if source.name=='HttpContentHeaders.cs':
   if text.count('MediaTypeHeaderValue')!=2:raise ValueError('Unexpected HTTP header type qualification')
   text=text.replace('MediaTypeHeaderValue','global::System.Net.Http.Http.Headers.MediaTypeHeaderValue');reasons.append('qualify intended nanoFramework header type over desktop namespace shadow')
  if source.name in ['System.Net.WebRequest.cs','System.Net.WebResponse.cs']:
   name='WebRequest' if source.name.endswith('.WebRequest.cs') else 'WebResponse';needle='        ~'+name+'()\n        {\n            Dispose(false);\n        }'
   if text.count(needle)!=1:raise ValueError('Unexpected HTTP finalizer shape')
   text=text.replace(needle,'// Explicit-disposal profile: finalization queue is not installed.');reasons.append('explicit Dispose profile; no automatic finalization fallback')
  if source.name=='System.Net.WebRequest.cs':
   needle='private static WebRequest CreateInternal(Uri requestUri)\n        {'
   if text.count(needle)!=1:raise ValueError('Unexpected HTTP prefix bootstrap')
   text=text.replace(needle,needle+'\n            _ = HttpWebRequest.DefaultMaximumResponseHeadersLength;');reasons.append('bootstrap actual HTTP prefix static constructor under lazy type initialization')
  if source.name=='System.Net.HttpWebRequest.cs':
   needle='private SslVerification _sslVerification;'
   if text.count(needle)!=1:raise ValueError('Unexpected HTTP TLS verification default')
   text=text.replace(needle,'private SslVerification _sslVerification = SslVerification.CertificateRequired;');reasons.append('explicit certificate-required default instead of undefined zero verification; no certificate validation bypass')
  if text!=original:
   target=output/source.name;target.write_text(text,encoding='utf-8');changes.append({'original':str(source),'compiled':str(target),'originalSha256':hashlib.sha256(source.read_bytes()).hexdigest(),'compiledSha256':hashlib.sha256(target.read_bytes()).hexdigest(),'changes':reasons});result.append(str(target))
  else:result.append(str(source))
 return result,changes
