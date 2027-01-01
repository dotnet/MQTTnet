// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Text;
using MQTTnet.Exceptions;
using MQTTnet.Formatter;
using MQTTnet.Internal;
using MQTTnet.Packets;
using MQTTnet.Protocol;
using MQTTnet.Server;
using MQTTnet.Tests.Helpers;

namespace MQTTnet.Tests.Server;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class Subscribe_Tests : BaseTestClass
{
    [TestMethod]
    [DataRow("A", "A", true)]
    [DataRow("A", "B", false)]
    [DataRow("A", "#", true)]
    [DataRow("A", "+", true)]
    [DataRow("A/B", "A/B", true)]
    [DataRow("A/B", "A/+", true)]
    [DataRow("A/B", "A/#", true)]
    [DataRow("A/B/C", "A/B/C", true)]
    [DataRow("A/B/C", "A/+/C", true)]
    [DataRow("A/B/C", "A/+/+", true)]
    [DataRow("A/B/C", "A/+/#", true)]
    [DataRow("A/B/C/D", "A/B/C/D", true)]
    [DataRow("A/B/C/D", "A/+/C/+", true)]
    [DataRow("A/B/C/D", "A/+/C/#", true)]
    [DataRow("A/B/C", "A/B/+", true)]
    [DataRow("A/B1/B2/C", "A/+/C", false)]
    [DataRow("A//C", "A/+/C", true)]
    [DataRow("/B/C", "+/B/C", true)]
    [DataRow("A/C", "A/+/C", false)]
    public async Task Subscription_Roundtrip(string topic, string filter, bool shouldWork)
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        var receiver = await testEnvironment.ConnectClient();
        await receiver.SubscribeAsync(filter);
        var receivedMessages = receiver.TrackReceivedMessages();

        var sender = await testEnvironment.ConnectClient();
        await sender.PublishStringAsync(topic, "PAYLOAD");

        await LongTestDelay();

