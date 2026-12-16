using System;
using System.Collections;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using nanoFramework.M2Mqtt.Exceptions;
using nanoFramework.M2Mqtt.Messages;
using NilFramework.Networking;
using NilFramework.Scheduling;

// An MQTT 3.1.1 client written for the single cooperative context of NilFramework. Its public
// names follow the nanoFramework M2Mqtt client so that application code carries over; the
// implementation is our own. A scheduler timer reads the broker's packets, resends what was not
// acknowledged and keeps the connection alive, so the application must let the scheduler run.
namespace nanoFramework.M2Mqtt.Messages
{
    public enum MqttQoSLevel : byte
    {
        AtMostOnce = 0,
        AtLeastOnce = 1,
        ExactlyOnce = 2,
        GrantedFailure = 0x80,
    }

    // The connect return codes of MQTT 3.1.1.
    public enum MqttReasonCode : byte
    {
        Success = 0,
        ConnectionRefusedUnacceptableProtocolVersion = 1,
        ConnectionRefusedIdentifierRejected = 2,
        ConnectionRefusedServerUnavailable = 3,
        ConnectionRefusedBadUserNameOrPassword = 4,
        ConnectionRefusedNotAuthorized = 5,
    }

    public class MqttMsgPublishEventArgs : EventArgs
    {
        public string Topic { get; internal set; }
        public byte[] Message { get; internal set; }
        public bool DupFlag { get; internal set; }
        public MqttQoSLevel QosLevel { get; internal set; }
        public bool Retain { get; internal set; }

        public MqttMsgPublishEventArgs(string topic, byte[] message, bool dupFlag, MqttQoSLevel qosLevel, bool retain)
        {
            Topic = topic;
            Message = message;
            DupFlag = dupFlag;
            QosLevel = qosLevel;
            Retain = retain;
        }
    }

    public class MqttMsgPublishedEventArgs : EventArgs
    {
        public ushort MessageId { get; set; }
        public bool IsPublished { get; set; }

        public MqttMsgPublishedEventArgs(ushort messageId)
            : this(messageId, true) { }

        public MqttMsgPublishedEventArgs(ushort messageId, bool isPublished)
        {
            MessageId = messageId;
            IsPublished = isPublished;
        }
    }

    public class MqttMsgSubscribedEventArgs : EventArgs
    {
        public ushort MessageId { get; internal set; }
        public MqttQoSLevel[] GrantedQoSLevels { get; internal set; }

        public MqttMsgSubscribedEventArgs(ushort messageId, MqttQoSLevel[] grantedQosLevels)
        {
            MessageId = messageId;
            GrantedQoSLevels = grantedQosLevels;
        }
    }

    public class MqttMsgUnsubscribedEventArgs : EventArgs
    {
        public ushort MessageId { get; }

        public MqttMsgUnsubscribedEventArgs(ushort messageId)
        {
            MessageId = messageId;
        }
    }
}

namespace nanoFramework.M2Mqtt.Exceptions
{
    public class MqttCommunicationException : Exception
    {
        public MqttCommunicationException()
            : base("MQTT communication failed.") { }

        public MqttCommunicationException(Exception inner)
            : base("MQTT communication failed.", inner) { }
    }

    public class MqttConnectionException : Exception
    {
        public MqttConnectionException(string message, Exception inner)
            : base(message, inner) { }
    }
}

namespace nanoFramework.M2Mqtt
{
    public enum MqttProtocolVersion : byte
    {
        Version_3_1 = 3,
        Version_3_1_1 = 4,
        Version_5 = 5,
    }

    public enum MqttSslProtocols
    {
        None,
        SSLv3,
        TLSv1_0,
        TLSv1_1,
        TLSv1_2,
        TLSv1_3,
    }

    public class MqttClient : IDisposable
    {
        public const int BrokerDefaultPort = 1883,
            BrokerDefaultSslPort = 8883;

