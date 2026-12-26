// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text;
using MQTTnet.Formatter;
using MQTTnet.Internal;
using MQTTnet.LowLevelClient;
using MQTTnet.Packets;
using MQTTnet.Protocol;
using MQTTnet.Tests.Mockups;

namespace MQTTnet.Tests.Server;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class Session_Tests : BaseTestClass
{
    [TestMethod]
    public async Task Clean_Session_Persistence()
    {
        using var testEnvironment = new TestEnvironment(TestContext);
        // Create server with persistent sessions enabled

        await testEnvironment.StartServer(o => o.WithPersistentSessions());

        const string clientId = "Client1";

        // Create client with clean session and long session expiry interval

        var client1 = await testEnvironment.ConnectClient(
            o => o.WithProtocolVersion(MqttProtocolVersion.V311)
                .WithTcpServer("127.0.0.1", testEnvironment.ServerPort)
                .WithSessionExpiryInterval(9999) // not relevant for v311 but testing impact
                .WithCleanSession() // start and end with clean session
                .WithClientId(clientId)
                .Build());

        // Disconnect; empty session should be removed from server

        await client1.DisconnectAsync();

        // Simulate some time delay between connections

        await Task.Delay(1000);

        // Reconnect the same client ID without clean session

        var client2 = testEnvironment.CreateClient();
        var options = testEnvironment.ClientFactory.CreateClientOptionsBuilder()
            .WithProtocolVersion(MqttProtocolVersion.V311)
            .WithTcpServer("127.0.0.1", testEnvironment.ServerPort)
            .WithSessionExpiryInterval(9999) // not relevant for v311 but testing impact
            .WithCleanSession(false) // see if there is a session
            .WithClientId(clientId)
            .Build();


        var result = await client2.ConnectAsync(options);

        await client2.DisconnectAsync();

        // Session should NOT be present for MQTT v311 and initial CleanSession == true

        Assert.IsFalse(result.IsSessionPresent, "Session present");
    }

    [TestMethod]
    [DataRow(MqttQualityOfServiceLevel.AtLeastOnce)]
    [DataRow(MqttQualityOfServiceLevel.ExactlyOnce)]
    public async Task Resumed_Session_Resends_Unacknowledged_Publish_With_Original_Identifier(MqttQualityOfServiceLevel qos)
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer(o => o.WithPersistentSessions());
        var clientId = TestContext.TestName + "_" + qos;

        async Task<(ILowLevelMqttClient Client, MqttConnAckPacket ConnAck)> Connect()
        {
            var client = await testEnvironment.ConnectLowLevelClient();
            await client.SendAsync(new MqttConnectPacket { ClientId = clientId, CleanSession = false, SessionExpiryInterval = 60 }, CancellationToken.None);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            return (client, (MqttConnAckPacket)await client.ReceiveAsync(timeout.Token));
        }

