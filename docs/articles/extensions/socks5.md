---
title: Connect an MQTTnet Client Through a SOCKS5 Proxy in C#
description: Tunnel MQTTnet TCP and TLS connections through a SOCKS5 proxy (RFC 1928 / RFC 1929) with optional username/password authentication and remote DNS resolution.
---

# SOCKS5 Proxy (`MQTTnet.Extensions.Socks5`)

`MQTTnet.Extensions.Socks5` tunnels MQTTnet TCP and TLS client connections through a SOCKS5 proxy (RFC 1928), with optional username/password authentication (RFC 1929).

## Install

```bash
dotnet add package MQTTnet.Extensions.Socks5
```

## Connecting with TLS Through an Authenticated SOCKS5 Proxy

TLS is layered on top of the SOCKS5 tunnel—SNI and certificate validation use the **broker** hostname, not the proxy hostname. By default, DNS resolution happens on the proxy (`WithResolveDnsRemotely(true)`), which lets clients reach brokers whose hostnames are only resolvable inside the proxy's network.

```csharp
using MQTTnet;
using MQTTnet.Extensions.Socks5;

var mqttFactory = new MqttClientFactory();
using var mqttClient = mqttFactory.CreateMqttClient();

var options = new MqttClientOptionsBuilder()
    .WithTcpServer("broker.internal.example", 8883)
    .WithTlsOptions(tls => tls
        .WithTargetHost("broker.internal.example"))
    .WithSocks5Proxy(socks => socks
        .WithHost("proxy.example.com")
        .WithPort(1080)
        .WithCredentials("proxy-user", "proxy-password")
        .WithResolveDnsRemotely(true)
        .WithHandshakeTimeout(TimeSpan.FromSeconds(10)))
    .Build();

await mqttClient.ConnectAsync(options, CancellationToken.None);
```

## Full Runnable Sample

See [Samples/Client/Client_Socks5_Samples.cs](https://github.com/dotnet/MQTTnet/blob/master/Samples/Client/Client_Socks5_Samples.cs).
