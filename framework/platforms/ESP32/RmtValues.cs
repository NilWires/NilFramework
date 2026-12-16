using System;
using System.Collections;

namespace nanoFramework.Hardware.Esp32.Rmt;

public class RmtSymbol
{
    ushort first,
        second;

    public RmtSymbol(ushort duration0, bool level0, ushort duration1, bool level1)
    {
        Duration0 = duration0;
        Duration1 = duration1;
        Level0 = level0;
        Level1 = level1;
    }

    public ushort Duration0
    {
        get => first;
        set
        {
            if (value > 32767)
                throw new ArgumentOutOfRangeException();
            first = value;
        }
    }
    public ushort Duration1
    {
        get => second;
        set
        {
            if (value > 32767)
                throw new ArgumentOutOfRangeException();
            second = value;
        }
    }
    public bool Level0 { get; set; }
    public bool Level1 { get; set; }
    internal uint Packed => (uint)(first | (Level0 ? 32768 : 0)) | ((uint)(second | (Level1 ? 32768 : 0)) << 16);

    internal static RmtSymbol Unpack(uint value) =>
        new RmtSymbol(
            (ushort)(value & 32767),
            (value & 32768) != 0,
            (ushort)((value >> 16) & 32767),
            (value & 0x80000000) != 0
        );
}

public class RmtSymbols : IEnumerable
{
    RmtSymbol[] values = new RmtSymbol[8];
    int count;

    public RmtSymbols() { }

    public RmtSymbols(RmtSymbol[] symbolsArray)
    {
        if (symbolsArray == null)
            throw new ArgumentNullException(nameof(symbolsArray));
        foreach (var symbol in symbolsArray)
            Add(symbol);
    }

    public int Count => count;
    public RmtSymbol this[int index]
    {
        get
        {
            if ((uint)index >= (uint)count)
                throw new IndexOutOfRangeException();
            return values[index];
        }
        set
        {
            if ((uint)index >= (uint)count)
                throw new IndexOutOfRangeException();
            if (value == null)
                throw new ArgumentNullException(nameof(value));
            values[index] = value;
        }
    }

    public void Add(RmtSymbol cmd)
    {
        if (cmd == null)
            throw new ArgumentNullException(nameof(cmd));
        if (count == 4096)
            throw new ArgumentOutOfRangeException();
        if (count == values.Length)
        {
            var larger = new RmtSymbol[count * 2];
            Array.Copy(values, larger, count);
            values = larger;
        }
        values[count++] = cmd;
    }

    public void Clear()
    {
        for (int i = 0; i < count; i++)
            values[i] = null;
        count = 0;
    }

    public RmtSymbol[] ToArray()
    {
        var result = new RmtSymbol[count];
        Array.Copy(values, result, count);
        return result;
    }

    public byte[] Serialize()
    {
        var result = new byte[count * 4];
        for (int i = 0; i < count; i++)
        {
            uint bits = values[i].Packed;
            for (int j = 0; j < 4; j++)
                result[i * 4 + j] = (byte)(bits >> (8 * j));
        }
        return result;
    }

    public IEnumerator GetEnumerator() => ((IEnumerable)(object)ToArray()).GetEnumerator();
}

public abstract class RmtChannelSettings
{
    int pin,
        resolution = 1000000;
    byte blocks = 1;
    public int PinNumber
    {
        get => pin;
        set
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException();
            pin = value;
        }
    }
    public int ResolutionHz
    {
        get => resolution;
        set
        {
            if (value < 1)
                throw new ArgumentOutOfRangeException();
            resolution = value;
        }
    }
    public byte NumberOfMemoryBlocks
    {
        get => blocks;
        set
        {
            if (value < 1 || value > 8)
                throw new ArgumentOutOfRangeException();
            blocks = value;
        }
    }
    public bool SignalInverterEnabled { get; set; }

    protected RmtChannelSettings(int pinNumber)
    {
        PinNumber = pinNumber;
    }

    internal void Copy(RmtChannelSettings other)
    {
        PinNumber = other.PinNumber;
        ResolutionHz = other.ResolutionHz;
        NumberOfMemoryBlocks = other.NumberOfMemoryBlocks;
        SignalInverterEnabled = other.SignalInverterEnabled;
    }
}

public sealed class TransmitChannelSettings : RmtChannelSettings
{
    int frequency = 38000,
        loops = 1;
    float duty = 33;

    public TransmitChannelSettings(int pinNumber)
        : base(pinNumber) { }

