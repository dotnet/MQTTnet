// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using MQTTnet.Packets;

namespace MQTTnet.Server.Internal;

public sealed class MqttClientStatistics
{
    Statistics _statistics = new Statistics     // mutable struct, don't make readonly!
    {
        // Start with 1 because the CONNACK packet is not counted here.
        _receivedPacketsCount = 1,

        // Start with 1 because the CONNECT packet is not counted here.
        _sentPacketsCount = 1
    };

    // Monotonic timestamp (Environment.TickCount64) of the last packet received from the client. The keep alive monitor
    // uses it instead of LastPacketSentTimestamp so that changes of the system time don't disconnect clients.
    long _lastPacketSentTickCount = Environment.TickCount64;

    public MqttClientStatistics()
    {
        ConnectedTimestamp = DateTime.UtcNow;

        LastPacketReceivedTimestamp = ConnectedTimestamp;
        LastPacketSentTimestamp = ConnectedTimestamp;

        LastNonKeepAlivePacketReceivedTimestamp = ConnectedTimestamp;
    }

    public DateTime ConnectedTimestamp { get; }
    public DateTime LastNonKeepAlivePacketReceivedTimestamp { get; private set; }

    /// <summary>
    ///     Timestamp of the last package that has been sent to the client ("received" from the client's perspective)
    /// </summary>
    public DateTime LastPacketReceivedTimestamp { get; private set; }

    /// <summary>
    ///     Timestamp of the last package that has been received from the client ("sent" from the client's perspective)
    /// </summary>
    public DateTime LastPacketSentTimestamp { get; private set; }

    public long SentApplicationMessagesCount => Volatile.Read(ref _statistics._sentApplicationMessagesCount);

    public long ReceivedApplicationMessagesCount => Volatile.Read(ref _statistics._receivedApplicationMessagesCount);

    public long SentPacketsCount => Volatile.Read(ref _statistics._sentPacketsCount);

    public long ReceivedPacketsCount => Volatile.Read(ref _statistics._receivedPacketsCount);

    internal long LastPacketSentTickCount => Volatile.Read(ref _lastPacketSentTickCount);

    public void HandleReceivedPacket(MqttPacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);

        // This class is tracking all values from Clients perspective!
        LastPacketSentTimestamp = DateTime.UtcNow;
        Volatile.Write(ref _lastPacketSentTickCount, Environment.TickCount64);

        Interlocked.Increment(ref _statistics._sentPacketsCount);

        if (packet is MqttPublishPacket)
        {
            Interlocked.Increment(ref _statistics._sentApplicationMessagesCount);
        }

        if (!(packet is MqttPingReqPacket || packet is MqttPingRespPacket))
        {
            LastNonKeepAlivePacketReceivedTimestamp = LastPacketReceivedTimestamp;
        }
    }
    public void ResetStatistics() => _statistics.Reset();

    public void HandleSentPacket(MqttPacket packet)
    {
        ArgumentNullException.ThrowIfNull(packet);

        // This class is tracking all values from Clients perspective!
        LastPacketReceivedTimestamp = DateTime.UtcNow;

        Interlocked.Increment(ref _statistics._receivedPacketsCount);

        if (packet is MqttPublishPacket)
        {
            Interlocked.Increment(ref _statistics._receivedApplicationMessagesCount);
        }
    }

    struct Statistics
    {
        public long _receivedPacketsCount;
        public long _sentPacketsCount;

        public long _receivedApplicationMessagesCount;
        public long _sentApplicationMessagesCount;

        public void Reset()
        {
            Volatile.Write(ref _receivedPacketsCount, 0);
            Volatile.Write(ref _sentPacketsCount, 0);
            Volatile.Write(ref _receivedApplicationMessagesCount, 0);
            Volatile.Write(ref _sentApplicationMessagesCount, 0);
        }
    }
}