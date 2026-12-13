using System;
using System.Runtime.InteropServices;
using NilFramework.Interop;
namespace ManagedDelegates;
public static class NativeCases
{
    [DllImport("nilframework",EntryPoint="hex_delegate_i32",CallingConvention=CallingConvention.Cdecl)]private static extern int Call(int token,int argument,out int result);
    [DllImport("nilframework",EntryPoint="hex_delegate_collect",CallingConvention=CallingConvention.Cdecl)]private static extern int Collect();
    public static int Run()
    {
        int checks=0,value=7;Func<int,int> function=n=>value+n;
        var registration=NativeCallback.Register(function);int token=registration.Token;
        registration.ThrowIfFailed(Call(token,3,out int result));if(result==10)checks|=1;
        function=null!;if(Collect()==0)checks|=2;
        value=11;registration.ThrowIfFailed(Call(token,-5,out result));if(result==6)checks|=4;
        registration.Dispose();registration.Dispose();if(!registration.IsRegistered)checks|=8;
        if(Call(token,1,out result)!=0)checks|=16;
        using(var next=NativeCallback.Register<Func<int,int>>(n=>n*2)){
            next.ThrowIfFailed(Call(next.Token,9,out result));if(result==18 && next.Token!=token)checks|=32;
        }
        var error=new ApplicationException("generic callback");
        using(var broken=NativeCallback.Register<Func<int,int>>(n=>throw error)){
            try{broken.ThrowIfFailed(Call(broken.Token,1,out result));}catch(ApplicationException caught){if(object.ReferenceEquals(caught,error))checks|=64;}
            if(broken.TakeException()==null)checks|=128;
        }
        return checks;
    }
}
