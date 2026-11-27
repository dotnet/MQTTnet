// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using MQTTnet.Adapter;
using MQTTnet.Channel;
using MQTTnet.Diagnostics.Logger;
using MQTTnet.Exceptions;
using MQTTnet.Formatter;
using MQTTnet.Implementations;
using MQTTnet.Internal;
using MQTTnet.Packets;
using MQTTnet.Protocol;
using MQTTnet.Server;
using MQTTnet.Tests.Mockups;

namespace MQTTnet.Tests.Server;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class Maximum_Packet_Size_Tests : BaseTestClass
{
    [TestMethod]
    public async Task Default_Allows_Large_Payloads()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var client = testEnvironment.CreateClient();
        var connectResult = await client.ConnectAsync(testEnvironment.CreateDefaultClientOptions());

        Assert.AreEqual(0U, connectResult.MaximumPacketSize);

        var subscriber = await testEnvironment.ConnectClient();
        var receivedMessages = testEnvironment.CreateApplicationMessageHandler(subscriber);
        await subscriber.SubscribeAsync("large/topic");

        var largePayload = new byte[100_000];
        Random.Shared.NextBytes(largePayload);

        await client.PublishBinaryAsync("large/topic", largePayload, MqttQualityOfServiceLevel.AtLeastOnce);

        await LongTestDelay();

