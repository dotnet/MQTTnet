// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Net;
using System.Security.Cryptography.X509Certificates;
using MQTTnet.Formatter;
using MQTTnet.Packets;

namespace MQTTnet.Adapter;

public interface IMqttChannelAdapter : IDisposable
{
    long BytesReceived { get; }

    long BytesSent { get; }

    X509Certificate2 ClientCertificate { get; }

    EndPoint RemoteEndPoint { get; }

    EndPoint LocalEndPoint { get; }

    bool IsSecureConnection { get; }

    public uint MaximumOutboundPacketSize
    {
        get => 0;
        set { }
    }

    public uint MaximumPacketSize
    {
        get => 0;
        set { }
    }

    MqttPacketFormatterAdapter PacketFormatterAdapter { get; }

    Task ConnectAsync(CancellationToken cancellationToken);

    Task DisconnectAsync(CancellationToken cancellationToken);

    Task<MqttPacket> ReceivePacketAsync(CancellationToken cancellationToken);

    void ResetStatistics();

    Task SendPacketAsync(MqttPacket packet, CancellationToken cancellationToken);
}