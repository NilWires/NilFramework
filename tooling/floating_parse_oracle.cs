using System;
using System.Collections.Generic;
using System.Globalization;
using NilFramework.CompilerServices;

static class ParseOracle
{
    public static List<string?[]> Run()
    {
        var rows = new List<string?[]>();
        string?[] edges =
        {
            null,
            "",
            " ",
            "+",
            "-",
            ".",
            "1e",
            "e1",
            ".5",
            "1.",
            "1,",
            "1,,2",
            "1,.2",
            ",1",
            "1,2.3,4",
            "1e1,2",
            "  -0  ",
            "NaN",
            "+nan",
            "-NaN",
            "INFINITY",
            "-Infinity",
            "+infinity",
            "\u00a01\u00a0",
            "\u00a0NaN\u00a0",
            "1\0",
            "1 \0",
            "1\0 ",
            "NaN\0",
            "-1e99999999",
            "1e-99999999",
            "0e99999999",
            "5e-324",
            "2.4703282292062327e-324",
            "2.4703282292062328e-324",
            "1.7976931348623157e308",
            "1.7976931348623159e308",
            "3.4028234663852886e38",
            "3.4028235677973366e38",
            "7.0064923216240853546186479164495e-46",
            "1.000000059604644775390625",
            "1.000000059604644775390626",
            "1.00000000000000011102230246251565404236316680908203125",
            "1.00000000000000011102230246251565404236316680908203126",
            "1" + new string('0', 900) + "e-900",
            "1." + new string('0', 900) + "1",
        };
        string halfDigits = System.Numerics.BigInteger.Pow(5, 1075).ToString(CultureInfo.InvariantCulture);
        string half = "0." + new string('0', 1075 - halfDigits.Length) + halfDigits;
        string overflow = ((System.Numerics.BigInteger.One << 54) - 1 << 970).ToString(CultureInfo.InvariantCulture);
        edges =
        [
            .. edges,
            half,
            half + new string('0', 900) + "1",
            overflow,
            (System.Numerics.BigInteger.Parse(overflow) - 1).ToString(CultureInfo.InvariantCulture),
        ];
        int checks = 0;
        void Check(string? text)
        {
            bool d = double.TryParse(
                text,
                NumberStyles.Float | NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture,
                out double x
            );
            bool f = float.TryParse(
                text,
                NumberStyles.Float | NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture,
                out float y
            );
            bool da = FloatingFormat.TryParseDouble(text, out double dx),
                fa = FloatingFormat.TryParseSingle(text, out float fy);
            if (
                d != da
                || f != fa
                || BitConverter.DoubleToInt64Bits(x) != BitConverter.DoubleToInt64Bits(dx)
                || BitConverter.SingleToInt32Bits(y) != BitConverter.SingleToInt32Bits(fy)
            )
                throw new Exception(
                    "Parse mismatch input="
                        + text
                        + " double="
                        + d
                        + "/"
                        + da
                        + " bits="
                        + BitConverter.DoubleToInt64Bits(x)
                        + "/"
                        + BitConverter.DoubleToInt64Bits(dx)
                        + " float="
                        + f
                        + "/"
                        + fa
                        + " bits="
                        + BitConverter.SingleToInt32Bits(y)
                        + "/"
                        + BitConverter.SingleToInt32Bits(fy)
                );
            checks += 2;
            if (rows.Count < edges.Length || rows.Count < 120 && checks % 101 == 0)
                rows.Add(
                    new[]
                    {
                        text,
                        d ? "1" : "0",
                        BitConverter.DoubleToUInt64Bits(x).ToString(),
                        f ? "1" : "0",
                        BitConverter.SingleToUInt32Bits(y).ToString(),
                    }
                );
        }
        foreach (string? text in edges)
            Check(text);
        var random = new Random(2354);
        for (int i = 0; i < 5000; i++)
        {
            ulong bits = (ulong)random.NextInt64() | ((ulong)random.Next(2) << 63);
            double x = BitConverter.UInt64BitsToDouble(bits);
            Check(x.ToString("R", CultureInfo.InvariantCulture));
            Check(x.ToString("G40", CultureInfo.InvariantCulture));
            uint bits32 = (uint)random.NextInt64(0, 1L << 32);
            Check(BitConverter.UInt32BitsToSingle(bits32).ToString("R", CultureInfo.InvariantCulture));
        }
        const string alphabet = "0123456789eE+-,. \t\0nNaAiIfFtTyY";
        for (int i = 0; i < 2000; i++)
        {
            var chars = new char[random.Next(46)];
            for (int j = 0; j < chars.Length; j++)
                chars[j] = alphabet[random.Next(alphabet.Length)];
            Check(new string(chars));
        }
        for (int i = 0; i < 1000; i++)
        {
            var chars = new char[random.Next(1, 1100)];
            for (int j = 0; j < chars.Length; j++)
                chars[j] = (char)('0' + random.Next(10));
            Check(new string(chars) + "e" + random.Next(-1400, 400).ToString(CultureInfo.InvariantCulture));
        }
        Console.Error.WriteLine("Managed parse CLR comparisons=" + checks);
        return rows;
    }
}
