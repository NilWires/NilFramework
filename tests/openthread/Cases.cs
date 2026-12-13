using System;
using System.Device.Gpio;
using System.Device.I2c;
using System.Runtime.InteropServices;
using NilFramework.Networking;
namespace NilFramework.Tests.OpenThread;
public static class Cases {
    [DllImport("nilframework",EntryPoint="hex_ot_test_collect",CallingConvention=CallingConvention.Cdecl)]private static extern int Collect();
    [DllImport("nilframework",EntryPoint="hex_ot_test_role",CallingConvention=CallingConvention.Cdecl)]private static extern int SetRole(int role);
    [DllImport("nilframework",EntryPoint="hex_ot_test_receive",CallingConvention=CallingConvention.Cdecl)]private static extern int Receive(int length,int value);
    [DllImport("nilframework",EntryPoint="hex_ot_test_failure",CallingConvention=CallingConvention.Cdecl)]private static extern int Failure(int stage);
    [DllImport("nilframework",EntryPoint="hex_ot_test_sent",CallingConvention=CallingConvention.Cdecl)]private static extern int Sent();
    [DllImport("nilframework",EntryPoint="hex_ot_test_wrong_owner",CallingConvention=CallingConvention.Cdecl)]private static extern int Owner(int id);
    [DllImport("nilframework",EntryPoint="hex_ot_test_close_failure",CallingConvention=CallingConvention.Cdecl)]private static extern int CloseFailure(int value);
    public static int CloseRetry() {
        Failure(0);var node=OpenThreadNode.OpenStored(61631);node.Poll();Receive(3,4);CloseFailure(1);
        try{node.Dispose();return 1;}catch(InvalidOperationException){}
        CloseFailure(0);node.Dispose();node.Dispose();
        try{ThreadRole ignored=node.Role;return 2;}catch(InvalidOperationException){}
        using var next=OpenThreadNode.OpenStored(61631);next.Poll();Receive(512,2);next.Poll();return 255;
    }
    private static int roles,packets;private static ThreadDatagram? saved;
    private static void Role(OpenThreadNode node,ThreadRoleChangedEventArgs args){if(node.Role!=args.Role)throw new InvalidOperationException("role");roles++;}
    private static void Packet(OpenThreadNode node,ThreadDatagram value){packets++;saved=value;node.Send(value.Address,value.Port,value.Data);}
    public static int Lifecycle() {
        for(int i=1;i<=7;i++){Failure(i);try{using var bad=OpenThreadNode.Open(new byte[]{1,0},61631);return 1;}catch(InvalidOperationException){}Collect();}
        Failure(0);using(var node=OpenThreadNode.OpenStored(61631)) {
            try{using var duplicate=OpenThreadNode.OpenStored(61631);return 2;}catch(InvalidOperationException){}
            Owner(2);try{ThreadRole ignored=node.Role;return 3;}catch(InvalidOperationException){}finally{Owner(1);}
            if(node.Role!=ThreadRole.Detached || node.LocalAddress[0]!=0xfd)return 4;
        }
        using var reopened=OpenThreadNode.OpenStored(61631);return 255;
    }
    public static int Delivery() {
        Failure(0);roles=packets=0;saved=null;
        using(var node=OpenThreadNode.OpenStored(61631)) {
            node.Poll();node.RoleChanged+=Role;node.DatagramReceived+=Packet;
            SetRole(2);Receive(3,128);Collect();if(roles!=0 || packets!=0)return 1;
            node.Poll();if(roles!=1 || packets!=1 || saved!.Data[0]!=128 || saved.Data[2]!=130 || saved.Address[15]!=2 || saved.Port!=12345)return 2;
            if(Sent()!=312473)return 3;
            Collect();if(saved.Data[0]!=128)return 4;
            node.DatagramReceived-=Packet;Receive(0,0);node.Poll();if(packets!=1)return 5;
            node.DatagramReceived+=Packet;Receive(512,1);node.Poll();if(saved.Data.Length!=512 || saved.Data[511]!=0)return 6;
        }
        saved=null;return 255;
    }
    public static int Queue() {
        Failure(0);packets=0;saved=null;
        using(var node=OpenThreadNode.OpenStored(61631)) {
            node.Poll();node.DatagramReceived+=Packet;
            for(int i=0;i<10;i++)Receive(1,i);
            if(node.DroppedEvents!=2 || packets!=0)return 1;
            for(int i=0;i<8;i++)node.Poll(1);if(packets!=8)return 2;
            Receive(513,0);if(node.DroppedEvents!=3)return 3;
            for(int i=0;i<8;i++)Receive(1,i); // Dispose clears all pending native payloads.
        }
        using(var node=OpenThreadNode.OpenStored(61631)){node.Poll();for(int i=0;i<8;i++)Receive(1,7);if(node.DroppedEvents!=0)return 4;node.Poll();}
        saved=null;return 255;
    }
    private static readonly Exception original=new InvalidOperationException("handler");
    private static void Throw(OpenThreadNode node,ThreadDatagram packet){throw original;}
    private static void Reenter(OpenThreadNode node,ThreadDatagram packet){bool caught=false;try{node.Poll();}catch(InvalidOperationException){caught=true;}if(!caught)throw original;caught=false;try{node.Dispose();}catch(InvalidOperationException){caught=true;}if(!caught)throw original;packets++;}
    public static int Errors() {
        Failure(0);packets=0;using var node=OpenThreadNode.OpenStored(61631);node.Poll();node.DatagramReceived+=Throw;
        Receive(1,1);try{node.Poll();return 1;}catch(InvalidOperationException error){if(error!=original)return 2;}
        node.DatagramReceived-=Throw;node.DatagramReceived+=Reenter;Receive(1,2);node.Poll();if(packets!=1)return 3;
        var address=node.LocalAddress;var data=new byte[]{1,2,3};
        for(int i=1;i<=3;i++){Failure(i);try{node.Send(address,12345,data);return 4;}catch(InvalidOperationException){}}
        Failure(0);node.Send(address,12345,data);
        try{node.Send(new byte[15],1,data);return 5;}catch(ArgumentOutOfRangeException){}
        try{node.Send(address,0,data);return 6;}catch(ArgumentOutOfRangeException){}
        return 255;
    }
    public static int SensorRelay() {
        Failure(0);using var gpio=new GpioController();if(gpio.PinCount!=31)return 1;
        using(var pin=gpio.OpenPin(10,PinMode.Output))using(var device=I2cDevice.Create(new I2cConnectionSettings(0,0x23,I2cBusSpeed.FastMode)))using(var node=OpenThreadNode.OpenStored(61631)) {
            pin.Write(PinValue.Low);using var app=new NilFramework.Samples.ThreadNode.RelaySensorNode(node,pin,device);node.Poll();
            Receive(1,1);node.Poll();if((int)pin.Read()!=1 || Sent()!=112346)return 2;
            Receive(1,0);node.Poll();if((int)pin.Read()!=0)return 3;
            Receive(1,2);Collect();node.Poll();if(Sent()!=212409)return 4;

        }
        return 255;
    }
}
