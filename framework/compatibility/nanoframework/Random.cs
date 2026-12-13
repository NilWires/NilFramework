// Seeded engine adapted from dotnet/runtime v10.0.0 Random.CompatImpl.cs.
// Copyright (c) .NET Foundation and Contributors. MIT; see framework/THIRD-PARTY-NOTICES.txt.
using System.Runtime.InteropServices;
namespace System;

/// <summary>Single-owner, noncryptographic PRNG. Explicit seeds use the .NET compatibility sequence.</summary>
public class Random
{
    private readonly int[] seedArray;
    private int next, nextp;
    private static int serial;
    public Random() : this(DefaultSeed()) { }
    public Random(int seed)
    {
        unchecked
        {
            seedArray = new int[56];
            int subtraction = seed == int.MinValue ? int.MaxValue : seed < 0 ? -seed : seed;
            int mj = 161803398 - subtraction, mk = 1, ii = 0;
            seedArray[55] = mj;
            for (int i = 1; i < 55; i++)
            {
                if ((ii += 21) >= 55) ii -= 55;
                seedArray[ii] = mk; mk = mj - mk;
                if (mk < 0) mk += int.MaxValue;
                mj = seedArray[ii];
            }
            for (int k = 1; k < 5; k++)
                for (int i = 1; i < 56; i++)
                {
                    int n = i + 30; if (n >= 55) n -= 55;
                    seedArray[i] -= seedArray[1 + n];
                    if (seedArray[i] < 0) seedArray[i] += int.MaxValue;
                }
            nextp = 21;
        }
    }
    private static int DefaultSeed()
    {
        unchecked { serial++; return (int)(Clock() >> 7) ^ serial * (int)0x9e3779b9U; }
    }
    [DllImport("nilframework", EntryPoint = "hex_clock_ticks", CallingConvention = CallingConvention.Cdecl)]
    private static extern long Clock();
    private int InternalSample()
    {
        unchecked
        {
            int a = next + 1; if (a >= 56) a = 1;
            int b = nextp + 1; if (b >= 56) b = 1;
            int value = seedArray[a] - seedArray[b];
            if (value == int.MaxValue) value--;
            if (value < 0) value += int.MaxValue;
            seedArray[a] = value; next = a; nextp = b; return value;
        }
    }
    protected virtual double Sample() => InternalSample() * (1.0 / int.MaxValue);
    public virtual int Next() => InternalSample();
    public virtual int Next(int maxValue)
    {
        if (maxValue < 0) throw new ArgumentOutOfRangeException(nameof(maxValue));
        return (int)(Sample() * maxValue);
    }
    private double LargeSample()
    {
        int value = InternalSample(); if (InternalSample() % 2 == 0) value = -value;
        double result = value; result += int.MaxValue - 1; return result / (2U * int.MaxValue - 1);
    }
    public virtual int Next(int minValue, int maxValue)
    {
        if (minValue > maxValue) throw new ArgumentOutOfRangeException(nameof(minValue));
        long range = (long)maxValue - minValue;
        return range <= int.MaxValue ? (int)(Sample() * range) + minValue : (int)((long)(LargeSample() * range) + minValue);
    }
    public virtual double NextDouble() => Sample();
    public virtual void NextBytes(byte[] buffer)
    {
        if (buffer == null) throw new ArgumentNullException(nameof(buffer));
        for (int i = 0; i < buffer.Length; i++) buffer[i] = unchecked((byte)InternalSample());
    }
}