        // The broker's answer to CONNECT is waited for this long; an unacknowledged message is sent
        // again after RetryDelay, three times in all.
        const int PollPeriod = 20,
            ConnectTimeout = 30000,
            RetryDelay = 10000,
            Attempts = 3,
            Inflight = 16;
        public delegate void MqttMsgPublishEventHandler(object sender, MqttMsgPublishEventArgs e);
        public delegate void MqttMsgPublishedEventHandler(object sender, MqttMsgPublishedEventArgs e);
        public delegate void MqttMsgSubscribedEventHandler(object sender, MqttMsgSubscribedEventArgs e);
        public delegate void MqttMsgUnsubscribedEventHandler(object sender, MqttMsgUnsubscribedEventArgs e);
        public delegate void ConnectionClosedEventHandler(object sender, EventArgs e);
        public event MqttMsgPublishEventHandler MqttMsgPublishReceived;
        public event MqttMsgPublishedEventHandler MqttMsgPublished;
        public event MqttMsgSubscribedEventHandler MqttMsgSubscribed;
        public event MqttMsgUnsubscribedEventHandler MqttMsgUnsubscribed;
        public event ConnectionClosedEventHandler ConnectionClosed;

        sealed class Flight
        {
            internal ushort Id;
            internal byte[] Packet;
            internal long Sent;
            internal int Attempts;
        }

        readonly string host;
        readonly int port;
        readonly bool secure;
        readonly X509Certificate authority;
        readonly Flight[] flights = new Flight[Inflight];
        readonly ushort[] incoming = new ushort[Inflight],
            finished = new ushort[Inflight];
        readonly byte[] input = new byte[256];
        Socket socket;
        SslStream tls;
        Timer timer;
        MqttFrameDecoder decoder;
        int connack,
            keepAlive,
            incomingNext,
            finishedCount;
        ushort lastId;
        long lastSent,
            pingSent;
        bool awaitingPing,
            polling;
        public bool IsConnected { get; private set; }
        public string ClientId { get; private set; }
        public bool CleanSession { get; private set; }
        public MqttProtocolVersion ProtocolVersion { get; set; } = MqttProtocolVersion.Version_3_1_1;

        // Why the connection was lost, when it was not closed by Disconnect.
        public Exception LastError { get; private set; }

        public MqttClient(string brokerHostName)
            : this(brokerHostName, BrokerDefaultPort, false, null, null, MqttSslProtocols.None) { }

        public MqttClient(
            string brokerHostName,
            int brokerPort,
            bool secure,
            X509Certificate caCert,
            X509Certificate clientCert,
            MqttSslProtocols sslProtocol
        )
        {
            if (brokerHostName == null)
                throw new ArgumentNullException(nameof(brokerHostName));
            if (brokerHostName.Length == 0)
                throw new ArgumentException("A broker host is required.", nameof(brokerHostName));
            if (brokerPort < 1 || brokerPort > 65535)
                throw new ArgumentOutOfRangeException(nameof(brokerPort));
            if (secure)
            {
                if (caCert == null)
                    throw new ArgumentNullException(
                        nameof(caCert),
                        "The certificate of the authority that the broker's certificate is checked against."
                    );
                if (clientCert != null)
                    throw new NotSupportedException("A client certificate is not supported.");
                if (sslProtocol != MqttSslProtocols.TLSv1_2 && sslProtocol != MqttSslProtocols.None)
                    throw new NotSupportedException("TLS 1.2 only.");
            }
            host = brokerHostName;
            port = brokerPort;
            this.secure = secure;
            authority = caCert;
        }

        static long Now => Scheduler.NowTicks / TimeSpan.TicksPerMillisecond;

        public MqttReasonCode Connect(string clientId) =>
            Connect(clientId, null, null, false, MqttQoSLevel.AtMostOnce, false, null, null, true, 60);

        public MqttReasonCode Connect(string clientId, bool cleanSession) =>
            Connect(clientId, null, null, false, MqttQoSLevel.AtMostOnce, false, null, null, cleanSession, 60);

        public MqttReasonCode Connect(string clientId, string username, string password) =>
            Connect(clientId, username, password, false, MqttQoSLevel.AtMostOnce, false, null, null, true, 60);

