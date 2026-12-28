// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using MQTTnet.Formatter;
using MQTTnet.Internal;
using MQTTnet.LowLevelClient;
using MQTTnet.Packets;
using MQTTnet.Protocol;
using MQTTnet.Server;
using MQTTnet.Tests.Mockups;

namespace MQTTnet.Tests.Server;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class Shared_Subscriptions_Tests : BaseTestClass
{
    [TestMethod]
    public async Task Server_Reports_Shared_Subscriptions_Supported()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var client = testEnvironment.CreateClient();
        var connectResult = await client.ConnectAsync(testEnvironment.CreateDefaultClientOptions());

        Assert.IsTrue(connectResult.SharedSubscriptionAvailable);
    }

    [TestMethod]
    [DataRow("$share/A")]
    [DataRow("$share//A")]
    [DataRow("$share/G/")]
    [DataRow("$share/+/A")]
    public async Task Invalid_Shared_Subscription_Is_Denied(string topic)
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        var interceptorCalled = false;
        server.InterceptingSubscriptionAsync += _ =>
        {
            interceptorCalled = true;
            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient();
        var subscribeResult = await client.SubscribeAsync(topic);

        Assert.AreEqual(MqttClientSubscribeResultCode.TopicFilterInvalid, subscribeResult.Items.First().ResultCode);
        Assert.IsFalse(interceptorCalled);
    }

    [TestMethod]
    [DataRow("$share/A", false)]
    [DataRow("$share/G/A", true)]
    public async Task Invalid_Shared_Subscription_From_Interceptor_Is_Denied(string topic, bool noLocal)
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        server.InterceptingSubscriptionAsync += e =>
        {
            e.TopicFilter.Topic = topic;
            e.TopicFilter.NoLocal = noLocal;
            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient();
        var subscribeResult = await client.SubscribeAsync("A");

        Assert.AreEqual(MqttClientSubscribeResultCode.TopicFilterInvalid, subscribeResult.Items.First().ResultCode);
    }

    [TestMethod]
    public async Task Interceptor_Can_Deny_Shared_Subscription()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        string interceptedTopic = null;
        server.InterceptingSubscriptionAsync += e =>
        {
            interceptedTopic = e.TopicFilter.Topic;
            e.Response.ReasonCode = MqttSubscribeReasonCode.NotAuthorized;
            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient();
        var handler = testEnvironment.CreateApplicationMessageHandler(client);
        var subscribeResult = await client.SubscribeAsync("$share/G/A");
        await client.PublishStringAsync("A");
        await MediumTestDelay();

        Assert.AreEqual("$share/G/A", interceptedTopic);
        Assert.AreEqual(MqttClientSubscribeResultCode.NotAuthorized, subscribeResult.Items.First().ResultCode);
        handler.AssertReceivedCountEquals(0);
    }

    [TestMethod]
    public async Task No_Local_Closes_Connection()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        // Use the low level client to make sure that the packet is not rejected by the client.
        var client = await ConnectLowLevelClient(testEnvironment, "client", true);
        await client.SendAsync(
            new MqttSubscribePacket
            {
                PacketIdentifier = 1,
                TopicFilters = [new MqttTopicFilter { Topic = "$share/G/A", NoLocal = true }]
            });

        var disconnectPacket = await Receive<MqttDisconnectPacket>(client);

        Assert.AreEqual(MqttDisconnectReasonCode.ProtocolError, disconnectPacket.ReasonCode);
    }

    [TestMethod]
    [DataRow(MqttProtocolVersion.V311)]
    [DataRow(MqttProtocolVersion.V500)]
    public async Task Messages_Are_Distributed_To_All_Clients_Of_Group(MqttProtocolVersion protocolVersion)
    {
        using var testEnvironment = CreateTestEnvironment(protocolVersion);
        await testEnvironment.StartServer();

        var handlers = new List<TestApplicationMessageReceivedHandler>();
        for (var i = 0; i < 3; i++)
        {
            handlers.Add(await Subscribe(testEnvironment, "$share/G/A"));
        }

        await Publish(testEnvironment, "A", 9);

        foreach (var handler in handlers)
        {
            handler.AssertReceivedCountEquals(3);
        }

        // Every message must be received only once.
        Assert.AreEqual(9, handlers.SelectMany(h => h.ReceivedEventArgs).Select(e => e.ApplicationMessage.ConvertPayloadToString()).Distinct().Count());
    }

    [TestMethod]
    public async Task Normal_Subscription_Receives_All_Messages()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var shared1 = await Subscribe(testEnvironment, "$share/G/A");
        var shared2 = await Subscribe(testEnvironment, "$share/G/A");
        var normal = await Subscribe(testEnvironment, "A");

        await Publish(testEnvironment, "A", 4);

        shared1.AssertReceivedCountEquals(2);
        shared2.AssertReceivedCountEquals(2);
        normal.AssertReceivedCountEquals(4);
    }

    [TestMethod]
    public async Task Client_With_Normal_And_Shared_Subscription_Receives_Both()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var handler = await Subscribe(testEnvironment, "$share/G/A", "A");

        await Publish(testEnvironment, "A", 1);

        handler.AssertReceivedCountEquals(2);
    }

    [TestMethod]
    public async Task Client_With_Two_Matching_Shared_Subscriptions_Receives_Both()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var handler = await Subscribe(testEnvironment, "$share/G/A", "$share/G/+");

        await Publish(testEnvironment, "A", 1);

        handler.AssertReceivedCountEquals(2);
    }

    [TestMethod]
    public async Task Every_Group_Receives_Message()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var group1Client1 = await Subscribe(testEnvironment, "$share/G1/A");
        var group1Client2 = await Subscribe(testEnvironment, "$share/G1/A");
        var group2Client1 = await Subscribe(testEnvironment, "$share/G2/A");
        var group2Client2 = await Subscribe(testEnvironment, "$share/G2/A");

        await Publish(testEnvironment, "A", 4);

        group1Client1.AssertReceivedCountEquals(2);
        group1Client2.AssertReceivedCountEquals(2);
        group2Client1.AssertReceivedCountEquals(2);
        group2Client2.AssertReceivedCountEquals(2);
    }

    [TestMethod]
    public async Task Same_Group_Name_With_Different_Filters_Is_Not_Shared()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        // A shared subscription is identified by the group name AND the topic filter.
        var client1 = await Subscribe(testEnvironment, "$share/G/A/B");
        var client2 = await Subscribe(testEnvironment, "$share/G/A/+");
        var client3 = await Subscribe(testEnvironment, "$share/G/#");
        var client4 = await Subscribe(testEnvironment, "$share/G/X/+");

        await Publish(testEnvironment, "A/B", 2);

        client1.AssertReceivedCountEquals(2);
        client2.AssertReceivedCountEquals(2);
        client3.AssertReceivedCountEquals(2);
        client4.AssertReceivedCountEquals(0);
    }

    [TestMethod]
    [DataRow("$share/G/A")]
    [DataRow("$share/G/+")]
    public async Task Unsubscribe(string topic)
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var client = await testEnvironment.ConnectClient();
        var handler1 = testEnvironment.CreateApplicationMessageHandler(client);
        await client.SubscribeAsync(topic);
        var handler2 = await Subscribe(testEnvironment, topic);

        await Publish(testEnvironment, "A", 2);

        handler1.AssertReceivedCountEquals(1);
        handler2.AssertReceivedCountEquals(1);

        var unsubscribeResult = await client.UnsubscribeAsync(topic);
        Assert.AreEqual(MqttClientUnsubscribeResultCode.Success, unsubscribeResult.Items.First().ResultCode);

        await Publish(testEnvironment, "A", 2);

        handler1.AssertReceivedCountEquals(1);
        handler2.AssertReceivedCountEquals(3);
    }

    [TestMethod]
    public async Task Remaining_Client_Receives_All_Messages_After_Disconnect()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var client = await testEnvironment.ConnectClient();
        await client.SubscribeAsync("$share/G/A");
        var handler = await Subscribe(testEnvironment, "$share/G/A");

        await client.DisconnectAsync();
        await MediumTestDelay();

        await Publish(testEnvironment, "A", 4);

        handler.AssertReceivedCountEquals(4);
    }

    [TestMethod]
    public async Task Server_Can_Subscribe_And_Unsubscribe_Client()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        var client = await testEnvironment.ConnectClient();
        var handler1 = testEnvironment.CreateApplicationMessageHandler(client);
        var handler2 = await Subscribe(testEnvironment, "$share/G/A");

        await server.SubscribeAsync(client.Options.ClientId, "$share/G/A");
        await Publish(testEnvironment, "A", 2);

        handler1.AssertReceivedCountEquals(1);
        handler2.AssertReceivedCountEquals(1);

        await server.UnsubscribeAsync(client.Options.ClientId, ["$share/G/A"]);
        await Publish(testEnvironment, "A", 2);

        handler1.AssertReceivedCountEquals(1);
        handler2.AssertReceivedCountEquals(3);
    }

    [TestMethod]
    public async Task Retained_Messages_Are_Not_Sent_On_Subscribe()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var publisher = await testEnvironment.ConnectClient();
        await publisher.PublishStringAsync("A", "Retained", MqttQualityOfServiceLevel.AtLeastOnce, true);

        var shared = await Subscribe(testEnvironment, "$share/G/A");
        var normal = await Subscribe(testEnvironment, "A");
        await MediumTestDelay();

        shared.AssertReceivedCountEquals(0);
        normal.AssertReceivedCountEquals(1);
    }

    [TestMethod]
    public async Task Subscription_Options_Are_Used()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var client = await testEnvironment.ConnectClient();
        var handler = testEnvironment.CreateApplicationMessageHandler(client);

        await client.SubscribeAsync(
            testEnvironment.ClientFactory.CreateSubscribeOptionsBuilder()
                .WithSubscriptionIdentifier(5)
                .WithTopicFilter("$share/G/A", MqttQualityOfServiceLevel.AtLeastOnce, retainAsPublished: true)
                .Build());

        await client.PublishStringAsync("A", "1", MqttQualityOfServiceLevel.ExactlyOnce, true);
        await client.PublishStringAsync("A", "2");
        await MediumTestDelay();

        handler.AssertReceivedCountEquals(2);

        var message1 = handler.ReceivedEventArgs.Single(e => e.ApplicationMessage.ConvertPayloadToString() == "1").ApplicationMessage;
        Assert.AreEqual(MqttQualityOfServiceLevel.AtLeastOnce, message1.QualityOfServiceLevel);
        Assert.IsTrue(message1.Retain);
        CollectionAssert.AreEqual(new List<uint> { 5 }, message1.SubscriptionIdentifiers);

        var message2 = handler.ReceivedEventArgs.Single(e => e.ApplicationMessage.ConvertPayloadToString() == "2").ApplicationMessage;
        Assert.AreEqual(MqttQualityOfServiceLevel.AtMostOnce, message2.QualityOfServiceLevel);
        Assert.IsFalse(message2.Retain);
    }

    [TestMethod]
    public async Task Message_Is_Consumed_By_Shared_Subscription()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        var notConsumedTopics = new List<string>();
        server.ApplicationMessageNotConsumedAsync += e =>
        {
            lock (notConsumedTopics)
            {
                notConsumedTopics.Add(e.ApplicationMessage.Topic);
            }

            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient();
        await client.SubscribeAsync("$share/G/A");

        var result1 = await client.PublishStringAsync("A", qualityOfServiceLevel: MqttQualityOfServiceLevel.AtLeastOnce);
        var result2 = await client.PublishStringAsync("B", qualityOfServiceLevel: MqttQualityOfServiceLevel.AtLeastOnce);

        Assert.AreEqual(MqttClientPublishReasonCode.Success, result1.ReasonCode);
        Assert.AreEqual(MqttClientPublishReasonCode.NoMatchingSubscribers, result2.ReasonCode);
        CollectionAssert.AreEqual(new List<string> { "B" }, notConsumedTopics);
    }

    [TestMethod]
    public async Task Next_Client_Is_Used_If_Enqueue_Is_Not_Accepted()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        var client = await testEnvironment.ConnectClient();
        var handler1 = testEnvironment.CreateApplicationMessageHandler(client);
        await client.SubscribeAsync("$share/G/A");
        var handler2 = await Subscribe(testEnvironment, "$share/G/A");

        server.InterceptingClientEnqueueAsync += e =>
        {
            e.AcceptEnqueue = e.ReceiverClientId != client.Options.ClientId;
            return CompletedTask.Instance;
        };

        await Publish(testEnvironment, "A", 4);

        handler1.AssertReceivedCountEquals(0);
        handler2.AssertReceivedCountEquals(4);
    }

    [TestMethod]
    public async Task Message_Is_Not_Consumed_If_No_Client_Accepts_It()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        var notConsumedCount = 0;
        server.ApplicationMessageNotConsumedAsync += _ =>
        {
            Interlocked.Increment(ref notConsumedCount);
            return CompletedTask.Instance;
        };

        server.InterceptingClientEnqueueAsync += e =>
        {
            e.AcceptEnqueue = false;
            return CompletedTask.Instance;
        };

        var handler1 = await Subscribe(testEnvironment, "$share/G/A");
        var handler2 = await Subscribe(testEnvironment, "$share/G/A");

        var publisher = await testEnvironment.ConnectClient();
        var result = await publisher.PublishStringAsync("A", qualityOfServiceLevel: MqttQualityOfServiceLevel.AtLeastOnce);
        await MediumTestDelay();

        Assert.AreEqual(MqttClientPublishReasonCode.NoMatchingSubscribers, result.ReasonCode);
        Assert.AreEqual(1, notConsumedCount);
        handler1.AssertReceivedCountEquals(0);
        handler2.AssertReceivedCountEquals(0);
    }

    [TestMethod]
    public async Task Message_Is_Dropped_If_All_Queues_Are_Full()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer(
            o => o.WithPersistentSessions().WithMaxPendingMessagesPerClient(1).WithPendingMessagesOverflowStrategy(MqttPendingMessagesOverflowStrategy.DropNewMessage));

        var droppedCount = 0;
        server.ApplicationMessageEnqueuedOrDroppedAsync += e =>
        {
            if (e.IsDropped)
            {
                Interlocked.Increment(ref droppedCount);
            }

            return CompletedTask.Instance;
        };

        await SubscribeAndDisconnect(testEnvironment, "client1", 60, "$share/G/A");
        await SubscribeAndDisconnect(testEnvironment, "client2", 60, "$share/G/A");
        await Publish(testEnvironment, "A", 2);

        Assert.AreEqual(0, droppedCount);

        var publisher = await testEnvironment.ConnectClient();
        var result = await publisher.PublishStringAsync("A", qualityOfServiceLevel: MqttQualityOfServiceLevel.AtLeastOnce);

        // The same as for normal subscriptions: There are matching subscribers even if the message is dropped.
        Assert.AreEqual(MqttClientPublishReasonCode.Success, result.ReasonCode);
        Assert.AreEqual(2, droppedCount);
    }

    [TestMethod]
    public async Task Expired_Session_Is_Not_Used()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer(o => o.WithPersistentSessions());

        await SubscribeAndDisconnect(testEnvironment, "expired", 1, "$share/G/A");
        await SubscribeAndDisconnect(testEnvironment, "offline", 60, "$share/G/A");
        await Task.Delay(TimeSpan.FromSeconds(2));

        await Publish(testEnvironment, "A", 4);

        var handler = await Reconnect(testEnvironment, "offline");
        await MediumTestDelay();

        handler.AssertReceivedCountEquals(4);
    }

    [TestMethod]
    public async Task Concurrent_Messages_Are_Distributed_Evenly()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var handler1 = await Subscribe(testEnvironment, "$share/G/A");
        var handler2 = await Subscribe(testEnvironment, "$share/G/A");

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Publish(testEnvironment, "A", 50)));
        await MediumTestDelay();

        handler1.AssertReceivedCountEquals(100);
        handler2.AssertReceivedCountEquals(100);
    }

    [TestMethod]
    [DataRow(MqttPendingMessagesOverflowStrategy.DropNewMessage)]
    [DataRow(MqttPendingMessagesOverflowStrategy.DropOldestQueuedMessage)]
    public async Task Next_Client_Is_Used_If_Queue_Is_Full(MqttPendingMessagesOverflowStrategy overflowStrategy)
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer(
            o => o.WithPersistentSessions().WithMaxPendingMessagesPerClient(2).WithPendingMessagesOverflowStrategy(overflowStrategy));

        await SubscribeAndDisconnect(testEnvironment, "client1", 60, "$share/G/A", "B");
        await SubscribeAndDisconnect(testEnvironment, "client2", 60, "$share/G/A");

        // Fill the queue of the first client.
        await Publish(testEnvironment, "B", 2);
        await Publish(testEnvironment, "A", 2);

        var handler1 = await Reconnect(testEnvironment, "client1");
        var handler2 = await Reconnect(testEnvironment, "client2");
        await MediumTestDelay();

        Assert.AreEqual(2, handler1.ReceivedEventArgs.Count(e => e.ApplicationMessage.Topic == "B"));
        Assert.AreEqual(2, handler2.ReceivedEventArgs.Count(e => e.ApplicationMessage.Topic == "A"));
        handler1.AssertReceivedCountEquals(2);
        handler2.AssertReceivedCountEquals(2);
    }

    [TestMethod]
    public async Task Disconnected_Client_Is_Only_Used_If_No_Other_Client_Is_Available()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer(o => o.WithPersistentSessions());

        await SubscribeAndDisconnect(testEnvironment, "offline", 60, "$share/G/A");

        var onlineClient = await testEnvironment.ConnectClient();
        var onlineHandler = testEnvironment.CreateApplicationMessageHandler(onlineClient);
        await onlineClient.SubscribeAsync("$share/G/A");

        await Publish(testEnvironment, "A", 4);

        onlineHandler.AssertReceivedCountEquals(4);

        // Now only the disconnected client is left.
        await onlineClient.DisconnectAsync();
        await MediumTestDelay();
        await Publish(testEnvironment, "A", 3);

        var offlineHandler = await Reconnect(testEnvironment, "offline");
        await MediumTestDelay();

        offlineHandler.AssertReceivedCountEquals(3);

        // The client is connected again and must be used.
        await Publish(testEnvironment, "A", 2);
        offlineHandler.AssertReceivedCountEquals(5);
        onlineHandler.AssertReceivedCountEquals(4);
    }

    [TestMethod]
    public async Task Incomplete_QoS_2_Message_Is_Finished_With_Same_Client()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer(o => o.WithPersistentSessions());

        var client = await ConnectLowLevelClient(testEnvironment, "client", true);
        await client.SendAsync(
            new MqttSubscribePacket
            {
                PacketIdentifier = 1,
                TopicFilters = [new MqttTopicFilter { Topic = "$share/G/A", QualityOfServiceLevel = MqttQualityOfServiceLevel.ExactlyOnce }]
            });
        await Receive<MqttSubAckPacket>(client);

        var publisher = await testEnvironment.ConnectClient();
        await publisher.PublishStringAsync("A", "Payload", MqttQualityOfServiceLevel.ExactlyOnce);

        // Drop the connection without sending the PUBREC packet.
        var publishPacket = await Receive<MqttPublishPacket>(client);
        Assert.AreEqual(MqttQualityOfServiceLevel.ExactlyOnce, publishPacket.QualityOfServiceLevel);
        var otherHandler = await Subscribe(testEnvironment, "$share/G/A");
        client.Dispose();

        await LongTestDelay();
        otherHandler.AssertReceivedCountEquals(0);

        client = await ConnectLowLevelClient(testEnvironment, "client", false);
        publishPacket = await Receive<MqttPublishPacket>(client);
        Assert.AreEqual("A", publishPacket.Topic);

        await client.SendAsync(new MqttPubRecPacket { PacketIdentifier = publishPacket.PacketIdentifier });
        var pubRelPacket = await Receive<MqttPubRelPacket>(client);
        Assert.AreEqual(publishPacket.PacketIdentifier, pubRelPacket.PacketIdentifier);
        await client.SendAsync(new MqttPubCompPacket { PacketIdentifier = publishPacket.PacketIdentifier });

        await MediumTestDelay();
        otherHandler.AssertReceivedCountEquals(0);
    }

    async Task<ILowLevelMqttClient> ConnectLowLevelClient(TestEnvironment testEnvironment, string clientId, bool cleanStart)
    {
        var client = await testEnvironment.ConnectLowLevelClient(o => o.WithProtocolVersion(MqttProtocolVersion.V500));
        await client.SendAsync(new MqttConnectPacket { ClientId = TestContext.TestName + "_" + clientId, CleanSession = cleanStart, SessionExpiryInterval = 60 });

        var connAckPacket = await Receive<MqttConnAckPacket>(client);
        Assert.AreEqual(MqttConnectReasonCode.Success, connAckPacket.ReasonCode);

        return client;
    }

    static async Task Publish(TestEnvironment testEnvironment, string topic, int count)
    {
        var publisher = await testEnvironment.ConnectClient();
        for (var i = 0; i < count; i++)
        {
            await publisher.PublishStringAsync(topic, i.ToString(CultureInfo.InvariantCulture), MqttQualityOfServiceLevel.AtLeastOnce);
        }

        await MediumTestDelay();
    }

    static async Task<TPacket> Receive<TPacket>(ILowLevelMqttClient client) where TPacket : MqttPacket
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var packet = await client.ReceiveAsync(timeout.Token);

        Assert.IsInstanceOfType<TPacket>(packet);
        return (TPacket)packet;
    }

    static async Task<TestApplicationMessageReceivedHandler> Reconnect(TestEnvironment testEnvironment, string clientId)
    {
        // Attach the handler before connecting because the queued messages are sent immediately.
        var client = testEnvironment.CreateClient();
        var handler = testEnvironment.CreateApplicationMessageHandler(client);

        await client.ConnectAsync(testEnvironment.CreateDefaultClientOptionsBuilder().WithClientId(clientId).WithCleanStart(false).WithSessionExpiryInterval(60).Build());

        return handler;
    }

    static async Task<TestApplicationMessageReceivedHandler> Subscribe(TestEnvironment testEnvironment, params string[] topics)
    {
        var client = await testEnvironment.ConnectClient();
        var handler = testEnvironment.CreateApplicationMessageHandler(client);

        foreach (var topic in topics)
        {
            await client.SubscribeAsync(topic, MqttQualityOfServiceLevel.AtLeastOnce);
        }

        return handler;
    }

    static async Task SubscribeAndDisconnect(TestEnvironment testEnvironment, string clientId, uint sessionExpiryInterval, params string[] topics)
    {
        var client = await testEnvironment.ConnectClient(o => o.WithClientId(clientId).WithSessionExpiryInterval(sessionExpiryInterval));

        foreach (var topic in topics)
        {
            await client.SubscribeAsync(topic, MqttQualityOfServiceLevel.AtLeastOnce);
        }

        await client.DisconnectAsync();
        await MediumTestDelay();
    }
}
