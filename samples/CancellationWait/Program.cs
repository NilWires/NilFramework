using System;
using System.Threading;
namespace NilFramework.Samples.CancellationWait;
public static class Program
{
    public static int Main()
    {
        using var source=new CancellationTokenSource();
        var token=source.Token;
        var completion=token.WaitHandle;
        if(completion.WaitOne(0))return 1;
        source.CancelAfter(5);
        if(!completion.WaitOne(100) || !token.IsCancellationRequested)return 2;
        GC.Collect();
        if(!completion.WaitOne(0) || completion!=token.WaitHandle)return 3;
        return 255;
    }
}
