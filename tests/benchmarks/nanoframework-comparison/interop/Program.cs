using System;
using System.Runtime.InteropServices;
using System.Threading;
using NilFramework.Interop;

public delegate int Transform(int left, int right);
public static class Program
{
    [DllImport("nilframework", EntryPoint = "my_add", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Add(int left, int right);
    [DllImport("nilframework", EntryPoint = "my_add_loop", CallingConvention = CallingConvention.Cdecl)]
    private static extern int AddLoopInC(int count);
    [DllImport("nilframework", EntryPoint = "my_sum", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Sum(byte[] data, int count);
    [DllImport("nilframework", EntryPoint = "my_transform", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeTransform(int token, int left, int right, out int result);
    [DllImport("nilframework", EntryPoint = "esp_timer_get_time", CallingConvention = CallingConvention.Cdecl)]
    private static extern long Microseconds();

    private static int Twice(int left, int right) { return left + 2 * right; }
    private static void Report(string name, long microseconds, int count, int check) { Console.WriteLine("INTEROP " + name + " ns=" + (microseconds * 1000 / count) + " count=" + count + " check=" + check); }

    public static void Main()
    {
        Thread.Sleep(8000);
        const int N = 1000000;
        byte[] data = new byte[64]; for (int i = 0; i < data.Length; i++) data[i] = (byte)i;
        for (int round = 0; round < 5; round++)
        {
            long start = Microseconds(); int sum = 0;
            for (int i = 0; i < N; i++) sum = Add(sum, i);
            Report("pinvoke-add", Microseconds() - start, N, sum);

            start = Microseconds(); sum = AddLoopInC(N);
            Report("c-call-add", Microseconds() - start, N, sum);

            start = Microseconds(); sum = 0;
            for (int i = 0; i < N; i++) sum += i & 1;
            Report("empty-loop", Microseconds() - start, N, sum);

            start = Microseconds(); sum = 0;
            for (int i = 0; i < 100000; i++) sum += Sum(data, data.Length);
            Report("pinvoke-array-64", Microseconds() - start, 100000, sum);

            using (var callback = NativeCallback.Register<Transform>(new Transform(Twice)))
            {
                start = Microseconds(); sum = 0;
                for (int i = 0; i < 100000; i++) { int status = NativeTransform(callback.Token, i, 3, out int result); if (status != 0) { callback.ThrowIfFailed(status); } sum += result; }
                Report("callback-through-c", Microseconds() - start, 100000, sum);
            }
        }
        Console.WriteLine("BENCH interop done");
        while (true) Thread.Sleep(1000);
    }
}
