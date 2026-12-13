using System;
using System.Runtime.InteropServices;
using NilFramework.Interop;
namespace NilFramework.Samples.NativeCallbacks;
public delegate int Transform(int left,int right);
public sealed class Receiver
{
    public int Calls;
    public int Add(int left,int right) {
        Calls++;
        return left+right; // BREAK_CALLBACK
    }
    public int Fail(int left,int right) {
        try { throw new InvalidOperationException("callback failure"); }
        finally { Calls++; }
    }
}
public static class Program
{
    [DllImport("nilframework",EntryPoint="hex_callback_transform",CallingConvention=CallingConvention.Cdecl)]
    private static extern int Call(int token,int left,int right,out int result);
    [DllImport("nilframework",EntryPoint="hex_callback_collect",CallingConvention=CallingConvention.Cdecl)]
    private static extern int Collect();
    [DllImport("nilframework",EntryPoint="hex_callback_cleanups",CallingConvention=CallingConvention.Cdecl)]
    private static extern int Cleanups();
    private static NativeCallback Create() {
        var receiver=new Receiver();
        return NativeCallback.Register<Transform>(receiver.Add);
    }
    public static int Main()
    {
        int checks=0,result,before=Cleanups();
        var callback=Create(); // receiver/delegate locals leave this frame
        Collect(); // registration is now their only strong root
        int status=Call(callback.Token,7,5,out result); // BREAK_NATIVE_CALLBACK_CALL
        callback.ThrowIfFailed(status);
        if(result==12)checks|=1; // BREAK_CALLBACK_RETURN
        int token=callback.Token;
        callback.Dispose();
        Collect();
        if(Call(token,1,2,out result)==1)checks|=2; // stale token rejected
        var receiver=new Receiver();
        using(var failing=NativeCallback.Register<Transform>(receiver.Fail)) {
            status=Call(failing.Token,7,5,out result);
            if(status==4 && result==0 && receiver.Calls==1)checks|=4;
            Collect(); // the exception must survive in its native strong handle
            try { failing.ThrowIfFailed(status); }
            catch(InvalidOperationException e) { if(e.Message=="callback failure")checks|=8; }
        }
        if(Cleanups()==before+3)checks|=16; // cleanup ran even after callback exception
        return checks; // expected 31
    }
}