        var (subscriber, _) = await Connect();
        await subscriber.SendAsync(
            new MqttSubscribePacket { PacketIdentifier = 1, TopicFilters = { new MqttTopicFilter { Topic = "replay", QualityOfServiceLevel = qos } } },
            CancellationToken.None);
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            Assert.IsInstanceOfType<MqttSubAckPacket>(await subscriber.ReceiveAsync(timeout.Token));
        }

        var publisher = await testEnvironment.ConnectClient();
        await publisher.PublishStringAsync("replay", "payload", qos);

        MqttPublishPacket original;
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            original = (MqttPublishPacket)await subscriber.ReceiveAsync(timeout.Token);
        }

        // Drop the connection without acknowledging the PUBLISH.
        subscriber.Dispose();
        await LongTestDelay();

        var (resumed, connAck) = await Connect();
        MqttPublishPacket replayed;
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
        {
            replayed = (MqttPublishPacket)await resumed.ReceiveAsync(timeout.Token);
        }

        TestContext.WriteLine($"Original: id={original.PacketIdentifier} dup={original.Dup}; replayed: id={replayed.PacketIdentifier} dup={replayed.Dup}");
        Assert.IsTrue(connAck.IsSessionPresent);
        Assert.IsFalse(original.Dup);
        Assert.AreEqual(original.PacketIdentifier, replayed.PacketIdentifier, "MQTT-4.4.0-1: resend with the original Packet Identifier.");
        Assert.IsTrue(replayed.Dup, "MQTT-3.3.1-1: a re-delivered PUBLISH must have DUP set.");
        resumed.Dispose();
    }

    [TestMethod]
    public async Task Resumed_Session_Resends_PubRel_Instead_Of_Released_Publish()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer(o => o.WithPersistentSessions());
        var clientId = TestContext.TestName;

        async Task<TPacket> Expect<TPacket>(ILowLevelMqttClient client) where TPacket : MqttPacket
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var packet = await client.ReceiveAsync(timeout.Token);
            TestContext.WriteLine($"Received: {packet}");
            Assert.IsInstanceOfType<TPacket>(packet);
            return (TPacket)packet;
        }

        async Task<ILowLevelMqttClient> Connect(bool sessionPresent)
        {
            var client = await testEnvironment.ConnectLowLevelClient();
            await client.SendAsync(new MqttConnectPacket { ClientId = clientId, CleanSession = false, SessionExpiryInterval = 60 }, CancellationToken.None);
            Assert.AreEqual(sessionPresent, (await Expect<MqttConnAckPacket>(client)).IsSessionPresent);
            return client;
        }

        var subscriber = await Connect(false);
        await subscriber.SendAsync(
            new MqttSubscribePacket { PacketIdentifier = 1, TopicFilters = { new MqttTopicFilter { Topic = "released", QualityOfServiceLevel = MqttQualityOfServiceLevel.ExactlyOnce } } },
            CancellationToken.None);
        await Expect<MqttSubAckPacket>(subscriber);

        var publisher = await testEnvironment.ConnectClient();
        await publisher.PublishStringAsync("released", "payload", MqttQualityOfServiceLevel.ExactlyOnce);

        var publish = await Expect<MqttPublishPacket>(subscriber);
        await subscriber.SendAsync(new MqttPubRecPacket { PacketIdentifier = publish.PacketIdentifier }, CancellationToken.None);
        Assert.AreEqual(publish.PacketIdentifier, (await Expect<MqttPubRelPacket>(subscriber)).PacketIdentifier);

        // Drop the connection before PUBCOMP.
        subscriber.Dispose();
        await LongTestDelay();

        var resumed = await Connect(true);

        // MQTT-4.4.0-1: resend the unacknowledged PUBREL; MQTT-4.3.3-6: never re-send the PUBLISH after PUBREL.
        Assert.AreEqual(publish.PacketIdentifier, (await Expect<MqttPubRelPacket>(resumed)).PacketIdentifier);
        await resumed.SendAsync(new MqttPubCompPacket { PacketIdentifier = publish.PacketIdentifier }, CancellationToken.None);

        using (var quiet = new CancellationTokenSource(TimeSpan.FromSeconds(1)))
        {
            MqttPacket unexpected = null;
            try
            {
                unexpected = await resumed.ReceiveAsync(quiet.Token);
            }
            catch (Exception) when (quiet.IsCancellationRequested)
            {
                // The low level client reports the cancelled receive as a closed connection.
            }

            Assert.IsNull(unexpected, $"Unexpected packet after PUBCOMP: {unexpected}");
        }

        resumed.Dispose();
    }

    [TestMethod]
    public async Task Do_Not_Use_Expired_Session()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer(o => o.WithPersistentSessions());

        var c1 = await testEnvironment.ConnectClient(o => o.WithClientId("Client1").WithCleanSession(false).WithSessionExpiryInterval(3));

        // Kill the client connection and ensure that the session will stay there but is expired after 3 seconds!
        c1.Dispose();

        await Task.Delay(TimeSpan.FromSeconds(6));

        c1 = testEnvironment.CreateClient();
        var options = testEnvironment.CreateDefaultClientOptionsBuilder().WithClientId("Client1").WithCleanSession(false).WithSessionExpiryInterval(3).Build();

        var connectResult = await c1.ConnectAsync(options);
        Assert.IsFalse(connectResult.IsSessionPresent);
    }

    [TestMethod]
    public async Task Fire_Deleted_Event()
    {
        using var testEnvironment = CreateTestEnvironment();
        // Arrange client and server.
        var server = await testEnvironment.StartServer(o => o.WithPersistentSessions(false));

        var deletedEventFired = false;
        server.SessionDeletedAsync += _ =>
        {
            deletedEventFired = true;
            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient();

        // Act: Disconnect the client -> Event must be fired.
        await client.DisconnectAsync();

        await LongTestDelay();

        // Assert that the event was fired properly.
        Assert.IsTrue(deletedEventFired);
    }

    [TestMethod]
    public async Task Get_Session_Items_In_Status()
    {
        using var testEnvironment = CreateTestEnvironment();
        var server = await testEnvironment.StartServer();

        server.ValidatingConnectionAsync += e =>
        {
            // Don't validate anything. Just set some session items.
            e.SessionItems["can_subscribe_x"] = true;
            e.SessionItems["default_payload"] = "Hello World";

            return CompletedTask.Instance;
        };

        await testEnvironment.ConnectClient();

        var sessionStatus = await testEnvironment.Server.GetSessionsAsync();
        var session = sessionStatus[0];

        Assert.IsTrue((bool)session.Items["can_subscribe_x"]!);
    }

    [TestMethod]
    [DataRow(MqttProtocolVersion.V310)]
    [DataRow(MqttProtocolVersion.V311)]
    [DataRow(MqttProtocolVersion.V500)]
    public async Task Handle_Parallel_Connection_Attempts(MqttProtocolVersion protocolVersion)
    {
        using var testEnvironment = CreateTestEnvironment();
        testEnvironment.IgnoreClientLogErrors = true;

        await testEnvironment.StartServer();

        var options = new MqttClientOptionsBuilder().WithClientId("1").WithTimeout(TimeSpan.FromSeconds(10)).WithProtocolVersion(protocolVersion);

        var hasReceive = false;

        // Try to connect 50 clients at the same time.
        var clients = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => ConnectAndSubscribe(testEnvironment, options, OnReceive)));

        var connectedClients = clients.Where(c => c?.TryPingAsync().GetAwaiter().GetResult() == true).ToList();

        await LongTestDelay();

        Assert.HasCount(1, connectedClients);

        var option2 = new MqttClientOptionsBuilder().WithClientId("2").WithKeepAlivePeriod(TimeSpan.FromSeconds(10));
        var sendClient = await testEnvironment.ConnectClient(option2);
        await sendClient.PublishStringAsync("aaa", "1");

        await LongTestDelay();

        Assert.IsTrue(hasReceive);
        return;

        void OnReceive()
        {
            hasReceive = true;
        }
    }

    [TestMethod]
    [DataRow(MqttQualityOfServiceLevel.ExactlyOnce)]
    [DataRow(MqttQualityOfServiceLevel.AtLeastOnce)]
    public async Task Retry_If_Not_PubAck(MqttQualityOfServiceLevel qos)
    {
        long count = 0;
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer(o => o.WithPersistentSessions());

        var publisher = await testEnvironment.ConnectClient();

        var subscriber = await testEnvironment.ConnectClient(o => o.WithClientId(qos.ToString()).WithCleanSession(false));

        subscriber.ApplicationMessageReceivedAsync += c =>
        {
            c.AutoAcknowledge = false;
            ++count;
            Console.WriteLine("process");
            return CompletedTask.Instance;
        };

        await subscriber.SubscribeAsync("#", qos);

        var pub = publisher.PublishStringAsync("a", null, qos);

        await Task.Delay(100);
        await subscriber.DisconnectAsync();
        await subscriber.ConnectAsync(subscriber.Options);
        await Task.Delay(100);

        var res = await pub;

        Assert.AreEqual(MqttClientPublishReasonCode.Success, res.ReasonCode);
        Assert.AreEqual(2, count);
    }

    [TestMethod]
    public async Task Session_Takeover()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        var options = new MqttClientOptionsBuilder().WithCleanSession(false)
            .WithProtocolVersion(MqttProtocolVersion.V500) // Disconnect reason is only available in MQTT 5+
            .WithClientId("a");

        var client1 = await testEnvironment.ConnectClient(options);
        await Task.Delay(500);

        var disconnectReason = MqttClientDisconnectReason.NormalDisconnection;
        client1.DisconnectedAsync += c =>
        {
            disconnectReason = c.Reason;
            return CompletedTask.Instance;
        };

        var client2 = await testEnvironment.ConnectClient(options);
        await Task.Delay(500);

        Assert.IsFalse(client1.IsConnected);
        Assert.IsTrue(client2.IsConnected);

        Assert.AreEqual(MqttClientDisconnectReason.SessionTakenOver, disconnectReason);
    }

    [TestMethod]
    public async Task Set_Session_Item()
    {
        using var testEnvironment = CreateTestEnvironment();
        var server = await testEnvironment.StartServer();

        server.ValidatingConnectionAsync += e =>
        {
            // Don't validate anything. Just set some session items.
            e.SessionItems["can_subscribe_x"] = true;
            e.SessionItems["default_payload"] = "Hello World";

            return CompletedTask.Instance;
        };

        server.InterceptingSubscriptionAsync += e =>
        {
            if (e.TopicFilter.Topic == "x")
            {
                if (e.SessionItems["can_subscribe_x"] as bool? == false)
                {
                    e.Response.ReasonCode = MqttSubscribeReasonCode.ImplementationSpecificError;
                }
            }

            return CompletedTask.Instance;
        };

        server.InterceptingPublishAsync += e =>
        {
            e.ApplicationMessage.PayloadSegment = new ArraySegment<byte>(Encoding.UTF8.GetBytes(e.SessionItems["default_payload"] as string ?? string.Empty));
            return CompletedTask.Instance;
        };

        string receivedPayload = null;

        var client = await testEnvironment.ConnectClient();
        client.ApplicationMessageReceivedAsync += e =>
        {
            receivedPayload = e.ApplicationMessage.ConvertPayloadToString();
            return CompletedTask.Instance;
        };

        var subscribeResult = await client.SubscribeAsync("x");

        Assert.AreEqual(MqttClientSubscribeResultCode.GrantedQoS0, subscribeResult.Items.First().ResultCode);

        var client2 = await testEnvironment.ConnectClient();
        await client2.PublishStringAsync("x");

        await Task.Delay(1000);

        Assert.AreEqual("Hello World", receivedPayload);
    }

    [TestMethod]
    public async Task Use_Clean_Session()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        var client = testEnvironment.CreateClient();
        var connectResult = await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("localhost", testEnvironment.ServerPort).WithCleanSession().Build());

        // Create the session including the subscription.
        var client1 = await testEnvironment.ConnectClient(new MqttClientOptionsBuilder().WithClientId("a").WithCleanSession(false));
        await client1.SubscribeAsync("x");
        await client1.DisconnectAsync();
        await Task.Delay(500);

        Assert.IsFalse(connectResult.IsSessionPresent);
    }

    [TestMethod]
    public async Task Will_Message_Do_Not_Send_On_Takeover()
    {
        using var testEnvironment = CreateTestEnvironment();
        var receivedMessagesCount = 0;

        await testEnvironment.StartServer();

        // C1 will receive the last will!
        var c1 = await testEnvironment.ConnectClient();
        c1.ApplicationMessageReceivedAsync += _ =>
        {
            Interlocked.Increment(ref receivedMessagesCount);
            return CompletedTask.Instance;
        };

        await c1.SubscribeAsync(new MqttTopicFilterBuilder().WithTopic("#").Build());

        // C2 has the last will defined.
        var clientOptions = new MqttClientOptionsBuilder().WithWillTopic("My/last/will").WithClientId("WillOwner");

        await testEnvironment.ConnectClient(clientOptions);

        // C3 will do the connection takeover.
        await testEnvironment.ConnectClient(clientOptions);

        await Task.Delay(1000);

        Assert.AreEqual(0, receivedMessagesCount);
    }

    static async Task<IMqttClient> ConnectAndSubscribe(TestEnvironment testEnvironment, MqttClientOptionsBuilder options, Action onReceive)
    {
        try
        {
            var client = await testEnvironment.ConnectClient(options);

            client.ApplicationMessageReceivedAsync += _ =>
            {
                onReceive();
                return CompletedTask.Instance;
            };

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await client.SubscribeAsync("aaa", MqttQualityOfServiceLevel.AtMostOnce, timeout.Token);

            return client;
        }
        catch
        {
            return null;
        }
    }
}