using System;using Windows.Storage.Streams;using Modern=System.IO.Ports;using NilFramework.Scheduling;
namespace Windows.Devices.SerialCommunication;
public enum SerialParity {None=0,Even=1,Mark=2,Odd=3,Space=4}
public enum SerialStopBitCount {One=0,OnePointFive=1,Two=2}
public enum SerialHandshake {None=0,RequestToSend=1,RequestToSendXOnXOff=2,XOnXOff=3}
public enum SerialMode {Normal=0,RS485=1}
public enum SerialData {Chars=0,WatchChar=1}
public sealed class SerialDataReceivedEventArgs : EventArgs {internal SerialDataReceivedEventArgs(SerialData value){EventType=value;}public SerialData EventType {get;}}
public delegate void SerialDataReceivedEventHandler(object sender,SerialDataReceivedEventArgs e);
public sealed class SerialDevice : IDisposable {
 private readonly Modern.SerialPort port;private readonly Input input;private readonly Output output;private bool disposed;private uint bytesReceived;private SerialDataReceivedEventHandler handlers;private readonly Modern.SerialDataReceivedEventHandler forward;
 private SerialDevice(string id){port=new Modern.SerialPort(id);input=new Input(this);output=new Output(this);forward=Changed;port.DataReceived+=forward;port.Open();}
 public static SerialDevice FromId(string deviceId)=>new SerialDevice(deviceId);
 public static string GetDeviceSelector(){var names=Modern.SerialPort.GetPortNames();string result="";for(int i=0;i<names.Length;i++){if(i!=0)result+=",";result+=names[i];}return result;}
 private void Alive(){if(disposed)throw new ObjectDisposedException(nameof(SerialDevice));}
 public string PortName {get{Alive();return port.PortName;}}public uint BytesToRead {get{Alive();return (uint)port.BytesToRead;}}public uint BytesReceived {get{Alive();return bytesReceived;}}
 public uint BaudRate {get{Alive();return (uint)port.BaudRate;}set{Alive();if(value>int.MaxValue)throw new ArgumentOutOfRangeException(nameof(value));port.BaudRate=(int)value;}}
 public ushort DataBits {get{Alive();return (ushort)port.DataBits;}set{Alive();port.DataBits=value;}}
 public SerialParity Parity {get{Alive();return port.Parity==Modern.Parity.None?SerialParity.None:port.Parity==Modern.Parity.Even?SerialParity.Even:SerialParity.Odd;}set{Alive();if(value==SerialParity.Mark || value==SerialParity.Space)throw new NotSupportedException("Mark/space parity is outside this UART profile.");if(value!=SerialParity.None && value!=SerialParity.Even && value!=SerialParity.Odd)throw new ArgumentOutOfRangeException(nameof(value));port.Parity=value==SerialParity.None?Modern.Parity.None:value==SerialParity.Even?Modern.Parity.Even:Modern.Parity.Odd;}}
 public SerialStopBitCount StopBits {get{Alive();return port.StopBits==Modern.StopBits.One?SerialStopBitCount.One:port.StopBits==Modern.StopBits.Two?SerialStopBitCount.Two:SerialStopBitCount.OnePointFive;}set{Alive();if((uint)value>2)throw new ArgumentOutOfRangeException(nameof(value));port.StopBits=value==SerialStopBitCount.One?Modern.StopBits.One:value==SerialStopBitCount.Two?Modern.StopBits.Two:Modern.StopBits.OnePointFive;}}
 public SerialHandshake Handshake {get{Alive();return port.Handshake==Modern.Handshake.None?SerialHandshake.None:port.Handshake==Modern.Handshake.RequestToSend?SerialHandshake.RequestToSend:port.Handshake==Modern.Handshake.XOnXOff?SerialHandshake.XOnXOff:SerialHandshake.RequestToSendXOnXOff;}set{Alive();if((uint)value>3)throw new ArgumentOutOfRangeException(nameof(value));port.Handshake=value==SerialHandshake.None?Modern.Handshake.None:value==SerialHandshake.RequestToSend?Modern.Handshake.RequestToSend:value==SerialHandshake.XOnXOff?Modern.Handshake.XOnXOff:Modern.Handshake.RequestToSendXOnXOff;}}
 public SerialMode Mode {get{Alive();return SerialMode.Normal;}set{Alive();if(value!=SerialMode.Normal)throw new NotSupportedException("RS485 is outside this UART profile.");}}
 public char WatchChar {get{Alive();return port.WatchChar;}set{Alive();port.WatchChar=value;}}
 private static int Timeout(TimeSpan value){if(value.Ticks==-10000)return -1;if(value.Ticks<0 || value.Ticks>(long)int.MaxValue*10000)throw new ArgumentOutOfRangeException(nameof(value));return (int)((value.Ticks+9999)/10000);}
 public TimeSpan ReadTimeout {get{Alive();return new TimeSpan((long)port.ReadTimeout*10000);}set{Alive();port.ReadTimeout=Timeout(value);}}
 public TimeSpan WriteTimeout {get{Alive();return new TimeSpan((long)port.WriteTimeout*10000);}set{Alive();port.WriteTimeout=Timeout(value);}}
 public IInputStream InputStream {get{Alive();return input;}}public IOutputStream OutputStream {get{Alive();return output;}}
 private void Changed(object sender,Modern.SerialDataReceivedEventArgs e){var callback=handlers;if(callback!=null)callback(this,new SerialDataReceivedEventArgs(e.EventType==Modern.SerialData.WatchChar?SerialData.WatchChar:SerialData.Chars));}
 public event SerialDataReceivedEventHandler DataReceived {add{Alive();handlers+=value;}remove{Alive();handlers-=value;}}
 public void Dispose(){if(disposed)return;port.Dispose();disposed=true;handlers=null;output.Clear();}
 private sealed class Input : IInputStream {
  private readonly SerialDevice owner;internal Input(SerialDevice owner){this.owner=owner;}
  public uint Read(IBuffer buffer,uint count,InputStreamOptions options){owner.Alive();ByteBuffer.Options(options);var b=ByteBuffer.Require(buffer);if(count>b.Capacity)throw new ArgumentOutOfRangeException(nameof(count));int total=0,timeout=owner.port.ReadTimeout;long start=Scheduler.NowTicks;
   try{while(total<(int)count){if(timeout>=0){long elapsed=(Scheduler.NowTicks-start)/10000;owner.port.ReadTimeout=elapsed>=timeout?0:timeout-(int)elapsed;}int n;try{n=owner.port.Read(b.data,total,(int)count-total);}catch(TimeoutException){if(total==0)throw;break;}total+=n;if(options==InputStreamOptions.Partial || (owner.port.WatchChar!=0 && n>0 && b.data[total-1]==(byte)owner.port.WatchChar))break;}}
   finally{owner.port.ReadTimeout=timeout;}
   b.Length=(uint)total;owner.bytesReceived=(uint)total;return (uint)total;
  }
 }
 private sealed class Output : IOutputStream {
  private readonly SerialDevice owner;private byte[] pending=new byte[1024];private int length;private bool failed;
  internal Output(SerialDevice owner){this.owner=owner;}internal void Clear(){pending=null;length=0;}
  private void Alive(){owner.Alive();if(failed)throw new InvalidOperationException("A failed UART Store may have transmitted a prefix; dispose before retrying.");}
  public uint UnstoredBufferLength {get{Alive();return (uint)length;}set{Alive();if(value!=(uint)length)throw new NotSupportedException("Pending output length is controlled by Write/Store.");}}
  public void Write(byte[] buffer){Alive();if(buffer==null)throw new ArgumentNullException(nameof(buffer));if(buffer.Length>pending.Length-length)throw new InvalidOperationException("UART output queue limit exceeded.");Array.Copy(buffer,0,pending,length,buffer.Length);length+=buffer.Length;}
  public uint Store(){Alive();int count=length;if(count==0)return 0;try{owner.port.Write(pending,0,count);}catch{failed=true;throw;}length=0;return (uint)count;}
  public bool Flush(){Store();return true;}
 }
}
