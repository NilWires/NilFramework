using System;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Device.Spi;
using NilFramework.Scheduling;
namespace NilFramework.Tests.Tasks;
public static partial class Cases {
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="task_model_fault")]private static extern void BackendFault(int mode,int ticket);
    [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="task_model_recover")]private static extern int RecoverBackend();
    public static int DeviceBackendFaults(){
        for(int mode=1;mode<=2;mode++){
            using var spi=SpiDevice.Create(new SpiConnectionSettings(0));
            using var cancel=new CancellationTokenSource();
            Pause(1);byte[] tx=new byte[8],rx=new byte[8];
            var operation=spi.BeginTransferFullDuplex(new SpanByte(tx),new SpanByte(rx));
            var task=NilFramework.Devices.DeviceTask.Start(operation,-1,cancel.Token);
            BackendFault(mode,operation.Ticket);if(mode==2)cancel.Cancel();
            for(int i=0;i<8;i++){try{Scheduler.RunOnce(1);}catch(Exception){return 1;}}
            if(!task.IsFaulted || Handles()==0 || Channels()==0)return 2;
            // Failed release must quarantine resources, without stopping continuations.
            effects=0;Scheduler.Post(Increment);Scheduler.RunOnce(1);if(effects!=1)return 3;
            Collect();if(RecoverBackend()!=0 || Handles()!=0 || Channels()!=0)return 4;
            Pause(0);var retry=spi.TransferFullDuplexAsync(new SpanByte(tx),new SpanByte(rx));
            for(int i=0;i<20 && !retry.IsCompleted;i++)Scheduler.RunOnce(1);
            if(!retry.IsCompletedSuccessfully || Handles()!=0 || Channels()!=0)return 5;
        }
        return 255;
    }
}
