using System.Threading.Tasks;
using NilFramework.Scheduling;
namespace NilFramework.Tests.Tasks;
public static class CoreOnly {
    private static async Task<int> Compute(){await Task.Yield();await Task.Delay(0);return 255;}
    public static int Main(){var task=Compute();Scheduler.RunOnce();return task.Result;}
#if TASK_ASYNC_VOID_PROBE
    private static async void Unsupported(){await Task.Yield();}
    public static int AsyncVoid(){Unsupported();return 255;}
#endif
}
