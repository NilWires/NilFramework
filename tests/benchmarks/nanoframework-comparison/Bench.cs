// One benchmark source for .NET nanoFramework and NilFramework.
// Every test runs a body `count` times and returns a checksum; the harness doubles `count`
// until one run takes at least 300 ms and prints nanoseconds per iteration.
using System;
using System.Collections;
using System.Device.Gpio;
using System.Text;
using System.Threading;
#if NANOFRAMEWORK
using System.IO.Ports;
using nanoFramework.Hardware.Esp32;
#endif

public static class Program
{
#if NANOFRAMEWORK
    private static SerialPort port;
    private static void Print(string text) { byte[] b = Encoding.UTF8.GetBytes(text + "\r\n"); port.Write(b, 0, b.Length); }
    private const string Runtime = "nanoFramework";
#else
    private static void Print(string text) { Console.WriteLine(text); }
    private const string Runtime = "NilFramework";
#endif

    private sealed class Node { public int Value; public Node Next; }
    private abstract class Shape { public abstract int Area(int k); }
    private sealed class Square : Shape { public int Side; public override int Area(int k) { return Side * k + 1; } }
    private sealed class Strip : Shape { public int Width; public override int Area(int k) { return Width + k; } }
    private interface ICounter { int Step(int k); }
    private sealed class Adder : ICounter { public int Total; public int Step(int k) { Total += k; return Total; } }

    private static readonly Node[] ring = new Node[16];
    private static readonly int[] numbers = new int[256];
    private static GpioPin pin;

    private static int Xorshift(int count)
    {
        uint x = 2463534242u;
        for (int i = 0; i < count; i++) { x ^= x << 13; x ^= x >> 17; x ^= x << 5; }
        return (int)x;
    }
    private static int ArraySum(int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++) sum += numbers[i & 255] ^ i;
        return sum;
    }
    private static int Add3(int a, int b, int c) { return a + (b ^ c); }
    private static int StaticCall(int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++) sum = Add3(sum, i, 7);
        return sum;
    }
    private static int VirtualCall(int count)
    {
        Shape a = new Square { Side = 3 }, b = new Strip { Width = 5 };
        int sum = 0;
        for (int i = 0; i < count; i++) sum += ((i & 1) == 0 ? a : b).Area(i & 15);
        return sum;
    }
    private static int InterfaceCall(int count)
    {
        ICounter counter = new Adder();
        int last = 0;
        for (int i = 0; i < count; i++) last = counter.Step(i & 3);
        return last;
    }
    private static int FloatMath(int count)
    {
        float value = 1.0f;
        for (int i = 0; i < count; i++) { value = value * 1.0001f + 0.5f; if (value > 1000f) value -= 999f; }
        return (int)(value * 100f);
    }
    private static int NewObject(int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++) { Node node = new Node(); node.Value = i; Node next = ring[(i + 1) & 15]; if (next != null) next.Next = null; node.Next = next; ring[i & 15] = node; sum += node.Value & 1; }
        return sum;
    }
    private static int NewByteArray(int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++) { byte[] buffer = new byte[64]; buffer[i & 63] = 1; sum += buffer.Length; }
        return sum;
    }
    private static int StringConcat(int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++) { string text = "value=" + (i & 1023).ToString(); sum += text.Length; }
        return sum;
    }
    private static int Builder(int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            StringBuilder builder = new StringBuilder();
            for (int k = 0; k < 8; k++) builder.Append("ab").Append(k);
            sum += builder.ToString().Length;
        }
        return sum;
    }
    private static int ListOfBoxed(int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            ArrayList list = new ArrayList();
            for (int k = 0; k < 16; k++) list.Add(k + i);
            for (int k = 0; k < 16; k++) sum += (int)list[k] & 1;
        }
        return sum;
    }
    private static int ThrowCatch(int count)
    {
        int caught = 0;
        for (int i = 0; i < count; i++) { try { if (i >= 0) throw new InvalidOperationException(); } catch (InvalidOperationException) { caught++; } }
        return caught;
    }
    private static int GpioWrite(int count)
    {
        for (int i = 0; i < count; i++) pin.Write((i & 1) == 0 ? PinValue.High : PinValue.Low);
        return count;
    }

    private static int Call(int test, int count)
    {
        switch (test)
        {
            case 0: return Xorshift(count);
            case 1: return ArraySum(count);
            case 2: return StaticCall(count);
            case 3: return VirtualCall(count);
            case 4: return InterfaceCall(count);
            case 5: return FloatMath(count);
            case 6: return NewObject(count);
            case 7: return NewByteArray(count);
            case 8: return StringConcat(count);
            case 9: return Builder(count);
            case 10: return ListOfBoxed(count);
            case 11: return ThrowCatch(count);
            default: return GpioWrite(count);
        }
    }
    private static readonly string[] names = { "xorshift", "array-sum", "static-call", "virtual-call", "interface-call", "float-math", "new-object", "new-byte-64", "string-concat", "string-builder", "arraylist-16-boxed", "throw-catch", "gpio-write" };

    private static void Measure(int round, int test)
    {
        int count = 64;
        while (true)
        {
            long start = DateTime.UtcNow.Ticks;
            int check = Call(test, count);
            long ticks = DateTime.UtcNow.Ticks - start;
            if (ticks >= 3000000 || count >= 1 << 28)
            {
                Print("BENCH " + Runtime + " round=" + round + " test=" + names[test] + " ns=" + (ticks * 100 / count).ToString() + " count=" + count + " check=" + check);
                return;
            }
            count *= 2;
        }
    }

    public static void Main()
    {
#if NANOFRAMEWORK
        Configuration.SetPinFunction(16, DeviceFunction.COM2_TX);
        Configuration.SetPinFunction(17, DeviceFunction.COM2_RX);
        port = new SerialPort("COM2", 115200, Parity.None, 8, StopBits.One);
        port.Open();
#endif
        Thread.Sleep(3000);
        for (int i = 0; i < numbers.Length; i++) numbers[i] = i * 7919;
        pin = new GpioController().OpenPin(2, PinMode.Output);
        Print("BENCH " + Runtime + " start");
        for (int round = 0; round < 10; round++)
            for (int test = 0; test < names.Length; test++)
            {
                try { Measure(round, test); }
                catch (Exception error) { Print("BENCH " + Runtime + " round=" + round + " test=" + names[test] + " FAILED " + error.Message); }
            }
        Print("BENCH " + Runtime + " done");
        while (true) { Thread.Sleep(1000); Print("BENCH " + Runtime + " idle"); }
    }
}
