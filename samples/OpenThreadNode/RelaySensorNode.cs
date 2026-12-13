using System;
using System.Device.Gpio;
using System.Device.I2c;
using NilFramework.Networking;
namespace NilFramework.Samples.ThreadNode;
// Binary demonstration protocol: one byte 0=off, 1=on, 2=read two raw sensor bytes.
// This application class borrows the devices; the caller owns their lifetimes.
public sealed class RelaySensorNode : IDisposable {
    private readonly OpenThreadNode node;private readonly GpioPin relay;private readonly I2cDevice sensor;
    private bool disposed;
    public RelaySensorNode(OpenThreadNode node,GpioPin relay,I2cDevice sensor){this.node=node;this.relay=relay;this.sensor=sensor;relay.Write(PinValue.Low);node.DatagramReceived+=Receive;}
    private void Receive(OpenThreadNode source,ThreadDatagram packet) {
        if(packet.Data.Length!=1)return;
        byte command=packet.Data[0];
        if(command<=1){relay.Write(command==1);source.Send(packet.Address,packet.Port,new byte[]{command});}
        else if(command==2){var reading=new byte[2];var result=sensor.Read(new SpanByte(reading));if(result.Status!=I2cTransferStatus.FullTransfer)throw new InvalidOperationException("Sensor read failed.");source.Send(packet.Address,packet.Port,reading);}
    }
    public void Dispose(){if(disposed)return;node.DatagramReceived-=Receive;relay.Write(PinValue.Low);disposed=true;}
}