        if (shouldWork)
        {
            Assert.AreEqual(1, receivedMessages.Count, message: "The filter should work!");
        }
        else
        {
            Assert.AreEqual(0, receivedMessages.Count, message: "The filter should not work!");
        }
    }

    [TestMethod]
    public async Task Deny_Invalid_Topic()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        server.InterceptingSubscriptionAsync += e =>
        {
            if (e.TopicFilter.Topic == "not_allowed_topic")
            {
                e.Response.ReasonCode = MqttSubscribeReasonCode.TopicFilterInvalid;
            }

            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient();

        var subscribeResult = await client.SubscribeAsync("allowed_topic");
        Assert.AreEqual(MqttClientSubscribeResultCode.GrantedQoS0, subscribeResult.Items.First().ResultCode);

        subscribeResult = await client.SubscribeAsync("not_allowed_topic");
        Assert.AreEqual(MqttClientSubscribeResultCode.TopicFilterInvalid, subscribeResult.Items.First().ResultCode);
    }

    // Issue #2062: a SUBSCRIBE whose topic filters are all rejected by the interceptor must not
    // register the session as a subscriber session.
    [TestMethod]
    public async Task Session_Not_Tracked_As_Subscriber_When_All_Subscriptions_Not_Processed()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        server.InterceptingSubscriptionAsync += e =>
        {
            e.ProcessSubscription = false;
            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient();
        await client.SubscribeAsync("A");
        await client.SubscribeAsync("B");

        Assert.AreEqual(0, GetSubscriberSessionsCount(server));
    }

    // Issue #2062: same as above, but rejected via a failure reason code instead of ProcessSubscription.
    [TestMethod]
    public async Task Session_Not_Tracked_As_Subscriber_When_All_Subscriptions_Denied()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        server.InterceptingSubscriptionAsync += e =>
        {
            e.Response.ReasonCode = MqttSubscribeReasonCode.NotAuthorized;
            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient();
        await client.SubscribeAsync("A");

        Assert.AreEqual(0, GetSubscriberSessionsCount(server));
    }

    static int GetSubscriberSessionsCount(MqttServer server)
    {
        var sessionsManager = server.GetFieldValue("_clientSessionsManager");
        return ((HashSet<MQTTnet.Server.Internal.MqttSession>)sessionsManager.GetFieldValue("_subscriberSessions")).Count;
    }

    [TestMethod]
    [DataRow(MqttProtocolVersion.V311)]
    [DataRow(MqttProtocolVersion.V500)]
    public async Task Is_Success_Only_When_All_Topic_Filters_Are_Granted(MqttProtocolVersion protocolVersion)
    {
        using var testEnvironment = CreateTestEnvironment(protocolVersion);
        var server = await testEnvironment.StartServer();

        server.InterceptingSubscriptionAsync += e =>
        {
            if (e.TopicFilter.Topic == "not_allowed_topic")
            {
                e.Response.ReasonCode = MqttSubscribeReasonCode.NotAuthorized;
            }
            else if (e.TopicFilter.Topic == "lower_qos_topic")
            {
                e.Response.ReasonCode = MqttSubscribeReasonCode.GrantedQoS0;
            }

            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient();

        var allGranted = new MqttClientSubscribeOptionsBuilder().WithTopicFilter("a")
            .WithTopicFilter("b", MqttQualityOfServiceLevel.AtLeastOnce)
            .WithTopicFilter("c", MqttQualityOfServiceLevel.ExactlyOnce)
            .WithTopicFilter("lower_qos_topic", MqttQualityOfServiceLevel.ExactlyOnce)
            .Build();

        var subscribeResult = await client.SubscribeAsync(allGranted);
        Assert.IsTrue(subscribeResult.IsSuccess);

        subscribeResult = await client.SubscribeAsync("not_allowed_topic");
        Assert.IsFalse(subscribeResult.IsSuccess);

        var partiallyGranted = new MqttClientSubscribeOptionsBuilder().WithTopicFilter("d").WithTopicFilter("not_allowed_topic").WithTopicFilter("e").Build();

        subscribeResult = await client.SubscribeAsync(partiallyGranted);
        Assert.IsFalse(subscribeResult.IsSuccess);

        // The topic filters which were not rejected are still subscribed.
        var messageHandler = testEnvironment.CreateApplicationMessageHandler(client);
        await client.PublishStringAsync("d");
        await client.PublishStringAsync("not_allowed_topic");
        await client.PublishStringAsync("e");
        await LongTestDelay();

        var expectedTopics = new[] { "d", "e" };
        CollectionAssert.AreEqual(expectedTopics, messageHandler.ReceivedEventArgs.Select(e => e.ApplicationMessage.Topic).ToList());
    }

    [TestMethod]
    public async Task Intercept_Subscribe_With_User_Properties()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        InterceptingSubscriptionEventArgs eventArgs = null;
        server.InterceptingSubscriptionAsync += e =>
        {
            eventArgs = e;
            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient();

        var subscribeOptions = testEnvironment.ClientFactory.CreateSubscribeOptionsBuilder().WithTopicFilter("X").WithUserProperty("A", Encoding.UTF8.GetBytes("1")).Build();
        await client.SubscribeAsync(subscribeOptions);

        CollectionAssert.AreEqual(subscribeOptions.UserProperties.ToList(), eventArgs.UserProperties);
    }

    [TestMethod]
    public Task Disconnect_While_Subscribing()
    {
        return Assert.ThrowsExactlyAsync<MqttClientDisconnectedException>(async () =>
        {
            using var testEnvironment = CreateTestEnvironment();
            var server = await testEnvironment.StartServer();

            // The client will be disconnected directly after subscribing!
            server.ClientSubscribedTopicAsync += ev => server.DisconnectClientAsync(ev.ClientId);

            var client = await testEnvironment.ConnectClient();
            await client.SubscribeAsync("#");
        });
    }

    [TestMethod]
    public async Task Enqueue_Message_After_Subscription()
    {
        using var testEnvironment = CreateTestEnvironment();
        var server = await testEnvironment.StartServer();

        server.ClientSubscribedTopicAsync += _ =>
        {
            server.InjectApplicationMessage(new InjectedMqttApplicationMessage(new MqttApplicationMessageBuilder().WithTopic("test_topic").Build()));
            return CompletedTask.Instance;
        };

        var client = await testEnvironment.ConnectClient();
        var receivedMessages = testEnvironment.CreateApplicationMessageHandler(client);

        await client.SubscribeAsync("test_topic");

        await LongTestDelay();

        Assert.HasCount(1, receivedMessages.ReceivedEventArgs);
    }

    [TestMethod]
    public async Task Intercept_Subscription()
    {
        using var testEnvironment = CreateTestEnvironment();
        var server = await testEnvironment.StartServer();

        server.InterceptingSubscriptionAsync += e =>
        {
            // Set the topic to "a" regards what the client wants to subscribe.
            e.TopicFilter.Topic = "a";
            return CompletedTask.Instance;
        };

        var topicAReceived = false;
        var topicBReceived = false;

        var client = await testEnvironment.ConnectClient();
        client.ApplicationMessageReceivedAsync += e =>
        {
            if (e.ApplicationMessage.Topic == "a")
            {
                topicAReceived = true;
            }
            else if (e.ApplicationMessage.Topic == "b")
            {
                topicBReceived = true;
            }

            return CompletedTask.Instance;
        };

        await client.SubscribeAsync("b");

        await client.PublishStringAsync("a");

        await Task.Delay(500);

        Assert.IsTrue(topicAReceived);
        Assert.IsFalse(topicBReceived);
    }

    [TestMethod]
    public async Task Response_Contains_Equal_Reason_Codes()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();
        var client = await testEnvironment.ConnectClient();

        var subscribeOptions = new MqttClientSubscribeOptionsBuilder().WithTopicFilter("a")
            .WithTopicFilter("b", MqttQualityOfServiceLevel.AtLeastOnce)
            .WithTopicFilter("c", MqttQualityOfServiceLevel.ExactlyOnce)
            .WithTopicFilter("d")
            .Build();

        var response = await client.SubscribeAsync(subscribeOptions);

        Assert.HasCount(subscribeOptions.TopicFilters.Count, response.Items);
    }

    [TestMethod]
    [DataRow(MqttProtocolVersion.V311)]
    [DataRow(MqttProtocolVersion.V500)]
    public async Task Response_Contains_Reason_Codes_In_Order_Of_Topic_Filters(MqttProtocolVersion protocolVersion)
    {
        using var testEnvironment = CreateTestEnvironment(protocolVersion);
        await testEnvironment.StartServer();
        var client = await testEnvironment.ConnectClient();

        // The QoS levels are intentionally not in descending order.
        var subscribeOptions = new MqttClientSubscribeOptionsBuilder().WithTopicFilter("a")
            .WithTopicFilter("b", MqttQualityOfServiceLevel.AtLeastOnce)
            .WithTopicFilter("c", MqttQualityOfServiceLevel.ExactlyOnce)
            .WithTopicFilter("d")
            .WithTopicFilter("e", MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();

        var response = await client.SubscribeAsync(subscribeOptions);

        // The SUBACK must contain the reason codes in the same order as the topic filters
        // of the SUBSCRIBE packet [MQTT-3.9.3-1].
        var expectedResultCodes = new[]
        {
            MqttClientSubscribeResultCode.GrantedQoS0,
            MqttClientSubscribeResultCode.GrantedQoS1,
            MqttClientSubscribeResultCode.GrantedQoS2,
            MqttClientSubscribeResultCode.GrantedQoS0,
            MqttClientSubscribeResultCode.GrantedQoS1
        };

        CollectionAssert.AreEqual(expectedResultCodes, response.Items.Select(i => i.ResultCode).ToList());
    }

    [TestMethod]
    public async Task Subscribe_Lots_In_Multiple_Requests()
    {
        using var testEnvironment = CreateTestEnvironment();
        var receivedMessagesCount = 0;

        await testEnvironment.StartServer();

        var c1 = await testEnvironment.ConnectClient();
        c1.ApplicationMessageReceivedAsync += _ =>
        {
            Interlocked.Increment(ref receivedMessagesCount);
            return CompletedTask.Instance;
        };

        for (var i = 0; i < 500; i++)
        {
            var so = new MqttClientSubscribeOptionsBuilder().WithTopicFilter(i.ToString(CultureInfo.InvariantCulture)).Build();

            await c1.SubscribeAsync(so);

            await Task.Delay(10);
        }

        var c2 = await testEnvironment.ConnectClient();

        var messageBuilder = new MqttApplicationMessageBuilder();
        for (var i = 0; i < 500; i++)
        {
            messageBuilder.WithTopic(i.ToString(CultureInfo.InvariantCulture));

            await c2.PublishAsync(messageBuilder.Build());

            await Task.Delay(10);
        }

        SpinWait.SpinUntil(() => receivedMessagesCount == 500, 5000);

        Assert.AreEqual(500, receivedMessagesCount);
    }

    [TestMethod]
    public async Task Subscribe_Lots_In_Single_Request()
    {
        using var testEnvironment = CreateTestEnvironment();
        var receivedMessagesCount = 0;

        await testEnvironment.StartServer();

        var c1 = await testEnvironment.ConnectClient();
        c1.ApplicationMessageReceivedAsync += _ =>
        {
            Interlocked.Increment(ref receivedMessagesCount);
            return CompletedTask.Instance;
        };

        var optionsBuilder = new MqttClientSubscribeOptionsBuilder();
        for (var i = 0; i < 500; i++)
        {
            optionsBuilder.WithTopicFilter(i.ToString(CultureInfo.InvariantCulture));
        }

        await c1.SubscribeAsync(optionsBuilder.Build());

        var c2 = await testEnvironment.ConnectClient();

        var messageBuilder = new MqttApplicationMessageBuilder();
        for (var i = 0; i < 500; i++)
        {
            messageBuilder.WithTopic(i.ToString(CultureInfo.InvariantCulture));

            await c2.PublishAsync(messageBuilder.Build());
        }

        SpinWait.SpinUntil(() => receivedMessagesCount == 500, TimeSpan.FromSeconds(20));

        Assert.AreEqual(500, receivedMessagesCount);
    }

    [TestMethod]
    public async Task Subscribe_Multiple_In_Multiple_Request()
    {
        using var testEnvironment = CreateTestEnvironment();
        var receivedMessagesCount = 0;

        await testEnvironment.StartServer();

        var c1 = await testEnvironment.ConnectClient();
        c1.ApplicationMessageReceivedAsync += _ =>
        {
            Interlocked.Increment(ref receivedMessagesCount);
            return CompletedTask.Instance;
        };

        await c1.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter("a").Build());

        await c1.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter("b").Build());

        await c1.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter("c").Build());

        var c2 = await testEnvironment.ConnectClient();

        await c2.PublishStringAsync("a");
        await Task.Delay(100);
        Assert.AreEqual(1, receivedMessagesCount);

        await c2.PublishStringAsync("b");
        await Task.Delay(100);
        Assert.AreEqual(2, receivedMessagesCount);

        await c2.PublishStringAsync("c");
        await Task.Delay(100);
        Assert.AreEqual(3, receivedMessagesCount);
    }

    [TestMethod]
    public async Task Subscribe_Multiple_In_Single_Request()
    {
        using var testEnvironment = CreateTestEnvironment();
        var receivedMessagesCount = 0;

        await testEnvironment.StartServer();

        var c1 = await testEnvironment.ConnectClient();
        c1.ApplicationMessageReceivedAsync += _ =>
        {
            Interlocked.Increment(ref receivedMessagesCount);
            return CompletedTask.Instance;
        };

        await c1.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter("a").WithTopicFilter("b").WithTopicFilter("c").Build());

        var c2 = await testEnvironment.ConnectClient();

        await c2.PublishStringAsync("a");
        await Task.Delay(100);
        Assert.AreEqual(1, receivedMessagesCount);

        await c2.PublishStringAsync("b");
        await Task.Delay(100);
        Assert.AreEqual(2, receivedMessagesCount);

        await c2.PublishStringAsync("c");
        await Task.Delay(100);
        Assert.AreEqual(3, receivedMessagesCount);
    }

    [TestMethod]
    public async Task Subscribe_Unsubscribe()
    {
        using var testEnvironment = CreateTestEnvironment();
        var receivedMessagesCount = 0;

        var server = await testEnvironment.StartServer();

        var c1 = await testEnvironment.ConnectClient(new MqttClientOptionsBuilder().WithClientId("c1"));
        c1.ApplicationMessageReceivedAsync += _ =>
        {
            Interlocked.Increment(ref receivedMessagesCount);
            return CompletedTask.Instance;
        };

        var c2 = await testEnvironment.ConnectClient(new MqttClientOptionsBuilder().WithClientId("c2"));

        var message = new MqttApplicationMessageBuilder().WithTopic("a").WithQualityOfServiceLevel(MqttQualityOfServiceLevel.ExactlyOnce).Build();
        await c2.PublishAsync(message);

        await Task.Delay(500);
        Assert.AreEqual(0, receivedMessagesCount);

        var subscribeEventCalled = false;
        server.ClientSubscribedTopicAsync += e =>
        {
            subscribeEventCalled = e.TopicFilter.Topic == "a" && e.ClientId == c1.Options.ClientId;
            return CompletedTask.Instance;
        };

        await c1.SubscribeAsync(new MqttTopicFilter { Topic = "a", QualityOfServiceLevel = MqttQualityOfServiceLevel.AtLeastOnce });
        await Task.Delay(250);
        Assert.IsTrue(subscribeEventCalled, "Subscribe event not called.");

        await c2.PublishAsync(message);
        await Task.Delay(250);
        Assert.AreEqual(1, receivedMessagesCount);

        var unsubscribeEventCalled = false;
        server.ClientUnsubscribedTopicAsync += e =>
        {
            unsubscribeEventCalled = e.TopicFilter == "a" && e.ClientId == c1.Options.ClientId;
            return CompletedTask.Instance;
        };

        await c1.UnsubscribeAsync("a");
        await Task.Delay(250);
        Assert.IsTrue(unsubscribeEventCalled, "Unsubscribe event not called.");

        await c2.PublishAsync(message);
        await Task.Delay(500);
        Assert.AreEqual(1, receivedMessagesCount);

        await Task.Delay(500);

        Assert.AreEqual(1, receivedMessagesCount);
    }
}