// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text;
using MQTTnet.Formatter;
using MQTTnet.Packets;
using MQTTnet.Protocol;

namespace MQTTnet.Tests.Server;

// ReSharper disable InconsistentNaming
[TestClass]
public class Retained_Messages_Tests : BaseTestClass
{
    [TestMethod]
    public async Task Clear_Retained_Message_With_Empty_Payload()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        var c1 = await testEnvironment.ConnectClient();

        await c1.PublishAsync(new MqttApplicationMessageBuilder().WithTopic("retained").WithPayload(new byte[3]).WithRetainFlag().Build());
        await c1.PublishAsync(new MqttApplicationMessageBuilder().WithTopic("retained").WithPayload([]).WithRetainFlag().Build());

        await c1.DisconnectAsync();

        var c2 = await testEnvironment.ConnectClient();
        var messageHandler = testEnvironment.CreateApplicationMessageHandler(c2);

        await c2.SubscribeAsync(new MqttTopicFilter { Topic = "retained", QualityOfServiceLevel = MqttQualityOfServiceLevel.AtMostOnce });

        await MediumTestDelay();

        messageHandler.AssertReceivedCountEquals(0);
    }

    [TestMethod]
    public async Task Clear_Retained_Message_With_Null_Payload()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        var c1 = await testEnvironment.ConnectClient();

        await c1.PublishAsync(new MqttApplicationMessageBuilder().WithTopic("retained").WithPayload(new byte[3]).WithRetainFlag().Build());
        await c1.PublishAsync(new MqttApplicationMessageBuilder().WithTopic("retained").WithPayload((byte[])null).WithRetainFlag().Build());

        await c1.DisconnectAsync();

        var c2 = await testEnvironment.ConnectClient();
        var messageHandler = testEnvironment.CreateApplicationMessageHandler(c2);

        await c2.SubscribeAsync(new MqttTopicFilter { Topic = "retained", QualityOfServiceLevel = MqttQualityOfServiceLevel.AtMostOnce });

        await MediumTestDelay();

        messageHandler.AssertReceivedCountEquals(0);
    }

    [TestMethod]
    public async Task Downgrade_QoS_Level()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        var c1 = await testEnvironment.ConnectClient();

        // Add the retained message with QoS 2!
        await c1.PublishAsync(
            new MqttApplicationMessageBuilder().WithTopic("retained")
                .WithPayload(new byte[3])
                .WithRetainFlag()
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.ExactlyOnce)
                .Build());

        // The second client uses QoS 1 so a downgrade is required.
        var c2 = await testEnvironment.ConnectClient();
        var messageHandler = testEnvironment.CreateApplicationMessageHandler(c2);
        await c2.SubscribeAsync(new MqttTopicFilter { Topic = "retained", QualityOfServiceLevel = MqttQualityOfServiceLevel.AtLeastOnce });

        await MediumTestDelay();

        messageHandler.AssertReceivedCountEquals(1);

        Assert.AreEqual(MqttQualityOfServiceLevel.AtLeastOnce, messageHandler.ReceivedEventArgs.First().ApplicationMessage.QualityOfServiceLevel);
    }

    [TestMethod]
    public async Task No_Upgrade_QoS_Level()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        var c1 = await testEnvironment.ConnectClient();

        // Add the retained message with QoS 1!
        await c1.PublishAsync(
            new MqttApplicationMessageBuilder().WithTopic("retained")
                .WithPayload(new byte[3])
                .WithRetainFlag()
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .Build());

        // The second client uses QoS 2 so an upgrade is expected but according to the MQTT spec this is not supported!
        var c2 = await testEnvironment.ConnectClient();
        var messageHandler = testEnvironment.CreateApplicationMessageHandler(c2);
        await c2.SubscribeAsync(new MqttTopicFilter { Topic = "retained", QualityOfServiceLevel = MqttQualityOfServiceLevel.ExactlyOnce });

        await MediumTestDelay();

        messageHandler.AssertReceivedCountEquals(1);

        Assert.AreEqual(MqttQualityOfServiceLevel.AtLeastOnce, messageHandler.ReceivedEventArgs.First().ApplicationMessage.QualityOfServiceLevel);
    }

    [TestMethod]
    public async Task Receive_No_Retained_Message_After_Subscribe()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        var c1 = await testEnvironment.ConnectClient();
        await c1.PublishAsync(new MqttApplicationMessageBuilder().WithTopic("retained").WithPayload(new byte[3]).WithRetainFlag().Build());
        await c1.DisconnectAsync();

        var c2 = await testEnvironment.ConnectClient();
        var messageHandler = testEnvironment.CreateApplicationMessageHandler(c2);
        await c2.SubscribeAsync(new MqttTopicFilterBuilder().WithTopic("retained_other").Build());

        await MediumTestDelay();

        messageHandler.AssertReceivedCountEquals(0);
    }

    [TestMethod]
    public async Task Receive_Retained_Message_After_Subscribe()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        var c1 = await testEnvironment.ConnectClient();
        await c1.PublishAsync(new MqttApplicationMessageBuilder().WithTopic("retained").WithPayload(new byte[3]).WithRetainFlag().Build());
        await c1.DisconnectAsync();

        var c2 = await testEnvironment.ConnectClient();
        var messageHandler = testEnvironment.CreateApplicationMessageHandler(c2);

        await c2.SubscribeAsync(new MqttTopicFilterBuilder().WithTopic("retained").Build());

        await Task.Delay(500);

        messageHandler.AssertReceivedCountEquals(1);
        Assert.IsTrue(messageHandler.ReceivedEventArgs.First().ApplicationMessage.Retain);
    }

    [TestMethod]
    public async Task Receive_Retained_Messages_From_Higher_Qos_Level()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        // Upload retained message.
        var c1 = await testEnvironment.ConnectClient();
        await c1.PublishAsync(
            new MqttApplicationMessageBuilder().WithTopic("retained")
                .WithPayload(new byte[1])
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .WithRetainFlag()
                .Build());

        await c1.DisconnectAsync();

        // Subscribe using a new client.
        var c2 = await testEnvironment.ConnectClient();
        var messageHandler = testEnvironment.CreateApplicationMessageHandler(c2);

        // Using QoS 2 will lead to 1 instead because the publish was made with QoS level 1 (see 3.8.4 SUBSCRIBE Actions)!
        await c2.SubscribeAsync(new MqttTopicFilter { Topic = "retained", QualityOfServiceLevel = MqttQualityOfServiceLevel.ExactlyOnce });

        await MediumTestDelay();

        messageHandler.AssertReceivedCountEquals(1);
    }

    [TestMethod]
    public async Task Replace_Retained_Message_When_Only_Properties_Change()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var c1 = await testEnvironment.ConnectClient();
        await c1.PublishAsync(CreateMessage("1"));
        await c1.PublishAsync(CreateMessage("2"));

        var c2 = await testEnvironment.ConnectClient();
        var messageHandler = testEnvironment.CreateApplicationMessageHandler(c2);
        await c2.SubscribeAsync("retained");

        await MediumTestDelay();

        messageHandler.AssertReceivedCountEquals(1);
        var message = messageHandler.ReceivedEventArgs[0].ApplicationMessage;
        Assert.AreEqual("type/2", message.ContentType);
        Assert.AreEqual("response/2", message.ResponseTopic);
        CollectionAssert.AreEqual("2"u8.ToArray(), message.CorrelationData);
        Assert.HasCount(1, message.UserProperties);
        Assert.AreEqual("2", message.UserProperties[0].ReadValueAsString());

        static MqttApplicationMessage CreateMessage(string version)
        {
            return new MqttApplicationMessageBuilder().WithTopic("retained")
                .WithPayload("same payload")
                .WithRetainFlag()
                .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                .WithContentType($"type/{version}")
                .WithResponseTopic($"response/{version}")
                .WithCorrelationData(Encoding.UTF8.GetBytes(version))
                .WithUserProperty("version", Encoding.UTF8.GetBytes(version))
                .Build();
        }
    }

    [TestMethod]
    [DataRow(nameof(MqttApplicationMessage.ContentType))]
    [DataRow(nameof(MqttApplicationMessage.CorrelationData))]
    [DataRow(nameof(MqttApplicationMessage.MessageExpiryInterval))]
    [DataRow(nameof(MqttApplicationMessage.Payload))]
    [DataRow(nameof(MqttApplicationMessage.PayloadFormatIndicator))]
    [DataRow(nameof(MqttApplicationMessage.QualityOfServiceLevel))]
    [DataRow(nameof(MqttApplicationMessage.ResponseTopic))]
    [DataRow(nameof(MqttApplicationMessage.UserProperties))]
    public async Task Report_Changed_Retained_Message_Only_When_Something_Changed(string changedProperty)
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        var storedMessages = new List<string>();
        server.RetainedMessageChangedAsync += e =>
        {
            storedMessages.Add(Describe(e.StoredRetainedMessages.Single()));
            return Task.CompletedTask;
        };

        var c1 = await testEnvironment.ConnectClient();
        foreach (var version in new[] { "1", "1", "2", "2" })
        {
            await c1.PublishAsync(CreateMessage(version));
        }

        CollectionAssert.AreEqual(new[] { Describe(CreateMessage("1")), Describe(CreateMessage("2")) }, storedMessages);

        MqttApplicationMessage CreateMessage(string version)
        {
            return new MqttApplicationMessageBuilder().WithTopic("retained")
                .WithRetainFlag()
                .WithContentType($"type/{VersionOf(nameof(MqttApplicationMessage.ContentType))}")
                .WithCorrelationData(Encoding.UTF8.GetBytes(VersionOf(nameof(MqttApplicationMessage.CorrelationData))))
                .WithMessageExpiryInterval(VersionOf(nameof(MqttApplicationMessage.MessageExpiryInterval)) == "1" ? 100U : 200U)
                .WithPayload($"payload/{VersionOf(nameof(MqttApplicationMessage.Payload))}")
                .WithPayloadFormatIndicator(VersionOf(nameof(MqttApplicationMessage.PayloadFormatIndicator)) == "1" ? MqttPayloadFormatIndicator.Unspecified : MqttPayloadFormatIndicator.CharacterData)
                .WithQualityOfServiceLevel(VersionOf(nameof(MqttApplicationMessage.QualityOfServiceLevel)) == "1" ? MqttQualityOfServiceLevel.AtLeastOnce : MqttQualityOfServiceLevel.ExactlyOnce)
                .WithResponseTopic($"response/{VersionOf(nameof(MqttApplicationMessage.ResponseTopic))}")
                .WithUserProperty("version", Encoding.UTF8.GetBytes(VersionOf(nameof(MqttApplicationMessage.UserProperties))))
                .Build();

            // Only one property is different in the second version.
            string VersionOf(string property)
            {
                return property == changedProperty ? version : "1";
            }
        }

        static string Describe(MqttApplicationMessage message)
        {
            return string.Join(
                ", ",
                message.ContentType,
                Encoding.UTF8.GetString(message.CorrelationData),
                message.MessageExpiryInterval,
                message.ConvertPayloadToString(),
                message.PayloadFormatIndicator,
                message.QualityOfServiceLevel,
                message.ResponseTopic,
                message.UserProperties.Single().ReadValueAsString());
        }
    }

    [TestMethod]
    public async Task Report_Changed_Retained_Message_When_Empty_Correlation_Data_Is_Added_Or_Removed()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();

        var storedCorrelationData = new List<string>();
        server.RetainedMessageChangedAsync += e =>
        {
            storedCorrelationData.Add(e.StoredRetainedMessages.Single().CorrelationData == null ? "absent" : "empty");
            return Task.CompletedTask;
        };

        var c1 = await testEnvironment.ConnectClient();
        foreach (var correlationData in new byte[][] { null, null, [], [], null })
        {
            await c1.PublishAsync(
                new MqttApplicationMessageBuilder().WithTopic("retained")
                    .WithPayload("same payload")
                    .WithRetainFlag()
                    .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                    .WithCorrelationData(correlationData)
                    .Build());
        }

        Assert.AreEqual("absent,empty,absent", string.Join(",", storedCorrelationData));
    }

    [TestMethod]
    public async Task Deliver_Retained_Message_With_QoS_0_After_It_Was_Sent_Again_With_Dup_Flag()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var message = new MqttApplicationMessageBuilder().WithTopic("retained")
            .WithPayload("1")
            .WithRetainFlag()
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();

        var c1 = await testEnvironment.ConnectClient();
        await c1.PublishAsync(message);
        message.Dup = true;
        await c1.PublishAsync(message);

        var c2 = await testEnvironment.ConnectClient();
        var messageHandler = testEnvironment.CreateApplicationMessageHandler(c2);
        await c2.SubscribeAsync("retained");

        await MediumTestDelay();

        messageHandler.AssertReceivedCountEquals(1);
        Assert.IsFalse(messageHandler.ReceivedEventArgs[0].ApplicationMessage.Dup);
    }

    [TestMethod]
    public async Task Retained_Messages_Flow()
    {
        using var testEnvironment = CreateTestEnvironment();
        var retainedMessage = new MqttApplicationMessageBuilder().WithTopic("r").WithPayload("r").WithRetainFlag().Build();

        await testEnvironment.StartServer();
        var c1 = await testEnvironment.ConnectClient();

        var c2 = await testEnvironment.ConnectClient();
        var messageHandler = testEnvironment.CreateApplicationMessageHandler(c2);

        await c1.PublishAsync(retainedMessage);
        await c1.DisconnectAsync();
        await LongTestDelay();

        for (var i = 0; i < 5; i++)
        {
            await c2.UnsubscribeAsync("r");
            await Task.Delay(100);
            messageHandler.AssertReceivedCountEquals(i);

            await c2.SubscribeAsync("r");
            await Task.Delay(100);
            messageHandler.AssertReceivedCountEquals(i + 1);
        }

        await c2.DisconnectAsync();
    }

    [TestMethod]
    public async Task Server_Reports_Retained_Messages_Supported_V3()
    {
        using var testEnvironment = CreateTestEnvironment();
        await testEnvironment.StartServer();

        var client = testEnvironment.CreateClient();

        var connectResult = await client.ConnectAsync(
            testEnvironment.ClientFactory.CreateClientOptionsBuilder()
                .WithProtocolVersion(MqttProtocolVersion.V311)
                .WithTcpServer("127.0.0.1", testEnvironment.ServerPort)
                .Build());

        Assert.IsTrue(connectResult.RetainAvailable);
    }

    [TestMethod]
    public async Task Server_Reports_Retained_Messages_Supported_V5()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        await testEnvironment.StartServer();

        var client = testEnvironment.CreateClient();
        var connectResult = await client.ConnectAsync(
            testEnvironment.ClientFactory.CreateClientOptionsBuilder()
                .WithProtocolVersion(MqttProtocolVersion.V500)
                .WithTcpServer("127.0.0.1", testEnvironment.ServerPort)
                .Build());

        Assert.IsTrue(connectResult.RetainAvailable);
    }

    [TestMethod]
    public async Task Skip_Enqueue_Of_Retained_Message()
    {
        using var testEnvironment = CreateTestEnvironment();

        var server = await testEnvironment.StartServer();
        server.InterceptingClientEnqueueAsync += e =>
        {
            e.AcceptEnqueue = false;

            return Task.CompletedTask;
        };

        var c1 = await testEnvironment.ConnectClient();

        await c1.PublishAsync(new MqttApplicationMessageBuilder().WithTopic("retained").WithPayload(new byte[3]).WithRetainFlag().Build());

        await c1.DisconnectAsync();

        var c2 = await testEnvironment.ConnectClient();
        var messageHandler = testEnvironment.CreateApplicationMessageHandler(c2);

        await c2.SubscribeAsync(new MqttTopicFilter { Topic = "retained", QualityOfServiceLevel = MqttQualityOfServiceLevel.AtMostOnce });

        await MediumTestDelay();

        messageHandler.AssertReceivedCountEquals(0);
    }
}