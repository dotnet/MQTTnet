// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MQTTnet.Adapter;
using MQTTnet.Channel;
using MQTTnet.Diagnostics.Logger;
using MQTTnet.Diagnostics.PacketInspection;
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
    public async Task Client_Throws_PacketTooLarge_Locally_Without_Disconnecting_When_Server_Limit_Exceeded_V5(uint maxPacketSize, int oversizedPayloadLength)
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);

        var server = await testEnvironment.StartServer(o => o.WithMaximumPacketSize(maxPacketSize));

        var interceptedCount = 0;
        server.InterceptingPublishAsync += _ =>
        {
            Interlocked.Increment(ref interceptedCount);
            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient(o => o.WithClientId("c1"));

        // Within limit -> succeeds.
        var smallResult = await client.PublishBinaryAsync("t", new byte[16], MqttQualityOfServiceLevel.AtLeastOnce);
        Assert.IsTrue(smallResult.IsSuccess);
        Assert.AreEqual(1, interceptedCount);

        // Exceeds server's advertised MaximumPacketSize -> compliant client throws locally without sending or disconnecting.
        await Assert.ThrowsExactlyAsync<MqttPacketTooLargeException>(() =>
            client.PublishBinaryAsync("t", new byte[oversizedPayloadLength], MqttQualityOfServiceLevel.AtLeastOnce));

        Assert.IsTrue(client.IsConnected);
        Assert.AreEqual(1, interceptedCount);

        // Connection remains usable for valid packets.
        var followUpResult = await client.PublishBinaryAsync("t", new byte[16], MqttQualityOfServiceLevel.AtLeastOnce);
        Assert.IsTrue(followUpResult.IsSuccess);
        Assert.AreEqual(2, interceptedCount);
    }

    [TestMethod]
    [DataRow(128U, 200)]
    [DataRow(1024U, 4096)]
    [DataRow(1024U, 100_000)]
    public async Task Server_Disconnects_Misbehaving_Client_With_PacketTooLarge_When_Limit_Exceeded_V5(uint maxPacketSize, int oversizedPayloadLength)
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

        using var rawSocket = new CrossPlatformSocket(AddressFamily.InterNetwork, ProtocolType.Tcp);
        await rawSocket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, testEnvironment.ServerPort), CancellationToken.None);

        var formatter = new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535));
        var connectBytes = formatter.Encode(new MqttConnectPacket
        {
            ClientId = TestContext.TestName + "_raw_" + maxPacketSize,
            CleanSession = true
        }).ToArray();
        await rawSocket.SendAsync(new ArraySegment<byte>(connectBytes), SocketFlags.None);

        var receiveBuffer = new byte[256];
        var connAckRead = await rawSocket.ReceiveAsync(new ArraySegment<byte>(receiveBuffer), SocketFlags.None);
        Assert.IsGreaterThan(0, connAckRead);

        // Misbehaving client ignores CONNACK.MaximumPacketSize and sends an oversized PUBLISH.
        var oversizedBytes = formatter.Encode(new MqttPublishPacket
        {
            Topic = "t",
            PayloadSegment = new byte[oversizedPayloadLength],
            QualityOfServiceLevel = MqttQualityOfServiceLevel.AtLeastOnce,
            PacketIdentifier = 1
        }).ToArray();
        await rawSocket.SendAsync(new ArraySegment<byte>(oversizedBytes), SocketFlags.None);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var networkStream = rawSocket.GetStream();
        var disconnectBytesRead = await networkStream.ReadAsync(receiveBuffer.AsMemory(), timeout.Token);

        Assert.IsGreaterThanOrEqualTo(3, disconnectBytesRead);
        Assert.AreEqual(0xE0, receiveBuffer[0]);
        Assert.AreEqual((byte)MqttDisconnectReasonCode.PacketTooLarge, receiveBuffer[2]);
        Assert.AreEqual(0, interceptedCount);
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

    [TestMethod]
    public async Task Default_MaximumConnectPacketSize_Rejects_Oversized_Connect_And_Allows_Large_Publish()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        testEnvironment.IgnoreClientLogErrors = true;

        await testEnvironment.StartServer();

        var oversizedConnectClient = testEnvironment.CreateClient();
        var oversizedConnectOptions = testEnvironment.CreateDefaultClientOptionsBuilder()
            .WithWillTopic("will/topic")
            .WithWillPayload(new byte[70_000])
            .Build();

        await Assert.ThrowsAsync<Exception>(() => oversizedConnectClient.ConnectAsync(oversizedConnectOptions));
        Assert.IsFalse(oversizedConnectClient.IsConnected);

        // A normal client can still connect and publish >64 KiB because MaximumPacketSize defaults to 0 (unlimited).
        var publisher = await testEnvironment.ConnectClient();
        var publishResult = await publisher.PublishBinaryAsync("large/topic", new byte[100_000], MqttQualityOfServiceLevel.AtLeastOnce);
        Assert.IsTrue(publishResult.IsSuccess);
    }

    [TestMethod]
    public async Task Custom_MaximumConnectPacketSize_And_Zero_Behavior()
    {
        // 1) Custom MaximumConnectPacketSize (256) rejects oversized CONNECT while allowing larger PUBLISH.
        using (var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500))
        {
            testEnvironment.IgnoreClientLogErrors = true;
            await testEnvironment.StartServer(o => o.WithMaximumConnectPacketSize(256));

            var badClient = testEnvironment.CreateClient();
            var badOptions = testEnvironment.CreateDefaultClientOptionsBuilder()
                .WithWillTopic("will/topic")
                .WithWillPayload(new byte[300])
                .Build();
            await Assert.ThrowsAsync<Exception>(() => badClient.ConnectAsync(badOptions));
            Assert.IsFalse(badClient.IsConnected);

            var goodClient = await testEnvironment.ConnectClient();
            var result = await goodClient.PublishBinaryAsync("t", new byte[2048], MqttQualityOfServiceLevel.AtLeastOnce);
            Assert.IsTrue(result.IsSuccess);
        }

        // 2) WithMaximumConnectPacketSize(0) disables the separate CONNECT limit when MaximumPacketSize is 0.
        using (var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500))
        {
            await testEnvironment.StartServer(o => o.WithMaximumConnectPacketSize(0));

            var client = testEnvironment.CreateClient();
            var options = testEnvironment.CreateDefaultClientOptionsBuilder()
                .WithWillTopic("will/topic")
                .WithWillPayload(new byte[70_000])
                .Build();
            var connectResult = await client.ConnectAsync(options);
            Assert.AreEqual(MqttClientConnectResultCode.Success, connectResult.ResultCode);
        }

        // 3) MaximumPacketSize (128) still caps CONNECT when smaller than MaximumConnectPacketSize (1024).
        using (var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500))
        {
            testEnvironment.IgnoreClientLogErrors = true;
            await testEnvironment.StartServer(o => o.WithMaximumConnectPacketSize(1024).WithMaximumPacketSize(128));

            var client = testEnvironment.CreateClient();
            var options = testEnvironment.CreateDefaultClientOptionsBuilder()
                .WithWillTopic("will/topic")
                .WithWillPayload(new byte[200])
                .Build();
            await Assert.ThrowsAsync<Exception>(() => client.ConnectAsync(options));
            Assert.IsFalse(client.IsConnected);
        }
    }

    [TestMethod]
    public async Task Adapter_Rejects_Non_Connect_First_Packet_At_Fixed_Header()
    {
        var nonConnectHeader = new byte[] { 0x30, 0xFF, 0xFF, 0xFF, 0x7F, 1, 2, 3, 4 };
        using var stream = new MemoryStream(nonConnectHeader);
        var channel = new MemoryMqttChannel(stream);
        var formatter = new MqttPacketFormatterAdapter(new MqttBufferWriter(4096, 65535));
        using var adapter = new MqttChannelAdapter(channel, formatter, MqttNetNullLogger.Instance);

        await Assert.ThrowsExactlyAsync<MqttProtocolViolationException>(() => adapter.ReceivePacketAsync(CancellationToken.None));

        // Stopped right after reading the first 2 fixed-header bytes without reading remaining length or body.
        Assert.AreEqual(2L, stream.Position);
    }

    [TestMethod]
    public async Task Server_Rejects_Non_Connect_First_Packet_Immediately_Without_Waiting_For_Body()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        testEnvironment.IgnoreServerLogErrors = true;
        await testEnvironment.StartServer(o => o.WithMaximumConnectPacketSize(0).WithDefaultCommunicationTimeout(TimeSpan.FromSeconds(30)));

        using var rawSocket = new CrossPlatformSocket(AddressFamily.InterNetwork, ProtocolType.Tcp);
        await rawSocket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, testEnvironment.ServerPort), CancellationToken.None);

        // Send only 5-byte PUBLISH fixed header claiming ~256 MB and NO body.
        await rawSocket.SendAsync(new ArraySegment<byte>([0x30, 0xFF, 0xFF, 0xFF, 0x7F]), SocketFlags.None);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[64];
        var bytesRead = await rawSocket.GetStream().ReadAsync(buffer.AsMemory(), timeout.Token);

        Assert.AreEqual(0, bytesRead);
    }

    [TestMethod]
    public async Task Server_Discards_Oversized_Outbound_Publish_Without_Disconnecting_Client_V5()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var subscriber = await testEnvironment.ConnectClient(o => o.WithMaximumPacketSize(256));
        var receivedMessages = testEnvironment.CreateApplicationMessageHandler(subscriber);
        await subscriber.SubscribeAsync("t");

        var publisher = await testEnvironment.ConnectClient();

        // Exceeds subscriber's MaximumPacketSize (256), server must discard without disconnecting subscriber.
        await publisher.PublishBinaryAsync("t", new byte[512], MqttQualityOfServiceLevel.AtLeastOnce);

        // Within subscriber's MaximumPacketSize (256), subscriber must still be connected and receive this message.
        var smallPayload = new byte[32];
        Random.Shared.NextBytes(smallPayload);
        await publisher.PublishBinaryAsync("t", smallPayload, MqttQualityOfServiceLevel.AtLeastOnce);

        await LongTestDelay();

        Assert.IsTrue(subscriber.IsConnected);
        receivedMessages.AssertReceivedCountEquals(1);
        CollectionAssert.AreEqual(smallPayload, receivedMessages.ReceivedEventArgs[0].ApplicationMessage.Payload.ToArray());
    }

    [TestMethod]
    public async Task Server_Strips_Optional_Properties_On_ConnAck_When_Exceeding_Client_MaximumPacketSize_V5()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        server.ValidatingConnectionAsync += e =>
        {
            e.ReasonString = new string('x', 120);
            e.ResponseUserProperties = [new MqttUserProperty("k", Encoding.UTF8.GetBytes(new string('v', 120)))];
            return CompletedTask.Instance;
        };

        var client = testEnvironment.CreateClient();
        var options = testEnvironment.CreateDefaultClientOptionsBuilder()
            .WithMaximumPacketSize(32)
            .Build();

        var connectResult = await client.ConnectAsync(options);

        Assert.AreEqual(MqttClientConnectResultCode.Success, connectResult.ResultCode);
        Assert.IsTrue(client.IsConnected);
        Assert.IsNull(connectResult.ReasonString);
        Assert.IsNull(connectResult.UserProperties);
    }

    [TestMethod]
    public async Task Client_Disconnects_With_PacketTooLarge_On_Oversized_Inbound_Publish_V5()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var receivedDisconnectTcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);

        var serverTask = Task.Run(async () =>
        {
            using var accepted = await listener.AcceptTcpClientAsync();
            await using var stream = accepted.GetStream();

            var readBuf = new byte[1024];
            _ = await stream.ReadAsync(readBuf);

            var formatter = new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535));
            var connAckBytes = formatter.Encode(new MqttConnAckPacket { ReasonCode = MqttConnectReasonCode.Success }).ToArray();
            await stream.WriteAsync(connAckBytes);

            var oversizedPublishBytes = formatter.Encode(new MqttPublishPacket
            {
                Topic = "t",
                PayloadSegment = new byte[256]
            }).ToArray();
            await stream.WriteAsync(oversizedPublishBytes);

            var disconnectBuf = new byte[64];
            var n = await stream.ReadAsync(disconnectBuf);
            receivedDisconnectTcs.TrySetResult(disconnectBuf[..n]);
        });

        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        testEnvironment.IgnoreClientLogErrors = true;
        var client = testEnvironment.CreateClient();

        var disconnectedTcs = new TaskCompletionSource<MqttClientDisconnectedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.DisconnectedAsync += e =>
        {
            disconnectedTcs.TrySetResult(e);
            return CompletedTask.Instance;
        };

        var options = new MqttClientOptionsBuilder()
            .WithProtocolVersion(MqttProtocolVersion.V500)
            .WithTcpServer("127.0.0.1", port)
            .WithMaximumPacketSize(128)
            .Build();

        await client.ConnectAsync(options);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var disconnectedArgs = await disconnectedTcs.Task.WaitAsync(timeout.Token);
        var disconnectBytes = await receivedDisconnectTcs.Task.WaitAsync(timeout.Token);
        await serverTask.WaitAsync(timeout.Token);

        Assert.AreEqual(MqttClientDisconnectReason.PacketTooLarge, disconnectedArgs.Reason);
        Assert.IsInstanceOfType<MqttPacketTooLargeException>(disconnectedArgs.Exception);
        Assert.IsGreaterThanOrEqualTo(3, disconnectBytes.Length);
        Assert.AreEqual(0xE0, disconnectBytes[0]);
        Assert.AreEqual((byte)MqttDisconnectReasonCode.PacketTooLarge, disconnectBytes[2]);
    }

    [TestMethod]
    [DataRow(MqttProtocolVersion.V311)]
    [DataRow(MqttProtocolVersion.V310)]
    public async Task Client_Disconnects_Without_Disconnect_Packet_On_Oversized_Inbound_Publish_V3(MqttProtocolVersion protocolVersion)
    {
        using var testEnvironment = CreateTestEnvironment(protocolVersion);
        testEnvironment.IgnoreClientLogErrors = true;
        await testEnvironment.StartServer();

        var subscriber = testEnvironment.CreateClient();
        var disconnectedTcs = new TaskCompletionSource<MqttClientDisconnectedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sentDisconnectPacket = false;

        subscriber.InspectPacketAsync += e =>
        {
            if (e.Direction == MqttPacketFlowDirection.Outbound && e.Buffer.Length > 0 && (e.Buffer[0] >> 4) == (int)MqttControlPacketType.Disconnect)
            {
                sentDisconnectPacket = true;
            }

            return CompletedTask.Instance;
        };

        subscriber.DisconnectedAsync += e =>
        {
            disconnectedTcs.TrySetResult(e);
            return CompletedTask.Instance;
        };

        await subscriber.ConnectAsync(testEnvironment.CreateDefaultClientOptionsBuilder().WithMaximumPacketSize(128).Build());

        await subscriber.SubscribeAsync("t");

        var publisher = await testEnvironment.ConnectClient();
        await publisher.PublishBinaryAsync("t", new byte[256], MqttQualityOfServiceLevel.AtLeastOnce);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var disconnectedArgs = await disconnectedTcs.Task.WaitAsync(timeout.Token);

        Assert.AreEqual(MqttClientDisconnectReason.PacketTooLarge, disconnectedArgs.Reason);
        Assert.IsInstanceOfType<MqttPacketTooLargeException>(disconnectedArgs.Exception);
        Assert.IsFalse(sentDisconnectPacket);
    }

    [TestMethod]
    public async Task Limit_Applies_To_Entire_Packet_Not_Only_Payload()
    {
        var formatter = new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535));
        var encoded = formatter.Encode(new MqttPublishPacket
        {
            Topic = "boundary/topic",
            PayloadSegment = new byte[100]
        }).ToArray();

        // Sanity check: payload is 100 bytes, while total packet on the wire is strictly larger.
        Assert.IsGreaterThan(100, encoded.Length);

        // Exact packet length succeeds.
        using (var stream = new MemoryStream(encoded))
        using (var adapter = new MqttChannelAdapter(new MemoryMqttChannel(stream), new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535)), MqttNetNullLogger.Instance)
        {
            MaximumPacketSize = (uint)encoded.Length
        })
        {
            var packet = (MqttPublishPacket)await adapter.ReceivePacketAsync(CancellationToken.None);
            Assert.IsNotNull(packet);
            Assert.AreEqual(100, packet.Payload.Length);
        }

        // One byte smaller than total packet length (even though > payload length 100) fails.
        using (var stream = new MemoryStream(encoded))
        using (var adapter = new MqttChannelAdapter(new MemoryMqttChannel(stream), new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535)), MqttNetNullLogger.Instance)
        {
            MaximumPacketSize = (uint)(encoded.Length - 1)
        })
        {
            await Assert.ThrowsExactlyAsync<MqttPacketTooLargeException>(() => adapter.ReceivePacketAsync(CancellationToken.None));
        }

        // End-to-end check on MqttServer: payload < limit, total packet > limit -> rejected.
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer(o => o.WithMaximumPacketSize((uint)(encoded.Length - 1)));
        var client = await testEnvironment.ConnectClient();

        await Assert.ThrowsExactlyAsync<MqttPacketTooLargeException>(() =>
            client.PublishBinaryAsync("boundary/topic", new byte[100]));
    }

    [TestMethod]
    [DataRow(MqttProtocolVersion.V311)]
    [DataRow(MqttProtocolVersion.V310)]
    public async Task Reject_Oversized_Connect_Packet_V3(MqttProtocolVersion protocolVersion)
    {
        using var testEnvironment = CreateTestEnvironment(protocolVersion);
        testEnvironment.IgnoreClientLogErrors = true;

        await testEnvironment.StartServer(o => o.WithMaximumConnectPacketSize(128));

        var client = testEnvironment.CreateClient();
        var options = testEnvironment.CreateDefaultClientOptionsBuilder()
            .WithWillTopic("will/topic")
            .WithWillPayload(new byte[256])
            .Build();

        await Assert.ThrowsAsync<Exception>(() => client.ConnectAsync(options));
        Assert.IsFalse(client.IsConnected);
    }

    [TestMethod]
    public async Task MaximumConnectPacketSize_Applies_To_Entire_Connect_Packet()
    {
        var clientId = TestContext.TestName + "_connect-boundary-client";
        var willPayload = new byte[100];
        var formatter = new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535));
        var templateOptions = new MqttClientOptionsBuilder()
            .WithProtocolVersion(MqttProtocolVersion.V500)
            .WithTcpServer("127.0.0.1")
            .WithClientId(clientId)
            .WithWillTopic("will/topic")
            .WithWillPayload(willPayload)
            .Build();
        var encodedLength = (uint)formatter.Encode(MqttConnectPacketFactory.Create(templateOptions)).Length;

        Assert.IsGreaterThan((uint)willPayload.Length, encodedLength);

        using (var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500))
        {
            await testEnvironment.StartServer(o => o.WithMaximumConnectPacketSize(encodedLength));
            var options = testEnvironment.CreateDefaultClientOptionsBuilder()
                .WithClientId(clientId)
                .WithWillTopic("will/topic")
                .WithWillPayload(willPayload)
                .Build();

            var client = testEnvironment.CreateClient();
            var result = await client.ConnectAsync(options);
            Assert.AreEqual(MqttClientConnectResultCode.Success, result.ResultCode);
            Assert.IsTrue(client.IsConnected);
        }

        using (var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500))
        {
            testEnvironment.IgnoreClientLogErrors = true;

            await testEnvironment.StartServer(o => o.WithMaximumConnectPacketSize(encodedLength - 1));
            var options = testEnvironment.CreateDefaultClientOptionsBuilder()
                .WithClientId(clientId)
                .WithWillTopic("will/topic")
                .WithWillPayload(willPayload)
                .Build();

            var client = testEnvironment.CreateClient();
            await Assert.ThrowsAsync<Exception>(() => client.ConnectAsync(options));
            Assert.IsFalse(client.IsConnected);
        }
    }

    [TestMethod]
    public async Task Server_Strips_Optional_Properties_On_Failure_ConnAck_When_Exceeding_Client_MaximumPacketSize_V5()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        server.ValidatingConnectionAsync += e =>
        {
            e.ReasonCode = MqttConnectReasonCode.NotAuthorized;
            e.ReasonString = new string('x', 120);
            e.ResponseUserProperties = [new MqttUserProperty("k", Encoding.UTF8.GetBytes(new string('v', 120)))];
            return CompletedTask.Instance;
        };

        var client = testEnvironment.CreateClient();
        var options = testEnvironment.CreateDefaultClientOptionsBuilder()
            .WithMaximumPacketSize(32)
            .Build();

        var connectResult = await client.ConnectAsync(options);

        Assert.AreEqual(MqttClientConnectResultCode.NotAuthorized, connectResult.ResultCode);
        Assert.IsFalse(client.IsConnected);
        Assert.IsNull(connectResult.ReasonString);
        Assert.IsNull(connectResult.UserProperties);
    }

    [TestMethod]
    public async Task Server_Strips_Optional_Properties_On_PubAck_When_Exceeding_Client_MaximumPacketSize_V5()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        server.InterceptingPublishAsync += e =>
        {
            e.Response.ReasonString = new string('r', 120);
            e.Response.UserProperties = [new MqttUserProperty("k", Encoding.UTF8.GetBytes(new string('v', 120)))];
            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient(o => o.WithMaximumPacketSize(64));
        var publishResult = await client.PublishBinaryAsync("t", new byte[4], MqttQualityOfServiceLevel.AtLeastOnce);

        Assert.IsTrue(publishResult.IsSuccess);
        Assert.IsNull(publishResult.ReasonString);
        Assert.IsEmpty(publishResult.UserProperties);
    }

    [TestMethod]
    public async Task Client_Throws_PacketTooLarge_Locally_For_All_QoS_And_Subscribe_V5()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer(o => o.WithMaximumPacketSize(128));

        var client = await testEnvironment.ConnectClient();
        var oversizedPayload = new byte[200];

        await Assert.ThrowsExactlyAsync<MqttPacketTooLargeException>(() =>
            client.PublishBinaryAsync("t", oversizedPayload, MqttQualityOfServiceLevel.AtMostOnce));
        Assert.IsTrue(client.IsConnected);

        await Assert.ThrowsExactlyAsync<MqttPacketTooLargeException>(() =>
            client.PublishBinaryAsync("t", oversizedPayload, MqttQualityOfServiceLevel.AtLeastOnce));
        Assert.IsTrue(client.IsConnected);

        await Assert.ThrowsExactlyAsync<MqttPacketTooLargeException>(() =>
            client.PublishBinaryAsync("t", oversizedPayload, MqttQualityOfServiceLevel.ExactlyOnce));
        Assert.IsTrue(client.IsConnected);

        await Assert.ThrowsExactlyAsync<MqttPacketTooLargeException>(() =>
            client.SubscribeAsync(new string('a', 200)));
        Assert.IsTrue(client.IsConnected);
    }

    [TestMethod]
    public async Task Client_Fails_Connect_When_ConnAck_Exceeds_MaximumPacketSize()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var serverTask = Task.Run(async () =>
        {
            using var accepted = await listener.AcceptTcpClientAsync();
            await using var stream = accepted.GetStream();

            var readBuf = new byte[1024];
            _ = await stream.ReadAsync(readBuf);

            var formatter = new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535));
            var oversizedConnAckBytes = formatter.Encode(new MqttConnAckPacket
            {
                ReasonCode = MqttConnectReasonCode.Success,
                ReasonString = new string('x', 120)
            }).ToArray();
            await stream.WriteAsync(oversizedConnAckBytes);
        });

        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        testEnvironment.IgnoreClientLogErrors = true;
        var client = testEnvironment.CreateClient();

        var options = new MqttClientOptionsBuilder()
            .WithProtocolVersion(MqttProtocolVersion.V500)
            .WithTcpServer("127.0.0.1", port)
            .WithMaximumPacketSize(16)
            .Build();

        var exception = await Assert.ThrowsExactlyAsync<MqttConnectingFailedException>(() => client.ConnectAsync(options));
        Assert.IsInstanceOfType<MqttPacketTooLargeException>(exception.InnerException);
        Assert.IsFalse(client.IsConnected);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await serverTask.WaitAsync(timeout.Token);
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
