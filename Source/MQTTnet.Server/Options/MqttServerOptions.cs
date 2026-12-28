// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace MQTTnet.Server;

public sealed class MqttServerOptions
{
    public TimeSpan DefaultCommunicationTimeout { get; set; } = TimeSpan.FromSeconds(100);

    public MqttServerTcpEndpointOptions DefaultEndpointOptions { get; } = new();

    public bool EnablePersistentSessions { get; set; }

    public MqttServerKeepAliveOptions KeepAliveOptions { get; } = new();

    /// <summary>
    ///     Gets or sets the maximum size in bytes of the initial CONNECT packet the server will accept from a client.
    ///     This applies to the entire MQTT packet (fixed header, variable header, and payload).
    ///     A value of 0 disables the separate CONNECT limit (falling back to <see cref="MaximumPacketSize" /> if set).
    ///     Default is 65,535 bytes (64 KiB) to mitigate pre-authentication memory exhaustion.
    /// </summary>
    public uint MaximumConnectPacketSize { get; set; } = 65535;

    /// <summary>
    ///     Gets or sets the maximum packet size in bytes the server will accept from a client.
    ///     This applies to the entire MQTT packet (fixed header, variable header, and payload).
    ///     A value of 0 indicates no limit beyond the MQTT protocol maximum (~256 MB).
    ///     Enforced for both MQTT 5.0 and MQTT 3.1.x clients (reported in CONNACK only for MQTT 5.0).
    /// </summary>
    public uint MaximumPacketSize { get; set; }

    public int MaxPendingMessagesPerClient { get; set; } = 1000;

    public MqttPendingMessagesOverflowStrategy PendingMessagesOverflowStrategy { get; set; } = MqttPendingMessagesOverflowStrategy.DropOldestQueuedMessage;

    public MqttServerTlsTcpEndpointOptions TlsEndpointOptions { get; } = new();

    /// <summary>
    ///     Gets or sets the default and initial size of the packet write buffer.
    ///     It is recommended to set this to a value close to the usual expected packet size * 1.5.
    ///     Do not change this value when no memory issues are experienced.
    /// </summary>
    public int WriterBufferSize { get; set; } = 4096;

    /// <summary>
    ///     Gets or sets the maximum size of the buffer writer. The writer will reduce its internal buffer
    ///     to this value after serializing a packet.
    ///     Do not change this value when no memory issues are experienced.
    /// </summary>
    public int WriterBufferSizeMax { get; set; } = 65535;
}