---
_layout: landing
title: "High-Performance .NET MQTT 5.0 Client & Broker"
description: High-performance, zero-dependency .NET library for MQTT 3.1.0, 3.1.1, and 5.0 communication. Build MQTT clients, embedded brokers, and ASP.NET Core WebSockets servers with NativeAOT support.
---

# MQTTnet

**High-performance .NET library for MQTT 3.1.0, 3.1.1, and 5.0 communication.**

Build MQTT clients, embedded MQTT brokers (servers), ASP.NET Core WebSockets endpoints, and IoT/IIoT messaging services in C# with zero external dependencies and full **NativeAOT** compatibility on **.NET 8** and **.NET 10**.

[Get Started](articles/getting-started.md) · [API Reference](api/index.md) · [Migrating from v4 to v5](articles/migration/migrating-from-v4-to-v5.md) · [GitHub](https://github.com/dotnet/MQTTnet)

---

## Quick Start

Install the core MQTT client package from NuGet:

```bash
dotnet add package MQTTnet
```

Connect to a broker, subscribe to a topic, and publish a message using MQTTnet v5:

```csharp
using MQTTnet;

var mqttFactory = new MqttClientFactory();
using var mqttClient = mqttFactory.CreateMqttClient();

var options = new MqttClientOptionsBuilder()
    .WithTcpServer("broker.hivemq.com", 1883)
    .Build();

mqttClient.ApplicationMessageReceivedAsync += e =>
{
    Console.WriteLine($"Received on '{e.ApplicationMessage.Topic}': {e.ApplicationMessage.ConvertPayloadToString()}");
    return Task.CompletedTask;
};

await mqttClient.ConnectAsync(options, CancellationToken.None);
await mqttClient.SubscribeAsync("samples/temperature/+");
await mqttClient.PublishStringAsync("samples/temperature/living_room", "21.5");
```

Need an embedded broker or ASP.NET Core WebSockets integration? See the [Embedded Broker guide](articles/server/embedded-broker.md) and [ASP.NET Core & WebSockets guide](articles/server/aspnetcore-websockets.md).

---

## Official NuGet Packages

| Package | Purpose | Guide |
| :--- | :--- | :--- |
| **[MQTTnet](https://www.nuget.org/packages/MQTTnet)** | MQTT 3.1.0 / 3.1.1 / 5.0 client over TCP, TLS/mTLS, and WebSockets | [Client Guides](articles/client/connecting.md) |
| **[MQTTnet.Server](https://www.nuget.org/packages/MQTTnet.Server)** | High-performance embedded MQTT broker (server) | [Embedded Broker](articles/server/embedded-broker.md) |
| **[MQTTnet.AspNetCore](https://www.nuget.org/packages/MQTTnet.AspNetCore)** | Host the MQTT broker in ASP.NET Core (Kestrel TCP, WebSockets, PROXY protocol) | [ASP.NET Core](articles/server/aspnetcore-websockets.md) |
| **[MQTTnet.Extensions.Rpc](https://www.nuget.org/packages/MQTTnet.Extensions.Rpc)** | Request/response (RPC) pattern over MQTT | [RPC Guide](articles/extensions/rpc.md) |
| **[MQTTnet.Extensions.TopicTemplate](https://www.nuget.org/packages/MQTTnet.Extensions.TopicTemplate)** | Type-safe AsyncAPI-compatible topic templates and routing | [Topic Templates](articles/extensions/topic-template.md) |
| **[MQTTnet.Extensions.Socks5](https://www.nuget.org/packages/MQTTnet.Extensions.Socks5)** | Connect MQTTnet clients through SOCKS5 proxies (RFC 1928 / 1929) | [SOCKS5 Proxy](articles/extensions/socks5.md) |

---

## Why MQTTnet?

- **Complete MQTT 5.0 & 3.1.1 support:** Uniform async API covering QoS 0/1/2, retained messages, wills, user properties, topic aliases, reason codes, shared subscriptions, and persistent sessions.
- **Built for performance:** Low-allocation packet parsing and serialization using `Span<T>`, `Memory<T>`, and pooled buffers, with zero external dependencies.
- **NativeAOT & trimming ready:** All official packages set `IsAotCompatible=true` for fast startup and small self-contained deployments on servers, containers, and edge devices.
- **Client & broker in one ecosystem:** Connect to Mosquitto, HiveMQ, EMQX, Azure IoT Hub, or AWS IoT Core—or embed a full MQTT broker directly inside your .NET or ASP.NET Core application.
- **.NET Foundation project:** Open source under the MIT license, maintained by the community.