        receivedMessages.AssertReceivedCountEquals(1);
        CollectionAssert.AreEqual(largePayload, receivedMessages.ReceivedEventArgs[0].ApplicationMessage.Payload.ToArray());
    }

    [TestMethod]
    public async Task Report_MaximumPacketSize_In_ConnAck_V5()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer(o => o.WithMaximumPacketSize(1024));

        var client = testEnvironment.CreateClient();
        var connectResult = await client.ConnectAsync(testEnvironment.CreateDefaultClientOptions());

        Assert.AreEqual(1024U, connectResult.MaximumPacketSize);
    }

    [TestMethod]
    public async Task Do_Not_Report_MaximumPacketSize_In_ConnAck_V311()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V311);
        await testEnvironment.StartServer(o => o.WithMaximumPacketSize(1024));

        var client = testEnvironment.CreateClient();
        var connectResult = await client.ConnectAsync(testEnvironment.CreateDefaultClientOptions());

        Assert.IsNull(connectResult.MaximumPacketSize);
    }

    [TestMethod]
    [DataRow(128U, 200)]
    [DataRow(1024U, 4096)]
    [DataRow(1024U, 100_000)]
    public async Task Disconnect_With_PacketTooLarge_When_Limit_Exceeded_V5(uint maxPacketSize, int oversizedPayloadLength)
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        testEnvironment.IgnoreClientLogErrors = true;

        var server = await testEnvironment.StartServer(o => o.WithMaximumPacketSize(maxPacketSize));

        var interceptedCount = 0;
        server.InterceptingPublishAsync += _ =>
        {
            Interlocked.Increment(ref interceptedCount);
            return CompletedTask.Instance;
        };

        var disconnectTcs = new TaskCompletionSource<MqttClientDisconnectedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);

        var client = await testEnvironment.ConnectClient(o => o.WithClientId("c1"));
        client.DisconnectedAsync += e =>
        {
            disconnectTcs.TrySetResult(e);
            return CompletedTask.Instance;
        };

        // Within limit -> succeeds.
        var smallResult = await client.PublishBinaryAsync("t", new byte[16], MqttQualityOfServiceLevel.AtLeastOnce);
        Assert.IsTrue(smallResult.IsSuccess);
        Assert.AreEqual(1, interceptedCount);

        // Exceeds limit -> server interrupts reading and disconnects with PacketTooLarge.
        try
        {
            await client.PublishBinaryAsync("t", new byte[oversizedPayloadLength], MqttQualityOfServiceLevel.AtLeastOnce);
            Assert.Fail("Publishing an oversized packet should fail.");
        }
        catch (MqttClientUnexpectedDisconnectReceivedException ex)
        {
            Assert.AreEqual(MqttDisconnectReasonCode.PacketTooLarge, ex.ReasonCode);
        }
        catch (MqttClientDisconnectedException)
        {
            // Also verify via DisconnectedAsync event args below.
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var disconnectedEventArgs = await disconnectTcs.Task.WaitAsync(timeout.Token);

        Assert.AreEqual(MqttClientDisconnectReason.PacketTooLarge, disconnectedEventArgs.Reason);
        Assert.AreEqual(1, interceptedCount);
    }

    [TestMethod]
    [DataRow(MqttProtocolVersion.V311)]
    [DataRow(MqttProtocolVersion.V310)]
    public async Task Disconnect_When_Limit_Exceeded_V3(MqttProtocolVersion protocolVersion)
    {
        using var testEnvironment = CreateTestEnvironment(protocolVersion);
        testEnvironment.IgnoreClientLogErrors = true;

        var server = await testEnvironment.StartServer(o => o.WithMaximumPacketSize(1024));

        var interceptedCount = 0;
        server.InterceptingPublishAsync += _ =>
        {
            Interlocked.Increment(ref interceptedCount);
            return CompletedTask.Instance;
        };

        var disconnectTcs = new TaskCompletionSource<MqttClientDisconnectedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);

        var client = await testEnvironment.ConnectClient();
        client.DisconnectedAsync += e =>
        {
            disconnectTcs.TrySetResult(e);
            return CompletedTask.Instance;
        };

        // Within limit -> succeeds.
        var smallResult = await client.PublishBinaryAsync("test/topic", new byte[512], MqttQualityOfServiceLevel.AtLeastOnce);
        Assert.IsTrue(smallResult.IsSuccess);
        Assert.AreEqual(1, interceptedCount);

        // Exceeds limit -> server interrupts reading and closes the connection.
        await Assert.ThrowsAsync<Exception>(() => client.PublishBinaryAsync("test/topic", new byte[4096], MqttQualityOfServiceLevel.AtLeastOnce));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await disconnectTcs.Task.WaitAsync(timeout.Token);

        Assert.IsFalse(client.IsConnected);
        Assert.AreEqual(1, interceptedCount);
    }

    [TestMethod]
    public async Task Reject_Oversized_Connect_Packet()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        testEnvironment.IgnoreClientLogErrors = true;

        await testEnvironment.StartServer(o => o.WithMaximumPacketSize(128));

        var client = testEnvironment.CreateClient();
        var options = testEnvironment.CreateDefaultClientOptionsBuilder()
            .WithWillTopic("will/topic")
            .WithWillPayload(new byte[1024])
            .Build();

        await Assert.ThrowsAsync<Exception>(() => client.ConnectAsync(options));
        Assert.IsFalse(client.IsConnected);
    }

    [TestMethod]
    public async Task Interrupt_Immediately_On_Header_Without_Reading_Body_Or_Allocating_Memory()
    {
        // Header claims RemainingLength = 268,435,455 (~256 MB), while stream only contains 16 bytes.
        var fake256MbHeader = new byte[] { 0x30, 0xFF, 0xFF, 0xFF, 0x7F, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
        using var stream = new MemoryStream(fake256MbHeader);
        var channel = new MemoryMqttChannel(stream);
        var formatter = new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535));
        using var adapter = new MqttChannelAdapter(channel, formatter, MqttNetNullLogger.Instance)
        {
            MaximumPacketSize = 1024
        };

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();

        await Assert.ThrowsExactlyAsync<MqttPacketTooLargeException>(() => adapter.ReceivePacketAsync(CancellationToken.None));

        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        // Reading stopped inside the fixed header (before reading all 5 header bytes, since byte 3 already exceeds 1024) and read 0 body bytes.
        Assert.IsLessThanOrEqualTo(5L, stream.Position);
        Assert.IsLessThan(16_384L, allocatedBytes);
    }

    [TestMethod]
    public async Task Do_Not_Preallocate_256MB_When_Client_Sends_Fake_RemainingLength_And_Closes()
    {
        // Even with MaximumPacketSize = 0 (unlimited), a client sending a 5-byte header claiming ~256 MB
        // and immediately closing must NOT trigger a 256 MB allocation.
        var fake256MbHeaderWithPartialBody = new byte[] { 0x30, 0xFF, 0xFF, 0xFF, 0x7F, 0x00, 0x01, (byte)'a' };
        using var stream = new MemoryStream(fake256MbHeaderWithPartialBody);
        var channel = new MemoryMqttChannel(stream);
        var formatter = new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535));
        using var adapter = new MqttChannelAdapter(channel, formatter, MqttNetNullLogger.Instance);

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();

        var packet = await adapter.ReceivePacketAsync(CancellationToken.None);

        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        Assert.IsNull(packet);
        Assert.IsLessThan(65_536L, allocatedBytes);
    }

    [TestMethod]
    public async Task Chunk_Based_Reading_Reconstructs_Multi_Chunk_Packet_And_Interrupts_At_Limit()
    {
        var payload = new byte[20_000];
        Random.Shared.NextBytes(payload);

        var writerFormatter = new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535));
        var encoded = writerFormatter.Encode(new MqttPublishPacket
        {
            Topic = "chunked/topic",
            PayloadSegment = new ArraySegment<byte>(payload)
        }).ToArray();

        // 1) Read in small 300-byte chunks when within limit -> reconstructs full payload accurately.
        using (var channel = new SmallChunkMqttChannel(encoded, maxBytesPerRead: 300))
        using (var adapter = new MqttChannelAdapter(channel, new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535)), MqttNetNullLogger.Instance)
        {
            MaximumPacketSize = (uint)encoded.Length
        })
        {
            var received = (MqttPublishPacket)await adapter.ReceivePacketAsync(CancellationToken.None);
            Assert.IsNotNull(received);
            Assert.AreEqual("chunked/topic", received.Topic);
            CollectionAssert.AreEqual(payload, received.Payload.ToArray());
        }

        // 2) If limit is lowered dynamically mid-stream during chunked reading, reading stops immediately on the chunk that crosses the limit.
        using (var channel = new SmallChunkMqttChannel(encoded, maxBytesPerRead: 512))
        {
            var adapter = new MqttChannelAdapter(channel, new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535)), MqttNetNullLogger.Instance);
            channel.OnAfterBytesRead = totalRead =>
            {
                if (totalRead >= 2048)
                {
                    adapter.MaximumPacketSize = 2048;
                }
            };

            using (adapter)
            {
                await Assert.ThrowsExactlyAsync<MqttPacketTooLargeException>(() => adapter.ReceivePacketAsync(CancellationToken.None));
                Assert.IsLessThan(4096, channel.TotalBytesRead);
            }
        }
    }

    [TestMethod]
    public async Task Server_Interrupts_Immediately_On_Header_Only_256MB_Publish_And_Sends_Disconnect_V5()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        // Set a long communication timeout so that if the server waited for the body it would time out this test.
        await testEnvironment.StartServer(o => o.WithMaximumPacketSize(1024).WithDefaultCommunicationTimeout(TimeSpan.FromSeconds(30)));

        using var rawSocket = new CrossPlatformSocket(AddressFamily.InterNetwork, ProtocolType.Tcp);
        await rawSocket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, testEnvironment.ServerPort), CancellationToken.None);

        var formatter = new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535));

        // Send valid MQTTv5 CONNECT packet.
        var connectBytes = formatter.Encode(new MqttConnectPacket
        {
            ClientId = TestContext.TestName + "_raw",
            CleanSession = true
        }).ToArray();
        await rawSocket.SendAsync(new ArraySegment<byte>(connectBytes), SocketFlags.None);

        // Read CONNACK.
        var receiveBuffer = new byte[256];
        var connAckRead = await rawSocket.ReceiveAsync(new ArraySegment<byte>(receiveBuffer), SocketFlags.None);
        Assert.IsGreaterThan(0, connAckRead);

        // Now send ONLY a 5-byte PUBLISH fixed header claiming 268,435,455 bytes (~256 MB) and NO body bytes at all!
        var headerOnly = new byte[] { 0x30, 0xFF, 0xFF, 0xFF, 0x7F };
        await rawSocket.SendAsync(new ArraySegment<byte>(headerOnly), SocketFlags.None);

        // Server must interrupt immediately (without waiting for the 256 MB body) and send DISCONNECT with ReasonCode = PacketTooLarge (0x95).
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var networkStream = rawSocket.GetStream();
        var disconnectBytesRead = await networkStream.ReadAsync(receiveBuffer.AsMemory(), timeout.Token);

        Assert.IsGreaterThanOrEqualTo(3, disconnectBytesRead);
        Assert.AreEqual(0xE0, receiveBuffer[0]); // DISCONNECT packet type
        Assert.AreEqual((byte)MqttDisconnectReasonCode.PacketTooLarge, receiveBuffer[2]);
    }

    sealed class SmallChunkMqttChannel(byte[] data, int maxBytesPerRead) : IMqttChannel
    {
        int _position;

        public Action<int> OnAfterBytesRead { get; set; }

        public int TotalBytesRead => _position;

        public X509Certificate2 ClientCertificate => null;

        public EndPoint RemoteEndPoint => null;

        public EndPoint LocalEndPoint => null;

        public bool IsSecureConnection => false;

        public Task ConnectAsync(CancellationToken cancellationToken) => CompletedTask.Instance;

        public Task DisconnectAsync(CancellationToken cancellationToken) => CompletedTask.Instance;

        public void Dispose()
        {
        }

        public async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            await Task.Yield();

            var remaining = data.Length - _position;
            if (remaining <= 0)
            {
                return 0;
            }

            var toCopy = Math.Min(Math.Min(count, maxBytesPerRead), remaining);
            Buffer.BlockCopy(data, _position, buffer, offset, toCopy);
            _position += toCopy;

            OnAfterBytesRead?.Invoke(_position);
            return toCopy;
        }

        public Task WriteAsync(ReadOnlySequence<byte> buffer, bool isEndOfPacket, CancellationToken cancellationToken) => CompletedTask.Instance;
    }
}