        public MqttReasonCode Connect(
            string clientId,
            string username,
            string password,
            bool cleanSession,
            ushort keepAlivePeriod
        ) =>
            Connect(
                clientId,
                username,
                password,
                false,
                MqttQoSLevel.AtMostOnce,
                false,
                null,
                null,
                cleanSession,
                keepAlivePeriod
            );

        // Waits for the broker's answer with the scheduler running (inside a timer or event handler
        // without it). The result is the broker's return code; a network or TLS failure is an exception.
        public MqttReasonCode Connect(
            string clientId,
            string username,
            string password,
            bool willRetain,
            MqttQoSLevel willQosLevel,
            bool willFlag,
            string willTopic,
            string willMessage,
            bool cleanSession,
            ushort keepAlivePeriod
        )
        {
            if (socket != null)
                throw new InvalidOperationException("The MQTT client is already connected.");
            if (ProtocolVersion != MqttProtocolVersion.Version_3_1_1)
                throw new NotSupportedException("MQTT 3.1.1 only.");
            if (clientId == null)
                throw new ArgumentNullException(nameof(clientId));
            if (password != null && username == null)
                throw new ArgumentException("A password needs a user name.", nameof(password));
            if (willFlag && (willTopic == null || willTopic.Length == 0 || willMessage == null))
                throw new ArgumentException("A will needs a topic and a message.", nameof(willTopic));
            if (willQosLevel > MqttQoSLevel.ExactlyOnce)
                throw new ArgumentOutOfRangeException(nameof(willQosLevel));
            byte[] id = Text(clientId),
                user = username == null ? null : Text(username),
                secret = password == null ? null : Text(password);
            byte[] topic = willFlag ? Text(willTopic) : null,
                message = willFlag ? Encoding.UTF8.GetBytes(willMessage) : null;
            if (message != null && message.Length > 65535)
                throw new ArgumentException("The will message is too long.", nameof(willMessage));
            int length =
                10
                + 2
                + id.Length
                + (willFlag ? 4 + topic.Length + message.Length : 0)
                + (user != null ? 2 + user.Length : 0)
                + (secret != null ? 2 + secret.Length : 0);
            byte[] packet = Packet(0x10, length, out int at);
            packet[at++] = 0;
            packet[at++] = 4;
            packet[at++] = (byte)'M';
            packet[at++] = (byte)'Q';
            packet[at++] = (byte)'T';
            packet[at++] = (byte)'T';
            packet[at++] = 4;
            packet[at++] = (byte)(
                (cleanSession ? 2 : 0)
                | (willFlag ? 4 | ((int)willQosLevel << 3) | (willRetain ? 32 : 0) : 0)
                | (secret != null ? 64 : 0)
                | (user != null ? 128 : 0)
            );
            packet[at++] = (byte)(keepAlivePeriod >> 8);
            packet[at++] = (byte)keepAlivePeriod;
            at = Put(packet, at, id);
            if (willFlag)
            {
                at = Put(packet, at, topic);
                at = Put(packet, at, message);
            }
            if (user != null)
                at = Put(packet, at, user);
            if (secret != null)
                at = Put(packet, at, secret);
            LastError = null;
            decoder = new MqttFrameDecoder();
            connack = -1;
            awaitingPing = false;
            finishedCount = 0;
            for (int i = 0; i < Inflight; i++)
            {
                flights[i] = null;
                incoming[i] = 0;
            }
            try
            {
                IPAddress address = null;
                IPAddress[] found = Dns.GetHostAddresses(host);
                for (int i = 0; i < found.Length && address == null; i++)
                    if (found[i].AddressFamily == AddressFamily.InterNetwork)
                        address = found[i];
                if (address == null)
                    throw new SocketException((int)SocketError.HostNotFound);
                socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                socket.ReceiveTimeout = 5000;
                socket.SendTimeout = 10000;
                socket.Connect(address, port);
                // Acknowledgements are small packets sent right after one another; without this each waits
                // for the peer's delayed acknowledgement of the one before.
                try
                {
                    socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.NoDelay, true);
                }
                catch (NotSupportedException) { }
                if (secure)
                {
                    tls = new SslStream(socket);
                    tls.ReadTimeout = 5000;
                    tls.AuthenticateAsClient(host, null, authority, SslProtocols.Tls12);
                }
                Write(packet);
            }
            catch (Exception error)
            {
                Drop();
                throw new MqttConnectionException("Exception connecting to the broker", error);
            }
            long start = Now;
            while (connack < 0 && socket != null && Now - start < ConnectTimeout)
            {
                Poll();
                if (!Scheduler.IsPumping)
                    Scheduler.RunOnce();
                Thread.Sleep(1);
            }
            if (connack < 0)
            {
                Exception why = LastError;
                Drop();
                throw why == null ? new MqttCommunicationException() : new MqttCommunicationException(why);
            }
            if (connack != 0)
            {
                Drop();
                return (MqttReasonCode)connack;
            }
            ClientId = clientId;
            CleanSession = cleanSession;
            keepAlive = keepAlivePeriod * 1000;
            IsConnected = true;
            timer = new Timer(Tick, null, PollPeriod, PollPeriod);
            return MqttReasonCode.Success;
        }

