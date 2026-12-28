// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Net;
using System.Net.Sockets;

namespace MQTTnet.Tests.Clients;

// ReSharper disable InconsistentNaming
[TestClass]
public class MqttClientOptionsBuilder_Tests
{
    [TestMethod]
    public void WithConnectionUri_Credential_Test()
    {
        var options = new MqttClientOptionsBuilder()
            .WithConnectionUri("mqtt://user:password@127.0.0.1")
            .Build();

        Assert.AreEqual("user", options.Credentials.GetUserName(null));
        Assert.IsTrue("password"u8.ToArray().SequenceEqual(options.Credentials.GetPassword(null)));
    }

    [TestMethod]
    public void WithTcpServer_Action_Uses_RemoteEndpoint()
    {
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(o =>
            {
                o.AddressFamily = AddressFamily.InterNetwork;
                o.RemoteEndpoint = new DnsEndPoint("localhost", 1884);
            })
            .Build();

        var tcpOptions = (MqttClientTcpOptions)options.ChannelOptions;
        var endPoint = (DnsEndPoint)tcpOptions.RemoteEndpoint;

        Assert.AreEqual("localhost", endPoint.Host);
        Assert.AreEqual(1884, endPoint.Port);
        Assert.AreEqual(AddressFamily.InterNetwork, tcpOptions.AddressFamily);
    }

    [TestMethod]
    public void WithTcpServer_Action_Without_RemoteEndpoint_Throws()
    {
        var builder = new MqttClientOptionsBuilder().WithTcpServer(o => o.NoDelay = false);

        Assert.ThrowsExactly<ArgumentException>(() => builder.Build());
    }

    [TestMethod]
    public void WithTcpServer_Action_Sets_Default_Port()
    {
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(o => o.RemoteEndpoint = new IPEndPoint(IPAddress.Loopback, 0))
            .Build();

        var endPoint = (IPEndPoint)((MqttClientTcpOptions)options.ChannelOptions).RemoteEndpoint;

        Assert.AreEqual(1883, endPoint.Port);
    }

    [TestMethod]
    public void WithTcpServer_Action_Sets_Default_Tls_Port()
    {
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(o => o.RemoteEndpoint = new DnsEndPoint("localhost", 0))
            .WithTlsOptions(o => o.UseTls())
            .Build();

        var endPoint = (DnsEndPoint)((MqttClientTcpOptions)options.ChannelOptions).RemoteEndpoint;

        Assert.AreEqual(8883, endPoint.Port);
    }

    [TestMethod]
    public void WithWillPayload_Keeps_Whitespace()
    {
        var options = new MqttClientOptionsBuilder().WithTcpServer("localhost").WithWillTopic("A").WithWillPayload(" ").Build();

        CollectionAssert.AreEqual(new byte[] { 0x20 }, options.WillPayload);
    }
}
