// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Net;
using System.Net.Sockets;
using MQTTnet.Server;

namespace MQTTnet.Tests.Server;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class Start_Tests
{
    [TestMethod]
    public async Task Failed_Start_Can_Be_Retried()
    {
        var blocker = new TcpListener(IPAddress.Any, 0);
        blocker.Start();
        var port = ((IPEndPoint)blocker.LocalEndpoint).Port;

        var options = new MqttServerOptionsBuilder()
            .WithDefaultEndpoint()
            .WithDefaultEndpointPort(port)
            .WithDefaultEndpointBoundIPV6Address(IPAddress.None)
            .Build();

        using var server = new MqttServerFactory().CreateMqttServer(options);

        try
        {
            await Assert.ThrowsExactlyAsync<SocketException>(() => server.StartAsync());
            Assert.IsFalse(server.IsStarted);
        }
        finally
        {
            blocker.Stop();
        }

        await server.StartAsync();
        Assert.IsTrue(server.IsStarted);

        await server.StopAsync(new MqttServerStopOptions());
    }
}
