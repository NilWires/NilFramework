using System;using System.IO;using System.Net.Sockets;using System.Runtime.InteropServices;using System.Security.Cryptography;using System.Security.Cryptography.X509Certificates;using System.Text;using NilFramework.Scheduling;
namespace System.Net.Security;
[Flags]public enum SslProtocols{None=0,Tls=192,Tls11=768,Tls12=3072,Tls13=12288}
public enum SslVerification{NoVerification=1,VerifyPeer=2,CertificateRequired=4,VerifyClientOnce=8}
public class SslStream:NetworkStream {
 readonly Socket socket;int token,readTimeout=30000,writeTimeout=30000;bool authenticated,failed,closing,closed,isServer,stored;SslVerification verification=SslVerification.CertificateRequired;
 public SslStream(Socket socket):base(socket,true){this.socket=socket;}
 void Alive(){if(closing)throw new ObjectDisposedException(nameof(SslStream));}
 void Active(){Alive();if(!authenticated || failed)throw new InvalidOperationException("TLS authentication has not completed.");}
 void Configurable(){Alive();if(authenticated || failed)throw new InvalidOperationException("TLS settings cannot change after authentication starts.");}
 static int Check(int status){if(status==-6)throw new NotSupportedException("The requested TLS or certificate-store capability is not installed.");if(status==-2)throw new ArgumentException("Invalid TLS configuration or buffer.");if(status==-3 || status==-10035)throw new InvalidOperationException("TLS resource is busy.");if(status==-10060 || status==-7)throw new TimeoutException("TLS deadline expired.");if(status<=-20000)throw new CryptographicException(status);if(status<0)throw new IOException("TLS provider failed ("+status.ToString()+").");return status;}
 static void Range(byte[] buffer,int offset,int count){if(buffer==null)throw new ArgumentNullException(nameof(buffer));if(offset<0)throw new ArgumentOutOfRangeException(nameof(offset));if(count<0)throw new ArgumentOutOfRangeException(nameof(count));if(offset>buffer.Length || count>buffer.Length-offset)throw new ArgumentException("Invalid buffer range.");}
 static byte[] Der(X509Certificate certificate){if(certificate==null)return Array.Empty<byte>();var raw=certificate.GetRawCertData();if(raw==null || raw.Length==0)throw new CryptographicException();return CertificateEncoding.Decode(raw,false);}
 public SslVerification SslVerification{get{Alive();return verification;}set{Configurable();if(value!=SslVerification.NoVerification && value!=SslVerification.VerifyPeer && value!=SslVerification.CertificateRequired && value!=SslVerification.VerifyClientOnce)throw new ArgumentOutOfRangeException();verification=value;}}
 public bool UseStoredDeviceCertificate{get{Alive();return stored;}set{Configurable();stored=value;}}
 public bool IsServer=>isServer;
 public override bool CanRead=>!closing && authenticated && !failed;public override bool CanWrite=>!closing && authenticated && !failed;
 int DecryptedAvailable(){Active();try{return Check(Available(token));}catch{failed=true;throw;}}
 public override bool DataAvailable=>DecryptedAvailable()>0;
 // Something to read without a long wait: decrypted data, or encrypted input that has arrived.
 internal bool InputReady=>DecryptedAvailable()>0 || socket.TlsInputReady();
 public override long Length=>DecryptedAvailable();
 public override int ReadTimeout{get{Alive();return readTimeout;}set{Alive();if(value<1)throw new ArgumentOutOfRangeException();readTimeout=value;}}
 public override int WriteTimeout{get{Alive();return writeTimeout;}set{Alive();if(value<1)throw new ArgumentOutOfRangeException();writeTimeout=value;}}
 public void AuthenticateAsClient(string targetHost,SslProtocols enabledSslProtocols)=>Authenticate(false,targetHost,null,null,enabledSslProtocols,verification);
 public void AuthenticateAsClient(string targetHost,X509Certificate clientCertificate,SslProtocols enabledSslProtocols)=>Authenticate(false,targetHost,clientCertificate,null,enabledSslProtocols,verification);
 public void AuthenticateAsClient(string targetHost,X509Certificate clientCertificate,X509Certificate ca,SslProtocols enabledSslProtocols)=>Authenticate(false,targetHost,clientCertificate,ca,enabledSslProtocols,verification);
 public void AuthenticateAsServer(X509Certificate serverCertificate,SslProtocols enabledSslProtocols)=>AuthenticateAsServer(serverCertificate,false,enabledSslProtocols);
 public void AuthenticateAsServer(X509Certificate serverCertificate,bool clientCertificateRequired,SslProtocols enabledSslProtocols)=>Authenticate(true,"",serverCertificate,null,enabledSslProtocols,clientCertificateRequired?SslVerification.VerifyClientOnce:SslVerification.NoVerification);
 void Authenticate(bool server,string host,X509Certificate certificate,X509Certificate ca,SslProtocols protocols,SslVerification verify){Configurable();if(host==null)throw new ArgumentNullException(nameof(host));if(!server && host.Length==0)throw new ArgumentException("A TLS target host is required.",nameof(host));if(protocols!=SslProtocols.None && protocols!=SslProtocols.Tls12)throw new NotSupportedException("This compact TLS profile selects TLS 1.2 explicitly.");if(stored)throw new NotSupportedException("A device certificate store is not installed.");
  var name=Encoding.UTF8.GetBytes(host);if(name.Length>253)throw new ArgumentOutOfRangeException(nameof(host));byte[] cert=Der(certificate);byte[] key=certificate is X509Certificate2 withKey?withKey.NativePrivateKey:Array.Empty<byte>();if(key==null)key=Array.Empty<byte>();if(server && (cert.Length==0 || key.Length==0))throw new ArgumentException("A server certificate and private key are required.");if(!server && ca==null)throw new NotSupportedException("An explicit trust anchor is required until a certificate store is installed.");byte[] anchor=Der(ca);
  failed=true;int result=OpenBegin(socket.TlsSocketToken,server?1:0,3072,(int)verify,name,name.Length,cert,cert.Length,key,key.Length,anchor,anchor.Length,readTimeout);token=Check(result);if(token==0)throw new InvalidOperationException("Invalid TLS token.");Handshake();authenticated=true;failed=false;isServer=server;verification=verify;
 }
 // The handshake waits for the peer's messages with the scheduler running, so timers and events
 // keep working between them; the computations of one message are not divided. Inside a
 // scheduler callback, or with a provider that cannot tell about input, the wait is native.
 void Handshake(){
  long start=Scheduler.NowTicks;int wait=0;
  while(true){
   int state=HandshakeNative(token,wait);wait=0;
   // A failed step has closed the native session already.
   if(state<0){token=0;Check(state);}
   if(state==0)return;
   long left=readTimeout-(Scheduler.NowTicks-start)/TimeSpan.TicksPerMillisecond;
   // Between two records of the peer: let what is due run.
   if(state==2 && left>0){if(!Scheduler.IsPumping)Scheduler.RunOnce();continue;}
   bool cooperative=left>0 && socket.TlsCooperative;
   if(left<=0 || (cooperative && !socket.TlsAwaitInput((int)left))){Check(Close(token));token=0;throw new TimeoutException("TLS deadline expired.");}
   wait=cooperative?1:(int)(left>1000?1000:left);
  }
 }
 // Waiting for the peer happens here with the scheduler running, so timers and events keep
 // working; a deadline that passes before anything arrived leaves the stream usable.
 public override int Read(byte[] buffer,int offset,int count){Active();Range(buffer,offset,count);if(count!=0 && DecryptedAvailable()==0 && !socket.TlsAwaitInput(readTimeout))throw new TimeoutException("TLS deadline expired.");try{return Check(ReadNative(token,buffer,buffer.Length,offset,count,readTimeout));}catch{failed=true;throw;}}
 public override void Write(byte[] buffer,int offset,int count){Active();Range(buffer,offset,count);try{while(count>0){int written=Check(WriteNative(token,buffer,buffer.Length,offset,count,writeTimeout));if(written==0)throw new IOException("TLS write made no progress.");offset+=written;count-=written;}}catch{failed=true;throw;}}
 public override void Flush(){Active();}
 protected override void Dispose(bool disposing){if(closed)return;closing=true;if(token!=0){Check(Close(token));token=0;}else if(failed && socket.TlsCleanupToken!=0)Check(Recover(socket.TlsCleanupToken));base.Dispose(disposing);closed=true;authenticated=false;}
 [DllImport("nilframework",EntryPoint="hex_tls_handshake",CallingConvention=CallingConvention.Cdecl)]static extern int HandshakeNative(int token,int wait);
 [DllImport("nilframework",EntryPoint="hex_tls_open_begin",CallingConvention=CallingConvention.Cdecl)]static extern int OpenBegin(int socket,int server,int protocol,int verify,byte[] host,int hostLength,byte[] cert,int certLength,byte[] key,int keyLength,byte[] anchor,int anchorLength,int timeout);
 [DllImport("nilframework",EntryPoint="hex_tls_close",CallingConvention=CallingConvention.Cdecl)]static extern int Close(int token);
 [DllImport("nilframework",EntryPoint="hex_tls_recover_socket",CallingConvention=CallingConvention.Cdecl)]static extern int Recover(int socket);
 [DllImport("nilframework",EntryPoint="hex_tls_read",CallingConvention=CallingConvention.Cdecl)]static extern int ReadNative(int token,byte[] buffer,int capacity,int offset,int count,int timeout);
 [DllImport("nilframework",EntryPoint="hex_tls_write",CallingConvention=CallingConvention.Cdecl)]static extern int WriteNative(int token,byte[] buffer,int capacity,int offset,int count,int timeout);
 [DllImport("nilframework",EntryPoint="hex_tls_available",CallingConvention=CallingConvention.Cdecl)]static extern int Available(int token);
}
