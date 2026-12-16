using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using nanoFramework.M2Mqtt.Exceptions;
using NilFramework.Networking;
using NilFramework.Scheduling;

namespace nanoFramework.M2Mqtt;

public partial class MqttClient
{
    int _connectionEpoch;
    bool _awaitingPing;
    long _pingStarted;
    Task _receiveLoop;

    CooperativeMqttWorker CreateWorker(Action step)
    {
        int epoch = _connectionEpoch;
        return new CooperativeMqttWorker(
            step,
            () => _isRunning && epoch == _connectionEpoch,
            error =>
            {
                if (epoch == _connectionEpoch)
                    WorkerFailed(error);
            }
        );
    }

    void WorkerFailed(Exception error)
    {
        _exReceiving = new MqttCommunicationException(error);
        OnConnectionClosing();
    }

    void ReceiveHandshake(int timeout)
    {
        if (ProtocolVersion != MqttProtocolVersion.Version_3_1_1)
            throw new NotSupportedException("This cooperative profile requires MQTT 3.1.1.");
        if (timeout <= 0)
            throw new TimeoutException();
        var decoder = new MqttFrameDecoder();
        var one = new byte[1];
        long started = Scheduler.NowTicks;
        while (!decoder.HasFrame)
        {
            long elapsed = (Scheduler.NowTicks - started) / TimeSpan.TicksPerMillisecond;
            if (elapsed < 0 || elapsed >= timeout)
                throw new TimeoutException("MQTT handshake deadline expired.");
            if (_channel.Receive(one, timeout - (int)elapsed) != 1)
                throw new IOException("MQTT handshake ended before a complete packet.");
            decoder.Push(one, 0, 1);
        }
        ReceiveFrame(decoder.TakeFrame());
    }

    void StartReceiveLoop()
    {
        _awaitingPing = false;
        _receiveLoop = ReceiveLoop(_connectionEpoch, (MqttNetworkChannel)_channel);
    }

    async Task ReceiveLoop(int epoch, MqttNetworkChannel channel)
    {
        try
        {
            while (_isRunning && epoch == _connectionEpoch)
            {
                byte[] packet = await channel.ReceiveFrameAsync();
                if (!_isRunning || epoch != _connectionEpoch)
                    return;
                ReceiveFrame(packet);
            }
        }
        catch (Exception error)
        {
            if (epoch == _connectionEpoch && _isRunning)
                WorkerFailed(error);
        }
    }
}

public partial class MqttNetworkChannel
{
    MqttFrameReceiver _frames;

    internal Task<byte[]> ReceiveFrameAsync()
    {
        if (_secure)
            throw new NotSupportedException("Cooperative MQTT TLS is not available in this profile.");
        if (_frames == null)
            _frames = new MqttFrameReceiver(_socket);
        return _frames.ReceiveFrameAsync(Timeout.Infinite);
    }
}

// The original codecs consume a complete bounded frame through their existing
// interface, so parsing cannot block the scheduler on a partial TCP record.
sealed class NilFrameworkMqttPacketChannel : IMqttNetworkChannel
{
    readonly byte[] packet;
    int position = 1;

    internal NilFrameworkMqttPacketChannel(byte[] packet)
    {
        if (packet == null || packet.Length < 2)
            throw new FormatException("Truncated MQTT frame.");
        this.packet = packet;
    }

    public bool DataAvailable => position < packet.Length;
    public bool ValidateServerCertificate
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public int Receive(byte[] buffer)
    {
        if (buffer.Length > packet.Length - position)
            throw new FormatException("Truncated MQTT packet.");
        for (int i = 0; i < buffer.Length; i++)
            buffer[i] = packet[position++];
        return buffer.Length;
    }

    public int Receive(byte[] buffer, int timeout) => Receive(buffer);

    public int Send(byte[] buffer) => throw new NotSupportedException();

    public void Close() { }

    public void Connect() => throw new NotSupportedException();

    public void Accept() => throw new NotSupportedException();
}
