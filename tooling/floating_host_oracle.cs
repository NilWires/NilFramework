// Compiled outside the checkout by test-floating-format.py; desktop CLR oracle.
using System;
using System.Globalization;
using NilFramework.CompilerServices;

static class FloatingHostOracle
{
    static int checks;

    static void Check(double value, string format)
    {
        string expected = value.ToString(format, CultureInfo.InvariantCulture),
            actual = FloatingFormat.FormatDouble(value, format);
        checks++;
        if (actual != expected)
            throw new Exception(
                "Double bits="
                    + BitConverter.DoubleToUInt64Bits(value).ToString("X16")
                    + " format="
                    + format
                    + " expected="
                    + expected
                    + " actual="
                    + actual
            );
    }

    static void Check(float value, string format)
    {
        string expected = value.ToString(format, CultureInfo.InvariantCulture),
            actual = FloatingFormat.FormatSingle(value, format);
        checks++;
        if (actual != expected)
            throw new Exception(
                "Single bits="
                    + BitConverter.SingleToUInt32Bits(value).ToString("X8")
                    + " format="
                    + format
                    + " expected="
                    + expected
                    + " actual="
                    + actual
            );
    }

    public static int Run()
    {
        string[] formats = { "G", "R", "G0", "G1", "G6", "G9", "G17", "G40", "F0", "F2", "F20", "E0", "E6", "e17" };
        double[] edges =
        {
            0,
            -0.0,
            1,
            -1,
            0.1,
            0.5,
            1.5,
            2.5,
            9.999,
            999.5,
            1e16,
            1e17,
            1e-4,
            1e-5,
            double.Epsilon,
            double.MaxValue,
            double.MinValue,
            double.PositiveInfinity,
            double.NaN,
            BitConverter.UInt64BitsToDouble(0x0010000000000000),
        };
        foreach (double value in edges)
        foreach (string format in formats)
        {
            Check(value, format);
            Check((float)value, format);
        }
        var random = new Random(2354);
        for (int i = 0; i < 20000; i++)
        {
            ulong bits = (ulong)random.NextInt64() | ((ulong)random.Next(2) << 63);
            double value = BitConverter.UInt64BitsToDouble(bits);
            uint bits32 = (uint)random.NextInt64(0, 1L << 32);
            float single = BitConverter.UInt32BitsToSingle(bits32);
            Check(value, "G");
            Check(value, "R");
            Check(single, "G");
            if (i < 2000)
                foreach (string format in formats)
                {
                    Check(value, format);
                    Check(single, format);
                }
        }
        return checks;
    }
}
