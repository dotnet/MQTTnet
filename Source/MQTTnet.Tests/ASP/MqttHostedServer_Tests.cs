// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MQTTnet.AspNetCore;
using MQTTnet.Server;

namespace MQTTnet.Tests.ASP;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class MqttHostedServer_Tests
{
    [TestMethod]
    public async Task Handlers_From_UseMqttServer_Are_Attached_Before_Start()
    {
        // The web host runs Configure (and UseMqttServer) in its own hosted service, which starts after
        // the MQTT hosted service when the services are registered via ConfigureServices or a Startup class.
        var loadingRetainedMessagesCalled = false;
        var startedCalled = false;

        using var host = Host.CreateDefaultBuilder()
            .ConfigureLogging(l => l.ClearProviders())
            .ConfigureWebHostDefaults(web =>
            {
                web.UseUrls("http://127.0.0.1:0");
                web.ConfigureServices(s => s.AddHostedMqttServer(o => o.WithoutDefaultEndpoint()));
                web.Configure(app => app.UseMqttServer(server =>
                {
                    server.LoadingRetainedMessageAsync += _ =>
                    {
                        loadingRetainedMessagesCalled = true;
                        return Task.CompletedTask;
                    };

                    server.StartedAsync += _ =>
                    {
                        startedCalled = true;
                        return Task.CompletedTask;
                    };
                }));
            })
            .Build();

        await host.StartAsync();

        try
        {
            Assert.IsTrue(loadingRetainedMessagesCalled);
            Assert.IsTrue(startedCalled);
            Assert.IsTrue(host.Services.GetRequiredService<MqttServer>().IsStarted);
        }
        finally
        {
            await host.StopAsync();
        }
    }

    [TestMethod]
    public async Task Stop_Does_Not_Wait_For_Shutdown_Timeout_With_Connected_Client()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseMqtt()));
        builder.Services.AddHostedMqttServer(o => o.WithoutDefaultEndpoint());
        builder.Services.AddMqttConnectionHandler();
        builder.Services.AddConnections();
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(10));

        await using var app = builder.Build();
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

        using var client = new MqttClientFactory().CreateMqttClient();
        await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", new Uri(address).Port).Build());

        var stopwatch = Stopwatch.StartNew();
        await app.StopAsync();

        // Kestrel waits for open connections when it stops. If the MQTT server is still running at that point,
        // the MQTT connections stay open and the host runs into its shutdown timeout.
        Assert.IsLessThan(5, stopwatch.Elapsed.TotalSeconds);
        Assert.IsFalse(client.IsConnected);
    }

    [TestMethod]
    public async Task Start_Fails_If_Port_Is_In_Use()
    {
        var blocker = new TcpListener(IPAddress.Any, 0);
        blocker.Start();
        var port = ((IPEndPoint)blocker.LocalEndpoint).Port;

        try
        {
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHostedMqttServer(o => o.WithDefaultEndpoint().WithDefaultEndpointPort(port).WithDefaultEndpointBoundIPV6Address(IPAddress.None));
            builder.Services.AddMqttTcpServerAdapter();

            await using var app = builder.Build();

            await Assert.ThrowsExactlyAsync<SocketException>(() => app.StartAsync());
            Assert.IsFalse(app.Services.GetRequiredService<MqttServer>().IsStarted);
        }
        finally
        {
            blocker.Stop();
        }
    }
}
