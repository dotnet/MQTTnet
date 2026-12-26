// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MQTTnet.AspNetCore;
using MQTTnet.Server;

namespace MQTTnet.Tests.ASP;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class ProxyProtocol_Tests
{
    // MQTT 3.1.1 CONNECT with client ID "c" and clean session.
    static readonly byte[] ConnectPacket = [0x10, 0x0D, 0x00, 0x04, (byte)'M', (byte)'Q', (byte)'T', (byte)'T', 0x04, 0x02, 0x00, 0x3C, 0x00, 0x01, (byte)'c'];

    static readonly byte[] V2Signature = [0x0D, 0x0A, 0x0D, 0x0A, 0x00, 0x0D, 0x0A, 0x51, 0x55, 0x49, 0x54, 0x0A];

    [TestMethod]
    [DataRow("PROXY TCP4 203.0.113.7 192.0.2.1 51234 1883\r\n", "203.0.113.7:51234")]
    [DataRow("PROXY TCP6 2001:db8::7 2001:db8::1 51234 1883\r\n", "[2001:db8::7]:51234")]
    public async Task V1_Header_Sets_Remote_EndPoint(string header, string expectedRemoteEndPoint)
    {
        var result = await Connect(Encoding.ASCII.GetBytes(header));

        Assert.IsTrue(result.IsConnected);
        Assert.AreEqual(expectedRemoteEndPoint, result.RemoteEndPoint);
    }

    [TestMethod]
    public async Task V1_Unknown_Keeps_Remote_EndPoint()
    {
        var result = await Connect("PROXY UNKNOWN\r\n"u8.ToArray());

        Assert.IsTrue(result.IsConnected);
        Assert.StartsWith("127.0.0.1:", result.RemoteEndPoint);
    }

    [TestMethod]
    public async Task V2_IPv4_Header_Sets_Remote_EndPoint()
    {
        var header = CreateV2Header(0x21, 0x11, [203, 0, 113, 7, 192, 0, 2, 1, 0xC8, 0x22, 0x07, 0x5B]);

        // Send the header in two parts to check that partial headers are handled.
        var result = await Connect(header[..10], header[10..]);

        Assert.IsTrue(result.IsConnected);
        Assert.AreEqual("203.0.113.7:51234", result.RemoteEndPoint);
    }

    [TestMethod]
    public async Task V2_IPv6_Header_Sets_Remote_EndPoint()
    {
        var addresses = IPAddress.Parse("2001:db8::7").GetAddressBytes()
            .Concat(IPAddress.Parse("2001:db8::1").GetAddressBytes())
            .Concat(new byte[] { 0xC8, 0x22, 0x07, 0x5B })
            .ToArray();

        var result = await Connect(CreateV2Header(0x21, 0x21, addresses));

        Assert.IsTrue(result.IsConnected);
        Assert.AreEqual("[2001:db8::7]:51234", result.RemoteEndPoint);
    }

    [TestMethod]
    public async Task V2_Local_Keeps_Remote_EndPoint()
    {
        var result = await Connect(CreateV2Header(0x20, 0x00, []));

        Assert.IsTrue(result.IsConnected);
        Assert.StartsWith("127.0.0.1:", result.RemoteEndPoint);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("PROXY TCP4 not-an-address 192.0.2.1 51234 1883\r\n")]
    [DataRow("PROXY TCP4 203.0.113.7 192.0.2.1 51234\r\n")]
    public async Task Connection_Without_Valid_Header_Is_Closed(string header)
    {
        var result = await Connect(Encoding.ASCII.GetBytes(header));

        Assert.IsFalse(result.IsConnected);
        Assert.IsNull(result.RemoteEndPoint);
    }

    static byte[] CreateV2Header(byte versionAndCommand, byte addressFamilyAndProtocol, byte[] addresses)
    {
        return V2Signature.Concat(new[] { versionAndCommand, addressFamilyAndProtocol, (byte)(addresses.Length >> 8), (byte)addresses.Length })
            .Concat(addresses)
            .ToArray();
    }

    static async Task<(bool IsConnected, string RemoteEndPoint)> Connect(params byte[][] headerParts)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseProxyProtocol(TimeSpan.FromSeconds(2)).UseMqtt()));
        builder.Services.AddHostedMqttServer(o => o.WithoutDefaultEndpoint());
        builder.Services.AddMqttConnectionHandler();
        builder.Services.AddConnections();

        await using var app = builder.Build();

        string remoteEndPoint = null;
        var server = app.Services.GetRequiredService<MqttServer>();
        server.ValidatingConnectionAsync += e =>
        {
            remoteEndPoint = e.RemoteEndPoint?.ToString();
            return Task.CompletedTask;
        };

        await app.StartAsync();

        try
        {
            // The hosted server starts in the background after the host has started.
            for (var i = 0; i < 50 && !server.IsStarted; i++)
            {
                await Task.Delay(100);
            }

            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, new Uri(address).Port);
            var stream = client.GetStream();

            var connAck = new byte[4];
            var received = 0;
            try
            {
                foreach (var headerPart in headerParts)
                {
                    await stream.WriteAsync(headerPart);
                    await stream.FlushAsync();
                    await Task.Delay(50);
                }

                await stream.WriteAsync(ConnectPacket);

                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                while (received < connAck.Length)
                {
                    var count = await stream.ReadAsync(connAck.AsMemory(received), timeout.Token);
                    if (count == 0)
                    {
                        break;
                    }

                    received += count;
                }
            }
            catch (IOException)
            {
                // The connection was aborted.
            }

            var isConnected = received == connAck.Length && connAck[0] == 0x20 && connAck[3] == 0x00;
            return (isConnected, remoteEndPoint);
        }
        finally
        {
            await app.StopAsync();
        }
    }
}
