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

// Receiver side of the QoS 2 flow: until PUBREL arrives, a PUBLISH with the same Packet Identifier
// must be acknowledged with PUBREC but must not be delivered to subscribers again [MQTT-4.3.3-10].
// ReSharper disable InconsistentNaming
[TestClass]
public sealed class QoS2_Inbound_Duplicate_Tests : BaseTestClass
{
    const ushort PacketIdentifier = 7;

    [TestMethod]
    [DataRow(MqttProtocolVersion.V311)]
    [DataRow(MqttProtocolVersion.V500)]
    public async Task Resent_Publish_Before_PubRel_Is_Delivered_Once(MqttProtocolVersion protocolVersion)
    {
        using var testEnvironment = CreateTestEnvironment(protocolVersion);
        await testEnvironment.StartServer();
        var received = await Subscribe(testEnvironment);
        var publisher = await ConnectPublisher(testEnvironment, protocolVersion, false);

        await SendPublish(publisher, "first", false);
        await Expect<MqttPubRecPacket>(publisher);
        await SendPublish(publisher, "first", true);
        await Expect<MqttPubRecPacket>(publisher);
        await Release(publisher);

        await LongTestDelay();
        TestContext.WriteLine($"{protocolVersion}: delivered {string.Join(",", received)}");
        Assert.AreEqual("first", string.Join(",", received));
    }

    [TestMethod]
    [DataRow(MqttProtocolVersion.V311)]
    [DataRow(MqttProtocolVersion.V500)]
    public async Task Resent_Publish_After_Session_Resume_Is_Delivered_Once(MqttProtocolVersion protocolVersion)
    {
        using var testEnvironment = CreateTestEnvironment(protocolVersion);
        await testEnvironment.StartServer(o => o.WithPersistentSessions());
        var received = await Subscribe(testEnvironment);

        var publisher = await ConnectPublisher(testEnvironment, protocolVersion, false);
        await SendPublish(publisher, "first", false);
        await Expect<MqttPubRecPacket>(publisher);

        // The connection drops before PUBREL; the client resends the PUBLISH after resuming [MQTT-4.4.0-1].
        publisher.Dispose();
        await LongTestDelay();

        publisher = await ConnectPublisher(testEnvironment, protocolVersion, true);
        await SendPublish(publisher, "first", true);
        await Expect<MqttPubRecPacket>(publisher);
        await Release(publisher);

        await LongTestDelay();
        TestContext.WriteLine($"{protocolVersion}: delivered {string.Join(",", received)}");
        Assert.AreEqual("first", string.Join(",", received));
    }

    [TestMethod]
    [DataRow(MqttProtocolVersion.V311)]
    [DataRow(MqttProtocolVersion.V500)]
    public async Task Identifier_Reused_After_PubRel_Is_A_New_Message(MqttProtocolVersion protocolVersion)
    {
        using var testEnvironment = CreateTestEnvironment(protocolVersion);
        await testEnvironment.StartServer();
        var received = await Subscribe(testEnvironment);
        var publisher = await ConnectPublisher(testEnvironment, protocolVersion, false);

        await SendPublish(publisher, "first", false);
        await Expect<MqttPubRecPacket>(publisher);
        await Release(publisher);
        await SendPublish(publisher, "second", false);
        await Expect<MqttPubRecPacket>(publisher);
        await Release(publisher);

        await LongTestDelay();
        Assert.AreEqual("first,second", string.Join(",", received));
    }

    [TestMethod]
    public async Task Identifier_Rejected_With_Error_PubRec_Is_A_New_Message()
    {
        using var testEnvironment = CreateTestEnvironment(MqttProtocolVersion.V500);
        var server = await testEnvironment.StartServer();
        server.InterceptingPublishAsync += e =>
        {
            if (e.ApplicationMessage.ConvertPayloadToString() == "reject")
            {
                e.ProcessPublish = false;
                e.Response.ReasonCode = MqttPubAckReasonCode.NotAuthorized;
            }

            return CompletedTask.Instance;
        };

        var received = await Subscribe(testEnvironment);
        var publisher = await ConnectPublisher(testEnvironment, MqttProtocolVersion.V500, false);

        await SendPublish(publisher, "reject", false);
        Assert.AreEqual(MqttPubRecReasonCode.NotAuthorized, (await Expect<MqttPubRecPacket>(publisher)).ReasonCode);

        // After a PUBREC >= 0x80 the identifier is free again [MQTT-4.3.3-9].
        await SendPublish(publisher, "accept", false);
        Assert.AreEqual(MqttPubRecReasonCode.Success, (await Expect<MqttPubRecPacket>(publisher)).ReasonCode);
        await Release(publisher);

        await LongTestDelay();
        Assert.AreEqual("accept", string.Join(",", received));
    }

    static async Task<List<string>> Subscribe(TestEnvironment testEnvironment)
    {
        var received = new List<string>();
        var subscriber = await testEnvironment.ConnectClient();
        subscriber.ApplicationMessageReceivedAsync += e =>
        {
            lock (received)
            {
                received.Add(e.ApplicationMessage.ConvertPayloadToString());
            }

            return CompletedTask.Instance;
        };

        await subscriber.SubscribeAsync("qos2", MqttQualityOfServiceLevel.ExactlyOnce);
        return received;
    }

    async Task<ILowLevelMqttClient> ConnectPublisher(TestEnvironment testEnvironment, MqttProtocolVersion protocolVersion, bool expectSessionPresent)
    {
        var client = await testEnvironment.ConnectLowLevelClient(o => o.WithProtocolVersion(protocolVersion));
        await client.SendAsync(
            new MqttConnectPacket
            {
                ClientId = TestContext.TestName + "_publisher",
                CleanSession = false,
                SessionExpiryInterval = 60
            },
            CancellationToken.None);

        var connAck = await Expect<MqttConnAckPacket>(client);
        Assert.AreEqual(expectSessionPresent, connAck.IsSessionPresent);
        return client;
    }

    static Task SendPublish(ILowLevelMqttClient client, string payload, bool dup)
    {
        return client.SendAsync(
            new MqttPublishPacket
            {
                Topic = "qos2",
                PayloadSegment = new ArraySegment<byte>(Encoding.UTF8.GetBytes(payload)),
                QualityOfServiceLevel = MqttQualityOfServiceLevel.ExactlyOnce,
                PacketIdentifier = PacketIdentifier,
                Dup = dup
            },
            CancellationToken.None);
    }

    static async Task Release(ILowLevelMqttClient client)
    {
        await client.SendAsync(new MqttPubRelPacket { PacketIdentifier = PacketIdentifier }, CancellationToken.None);
        Assert.AreEqual(PacketIdentifier, (await Expect<MqttPubCompPacket>(client)).PacketIdentifier);
    }

    static async Task<TPacket> Expect<TPacket>(ILowLevelMqttClient client) where TPacket : MqttPacket
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var packet = await client.ReceiveAsync(timeout.Token);
        Assert.IsInstanceOfType<TPacket>(packet);
        return (TPacket)packet;
    }
}
