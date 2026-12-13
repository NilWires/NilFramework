using System;
using System.Threading;
using System.Runtime.InteropServices;
using NilFramework.Scheduling;
namespace SleepTests;
public static class Cases
{
    static void Check(bool value){if(!value)throw new InvalidOperationException("sleep assertion");}
    [DllImport("nilframework",EntryPoint="sleep_model_reset",CallingConvention=CallingConvention.Cdecl)]static extern void Reset();
    [DllImport("nilframework",EntryPoint="sleep_model_calls",CallingConvention=CallingConvention.Cdecl)]static extern int Calls();
    [DllImport("nilframework",EntryPoint="sleep_model_last",CallingConvention=CallingConvention.Cdecl)]static extern int Last();
    [DllImport("nilframework",EntryPoint="sleep_model_fail",CallingConvention=CallingConvention.Cdecl)]static extern void Fail();
    public static int Validation()
    {
        Reset();bool rejected=false;
        try{Thread.Sleep(-2);}catch(ArgumentOutOfRangeException e){rejected=e.ParamName=="millisecondsTimeout";}
        Check(rejected&&Calls()==0);rejected=false;
        // The refusal is the explicit park boundary used by unmodified samples.
        try{Thread.Sleep(Timeout.Infinite);}catch(NotSupportedException e){rejected=e.Message=="Infinite thread suspension is outside this profile.";}
        Check(rejected&&Calls()==0);
        Thread.Sleep(0);Check(Calls()==1&&Last()==0);
        Thread.Sleep(1);Check(Calls()==2&&Last()==1);
        Thread.Sleep(int.MaxValue);Check(Calls()==3&&Last()==int.MaxValue);
        Check(Scheduler.NowTicks==((long)int.MaxValue+1)*10000);
        return 255;
    }
    // A program that only sleeps for finite times must not link the scheduler
    // or any GPIO/event adapter; the driver checks the generated module.
    public static int FiniteOnly()
    {
        Reset();Thread.Sleep(2);Thread.Sleep(TimeSpan.FromMilliseconds(3));
        return Calls()==2&&Last()==3 ? 255 : 1;
    }
    public static int CallbackBoundary()
    {
        Reset();int fired=0;
        Scheduler.Post(()=>{Thread.Sleep(2);fired++;});
        Thread.Sleep(3);Check(fired==0&&Calls()==1&&Scheduler.PendingContinuations==1);
        Scheduler.RunOnce(1);Check(fired==1&&Calls()==2&&Scheduler.PendingContinuations==0);
        return 255;
    }
    public static int Failures()
    {
        Reset();Fail();bool rejected=false;
        try{Thread.Sleep(7);}catch(InvalidOperationException){rejected=true;}
        Check(rejected&&Calls()==1);Thread.Sleep(8);Check(Calls()==2&&Last()==8);
        return 255;
    }
    public static int Conversions()
    {
        Check(Convert.ToByte(false)==0&&Convert.ToByte(true)==1);
        for(int i=0;i<=255;i++)Check(Convert.ToBoolean((byte)i)==(i!=0));
        return 255;
    }
}
