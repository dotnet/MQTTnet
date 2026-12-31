---
title: Connecting an MQTT Client in C# — TCP, TLS/mTLS & WebSockets
description: Connect an MQTTnet client in C# over TCP, TLS, mutual TLS (client certificates), custom CA chains, and WebSockets using MQTT 3.1.1 or MQTT 5.0.
---

# Connecting, TLS & WebSockets

`MqttClientOptionsBuilder` provides a fluent API for configuring TCP, TLS/mTLS, WebSockets, protocol versions, credentials, timeouts, and clean disconnects.

## TCP & MQTT 5.0

```csharp
using MQTTnet;
using MQTTnet.Formatter;

var mqttFactory = new MqttClientFactory();
using var mqttClient = mqttFactory.CreateMqttClient();

var options = new MqttClientOptionsBuilder()
    .WithTcpServer("broker.hivemq.com", 1883)
    .WithClientId("my-dotnet-client")
    .WithCredentials("username", "password")
    .WithProtocolVersion(MqttProtocolVersion.V500)
    .Build();

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var connectResult = await mqttClient.ConnectAsync(options, timeout.Token);

Console.WriteLine($"Connected: {connectResult.ResultCode}");
```

## TLS with a Custom CA Chain

By default, TLS validates the broker's certificate against the operating system trust store. When connecting to a broker signed by a private or custom CA, supply the trust chain via `WithTrustChain`:

```csharp
using System.Security.Cryptography.X509Certificates;
using MQTTnet;

var caChain = new X509Certificate2Collection();
caChain.ImportFromPemFile("ca.crt");

var options = new MqttClientOptionsBuilder()
    .WithTcpServer("broker.internal.example", 8883)
    .WithTlsOptions(tls => tls.WithTrustChain(caChain))
    .Build();
```

> [!WARNING]
> Avoid returning `true` unconditionally in `WithCertificateValidationHandler` in production. Use `WithTrustChain` or validate specific expected certificates instead.

## Mutual TLS (mTLS) with Client Certificates

Pass client certificates using `WithClientCertificates`:

```csharp
using System.Security.Cryptography.X509Certificates;
using MQTTnet;

using var pemCert = X509Certificate2.CreateFromPemFile("client.crt", "client.key");

// On Windows, SChannel requires exporting/importing PEM-loaded private keys via PFX.
// Linux and macOS can pass pemCert directly.
using var clientCert = X509CertificateLoader.LoadPkcs12(
    pemCert.Export(X509ContentType.Pfx),
    password: null);

var options = new MqttClientOptionsBuilder()
    .WithTcpServer("test.mosquitto.org", 8884)
    .WithTlsOptions(tls => tls
        .WithClientCertificates([clientCert])
        .WithTrustChain(caChain))
    .Build();
```

### Automatic Certificate Rotation

For long-lived clients whose certificates rotate at runtime, implement `IMqttClientCertificatesProvider` and pass it to `WithClientCertificatesProvider(...)`. MQTTnet invokes the provider on every connect and reconnect attempt so renewed certificates are picked up without rebuilding `MqttClientOptions`.

## Connecting over WebSockets

Use `WithWebSocketServer` to connect to an MQTT broker exposed over HTTP/HTTPS WebSockets (`ws://` or `wss://`):

```csharp
var options = new MqttClientOptionsBuilder()
    .WithWebSocketServer(o => o.WithUri("wss://broker.hivemq.com:8884/mqtt"))
    .Build();
```

For plain (unencrypted) WebSockets during local development:

```csharp
var options = new MqttClientOptionsBuilder()
    .WithWebSocketServer(o => o.WithUri("ws://localhost:5000/mqtt"))
    .Build();
```

## Clean Disconnect

Send a clean MQTT `DISCONNECT` packet before disposing the client so the broker does not publish the client's Will message:

```csharp
var disconnectOptions = mqttFactory.CreateClientDisconnectOptionsBuilder()
    .WithReason(MqttClientDisconnectOptionsReason.NormalDisconnection)
    .Build();

await mqttClient.DisconnectAsync(disconnectOptions, CancellationToken.None);
```

## Full Runnable Samples

See [Samples/Client/Client_Connection_Samples.cs](https://github.com/dotnet/MQTTnet/blob/master/Samples/Client/Client_Connection_Samples.cs) for complete examples including enhanced MQTT 5.0 authentication, TLS 1.2 pinning, certificate error inspection, and pings.