        public void Disconnect()
        {
            if (socket == null)
                return;
            if (IsConnected)
            {
                try
                {
                    Write(new byte[] { 0xE0, 0 });
                }
                catch (Exception) { }
            }
            Closed(null);
        }

        public void Close() => Disconnect();

        public void Dispose() => Disconnect();

        public ushort Publish(string topic, byte[] message) =>
            Publish(topic, message, null, null, MqttQoSLevel.AtMostOnce, false);

        public ushort Publish(string topic, byte[] message, string contentType) =>
            Publish(topic, message, contentType, null, MqttQoSLevel.AtMostOnce, false);

        public ushort Publish(string topic, byte[] message, string contentType, ArrayList userProperties) =>
            Publish(topic, message, contentType, userProperties, MqttQoSLevel.AtMostOnce, false);

        // Returns the message identifier. MqttMsgPublished follows: for QoS 0 once the message is
        // handed to the network, for QoS 1 and 2 when the broker has acknowledged it, or with
        // IsPublished false when it did not after three attempts or the connection was lost.
        public ushort Publish(
            string topic,
            byte[] message,
            string contentType,
            ArrayList userProperties,
            MqttQoSLevel qosLevel,
            bool retain
        )
        {
            if (topic == null)
                throw new ArgumentNullException(nameof(topic));
            if (topic.Length == 0 || topic.IndexOf('#') >= 0 || topic.IndexOf('+') >= 0)
                throw new ArgumentException("Not a topic name.", nameof(topic));
            if (qosLevel > MqttQoSLevel.ExactlyOnce)
                throw new ArgumentOutOfRangeException(nameof(qosLevel));
            if (
                (contentType != null && contentType.Length != 0)
                || (userProperties != null && userProperties.Count != 0)
            )
                throw new NotSupportedException("Content type and user properties belong to MQTT 5.");
            Connected();
            if (message == null)
                message = new byte[0];
            byte[] name = Text(topic);
            int slot = -1;
            if (qosLevel != MqttQoSLevel.AtMostOnce)
            {
                for (int i = 0; i < Inflight && slot < 0; i++)
                    if (flights[i] == null)
                        slot = i;
                if (slot < 0)
                    throw new InvalidOperationException("Too many messages wait for the broker's acknowledgement.");
            }
            else if (finishedCount == Inflight)
                throw new InvalidOperationException(
                    "Too many published messages wait to be reported; let the scheduler run."
                );
            ushort id = NextId();
            byte[] packet = Packet(
                (byte)(0x30 | ((int)qosLevel << 1) | (retain ? 1 : 0)),
                2 + name.Length + (slot < 0 ? 0 : 2) + message.Length,
                out int at
            );
            at = Put(packet, at, name);
            if (slot >= 0)
            {
                packet[at++] = (byte)(id >> 8);
                packet[at++] = (byte)id;
            }
            Array.Copy(message, 0, packet, at, message.Length);
            Send(packet);
            if (slot >= 0)
                flights[slot] = new Flight
                {
                    Id = id,
                    Packet = packet,
                    Sent = Now,
                    Attempts = 1,
                };
            else
                finished[finishedCount++] = id;
            return id;
        }

