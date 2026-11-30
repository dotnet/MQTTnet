// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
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
