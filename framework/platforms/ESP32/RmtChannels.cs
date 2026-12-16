using System;
using System.Runtime.InteropServices;

namespace nanoFramework.Hardware.Esp32.Rmt;

internal static class RmtNative
{
    internal static int Check(int value)
    {
        if (value == -6)
            throw new NotSupportedException("RMT capability is not installed.");
        if (value == -2)
            throw new ArgumentException("Invalid RMT configuration or buffer.");
        if (value == -3)
            throw new InvalidOperationException("RMT resource is busy.");
        if (value == -7)
            throw new TimeoutException();
        if (value < 0)
            throw new global::System.IO.IOException("RMT operation failed.");
        return value;
    }

    [DllImport("nilframework", EntryPoint = "hex_rmt_open", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int Open(int[] config, int count);

    [DllImport("nilframework", EntryPoint = "hex_rmt_close", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int Close(int token);

    [DllImport("nilframework", EntryPoint = "hex_rmt_change", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int Change(int token, int field, int value);

    [DllImport("nilframework", EntryPoint = "hex_rmt_send", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int Send(int token, byte[] data, int count, int wait);

    [DllImport("nilframework", EntryPoint = "hex_rmt_receive", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int Receive(int token, byte[] data, int capacity, int timeout);

    [DllImport("nilframework", EntryPoint = "hex_rmt_start", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int Start(int token, int start);

    [DllImport("nilframework", EntryPoint = "hex_rmt_idle", CallingConvention = CallingConvention.Cdecl)]
    internal static extern int Idle(int token);
}

public abstract class RmtChannel
{
    protected readonly RmtChannelSettings _settings;
    protected int token;
    protected bool _disposed;

    protected RmtChannel(RmtChannelSettings settings)
    {
        if (settings == null)
            throw new ArgumentNullException(nameof(settings));
        if (settings is ReceiverChannelSettings rx)
            _settings = new ReceiverChannelSettings(rx);
        else if (settings is TransmitChannelSettings tx)
            _settings = new TransmitChannelSettings(tx);
        else
            throw new NotSupportedException("Unknown RMT settings type.");
    }

    protected void Alive()
    {
        if (_disposed || token == 0)
            throw new ObjectDisposedException("RmtChannel");
    }

    protected void Change(int field, int value)
    {
        Alive();
        RmtNative.Check(RmtNative.Change(token, field, value));
    }

    public int Pin
    {
        get
        {
            Alive();
            return _settings.PinNumber;
        }
        set
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException();
            Change(1, value);
            _settings.PinNumber = value;
        }
    }
    public int ResolutionHz
    {
        get
        {
            Alive();
            return _settings.ResolutionHz;
        }
        set
        {
            if (value < 1)
                throw new ArgumentOutOfRangeException();
            Change(2, value);
            _settings.ResolutionHz = value;
        }
    }
    public byte NumberOfMemoryBlocks
    {
        get
        {
            Alive();
            return _settings.NumberOfMemoryBlocks;
        }
        set
        {
            if (value < 1 || value > 8)
                throw new ArgumentOutOfRangeException();
            Change(3, value);
            _settings.NumberOfMemoryBlocks = value;
        }
    }

    protected void Open()
    {
        int[] config = new int[18];
        config[1] = _settings.PinNumber;
        config[2] = _settings.ResolutionHz;
        config[3] = _settings.NumberOfMemoryBlocks;
        config[4] = _settings.SignalInverterEnabled ? 1 : 0;
        if (_settings is ReceiverChannelSettings rx)
        {
            if (rx.BufferSize > 4096 || rx.ReceiveTimeout.Ticks > 600000000L)
                throw new NotSupportedException("RMT receive is bounded to 4096 symbols and 60 seconds.");
            config[0] = 1;
            config[5] = rx.EnableDemodulation ? 1 : 0;
            config[6] = rx.CarrierLevel ? 1 : 0;
            config[7] = rx.CarrierWaveFrequency;
            config[8] = BitConverter.SingleToInt32Bits(rx.CarrierWaveDutyPercentage);
            config[13] = unchecked((int)rx.FilterThreshold);
            config[14] = unchecked((int)rx.IdleThreshold);
            config[15] = (int)((rx.ReceiveTimeout.Ticks + 9999) / 10000);
            config[16] = rx.BufferSize;
        }
        else
        {
            var tx = (TransmitChannelSettings)_settings;
            config[5] = tx.EnableCarrierWave ? 1 : 0;
            config[6] = tx.CarrierLevel ? 1 : 0;
            config[7] = tx.CarrierWaveFrequency;
            config[8] = BitConverter.SingleToInt32Bits(tx.CarrierWaveDutyPercentage);
            config[9] = tx.IdleLevel ? 1 : 0;
            config[10] = tx.EnableIdleLevelOutput ? 1 : 0;
            config[11] = tx.EnableLooping ? 1 : 0;
            config[12] = tx.LoopCount;
            config[17] = tx.CarrierAlwaysOn ? 1 : 0;
        }
        token = RmtNative.Check(RmtNative.Open(config, config.Length));
        if (token == 0)
            throw new InvalidOperationException("Invalid RMT token.");
    }

    protected void Close()
    {
        if (_disposed)
            return;
        RmtNative.Check(RmtNative.Close(token));
        token = 0;
        _disposed = true;
    }
}

public class ReceiverChannel : RmtChannel, IDisposable
{
    readonly ReceiverChannelSettings settings;

    public ReceiverChannel(ReceiverChannelSettings settings)
        : base(settings)
    {
        this.settings = (ReceiverChannelSettings)_settings;
        Open();
    }

    public uint IdleThreshold
    {
        get
        {
            Alive();
            return settings.IdleThreshold;
        }
        set
        {
            Change(14, unchecked((int)value));
            settings.IdleThreshold = value;
        }
    }
    public uint FilterThreshold
    {
        get
        {
            Alive();
            return settings.FilterThreshold;
        }
        set
        {
            Change(13, unchecked((int)value));
            settings.FilterThreshold = value;
        }
    }

    public void Start()
    {
        Alive();
        RmtNative.Check(RmtNative.Start(token, 1));
    }

    public void Stop()
    {
        Alive();
        RmtNative.Check(RmtNative.Start(token, 0));
    }

    RmtSymbols Read(int timeout)
    {
        Alive();
        var bytes = new byte[settings.BufferSize * 4];
        int count = RmtNative.Check(RmtNative.Receive(token, bytes, bytes.Length, timeout));
        if (count == 0)
            return null;
        var result = new RmtSymbols();
        for (int i = 0; i < count; i += 4)
            result.Add(RmtSymbol.Unpack(BitConverter.ToUInt32(bytes, i)));
        return result;
    }

    public RmtSymbols TryGetReceivedSymbols() => Read(-1);

    public RmtSymbols Receive() => Read((int)((settings.ReceiveTimeout.Ticks + 9999) / 10000));

    public void Dispose() => Dispose(true);

    protected virtual void Dispose(bool disposing) => Close();
}

public class TransmitterEncodedChannel : RmtChannel, IDisposable
{
    sealed class Plan
    {
        internal bool bytes,
            msb;
        internal uint zero,
            one;
        internal int length;
        internal byte[] data;
    }

    readonly TransmitChannelSettings settings;
    readonly Plan[] plans;

    public TransmitterEncodedChannel(TransmitChannelSettings settings, EncoderSettings[] encoderSettings)
        : base(settings)
    {
        this.settings = (TransmitChannelSettings)_settings;
        if (encoderSettings == null)
            encoderSettings = new EncoderSettings[] { new CopyEncoderSettings() };
        if (encoderSettings.Length < 1 || encoderSettings.Length > 8)
            throw new ArgumentOutOfRangeException();
        plans = new Plan[encoderSettings.Length];
        for (int i = 0; i < plans.Length; i++)
        {
            var plan = new Plan();
            if (encoderSettings[i] is ByteEncoderSettings b)
            {
                plan.bytes = true;
                plan.msb = b.MsbFirst;
                plan.zero = b.Bit0.Packed;
                plan.one = b.Bit1.Packed;
                plan.length = b.ByteLength;
            }
            else if (encoderSettings[i] is CopyEncoderSettings c)
            {
                if (c.FixedData != null)
                {
                    plan.data = new byte[c.FixedData.Length];
                    Array.Copy(c.FixedData, plan.data, c.FixedData.Length);
                }
            }
            else
                throw new NotSupportedException("Unknown RMT encoder.");
            plans[i] = plan;
        }
        Open();
    }

    public bool IsChannelIdle
    {
        get
        {
            Alive();
            return RmtNative.Check(RmtNative.Idle(token)) != 0;
        }
    }
    public bool EnableLooping
    {
        get
        {
            Alive();
            return settings.EnableLooping;
        }
        set
        {
            Change(11, value ? 1 : 0);
            settings.EnableLooping = value;
        }
    }
    public int LoopCount
    {
        get
        {
            Alive();
            return settings.LoopCount;
        }
        set
        {
            if (value < 1 || value > 1023)
                throw new ArgumentOutOfRangeException();
            Change(12, value);
            settings.LoopCount = value;
        }
    }
    public bool CarrierLevel
    {
        get
        {
            Alive();
            return settings.CarrierLevel;
        }
        set
        {
            Change(6, value ? 1 : 0);
            settings.CarrierLevel = value;
        }
    }
    public bool IdleLevel
    {
        get
        {
            Alive();
            return settings.IdleLevel;
        }
        set
        {
            Change(9, value ? 1 : 0);
            settings.IdleLevel = value;
        }
    }

    protected internal uint NativeTxWriteSymbolItems(byte[] item, bool waitTxDone)
    {
        Alive();
        if (item == null)
            throw new ArgumentNullException(nameof(item));
        RmtNative.Check(RmtNative.Send(token, item, item.Length, waitTxDone ? 1 : 0));
        return (uint)(item.Length / 4);
    }

    public void SendWithEncoders(EncoderData[] encoderData, bool waitTxDone = true)
    {
        Alive();
        if (encoderData == null)
            throw new ArgumentNullException(nameof(encoderData));
        var inputs = new byte[plans.Length][];
        var loops = new int[plans.Length];
        var counts = new int[plans.Length];
        int dynamicIndex = 0,
            total = 0;
        for (int i = 0; i < plans.Length; i++)
        {
            var plan = plans[i];
            byte[] data;
            int loop = 1;
            if (plan.data != null)
                data = plan.data;
            else
            {
                if (dynamicIndex >= encoderData.Length || encoderData[dynamicIndex] == null)
                    throw new ArgumentException("Missing RMT encoder data.");
                var input = encoderData[dynamicIndex++];
                data = input.Data;
                loop = input.Loop;
                if (data == null)
                    throw new ArgumentNullException("data");
            }
            int count = plan.bytes && plan.length != 0 ? plan.length : data.Length;
            if (count > data.Length || (!plan.bytes && count % 4 != 0))
                throw new ArgumentException("Invalid encoder input.");
            long bytes = (long)count * (plan.bytes ? 32 : 1) * loop;
            if (bytes > 32768 - total)
                throw new ArgumentOutOfRangeException("encoderData");
            total += (int)bytes;
            inputs[i] = data;
            loops[i] = loop;
            counts[i] = count;
        }
        if (dynamicIndex != encoderData.Length)
            throw new ArgumentException("Extra RMT encoder data.");
        var output = new byte[total];
        int at = 0;
        for (int i = 0; i < plans.Length; i++)
        {
            var plan = plans[i];
            for (int loop = 0; loop < loops[i]; loop++)
            for (int j = 0; j < counts[i]; j++)
            {
                byte value = inputs[i][j];
                if (!plan.bytes)
                    output[at++] = value;
                else
                    for (int bit = 0; bit < 8; bit++)
                    {
                        uint symbol = (value & (1 << (plan.msb ? 7 - bit : bit))) != 0 ? plan.one : plan.zero;
                        for (int k = 0; k < 4; k++)
                            output[at++] = (byte)(symbol >> (8 * k));
                    }
            }
        }
        NativeTxWriteSymbolItems(output, waitTxDone);
    }

    public void Dispose() => Dispose(true);

    protected virtual void Dispose(bool disposing) => Close();
}

public class TransmitterChannel : TransmitterEncodedChannel
{
    public TransmitterChannel(TransmitChannelSettings settings)
        : base(settings, null) { }

    public void Send(RmtSymbols symbols, bool waitTxDone = true)
    {
        if (symbols == null)
            throw new ArgumentNullException(nameof(symbols));
        SendData(symbols.Serialize(), waitTxDone);
    }

    public void SendData(byte[] data, bool waitTxDone = true) => NativeTxWriteSymbolItems(data, waitTxDone);
}