        // Returns the message identifier; MqttMsgSubscribed follows with the granted levels.
        public ushort Subscribe(string[] topics, MqttQoSLevel[] qosLevels)
        {
            if (topics == null)
                throw new ArgumentNullException(nameof(topics));
            if (qosLevels == null)
                throw new ArgumentNullException(nameof(qosLevels));
            if (topics.Length == 0 || topics.Length != qosLevels.Length)
                throw new ArgumentException("One level for each topic filter.", nameof(qosLevels));
            return Filters(0x82, topics, qosLevels);
        }

        public ushort Unsubscribe(string[] topics)
        {
            if (topics == null)
                throw new ArgumentNullException(nameof(topics));
            if (topics.Length == 0)
                throw new ArgumentException("A topic filter is required.", nameof(topics));
            return Filters(0xA2, topics, null);
        }

        ushort Filters(byte type, string[] topics, MqttQoSLevel[] levels)
        {
            var names = new byte[topics.Length][];
            int length = 2;
            for (int i = 0; i < topics.Length; i++)
            {
                if (topics[i] == null || topics[i].Length == 0)
                    throw new ArgumentException("An empty topic filter.", nameof(topics));
                if (levels != null && levels[i] > MqttQoSLevel.ExactlyOnce)
                    throw new ArgumentOutOfRangeException(nameof(levels));
                names[i] = Text(topics[i]);
                length += 2 + names[i].Length + (levels != null ? 1 : 0);
            }
            Connected();
            ushort id = NextId();
            byte[] packet = Packet(type, length, out int at);
            packet[at++] = (byte)(id >> 8);
            packet[at++] = (byte)id;
            for (int i = 0; i < names.Length; i++)
            {
                at = Put(packet, at, names[i]);
                if (levels != null)
                    packet[at++] = (byte)levels[i];
            }
            Send(packet);
            return id;
        }

        void Connected()
        {
            if (!IsConnected)
                throw new MqttCommunicationException();
        }

        static byte[] Text(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            if (bytes.Length > 65535)
                throw new ArgumentException("An MQTT string is at most 65535 bytes.");
            return bytes;
        }

        static int Put(byte[] packet, int at, byte[] field)
        {
            packet[at++] = (byte)(field.Length >> 8);
            packet[at++] = (byte)field.Length;
            Array.Copy(field, 0, packet, at, field.Length);
            return at + field.Length;
        }

        static byte[] Packet(byte first, int length, out int at)
        {
            if (length > 268435455)
                throw new ArgumentException("The MQTT packet is too large.");
            int digits =
                length < 128 ? 1
                : length < 16384 ? 2
                : length < 2097152 ? 3
                : 4;
            byte[] packet = new byte[1 + digits + length];
            packet[0] = first;
            at = 1;
            do
            {
                int digit = length & 127;
                length >>= 7;
                packet[at++] = (byte)(length != 0 ? digit | 128 : digit);
            } while (length != 0);
            return packet;
        }

        ushort NextId()
        {
            while (true)
            {
                lastId = lastId == 65535 ? (ushort)1 : (ushort)(lastId + 1);
                bool used = false;
                for (int i = 0; i < Inflight && !used; i++)
                    used = flights[i] != null && flights[i].Id == lastId;
                if (!used)
                    return lastId;
            }
        }

        void Write(byte[] packet)
        {
            if (tls != null)
                tls.Write(packet, 0, packet.Length);
            else
            {
                int done = 0;
                while (done < packet.Length)
                {
                    int sent = socket.Send(packet, done, packet.Length - done, SocketFlags.None);
                    if (sent <= 0)
                        throw new global::System.IO.IOException("MQTT send made no progress.");
                    done += sent;
                }
            }
            lastSent = Now;
        }

        // A send of the application: a failure ends the connection and is reported to the caller.
        void Send(byte[] packet)
        {
            try
            {
                Write(packet);
            }
            catch (Exception error)
            {
                Closed(error);
                throw new MqttCommunicationException(error);
            }
        }

