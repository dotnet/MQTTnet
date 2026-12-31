---
title: Getting Started with MQTTnet in C# (.NET 8 & .NET 10)
description: Install MQTTnet from NuGet and build your first MQTT 5.0 client and embedded MQTT broker in C# on .NET 8 or .NET 10.
---

# Getting Started with MQTTnet

This guide shows how to install **MQTTnet v5** from NuGet and run your first MQTT client and embedded MQTT broker in C#.

## Prerequisites

- **.NET 8** or **.NET 10** SDK (for legacy `.NET Framework` or `.NET Standard` targets, use the MQTTnet `4.x` packages).

## 1. Install the NuGet Packages

MQTTnet splits client, broker, ASP.NET Core integration, and optional extensions into focused packages so you only ship what you need:

```bash
# MQTT Client (TCP, TLS/mTLS, WebSockets)
dotnet add package MQTTnet

# Optional: Embedded MQTT Broker (Server)
dotnet add package MQTTnet.Server

# Optional: Host the Broker in ASP.NET Core (Kestrel TCP + WebSockets)
dotnet add package MQTTnet.AspNetCore
```

## 2. Connect an MQTT Client, Subscribe, and Publish

In MQTTnet v5, create clients with `MqttClientFactory` and configure connections with `MqttClientOptionsBuilder`. Always attach `ApplicationMessageReceivedAsync` **before** calling `ConnectAsync` so queued messages are not missed.

```csharp
using MQTTnet;
using MQTTnet.Formatter;

var mqttFactory = new MqttClientFactory();
using var mqttClient = mqttFactory.CreateMqttClient();

var options = new MqttClientOptionsBuilder()
    .WithTcpServer("broker.hivemq.com", 1883)
    .WithProtocolVersion(MqttProtocolVersion.V500)
    .Build();

mqttClient.ApplicationMessageReceivedAsync += e =>
{
    Console.WriteLine($"Received on '{e.ApplicationMessage.Topic}': {e.ApplicationMessage.ConvertPayloadToString()}");
    return Task.CompletedTask;
};

await mqttClient.ConnectAsync(options, CancellationToken.None);

await mqttClient.SubscribeAsync("samples/temperature/+");
await mqttClient.PublishStringAsync("samples/temperature/living_room", "21.5");

Console.WriteLine("Press Enter to disconnect.");
Console.ReadLine();

await mqttClient.DisconnectAsync();
```

## 3. Run an Embedded MQTT Broker (Server)

With the `MQTTnet.Server` package, you can host a standards-compliant MQTT broker directly inside any .NET process:

```csharp
using MQTTnet.Server;

var mqttServerFactory = new MqttServerFactory();

// The unencrypted default endpoint (port 1883) is disabled by default for security.
var options = new MqttServerOptionsBuilder()
    .WithDefaultEndpoint()
    .Build();

using var mqttServer = mqttServerFactory.CreateMqttServer(options);

mqttServer.ClientConnectedAsync += e =>
{
    Console.WriteLine($"Client '{e.ClientId}' connected.");
    return Task.CompletedTask;
};

await mqttServer.StartAsync();

Console.WriteLine("MQTT broker running on port 1883. Press Enter to stop.");
Console.ReadLine();

await mqttServer.StopAsync();
```

## Next Steps

- Learn about TLS, mutual TLS (client certificates), and WebSockets in [Connecting, TLS & WebSockets](client/connecting.md).
- Configure QoS 0/1/2, retained messages, and MQTT 5.0 properties in [Publishing & Subscribing](client/publishing-subscribing.md).
- Handle connection drops reliably in [Reconnecting & Resilience](client/reconnecting.md).
- Host a broker over Kestrel TCP and WebSockets in [ASP.NET Core & WebSockets](server/aspnetcore-websockets.md).
- Coming from v4? Read [Migrating from v4 to v5](migration/migrating-from-v4-to-v5.md).
