// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.Extensions.Hosting;
using MQTTnet.Diagnostics.Logger;
using MQTTnet.Server;

namespace MQTTnet.AspNetCore;

public sealed class MqttHostedServer : MqttServer, IHostedLifecycleService
{
    readonly MqttServerFactory _mqttFactory;

    // The host application lifetime is no longer used but kept to avoid a breaking change of the constructor.
    public MqttHostedServer(
        IHostApplicationLifetime hostApplicationLifetime,
        MqttServerFactory mqttFactory,
        MqttServerOptions options,
        IEnumerable<IMqttServerAdapter> adapters,
        IMqttNetLogger logger) : base(options, adapters, logger)
    {
        _mqttFactory = mqttFactory ?? throw new ArgumentNullException(nameof(mqttFactory));
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return StopAsync(_mqttFactory.CreateMqttServerStopOptionsBuilder().Build());
    }

    Task IHostedLifecycleService.StartedAsync(CancellationToken cancellationToken)
    {
        // The web host builds the request pipeline (including UseMqttServer) in its own hosted service.
        // Starting here, after all hosted services have started, ensures that all event handlers are attached.
        // Exceptions (e.g. a port that is already in use) abort the start of the host.
        return StartAsync();
    }

    Task IHostedLifecycleService.StartingAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    Task IHostedLifecycleService.StoppedAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    Task IHostedLifecycleService.StoppingAsync(CancellationToken cancellationToken)
    {
        // Kestrel waits for open connections when it stops, but MQTT connections only end when the MQTT server closes them.
        // The host stops the hosted services in reverse order, so Kestrel would stop before the MQTT server and run into
        // the shutdown timeout. StoppingAsync is called before any StopAsync, so the server is stopped here.
        // The call in StopAsync is a no-op then.
        return StopAsync(_mqttFactory.CreateMqttServerStopOptionsBuilder().Build());
    }
}