        void Drop()
        {
            Timer old = timer;
            timer = null;
            if (old != null)
                old.Dispose();
            SslStream stream = tls;
            Socket connection = socket;
            tls = null;
            socket = null;
            IsConnected = false;
            try
            {
                if (stream != null)
                    stream.Dispose();
            }
            catch (Exception) { }
            try
            {
                if (connection != null)
                    connection.Close();
            }
            catch (Exception) { }
        }

        // The end of a connection, by request (no error) or by failure. Messages that were not
        // acknowledged are reported as not published.
        void Closed(Exception error)
        {
            if (socket == null)
                return;
            bool was = IsConnected;
            if (error != null)
                LastError = error;
            Drop();
            if (!was)
                return;
            for (int i = 0; i < Inflight; i++)
                if (flights[i] != null)
                {
                    ushort id = flights[i].Id;
                    flights[i] = null;
                    MqttMsgPublished?.Invoke(this, new MqttMsgPublishedEventArgs(id, false));
                }
            ConnectionClosed?.Invoke(this, EventArgs.Empty);
        }

        void Tick(object state) => Poll();

        bool InputReady() => tls != null ? tls.InputReady : socket.Poll(0, SelectMode.SelectRead);

        // One pass of the client: report, read what has arrived, resend, keep alive. Never waits for
        // the broker.
        void Poll()
        {
            if (polling || socket == null)
                return;
            polling = true;
            try
            {
                while (finishedCount > 0 && socket != null)
                {
                    ushort id = finished[0];
                    finishedCount--;
                    for (int i = 0; i < finishedCount; i++)
                        finished[i] = finished[i + 1];
                    MqttMsgPublished?.Invoke(this, new MqttMsgPublishedEventArgs(id, true));
                }
                for (int round = 0; round < 8 && socket != null && InputReady(); round++)
                {
                    int count =
                        tls != null
                            ? tls.Read(input, 0, input.Length)
                            : socket.Receive(input, 0, input.Length, SocketFlags.None);
                    if (count <= 0)
                    {
                        Closed(new global::System.IO.IOException("The broker closed the connection."));
                        break;
                    }
                    int at = 0;
                    while (at < count && socket != null)
                    {
                        at += decoder.Push(input, at, count - at);
                        if (decoder.HasFrame)
                            Handle(decoder.TakeFrame());
                    }
                }
                if (socket == null || !IsConnected)
                    return;
                long now = Now;
                for (int i = 0; i < Inflight && socket != null; i++)
                {
                    Flight flight = flights[i];
                    if (flight == null || now - flight.Sent < RetryDelay)
                        continue;
                    if (flight.Attempts >= Attempts)
                    {
                        flights[i] = null;
                        MqttMsgPublished?.Invoke(this, new MqttMsgPublishedEventArgs(flight.Id, false));
                        continue;
                    }
                    flight.Attempts++;
                    flight.Sent = now;
                    if ((flight.Packet[0] >> 4) == 3)
                        flight.Packet[0] |= 8;
                    Write(flight.Packet);
                }
                if (socket == null || keepAlive == 0)
                    return;
                if (awaitingPing)
                {
                    if (now - pingSent >= keepAlive)
                        Closed(new TimeoutException("The broker did not answer the keep-alive request."));
                }
                else if (now - lastSent >= keepAlive)
                {
                    Write(new byte[] { 0xC0, 0 });
                    awaitingPing = true;
                    pingSent = now;
                }
            }
            catch (MqttCommunicationException) { }
            catch (SocketException error)
            {
                Closed(error);
            }
            catch (global::System.IO.IOException error)
            {
                Closed(error);
            }
            catch (TimeoutException error)
            {
                Closed(error);
            }
            catch (FormatException error)
            {
                Closed(error);
            }
            catch (global::System.Security.Cryptography.CryptographicException error)
            {
                Closed(error);
            }
            finally
            {
                polling = false;
            }
        }

        static int Word(byte[] frame, int at)
        {
            if (at + 2 > frame.Length)
                throw new FormatException("Truncated MQTT packet.");
            return frame[at] << 8 | frame[at + 1];
        }

        void Acknowledge(byte type, int id) => Write(new byte[] { type, 2, (byte)(id >> 8), (byte)id });