    public bool EnableCarrierWave { get; set; }
    public bool CarrierLevel { get; set; } = true;
    public bool CarrierAlwaysOn { get; set; }
    public bool EnableLooping { get; set; }
    public bool EnableIdleLevelOutput { get; set; } = true;
    public bool IdleLevel { get; set; }
    public int CarrierWaveFrequency
    {
        get => frequency;
        set
        {
            if (value < 1)
                throw new ArgumentOutOfRangeException();
            frequency = value;
        }
    }
    public float CarrierWaveDutyPercentage
    {
        get => duty;
        set
        {
            if (!(value > 0 && value <= 100))
                throw new ArgumentOutOfRangeException();
            duty = value;
        }
    }
    public int LoopCount
    {
        get => loops;
        set
        {
            if (value < 1 || value > 1023)
                throw new ArgumentOutOfRangeException();
            loops = value;
        }
    }

    internal TransmitChannelSettings(TransmitChannelSettings other)
        : base(other.PinNumber)
    {
        Copy(other);
        EnableCarrierWave = other.EnableCarrierWave;
        CarrierLevel = other.CarrierLevel;
        CarrierAlwaysOn = other.CarrierAlwaysOn;
        EnableLooping = other.EnableLooping;
        EnableIdleLevelOutput = other.EnableIdleLevelOutput;
        IdleLevel = other.IdleLevel;
        CarrierWaveFrequency = other.CarrierWaveFrequency;
        CarrierWaveDutyPercentage = other.CarrierWaveDutyPercentage;
        LoopCount = other.LoopCount;
    }
}

public sealed class ReceiverChannelSettings : RmtChannelSettings
{
    int frequency = 38000,
        size = 100;
    float duty = 33;
    TimeSpan timeout = TimeSpan.FromSeconds(1);

    public ReceiverChannelSettings(int pinNumber)
        : base(pinNumber) { }

    public uint IdleThreshold { get; set; } = 12000000;
    public uint FilterThreshold { get; set; } = 1200;
    public bool EnableDemodulation { get; set; } = true;
    public bool CarrierLevel { get; set; } = true;
    public int CarrierWaveFrequency
    {
        get => frequency;
        set
        {
            if (value < 1)
                throw new ArgumentOutOfRangeException();
            frequency = value;
        }
    }
    public float CarrierWaveDutyPercentage
    {
        get => duty;
        set
        {
            if (!(value > 0 && value <= 100))
                throw new ArgumentOutOfRangeException();
            duty = value;
        }
    }
    public int BufferSize
    {
        get => size;
        set
        {
            if (value < 1)
                throw new ArgumentOutOfRangeException();
            size = value;
        }
    }
    public TimeSpan ReceiveTimeout
    {
        get => timeout;
        set
        {
            if (value.Ticks < 0)
                throw new ArgumentOutOfRangeException();
            timeout = value;
        }
    }

    internal ReceiverChannelSettings(ReceiverChannelSettings other)
        : base(other.PinNumber)
    {
        Copy(other);
        IdleThreshold = other.IdleThreshold;
        FilterThreshold = other.FilterThreshold;
        EnableDemodulation = other.EnableDemodulation;
        CarrierLevel = other.CarrierLevel;
        CarrierWaveFrequency = other.CarrierWaveFrequency;
        CarrierWaveDutyPercentage = other.CarrierWaveDutyPercentage;
        BufferSize = other.BufferSize;
        ReceiveTimeout = other.ReceiveTimeout;
    }
}

public enum EncoderType : byte
{
    None,
    Copy,
    Byte,
}

public abstract class EncoderSettings
{
    public EncoderType Type { get; }

    private protected EncoderSettings(EncoderType t)
    {
        Type = t;
    }
}

public class ByteEncoderSettings : EncoderSettings
{
    public RmtSymbol Bit0 { get; }
    public RmtSymbol Bit1 { get; }
    public bool MsbFirst { get; }
    public int ByteLength { get; }

    public ByteEncoderSettings(RmtSymbol bit0, RmtSymbol bit1, bool msbFirst, int byteLength = 0)
        : base(EncoderType.Byte)
    {
        if (bit0 == null || bit1 == null)
            throw new ArgumentNullException();
        if (byteLength < 0)
            throw new ArgumentOutOfRangeException();
        Bit0 = bit0;
        Bit1 = bit1;
        MsbFirst = msbFirst;
        ByteLength = byteLength;
    }
}

public class CopyEncoderSettings : EncoderSettings
{
    internal readonly byte[] FixedData;

    public CopyEncoderSettings()
        : base(EncoderType.Copy) { }

    public CopyEncoderSettings(RmtSymbols symbols)
        : base(EncoderType.Copy)
    {
        FixedData = symbols == null ? null : symbols.Serialize();
    }

    public CopyEncoderSettings(RmtSymbol[] symbols)
        : this(new RmtSymbols(symbols)) { }
}

public class EncoderData
{
    int loops = 1;
    public byte[] Data { get; set; }
    public int Loop
    {
        get => loops;
        set
        {
            if (value < 1)
                throw new ArgumentOutOfRangeException();
            loops = value;
        }
    }

    public EncoderData(byte[] data, int loop = 1)
    {
        Data = data;
        Loop = loop;
    }
}
