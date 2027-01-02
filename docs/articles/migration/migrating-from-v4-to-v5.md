---
title: "Migrating from MQTTnet v4 to v5"
description: "Step-by-step upgrade guide from MQTTnet v4 to v5: replacing MqttFactory with MqttClientFactory and MqttServerFactory, replacing ManagedMqttClient, and .NET 8/10 changes."
---

# Migrating from MQTTnet v4 to v5

MQTTnet v5 modernizes the library for **.NET 8** and **.NET 10**, adds full **NativeAOT** compatibility, reduces allocations, and simplifies the API surface. This guide highlights the key breaking changes when upgrading from v4.

## 1. Target Frameworks

- **MQTTnet v5** targets **`net8.0`** and **`net10.0`**.
- Legacy `.NET Framework` and `.NET Standard` targets were dropped in v5. If your application must stay on `.NET Framework` or `.NET Standard`, remain on the **`4.x`** release line (which continues to receive critical security fixes).

## 2. `MqttFactory` Split into `MqttClientFactory` and `MqttServerFactory`

The combined `MqttFactory` class was split into focused factories so client-only applications do not pull in server concerns:

```csharp
// v4 (removed)
// var factory = new MqttFactory();
// var client = factory.CreateMqttClient();
// var server = factory.CreateMqttServer(serverOptions);

// v5
var clientFactory = new MqttClientFactory();
using var client = clientFactory.CreateMqttClient();

var serverFactory = new MqttServerFactory();
using var server = serverFactory.CreateMqttServer(serverOptions);
```

## 3. `ManagedMqttClient` Was Removed

`MQTTnet.Extensions.ManagedClient` (`IManagedMqttClient`) was removed in v5.

- For **automatic reconnections**, use the standard `IMqttClient` with a background monitor loop calling `TryPingAsync()` / `ConnectAsync()` or the `DisconnectedAsync` event. See [Reconnecting & Resilience](../client/reconnecting.md).
- For **guaranteed message delivery across outages**, persist outgoing messages in your own storage/outbox until `PublishAsync` returns `IsSuccess == true`, then replay unsent messages after reconnecting.

## 4. Separate NuGet Packages for Client & Server

Ensure you reference the packages that match your role:

- `MQTTnet` — Client library only
- `MQTTnet.Server` — Embedded MQTT broker
- `MQTTnet.AspNetCore` — ASP.NET Core hosting (Kestrel TCP + WebSockets + `UseProxyProtocol()`)

## 5. Payload Access (`ReadOnlySequence<byte>`)

`MqttApplicationMessage.Payload` uses `ReadOnlySequence<byte>` to avoid unnecessary byte-array allocations on hot paths.

- To read a UTF-8 string payload cleanly, use `e.ApplicationMessage.ConvertPayloadToString()`.
- To obtain a contiguous `byte[]`, use `System.Buffers.BuffersExtensions.ToArray(e.ApplicationMessage.Payload)`.

## 6. Persistent Sessions in MQTT 5.0

When connecting with `MqttProtocolVersion.V500`, setting `WithCleanSession(false)` alone no longer retains a session across disconnects. Also set a non-zero `WithSessionExpiryInterval(...)`. See [Persistent Sessions (MQTT 5)](../client/persistent-sessions.md).

## 7. Default TLS Certificate Validation

In v5, default TLS validation enforces options consistently: `IgnoreCertificateChainErrors` alone does not accept certificates with chain errors unless `AllowUntrustedCertificates` is also enabled, and custom CA chains should be supplied via `WithTrustChain(...)`.
