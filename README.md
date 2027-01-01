<p align="center">
  <img src="https://raw.githubusercontent.com/dotnet/MQTTnet/master/Images/icon_det_256.png" width="160" alt="MQTTnet — High-performance .NET MQTT client and broker logo">
</p>

<h1 align="center">MQTTnet</h1>

<p align="center">
  <strong>High-performance .NET library for MQTT 3.1.0, 3.1.1, and 5.0 communication.</strong><br/>
  Provides an MQTT client, an embedded MQTT broker (server), and ASP.NET Core / WebSockets integration with NativeAOT support.
</p>

<p align="center">
  <a href="https://www.nuget.org/packages/MQTTnet"><img src="https://img.shields.io/nuget/v/MQTTnet?label=NuGet" alt="NuGet Version"></a>
  <a href="https://www.nuget.org/packages/MQTTnet"><img src="https://img.shields.io/nuget/dt/MQTTnet" alt="NuGet Downloads"></a>
  <a href="https://github.com/dotnet/MQTTnet/actions/workflows/ci.yml"><img src="https://github.com/dotnet/MQTTnet/actions/workflows/ci.yml/badge.svg?branch=master" alt="CI Build Status"></a>
  <a href="https://www.myget.org/feed/mqttnet/package/nuget/MQTTnet"><img src="https://img.shields.io/myget/mqttnet/v/mqttnet?color=orange&label=preview" alt="MyGet Preview"></a>
  <a href="https://dotnet.github.io/MQTTnet/"><img src="https://img.shields.io/badge/Docs-dotnet.github.io%2FMQTTnet-blue" alt="Documentation"></a>
  <a href="https://github.com/dotnet/MQTTnet/discussions"><img src="https://img.shields.io/github/discussions/dotnet/MQTTnet" alt="GitHub Discussions"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-green.svg" alt="MIT License"></a>
</p>

---

**MQTTnet** is a high-performance, zero-dependency C# / .NET library for building MQTT clients, embedded MQTT brokers (servers), IoT/IIoT gateways, and real-time messaging services. Version 5 targets **.NET 8** and **.NET 10** and is fully **NativeAOT** and trimming compatible.

## Key Features

### General

* **Full MQTT protocol support:** MQTT 3.1.0, 3.1.1, and 5.0 with a uniform async API across protocol versions
* **High performance & low allocations:** Designed with `Span<T>`, `Memory<T>`, and pooled buffers; see [Source/MQTTnet.Benchmarks](Source/MQTTnet.Benchmarks)
* **Zero external dependencies & NativeAOT compatible:** All packages ship with `IsAotCompatible=true` for small, fast self-contained deployments
* **Flexible transports:** TCP, TLS/mTLS (including client certificates), WebSockets, and extensible custom communication channels (e.g., in-memory or SOCKS5 proxy)
* **QoS 0, 1, and 2:** For QoS 1 and 2, `PublishAsync` returns once the broker has acknowledged the message; persisting and retrying messages across failures is left to the application (see [publish samples](Samples/Client/Client_Publish_Samples.cs))
* **Diagnostics:** Access to internal trace messages and logging hooks

### MQTT Client

* Connects to any standards-compliant MQTT broker (such as Mosquitto, HiveMQ, EMQX, VerneMQ, Azure IoT Hub, AWS IoT Core, or MQTTnet.Server) over TCP, TLS/mTLS, or WebSockets
* Includes `LowLevelMqttClient` for direct packet-level control
* Supports MQTT 5.0 features such as user properties, topic aliases, session expiry intervals, reason codes, and shared subscriptions
* Extensible with official packages for RPC request/response, AsyncAPI-compatible topic templates, and SOCKS5 proxies

### Embedded MQTT Server (Broker)

* Host an in-process MQTT broker directly inside any .NET application or service
* Supports connected clients using different MQTT protocol versions simultaneously
* Publish and receive messages directly on the broker without a loopback client
* Extensible hooks for connection/credential validation, subscription authorization, message interception/transformation, and retained message persistence
* Native ASP.NET Core integration via `MQTTnet.AspNetCore` for Kestrel TCP endpoints, MQTT over WebSockets, dependency injection, and `UseProxyProtocol()` behind load balancers

## Packages

