using System;

namespace NilFramework.Networking;

/// <summary>Single-owner incremental MQTT framing; it does not interpret packet payloads.</summary>
public sealed class MqttFrameDecoder
{
    private readonly int maximum;
    private readonly byte[] prefix = new byte[5];
    private byte[] frame;
    private int prefixLength,
        remaining,
        multiplier = 1,
        position;
    private bool complete,
        faulted;

    public MqttFrameDecoder(int maximumPacketBytes = 65536)
    {
        if (maximumPacketBytes < 2 || maximumPacketBytes > 268435460)
            throw new ArgumentOutOfRangeException(nameof(maximumPacketBytes));
        maximum = maximumPacketBytes;
    }

    public bool HasFrame => complete;
    public bool IsFaulted => faulted;
    public bool HasPartialFrame => !complete && prefixLength != 0;

    public void Reset()
    {
        frame = null;
        prefixLength = remaining = position = 0;
        multiplier = 1;
        complete = faulted = false;
    }

    private void Fail(string message)
    {
        Reset();
        faulted = true;
        throw new FormatException(message);
    }

    // Consume at most one complete packet. Extra input remains owned by the caller.
    public int Push(byte[] data, int offset, int count)
    {
        if (data == null)
            throw new ArgumentNullException(nameof(data));
        if (offset < 0)
            throw new ArgumentOutOfRangeException(nameof(offset));
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (offset > data.Length || count > data.Length - offset)
            throw new ArgumentException("Invalid MQTT input range.");
        if (faulted)
            throw new InvalidOperationException("Reset the MQTT decoder after a framing error.");
        if (complete)
            return 0;
        int consumed = 0;
        while (consumed < count && !complete)
        {
            if (prefixLength == 0)
            {
                byte first = data[offset + consumed++];
                if ((first >> 4) == 0)
                    Fail("Reserved MQTT packet type.");
                prefix[prefixLength++] = first;
                continue;
            }
            if (frame == null)
            {
                byte next = data[offset + consumed++];
                prefix[prefixLength++] = next;
                remaining += (next & 127) * multiplier;
                if ((next & 128) != 0)
                {
                    if (prefixLength == 5)
                        Fail("MQTT remaining length exceeds four bytes.");
                    multiplier *= 128;
                    continue;
                }
                if (prefixLength > 2 && (next & 127) == 0)
                    Fail("Non-minimal MQTT remaining length.");
                if (remaining > maximum - prefixLength)
                    Fail("MQTT packet exceeds the configured limit.");
                try
                {
                    frame = new byte[prefixLength + remaining];
                }
                catch
                {
                    Reset();
                    faulted = true;
                    throw;
                }
                for (int i = 0; i < prefixLength; i++)
                    frame[i] = prefix[i];
                position = prefixLength;
                complete = remaining == 0;
                continue;
            }
            int copy = frame.Length - position;
            if (copy > count - consumed)
                copy = count - consumed;
            for (int i = 0; i < copy; i++)
                frame[position + i] = data[offset + consumed + i];
            position += copy;
            consumed += copy;
            complete = position == frame.Length;
        }
        return consumed;
    }

    public byte[] TakeFrame()
    {
        if (faulted)
            throw new InvalidOperationException("Reset the MQTT decoder after a framing error.");
        if (!complete)
            return null;
        byte[] result = frame;
        Reset();
        return result;
    }

    public void CompleteInput()
    {
        if (faulted)
            throw new InvalidOperationException("Reset the MQTT decoder after a framing error.");
        if (HasPartialFrame)
            Fail("Truncated MQTT packet at end of input.");
    }
}
