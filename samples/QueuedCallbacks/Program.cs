using System;
using System.Runtime.InteropServices;
using NilFramework.Interop;
namespace NilFramework.Samples.QueuedCallbacks;
public struct Origin {public long Stamp;public string? Name;}
public struct Packet {public int Sequence;public string? Text;public Origin Origin;}
public delegate void Received(Packet packet,int code);
public sealed class Receiver {
    public int Calls,Last,Next=-1;
    public void Apply(Packet packet,int code) {
        try {
            if(packet.Text!="μ\0🌍" || packet.Origin.Name!="native" || packet.Origin.Stamp!=1234567890123L+packet.Sequence)throw new InvalidOperationException("payload");
            string live=packet.Text+"/live";Program.Collect();
            if(live!="μ\0🌍/live" || packet.Origin.Name!="native")throw new InvalidOperationException("roots");
            Last=packet.Sequence;
            if(Next>=0){if(packet.Sequence!=Next)throw new InvalidOperationException("thread order");Next++;}
            if(code==1)throw new InvalidOperationException("queued callback");
            if(code==2 && Program.Reenter()!=0)throw new InvalidOperationException("reentry");
            if(code==3){var huge=new byte[100000];Last+=huge.Length;}
        } finally {Calls++;}
    }
}
public static class Program {
    [DllImport("nilframework",EntryPoint="hex_queue_init",CallingConvention=CallingConvention.Cdecl)]private static extern int Init();
    [DllImport("nilframework",EntryPoint="hex_queue_post",CallingConvention=CallingConvention.Cdecl)]private static extern int Post(int token,int sequence,int mode,int code);
    [DllImport("nilframework",EntryPoint="hex_queue_pump",CallingConvention=CallingConvention.Cdecl)]private static extern int Pump(int budget,out int token,out int cookie,out int processed);
    [DllImport("nilframework",EntryPoint="hex_queue_pending",CallingConvention=CallingConvention.Cdecl)]private static extern int Pending();
    [DllImport("nilframework",EntryPoint="hex_queue_clear",CallingConvention=CallingConvention.Cdecl)]private static extern int Clear();
    [DllImport("nilframework",EntryPoint="hex_queue_stop",CallingConvention=CallingConvention.Cdecl)]private static extern int Stop();
    [DllImport("nilframework",EntryPoint="hex_queue_collect",CallingConvention=CallingConvention.Cdecl)]public static extern int Collect();
    [DllImport("nilframework",EntryPoint="hex_queue_reenter",CallingConvention=CallingConvention.Cdecl)]public static extern int Reenter();
    [DllImport("nilframework",EntryPoint="hex_queue_contracts",CallingConvention=CallingConvention.Cdecl)]private static extern int Contracts(int token);
    [DllImport("nilframework",EntryPoint="hex_queue_threaded",CallingConvention=CallingConvention.Cdecl)]private static extern int Threaded(int token,int count);
    public static int Main() {
        if(Init()!=0)return 1;
        try {
            var receiver=new Receiver();
            using(var callback=NativeCallback.RegisterMarshalled<Received>(new Received(receiver.Apply))) {
                int token,cookie,count;
                if(Post(callback.Token,7,0,0)!=0 || Post(callback.Token,8,0,0)!=0)return 2;
                Collect();
                if(Pump(1,out token,out cookie,out count)!=0 || token!=callback.Token || cookie!=7 || count!=1 || receiver.Last!=7 || receiver.Calls!=1 || Pending()!=1)return 3;
                if(Pump(8,out token,out cookie,out count)!=0 || count!=1 || receiver.Last!=8 || Pending()!=0)return 4;
                for(int i=0;i<4;i++)if(Post(callback.Token,20+i,0,0)!=0)return 5;
                if(Post(callback.Token,30,0,0)!=2 || Pending()!=4)return 6;
                if(Pump(8,out token,out cookie,out count)!=0 || count!=4 || receiver.Last!=23)return 7;
                if(Post(callback.Token,31,2,0)!=3 || Pending()!=0)return 8;
                if(Post(callback.Token,32,0,0)!=0 || Clear()!=1 || Pending()!=0)return 9;
                if(Post(callback.Token,40,0,1)!=0 || Post(callback.Token,41,0,0)!=0)return 10;
                if(Pump(8,out token,out cookie,out count)!=4 || count!=1 || cookie!=40 || Pending()!=1)return 11;
                try {callback.ThrowIfFailed(4);return 12;}catch(InvalidOperationException e){if(e.Message!="queued callback")return 13;}
                if(Pump(8,out token,out cookie,out count)!=0 || count!=1 || receiver.Last!=41)return 14;
                if(Post(callback.Token,42,3,0)!=0 || Pump(1,out token,out cookie,out count)!=4)return 15;
                try {callback.ThrowIfFailed(4);return 16;}catch(FormatException) { }
                if(Post(callback.Token,43,0,3)!=0 || Pump(1,out token,out cookie,out count)!=4)return 17;
                try {callback.ThrowIfFailed(4);return 18;}catch(OutOfMemoryException) { }
                if(Post(callback.Token,44,0,2)!=0 || Pump(1,out token,out cookie,out count)!=0)return 19;
                int calls=receiver.Calls,stale;
                using(var other=NativeCallback.RegisterMarshalled<Received>(new Received(receiver.Apply))) {
                    stale=other.Token;if(Post(stale,50,0,0)!=0)return 20;
                }
                if(Pump(1,out token,out cookie,out count)!=1 || token!=stale || count!=1 || receiver.Calls!=calls)return 21;
                if(Contracts(callback.Token)!=0)return 22;
                if(Post(callback.Token,60,4,0)!=0 || Pump(1,out token,out cookie,out count)!=2)return 23;
                if(Post(callback.Token,61,0,0)!=0 || Pump(1,out token,out cookie,out count)!=0 || receiver.Last!=61)return 24;
                calls=receiver.Calls;receiver.Next=10000;
                int threaded=Threaded(callback.Token,1000);
                if(threaded!=0 && threaded!=1000)return 25;
                if(threaded==1000 && (receiver.Calls!=calls+1000 || receiver.Next!=11000))return 26;
            }
        } finally {Clear();if(Stop()!=0)throw new InvalidOperationException("native cleanup");}
        return 255;
    }
}
