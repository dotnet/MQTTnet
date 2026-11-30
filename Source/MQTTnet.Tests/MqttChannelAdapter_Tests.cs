// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using MQTTnet.Adapter;
using MQTTnet.Channel;
using MQTTnet.Diagnostics.Logger;
using MQTTnet.Exceptions;
using MQTTnet.Formatter;
using MQTTnet.Packets;

namespace MQTTnet.Tests;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class MqttChannelAdapter_Tests
{
    [TestMethod]
    public async Task Waiting_Send_Fails_With_Communication_Exception_When_Adapter_Is_Disposed()
    {
        var channel = new BlockingChannel();
        var adapter = new MqttChannelAdapter(channel, new MqttPacketFormatterAdapter(MqttProtocolVersion.V311, new MqttBufferWriter(4096, 65535)), MqttNetNullLogger.Instance);

        // The first send holds the send lock because the channel doesn't complete the write.
        var firstSend = adapter.SendPacketAsync(MqttPingReqPacket.Instance, CancellationToken.None);
        await channel.WriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // The second send waits for the lock.
        var secondSend = adapter.SendPacketAsync(MqttPingReqPacket.Instance, CancellationToken.None);

        adapter.Dispose();

        await Assert.ThrowsExactlyAsync<MqttCommunicationException>(() => secondSend.WaitAsync(TimeSpan.FromSeconds(5)));

        // The send that already holds the lock finishes normally.
        channel.CompleteWrite.TrySetResult();
        await firstSend.WaitAsync(TimeSpan.FromSeconds(5));
    }

    sealed class BlockingChannel : IMqttChannel
    {
        public TaskCompletionSource CompleteWrite { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public X509Certificate2 ClientCertificate => null;

        public bool IsSecureConnection => false;

        public EndPoint LocalEndPoint => null;

        public EndPoint RemoteEndPoint => null;

        public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose()
        {
        }

        public Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Task.FromResult(0);

        public Task WriteAsync(ReadOnlySequence<byte> buffer, bool isEndOfPacket, CancellationToken cancellationToken)
        {
            WriteStarted.TrySetResult();
            return CompleteWrite.Task;
        }
    }
}
