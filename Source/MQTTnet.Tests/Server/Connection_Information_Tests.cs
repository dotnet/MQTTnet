// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using MQTTnet.Formatter;
using MQTTnet.Packets;

namespace MQTTnet.Tests.Server;

[TestClass]
public sealed class Connection_Information_Tests : BaseTestClass
{
    [TestMethod]
    [DataRow(true, "reply/client", "reply/client")]
    [DataRow(false, "reply/client", null)]
    [DataRow(true, null, null)]
    public async Task Return_Response_Information_Only_When_Requested_And_Configured(bool requested, string configured, string expected)
    {
        using var environment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await environment.StartServer();
        server.ValidatingConnectionAsync += e =>
        {
            e.ResponseInformation = configured;
            e.ReasonString = "details";
            e.ResponseUserProperties = [new MqttUserProperty("key", "value"u8.ToArray())];
            return Task.CompletedTask;
        };

        var client = environment.CreateClient();
        var options = environment.CreateDefaultClientOptionsBuilder()
            .WithRequestResponseInformation(requested)
            .WithRequestProblemInformation(false)
            .Build();
        var result = await client.ConnectAsync(options);

        Assert.AreEqual(expected, result.ResponseInformation);
        Assert.AreEqual("details", result.ReasonString);
        Assert.HasCount(1, result.UserProperties);
    }

    [TestMethod]
    public async Task Omit_Response_Information_For_Mqtt_311()
    {
        using var environment = CreateTestEnvironment(MqttProtocolVersion.V311);
        var server = await environment.StartServer();
        server.ValidatingConnectionAsync += e =>
        {
            e.ResponseInformation = "reply/client";
            return Task.CompletedTask;
        };

        var client = environment.CreateClient();
        var result = await client.ConnectAsync(environment.CreateDefaultClientOptionsBuilder().Build());

        Assert.IsNull(result.ResponseInformation);
    }

    [TestMethod]
    public async Task Omit_Unrequested_Response_Information_Added_By_Interceptor()
    {
        using var environment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await environment.StartServer();
        server.InterceptingOutboundPacketAsync += e =>
        {
            if (e.Packet is MqttConnAckPacket connAck)
            {
                connAck.ResponseInformation = "reply/client";
            }

            return Task.CompletedTask;
        };

        var client = environment.CreateClient();
        var result = await client.ConnectAsync(environment.CreateDefaultClientOptionsBuilder().Build());

        Assert.IsNull(result.ResponseInformation);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Respect_Request_Problem_Information_On_SubAck(bool requested)
    {
        using var environment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await environment.StartServer();
        server.InterceptingOutboundPacketAsync += e =>
        {
            if (e.Packet is MqttSubAckPacket subAck)
            {
                subAck.ReasonString = "details";
                subAck.UserProperties = [new MqttUserProperty("key", "value"u8.ToArray())];
            }

            return Task.CompletedTask;
        };

        var client = await environment.ConnectClient(environment.CreateDefaultClientOptionsBuilder().WithRequestProblemInformation(requested));
        var result = await client.SubscribeAsync("test/topic");

        Assert.AreEqual(requested ? "details" : null, result.ReasonString);
        Assert.HasCount(requested ? 1 : 0, result.UserProperties);
    }
}