        void Handle(byte[] frame)
        {
            int type = frame[0] >> 4,
                flags = frame[0] & 15,
                body = 1;
            while ((frame[body++] & 128) != 0) { }
            if (!IsConnected)
            {
                if (type != 2 || frame.Length - body != 2 || connack >= 0)
                    throw new FormatException("The broker's first packet must be the answer to CONNECT.");
                connack = frame[body + 1];
                return;
            }
            switch (type)
            {
                case 3:
                {
                    int qos = (flags >> 1) & 3;
                    if (qos == 3)
                        throw new FormatException("Invalid QoS in a published message.");
                    int length = Word(frame, body),
                        at = body + 2 + length,
                        id = 0;
                    if (at > frame.Length)
                        throw new FormatException("Truncated MQTT topic.");
                    string topic = Encoding.UTF8.GetString(frame, body + 2, length);
                    if (qos != 0)
                    {
                        id = Word(frame, at);
                        at += 2;
                    }
                    byte[] message = new byte[frame.Length - at];
                    Array.Copy(frame, at, message, 0, message.Length);
                    bool deliver = true;
                    if (qos == 2)
                    {
                        // The broker repeats the message until it has our PUBREC; it is delivered once.
                        for (int i = 0; i < Inflight && deliver; i++)
                            deliver = incoming[i] != id;
                        if (deliver)
                        {
                            incoming[incomingNext] = (ushort)id;
                            incomingNext = (incomingNext + 1) % Inflight;
                        }
                    }
                    if (qos == 1)
                        Acknowledge(0x40, id);
                    else if (qos == 2)
                        Acknowledge(0x50, id);
                    if (deliver)
                        MqttMsgPublishReceived?.Invoke(
                            this,
                            new MqttMsgPublishEventArgs(
                                topic,
                                message,
                                (flags & 8) != 0,
                                (MqttQoSLevel)qos,
                                (flags & 1) != 0
                            )
                        );
                    break;
                }
                case 4:
                case 7:
                {
                    int id = Word(frame, body);
                    for (int i = 0; i < Inflight; i++)
                        if (
                            flights[i] != null
                            && flights[i].Id == id
                            && (flights[i].Packet[0] >> 4) == (type == 4 ? 3 : 6)
                            && (type == 7 || ((flights[i].Packet[0] >> 1) & 3) == 1)
                        )
                        {
                            flights[i] = null;
                            MqttMsgPublished?.Invoke(this, new MqttMsgPublishedEventArgs((ushort)id, true));
                            break;
                        }
                    break;
                }
                case 5:
                {
                    // QoS 2, second step: the broker has the message; from now on only PUBREL is repeated.
                    int id = Word(frame, body);
                    byte[] release = { 0x62, 2, (byte)(id >> 8), (byte)id };
                    for (int i = 0; i < Inflight; i++)
                        if (flights[i] != null && flights[i].Id == id)
                        {
                            flights[i].Packet = release;
                            flights[i].Sent = Now;
                            flights[i].Attempts = 1;
                            break;
                        }
                    Write(release);
                    break;
                }
                case 6:
                {
                    int id = Word(frame, body);
                    for (int i = 0; i < Inflight; i++)
                        if (incoming[i] == id)
                            incoming[i] = 0;
                    Acknowledge(0x70, id);
                    break;
                }
                case 9:
                {
                    int id = Word(frame, body);
                    var granted = new MqttQoSLevel[frame.Length - body - 2];
                    for (int i = 0; i < granted.Length; i++)
                        granted[i] = (MqttQoSLevel)frame[body + 2 + i];
                    MqttMsgSubscribed?.Invoke(this, new MqttMsgSubscribedEventArgs((ushort)id, granted));
                    break;
                }
                case 11:
                    MqttMsgUnsubscribed?.Invoke(this, new MqttMsgUnsubscribedEventArgs((ushort)Word(frame, body)));
                    break;
                case 13:
                    awaitingPing = false;
                    break;
                default:
                    throw new FormatException("Unexpected MQTT packet from the broker.");
            }
        }
    }
}
