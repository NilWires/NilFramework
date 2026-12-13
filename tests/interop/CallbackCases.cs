using System;
using System.Runtime.InteropServices;
using NilFramework.Interop;
using NilFramework.Samples.NativeCallbacks;
namespace NilFramework.Tests;
public delegate long WideCallback(long a,ulong b);
public delegate uint U32Callback(uint a);
public delegate ulong U64Callback(ulong a);
public delegate float F32Callback(float a);
public delegate double FloatCallback(float a,double b);
public delegate int MixedCallback(int a,long b,float c,double d);
public delegate void VoidCallback(int value);
public static class CallbackCases
{
    [DllImport("nilframework",EntryPoint="hex_callback_transform",CallingConvention=CallingConvention.Cdecl)] private static extern int Call(int token,int a,int b,out int result);
    [DllImport("nilframework",EntryPoint="hex_callback_wide",CallingConvention=CallingConvention.Cdecl)] private static extern int Wide(int token,long a,ulong b,out long result);
    [DllImport("nilframework",EntryPoint="hex_callback_u32",CallingConvention=CallingConvention.Cdecl)] private static extern int U32(int token,uint a,out uint result);
    [DllImport("nilframework",EntryPoint="hex_callback_u64",CallingConvention=CallingConvention.Cdecl)] private static extern int U64(int token,ulong a,out ulong result);
    [DllImport("nilframework",EntryPoint="hex_callback_f32",CallingConvention=CallingConvention.Cdecl)] private static extern int F32(int token,float a,out float result);
    [DllImport("nilframework",EntryPoint="hex_callback_float",CallingConvention=CallingConvention.Cdecl)] private static extern int Float(int token,float a,double b,out double result);
    [DllImport("nilframework",EntryPoint="hex_callback_mixed",CallingConvention=CallingConvention.Cdecl)] private static extern int Mixed(int token,int a,long b,float c,double d,out int result);
    [DllImport("nilframework",EntryPoint="hex_callback_void",CallingConvention=CallingConvention.Cdecl)] private static extern int Notify(int token,int value);
    [DllImport("nilframework",EntryPoint="hex_callback_action",CallingConvention=CallingConvention.Cdecl)] private static extern int Act(int token);
    [DllImport("nilframework",EntryPoint="hex_callback_contract",CallingConvention=CallingConvention.Cdecl)] private static extern int Contract(int token);
    [DllImport("nilframework",EntryPoint="hex_callback_buffer",CallingConvention=CallingConvention.Cdecl)] private static extern int Buffer(int token,byte[] bytes,int count);
    [DllImport("nilframework",EntryPoint="hex_callback_collect",CallingConvention=CallingConvention.Cdecl)] private static extern int Collect();
    [DllImport("nilframework",EntryPoint="hex_callback_live",CallingConvention=CallingConvention.Cdecl)] private static extern int Live();
    [DllImport("nilframework",EntryPoint="hex_callback_raise",CallingConvention=CallingConvention.Cdecl)] private static extern int Raise(byte[] bytes,int count);
    private static long WideHandler(long a,ulong b) => a+(long)(b&255UL);
    private static uint U32Handler(uint a) => a-1;
    private static ulong U64Handler(ulong a) => a-1;
    private static float F32Handler(float a) => a*2;
    private static double FloatHandler(float a,double b) => a+b;
    private static int MixedHandler(int a,long b,float c,double d) => a+(int)b+(int)c+(int)d;
    private static int Negative(int a,int b) => a-b;
    private static int WideTest() {
        using(var callback=NativeCallback.Register<WideCallback>(new WideCallback(WideHandler))) {
            int status=Wide(callback.Token,-1234567890123L,18446744073709551610UL,out long value);
            callback.ThrowIfFailed(status);if(value!=-1234567889873L)return 1;
        }
        using(var callback=NativeCallback.Register<U32Callback>(new U32Callback(U32Handler))) {
            callback.ThrowIfFailed(U32(callback.Token,4294967295U,out uint value));if(value!=4294967294U)return 2;
        }
        using(var callback=NativeCallback.Register<U64Callback>(new U64Callback(U64Handler))) {
            callback.ThrowIfFailed(U64(callback.Token,18446744073709551610UL,out ulong value));if(value!=18446744073709551609UL)return 3;
        }
        return 0;
    }
    private static int FloatTest() {
        using(var callback=NativeCallback.Register<F32Callback>(new F32Callback(F32Handler))) {
            callback.ThrowIfFailed(F32(callback.Token,1.25F,out float value));if(value!=2.5F)return 1;
        }
        using(var callback=NativeCallback.Register<FloatCallback>(new FloatCallback(FloatHandler))) {
            callback.ThrowIfFailed(Float(callback.Token,1.25F,-3.75,out double value));if(value!=-2.5)return 2;
        }
        using(var callback=NativeCallback.Register<MixedCallback>(new MixedCallback(MixedHandler))) {
            callback.ThrowIfFailed(Mixed(callback.Token,-20,1234567890123L%100L,2.5F,3.75,out int value));if(value!=8)return 3;
        }
        Transform direct=new Transform(Negative);if(direct(5,9)!=-4)return 4;
        FloatCallback floating=new FloatCallback(FloatHandler);if(floating(1.25F,-3.75)!=-2.5)return 5;
        return 0;
    }
    private sealed class State {
        public int Value,FilterCalls;
        public NativeCallback? Self;
        public Exception? Error;
        public void Action() { Value++;Collect(); }
        public void Notify(int value) { Value+=value;Collect(); }
        public int First(int a,int b) { Value=Value*10+1;return a+b; }
        public int Second(int a,int b) { Value=Value*10+2;return a-b; }
        public int Fail(int a,int b) { Error=new InvalidOperationException("original");throw Error; }
        public int Allocate(int a,int b) { var bytes=new byte[64];bytes[0]=7;Collect();return a+b+bytes[0]; }
        public int Oom(int a,int b) { var bytes=new byte[1000000];return bytes.Length; }
        public int Reenter(int a,int b) {
            int status=Call(Self!.Token,a,b,out int result);
            try { Self.Dispose(); }
            catch(InvalidOperationException) { Value++; }
            return status;
        }
        public bool Filter(Exception error) { FilterCalls++;return error==Error; }
    }
    private static int VoidTest() {
        var receiver=new State();
        using(var callback=NativeCallback.Register<Action>(new Action(receiver.Action))) { callback.ThrowIfFailed(Act(callback.Token)); }
        using(var callback=NativeCallback.Register<VoidCallback>(new VoidCallback(receiver.Notify))) { callback.ThrowIfFailed(Notify(callback.Token,7)); }
        return receiver.Value==8 ? 0 : 1;
    }
    private static int MulticastTest() {
        var receiver=new State();Transform first=new Transform(receiver.First),second=new Transform(receiver.Second);
        Transform both=first+second;
        using(var callback=NativeCallback.Register<Transform>(both)) {
            callback.ThrowIfFailed(Call(callback.Token,7,5,out int result));
            if(result!=2 || receiver.Value!=12)return 1;
        }
        receiver.Value=0;both=new Transform(receiver.Fail)+second;
        using(var callback=NativeCallback.Register<Transform>(both)) {
            if(Call(callback.Token,7,5,out int result)!=4 || result!=0 || receiver.Value!=0)return 2;
            if(callback.TakeException()!=receiver.Error)return 3;
        }
        return 0;
    }
    private static int BoundaryTest() {
        var receiver=new State();
        using(var callback=NativeCallback.Register<Transform>(new Transform(receiver.Fail))) {
            try {
                int status=Call(callback.Token,7,5,out int result);
                if(status!=4 || receiver.FilterCalls!=0)return 1;
                Collect();
                if(Call(callback.Token,1,2,out result)!=3)return 2; // unobserved error retained
                callback.ThrowIfFailed(status);
                return 3;
            }
            catch(InvalidOperationException error) when(receiver.Filter(error)) { }
            if(receiver.FilterCalls!=1)return 4;
            if(Call(callback.Token,1,2,out int ignored)!=4)return 5;
            if(callback.TakeException()!=receiver.Error || callback.TakeException()!=null)return 6;
        }
        using(var callback=NativeCallback.Register<Transform>(new Transform(receiver.Reenter))) {
            receiver.Self=callback;
            callback.ThrowIfFailed(Call(callback.Token,7,5,out int result));
            if(result!=3 || receiver.Value!=1 || !callback.IsRegistered)return 7;
        }
        using(var callback=NativeCallback.Register<Transform>(new Transform(receiver.Allocate))) {
            if(Contract(callback.Token)!=0)return 8;
            for(int i=0;i<20;i++) { callback.ThrowIfFailed(Call(callback.Token,7,5,out int value));if(value!=19)return 9; }
            if(Buffer(callback.Token,new byte[2],2)!=21)return 10;
        }
        using(var callback=NativeCallback.Register<Transform>(new Transform(receiver.Oom))) {
            if(Call(callback.Token,1,2,out int value)!=4 || value!=0)return 11;
            if(callback.TakeException() is not OutOfMemoryException)return 12;
        }
        return 0;
    }
    private static int CapacityTest() {
        var registrations=new NativeCallback[16];
        for(int i=0;i<16;i++)registrations[i]=NativeCallback.Register<Transform>(new Transform(Negative));
        int caught=0;
        try { NativeCallback.Register<Transform>(new Transform(Negative)); }
        catch(InvalidOperationException) { caught=1; }
        int token=registrations[0].Token;
        for(int i=0;i<16;i++) { registrations[i].Dispose();registrations[i].Dispose(); }
        if(caught!=1)return 1;
        using(var callback=NativeCallback.Register<Transform>(new Transform(Negative))) {
            if(callback.Token==token)return 2;
            if(Call(token,1,2,out int value)!=1)return 3;
            callback.ThrowIfFailed(Call(callback.Token,1,2,out value));if(value!=-1)return 4;
        }
        try { NativeCallback.Register<Transform>(null!); }
        catch(ArgumentNullException) { return 0; }
        return 5;
    }
    public static int Entry() {
        if(Program.Main()!=31)return 100;
        int result=WideTest();if(result!=0)return 200+result;
        result=FloatTest();if(result!=0)return 300+result;
        result=VoidTest();if(result!=0)return 400+result;
        result=MulticastTest();if(result!=0)return 500+result;
        result=BoundaryTest();if(result!=0)return 600+result;
        result=CapacityTest();if(result!=0)return 700+result;
        result=RootCleanupTest();if(result!=0)return 800+result;
        return 0;
    }
    private static int RootCleanupTest() {
        int baseline=Live();
        try { Raise(new byte[64],64); }
        catch(InvalidOperationException) { }
        return Live()==baseline ? 0 : 1;
    }
}
