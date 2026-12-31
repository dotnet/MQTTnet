---
title: Host an MQTT Broker in ASP.NET Core with WebSockets & Kestrel
description: Integrate MQTTnet.AspNetCore into ASP.NET Core to serve MQTT over Kestrel TCP, MQTT over WebSockets (/mqtt), dependency injection, and PROXY protocol behind load balancers.
---

# ASP.NET Core & WebSockets (`MQTTnet.AspNetCore`)

`MQTTnet.AspNetCore` hosts the MQTTnet broker inside an ASP.NET Core application. Clients can connect over raw MQTT TCP through a Kestrel endpoint, over MQTT WebSockets through an HTTP route, or both at the same time.

## Install

```bash
dotnet add package MQTTnet.AspNetCore
```

## Minimal Hosting Setup (Kestrel TCP + WebSockets)

```csharp
using MQTTnet.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(o =>
{
    // MQTT over TCP on port 1883
    o.ListenAnyIP(1883, l => l.UseMqtt());

    // HTTP + MQTT over WebSockets on /mqtt
    o.ListenAnyIP(5000);
});

builder.Services.AddHostedMqttServer(options =>
{
    // Disable the built-in TCP listener because Kestrel owns port 1883.
    options.WithoutDefaultEndpoint();
});
builder.Services.AddMqttConnectionHandler();
builder.Services.AddConnections();

var app = builder.Build();

app.MapMqtt("/mqtt");

app.UseMqttServer(server =>
{
    server.ClientConnectedAsync += e =>
    {
        Console.WriteLine($"Client '{e.ClientId}' connected.");
        return Task.CompletedTask;
    };
});

app.Run();
```

## Injecting `MqttServer` into Services and Endpoints

Once registered with `AddHostedMqttServer(...)`, you can inject `MqttServer` into Minimal API endpoints, controllers, or background services to publish messages or inspect connected clients:

```csharp
app.MapPost("/broadcast", async (MqttServer server, string text) =>
{
    var message = new MqttApplicationMessageBuilder()
        .WithTopic("announcements")
        .WithPayload(text)
        .Build();

    await server.InjectApplicationMessage(new InjectedMqttApplicationMessage(message)
    {
        SenderClientId = "api"
    });

    return Results.Ok();
});
```

## Running Behind a Load Balancer (`UseProxyProtocol`)

When terminating TCP behind a load balancer such as **HAProxy**, **AWS NLB**, or **Traefik**, call `UseProxyProtocol()` **before** `UseMqtt()` so `ValidatingConnectionEventArgs.RemoteEndPoint` reflects the real client IP address instead of the proxy address:

```csharp
builder.WebHost.ConfigureKestrel(o =>
{
    o.ListenAnyIP(1883, l => l
        .UseProxyProtocol()
        .UseMqtt());
});
```

> [!IMPORTANT]
> Connections without a valid PROXY protocol (v1 or v2) header are closed. Only enable `UseProxyProtocol()` on endpoints that are reachable exclusively through your load balancer.

## Full Runnable Sample

See [Samples/Server/Server_ASP_NET_Samples.cs](https://github.com/dotnet/MQTTnet/blob/master/Samples/Server/Server_ASP_NET_Samples.cs).