| Package | Description | NuGet |
| :--- | :--- | :--- |
| **MQTTnet** | Core MQTT 3.1.0 / 3.1.1 / 5.0 client library (TCP, TLS/mTLS, WebSockets) | [![NuGet](https://img.shields.io/nuget/v/MQTTnet)](https://www.nuget.org/packages/MQTTnet) |
| **MQTTnet.Server** | Embedded MQTT broker (server) over TCP and TLS/mTLS | [![NuGet](https://img.shields.io/nuget/v/MQTTnet.Server)](https://www.nuget.org/packages/MQTTnet.Server) |
| **MQTTnet.AspNetCore** | Host `MQTTnet.Server` in ASP.NET Core (Kestrel TCP, WebSockets, PROXY protocol) | [![NuGet](https://img.shields.io/nuget/v/MQTTnet.AspNetCore)](https://www.nuget.org/packages/MQTTnet.AspNetCore) |
| **MQTTnet.Extensions.Rpc** | Request/response (RPC) pattern over MQTT | [![NuGet](https://img.shields.io/nuget/v/MQTTnet.Extensions.Rpc)](https://www.nuget.org/packages/MQTTnet.Extensions.Rpc) |
| **MQTTnet.Extensions.TopicTemplate** | Type-safe AsyncAPI-compatible topic templates for routing and parameter extraction | [![NuGet](https://img.shields.io/nuget/v/MQTTnet.Extensions.TopicTemplate)](https://www.nuget.org/packages/MQTTnet.Extensions.TopicTemplate) |
| **MQTTnet.Extensions.Socks5** | SOCKS5 proxy support (RFC 1928 / RFC 1929) for MQTTnet TCP/TLS clients | [![NuGet](https://img.shields.io/nuget/v/MQTTnet.Extensions.Socks5)](https://www.nuget.org/packages/MQTTnet.Extensions.Socks5) |

## Quick Start

### Install

```bash
# MQTT Client
dotnet add package MQTTnet

# Embedded MQTT Broker (Server)
dotnet add package MQTTnet.Server

# ASP.NET Core + WebSockets Integration
dotnet add package MQTTnet.AspNetCore
```

### MQTT Client (Connect, Subscribe & Publish)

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

### Embedded MQTT Server (Broker)

```csharp
using MQTTnet.Server;

var mqttServerFactory = new MqttServerFactory();

var options = new MqttServerOptionsBuilder()
    .WithDefaultEndpoint() // Listens on port 1883 without encryption
    .Build();

using var mqttServer = mqttServerFactory.CreateMqttServer(options);

mqttServer.ClientConnectedAsync += e =>
{
    Console.WriteLine($"Client '{e.ClientId}' connected.");
    return Task.CompletedTask;
};

await mqttServer.StartAsync();
```

For hosting the broker inside ASP.NET Core with Kestrel TCP and WebSockets (`/mqtt`), see the [MQTTnet.AspNetCore README](Source/MQTTnet.AspnetCore/README.md) and [ASP.NET Core samples](Samples/Server/Server_ASP_NET_Samples.cs).

## Documentation & Samples

Full guides, broker interoperability recipes, v4-to-v5 migration instructions, and the generated API reference are available at **[dotnet.github.io/MQTTnet](https://dotnet.github.io/MQTTnet/)**:

* **[Getting Started](https://dotnet.github.io/MQTTnet/articles/getting-started.html)** · **[API Reference](https://dotnet.github.io/MQTTnet/api/index.html)** · **[Migrating from v4 to v5](https://dotnet.github.io/MQTTnet/articles/migration/migrating-from-v4-to-v5.html)**

Runnable samples for common scenarios are also included in the [Samples](Samples) directory:

* **Client:** [Connecting & Reconnecting](Samples/Client/Client_Connection_Samples.cs) · [Publishing & QoS](Samples/Client/Client_Publish_Samples.cs) · [Subscribing](Samples/Client/Client_Subscribe_Samples.cs) · [Topic Templates](Samples/Client/Client_Subscribe_TopicTemplate_Samples.cs) · [SOCKS5 Proxy](Samples/Client/Client_Socks5_Samples.cs)
* **Server (Broker):** [Simple Broker](Samples/Server/Server_Simple_Samples.cs) · [ASP.NET Core & WebSockets](Samples/Server/Server_ASP_NET_Samples.cs) · [TLS / Certificates](Samples/Server/Server_TLS_Samples.cs) · [Message Interception](Samples/Server/Server_Intercepting_Samples.cs) · [Retained Messages](Samples/Server/Server_Retained_Messages_Samples.cs)
* **RPC:** [Request/Response over MQTT](Samples/RpcClient/RpcClient_Samples.cs)
* **Release Notes:** [Source/ReleaseNotes.md](Source/ReleaseNotes.md)

### Upgrading from v4 to v5

* MQTTnet v5 targets **.NET 8** and **.NET 10** (for legacy `.NET Framework` / `.NET Standard` targets, use the `4.x` release line).
* Client and server factories were split into `MqttClientFactory` and `MqttServerFactory` (replacing `MqttFactory`).
* `ManagedMqttClient` was removed in v5; see the [reconnect samples](Samples/Client/Client_Connection_Samples.cs) for handling automatic reconnections with the regular client.

## Community & Contributing

* **Questions & Ideas:** Join [GitHub Discussions](https://github.com/dotnet/MQTTnet/discussions)
* **Bug Reports & Feature Requests:** Open an issue in [GitHub Issues](https://github.com/dotnet/MQTTnet/issues)
* **Contributing:** See [CONTRIBUTING.md](CONTRIBUTING.md)
* **Security:** To report a vulnerability privately, see [SECURITY.md](SECURITY.md)

## Code of Conduct

This project has adopted the code of conduct defined by the Contributor Covenant to clarify expected behavior in our
community. For more information, see [CODE-OF-CONDUCT.md](CODE-OF-CONDUCT.md) and the
[.NET Foundation Code of Conduct](https://dotnetfoundation.org/code-of-conduct).

## .NET Foundation

This project is supported by the [.NET Foundation](https://dotnetfoundation.org).
