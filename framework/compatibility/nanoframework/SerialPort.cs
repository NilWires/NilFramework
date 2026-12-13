using System;
using System.Runtime.InteropServices;
using System.Text;
using NilFramework.Scheduling;
namespace System.IO.Ports;
public enum Parity {None=0,Odd=1,Even=2}
public enum StopBits {One=1,Two=2,OnePointFive=3}
public enum Handshake {None=0,XOnXOff=1,RequestToSend=2,RequestToSendXOnXOff=3}
public enum SerialMode {Normal=0,RS485=1}
public enum SerialData {Chars=1,WatchChar=2}
public class SerialDataReceivedEventArgs : EventArgs { public SerialData EventType {get;} internal SerialDataReceivedEventArgs(SerialData eventCode){EventType=eventCode;} }
public delegate void SerialDataReceivedEventHandler(object sender,SerialDataReceivedEventArgs e);
public sealed class SerialPort : IDisposable {
    public const int InfiniteTimeout=-1;
    private static readonly SerialPort?[] ports=new SerialPort?[4];private static int cursor;
    private readonly int index;private readonly string name;
    private int handle,generation,baud,bits,stop,parity,handshake,invert,size=256,readTimeout=-1,writeTimeout=-1,threshold=1,watch;
    private bool disposed;private string newline="\n";private byte[]? work;private SerialStream? stream;private SerialDataReceivedEventHandler? received;
    public SerialPort(string portName,int baudRate=9600,Parity parity=Parity.None,int dataBits=8,StopBits stopBits=StopBits.One){
        if(portName==null)throw new ArgumentNullException("portName");if(portName.Length!=4||portName[0]!='C'||portName[1]!='O'||portName[2]!='M'||portName[3]<'1'||portName[3]>'4')throw new ArgumentException("Use a configured COM port name.","portName");
        index=portName[3]-'1';name=portName;int count=NativeCount();Check(count);if(index>=count)throw new ArgumentException("Port is not configured.","portName");
        ValidateSettings(baudRate,(int)parity,dataBits,(int)stopBits,0,0,size);Check(NativeValidate(index,baudRate,(int)parity,dataBits,(int)stopBits,0,0,size));baud=baudRate;this.parity=(int)parity;bits=dataBits;stop=(int)stopBits;
    }
    private void Validate(){if(disposed)throw new InvalidOperationException("SerialPort is disposed.");}
    private void Opened(){Validate();if(handle==0)throw new InvalidOperationException("SerialPort is closed.");}
    private static void Check(int status){if(status==-6)throw new NotSupportedException("UART setting is unsupported.");if(status<0)throw new IOException("UART adapter failed.");}
    private static void ValidateSettings(int b,int p,int d,int s,int h,int inv,int buffer){if(b<=0)throw new ArgumentOutOfRangeException("baudRate");if(p<0||p>2)throw new ArgumentOutOfRangeException("parity");if(d<5||d>8)throw new ArgumentOutOfRangeException("dataBits");if(s<1||s>3)throw new ArgumentOutOfRangeException("stopBits");if(h<0||h>3)throw new ArgumentOutOfRangeException("handshake");if(inv<0||inv>1||buffer<1||buffer>1024)throw new ArgumentOutOfRangeException("value");}
    private void Configure(int b,int p,int d,int s,int h,int inv){Validate();ValidateSettings(b,p,d,s,h,inv,size);Check(handle==0?NativeValidate(index,b,p,d,s,h,inv,size):NativeConfigure(handle,b,p,d,s,h,inv,size));baud=b;parity=p;bits=d;stop=s;handshake=h;invert=inv;}
    public static string[] GetPortNames(){int n=NativeCount();Check(n);var result=new string[n];for(int i=0;i<n;i++)result[i]="COM"+(i+1).ToString();return result;}
    public string PortName=>name;public bool IsOpen=>handle!=0;
    public int BaudRate {get=>baud;set=>Configure(value,parity,bits,stop,handshake,invert);}
    public int DataBits {get=>bits;set=>Configure(baud,parity,value,stop,handshake,invert);}
    public Parity Parity {get=>(Parity)parity;set=>Configure(baud,(int)value,bits,stop,handshake,invert);}
    public StopBits StopBits {get=>(StopBits)stop;set=>Configure(baud,parity,bits,(int)value,handshake,invert);}
    public Handshake Handshake {get=>(Handshake)handshake;set=>Configure(baud,parity,bits,stop,(int)value,invert);}
    public bool InvertSignalLevels {get=>invert!=0;set=>Configure(baud,parity,bits,stop,handshake,value?1:0);}
    public SerialMode Mode {get=>SerialMode.Normal;set{Validate();if(value!=SerialMode.Normal)throw new NotSupportedException("RS485 is outside the UART profile.");}}
    public int ReadBufferSize {get=>size;set{Validate();if(handle!=0)throw new InvalidOperationException("Port is open.");if(value<1||value>1024)throw new ArgumentOutOfRangeException("value");size=value;}}
    public int WriteBufferSize {get=>size;set=>ReadBufferSize=value;}
    private static void TimeoutValue(int value){if(value< -1)throw new ArgumentOutOfRangeException("value");}
    public int ReadTimeout {get=>readTimeout;set{Validate();TimeoutValue(value);readTimeout=value;}}
    public int WriteTimeout {get=>writeTimeout;set{Validate();TimeoutValue(value);writeTimeout=value;}}
    public int ReceivedBytesThreshold {get=>threshold;set{Validate();if(value<=0)throw new ArgumentOutOfRangeException("value");if(handle!=0)Check(NativeControl(handle,1,0));threshold=value;}}
    public char WatchChar {get=>(char)watch;set{Validate();if(value>255)throw new NotSupportedException("WatchChar is a wire byte.");if(handle!=0)Check(NativeControl(handle,0,value));watch=value;}}
    public string NewLine {get=>newline;set{Validate();if(value==null||value.Length==0)throw new ArgumentException("NewLine is required.","value");if(Encoding.UTF8.GetByteCount(value)>128)throw new ArgumentOutOfRangeException("value");newline=value;}}
    public int BytesToRead {get{Opened();int n=NativeStatus(handle,0);Check(n);return n;}}
    public Stream BaseStream {get{Opened();return stream!;}}
    public event SerialDataReceivedEventHandler DataReceived {add{Validate();received+=value;}remove{Validate();received-=value;}}
    public void Open(){
        Validate();if(handle!=0)throw new InvalidOperationException("Port is already open.");if(generation==int.MaxValue)throw new InvalidOperationException("Serial stream generation limit.");
        int slot=-1;for(int i=0;i<ports.Length;i++)if(ports[i]==null){slot=i;break;}if(slot<0)throw new InvalidOperationException("Serial port capacity exceeded.");
        var nextWork=new byte[size];var nextStream=new SerialStream(this,generation+1);Scheduler.SerialPump nextPump=Poll;
        Scheduler.PrepareSerial();int token=NativeOpen(index,baud,parity,bits,stop,handshake,invert,size);Check(token);
        // Everything that can allocate is done before native acquisition.
        handle=token;work=nextWork;stream=nextStream;generation++;ports[slot]=this;Scheduler.SerialService=nextPump;
        // Watch configuration only touches the portable native ring.
        if(watch!=0){int e=NativeControl(handle,0,watch);if(e<0){Close();Check(e);}}
    }
    public void Close(){Validate();if(handle==0)return;Check(NativeClose(handle));handle=0;work=null;stream=null;bool any=false;for(int i=0;i<ports.Length;i++){if(ports[i]==this)ports[i]=null;if(ports[i]!=null)any=true;}if(!any)Scheduler.SerialService=null;}
    public void Dispose(){if(disposed)return;Close();received=null;disposed=true;}
    private static bool Poll(){for(int i=0;i<ports.Length;i++){int slot=cursor;cursor=(cursor+1)%ports.Length;var p=ports[slot];if(p==null)continue;int flags=NativeEvents(p.handle,p.threshold);Check(flags);if(flags==0)continue;var callback=p.received;if(callback!=null)callback(p,new SerialDataReceivedEventArgs((flags&2)!=0?SerialData.WatchChar:SerialData.Chars));return true;}return false;}
    private static void Range(byte[] buffer,int offset,int count){if(buffer==null)throw new ArgumentNullException("buffer");if(offset<0)throw new ArgumentOutOfRangeException("offset");if(count<0)throw new ArgumentOutOfRangeException("count");if(offset>buffer.Length||count>buffer.Length-offset)throw new ArgumentException("Buffer range is invalid.");}
    private static bool Expired(long start,int timeout)=>timeout>=0&&(Scheduler.NowTicks-start)/10000>=timeout;
    public int Read(byte[] buffer,int offset,int count){Range(buffer,offset,count);Opened();if(count==0)return 0;long start=Scheduler.NowTicks;for(;;){int n=NativeRead(handle,buffer,offset,count);Check(n);if(n!=0)return n;if(Expired(start,readTimeout))throw new TimeoutException();NativeWait();}}
    public int ReadByte(){var b=new byte[1];Read(b,0,1);return b[0];}
    public void Write(byte[] buffer,int offset,int count){Range(buffer,offset,count);Opened();if(count==0)return;long start=Scheduler.NowTicks;int sent=0;while(sent<count){int n=NativeWrite(handle,buffer,offset+sent,count-sent);Check(n);sent+=n;if(sent<count){if(Expired(start,writeTimeout))throw new TimeoutException();if(n==0)NativeWait();}}Flush(start);}
    private void Flush(long start){while(true){int busy=NativeStatus(handle,1);Check(busy);if(busy==0)return;if(Expired(start,writeTimeout))throw new TimeoutException();NativeWait();}}
    internal void Flush(){Opened();Flush(Scheduler.NowTicks);}
    public void WriteByte(byte value)=>Write(new byte[]{value},0,1);
    public void Write(string text){if(text==null)throw new ArgumentNullException("text");Opened();var bytes=Encoding.UTF8.GetBytes(text);Write(bytes,0,bytes.Length);}
    public void WriteLine(string text){if(text==null)throw new ArgumentNullException("text");Write(text+newline);}
    private static int CompleteUtf8(byte[] b,int n){int i=0;while(i<n){int c=b[i],need=c>=0xc2&&c<=0xdf?2:c>=0xe0&&c<=0xef?3:c>=0xf0&&c<=0xf4?4:1;bool valid=true;for(int j=1;j<need&&i+j<n;j++){int d=b[i+j];if(d<0x80||d>0xbf||j==1&&(c==0xe0&&d<0xa0||c==0xed&&d>0x9f||c==0xf0&&d<0x90||c==0xf4&&d>0x8f)){valid=false;break;}}if(!valid){i++;continue;}if(i+need>n)return i;i+=need;}return i;}
    public string ReadExisting(){Opened();int n=NativePeek(handle,work!,0,size);Check(n);int complete=CompleteUtf8(work!,n);if(complete==0)return string.Empty;string value=Encoding.UTF8.GetString(work!,0,complete);Check(NativeConsume(handle,complete));return value;}
    public string ReadLine(){Opened();byte[] end=Encoding.UTF8.GetBytes(newline);long start=Scheduler.NowTicks;for(;;){int n=NativePeek(handle,work!,0,size);Check(n);for(int i=0;i<=n-end.Length;i++){bool match=true;for(int j=0;j<end.Length;j++)if(work![i+j]!=end[j]){match=false;break;}if(match){string value=Encoding.UTF8.GetString(work!,0,i);Check(NativeConsume(handle,i+end.Length));return value;}}if(n==size)throw new InvalidOperationException("Line exceeds the bounded UART buffer.");if(Expired(start,readTimeout))throw new TimeoutException();NativeWait();}}
    internal bool Current(int version)=>handle!=0&&!disposed&&generation==version;
    internal void ValidateStream(int version){if(!Current(version))throw new InvalidOperationException("Serial stream is closed.");}
    [DllImport("nilframework",EntryPoint="hex_uart_count",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeCount();
    [DllImport("nilframework",EntryPoint="hex_uart_validate",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeValidate(int index,int baud,int parity,int bits,int stop,int handshake,int invert,int size);
    [DllImport("nilframework",EntryPoint="hex_uart_open",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeOpen(int index,int baud,int parity,int bits,int stop,int handshake,int invert,int size);
    [DllImport("nilframework",EntryPoint="hex_uart_configure",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeConfigure(int token,int baud,int parity,int bits,int stop,int handshake,int invert,int size);
    [DllImport("nilframework",EntryPoint="hex_uart_close",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeClose(int token);
    [DllImport("nilframework",EntryPoint="hex_uart_read",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeRead(int token,byte[] buffer,int offset,int count);
    [DllImport("nilframework",EntryPoint="hex_uart_peek",CallingConvention=CallingConvention.Cdecl)] private static extern int NativePeek(int token,byte[] buffer,int offset,int count);
    [DllImport("nilframework",EntryPoint="hex_uart_consume",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeConsume(int token,int count);
    [DllImport("nilframework",EntryPoint="hex_uart_write",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeWrite(int token,byte[] buffer,int offset,int count);
    [DllImport("nilframework",EntryPoint="hex_uart_status",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeStatus(int token,int field);
    [DllImport("nilframework",EntryPoint="hex_uart_events",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeEvents(int token,int threshold);
    [DllImport("nilframework",EntryPoint="hex_uart_control",CallingConvention=CallingConvention.Cdecl)] private static extern int NativeControl(int token,int field,int value);
    [DllImport("nilframework",EntryPoint="hex_uart_wait",CallingConvention=CallingConvention.Cdecl)] private static extern void NativeWait();
}
internal sealed class SerialStream : Stream {
    private readonly SerialPort owner;private readonly int version;
    internal SerialStream(SerialPort owner,int version){this.owner=owner;this.version=version;}
    public override bool CanRead=>owner.Current(version);public override bool CanWrite=>owner.Current(version);public override bool CanSeek=>false;public override bool CanTimeout=>true;
    public override long Length=>throw new NotSupportedException();public override long Position {get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
    public override int ReadTimeout {get{owner.ValidateStream(version);return owner.ReadTimeout;}set{owner.ValidateStream(version);owner.ReadTimeout=value;}}
    public override int WriteTimeout {get{owner.ValidateStream(version);return owner.WriteTimeout;}set{owner.ValidateStream(version);owner.WriteTimeout=value;}}
    public override int Read(byte[] buffer,int offset,int count){owner.ValidateStream(version);return owner.Read(buffer,offset,count);}
    public override void Write(byte[] buffer,int offset,int count){owner.ValidateStream(version);owner.Write(buffer,offset,count);}
    public override void Flush(){owner.ValidateStream(version);owner.Flush();}
    public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();public override void SetLength(long value)=>throw new NotSupportedException();
    protected override void Dispose(bool disposing){if(disposing&&owner.Current(version))owner.Close();}
}
