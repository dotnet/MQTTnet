---
title: Embedded MQTT Broker (Server) in C# with MQTTnet.Server
description: Build a standalone embedded MQTT 3.1.1 / 5.0 broker in .NET using MQTTnet.Server with TLS, client authentication, subscription validation, and message interception.
---

# Embedded MQTT Broker (`MQTTnet.Server`)

`MQTTnet.Server` lets you embed a high-performance MQTT 3.1.0, 3.1.1, and 5.0 broker directly inside any .NET application—no external broker daemon required.

## Install

```bash
dotnet add package MQTTnet.Server
```

## Minimal Broker

For security reasons, the unencrypted default TCP endpoint (port `1883`) is disabled unless explicitly enabled with `WithDefaultEndpoint()`:

```csharp
using MQTTnet.Server;

var mqttServerFactory = new MqttServerFactory();

var options = new MqttServerOptionsBuilder()
    .WithDefaultEndpoint()
    .Build();

using var mqttServer = mqttServerFactory.CreateMqttServer(options);

mqttServer.ClientConnectedAsync += e =>
{
    Console.WriteLine($"Client '{e.ClientId}' connected from {e.RemoteEndPoint}.");
    return Task.CompletedTask;
};

await mqttServer.StartAsync();
```

## Authenticating Clients (`ValidatingConnectionAsync`)

Attach `ValidatingConnectionAsync` **before** calling `StartAsync()` to verify client IDs, usernames, passwords, or client certificates:

```csharp
using MQTTnet.Protocol;

mqttServer.ValidatingConnectionAsync += e =>
{
    if (string.IsNullOrWhiteSpace(e.ClientId))
    {
        e.ReasonCode = MqttConnectReasonCode.ClientIdentifierNotValid;
        return Task.CompletedTask;
    }

    if (e.UserName != "device-user" || e.Password != "secret")
    {
        e.ReasonCode = MqttConnectReasonCode.BadUserNameOrPassword;
        return Task.CompletedTask;
    }

    return Task.CompletedTask;
};
```

## Authorizing Subscriptions & Intercepting Messages

You can inspect, transform, or reject incoming publishes and subscriptions:

```csharp
using MQTTnet.Protocol;

// Deny subscribing to the root '#' wildcard
mqttServer.InterceptingSubscriptionAsync += e =>
{
    if (e.TopicFilter.Topic == "#")
    {
        e.Response.ReasonCode = MqttSubscribeReasonCode.NotAuthorized;
    }

    return Task.CompletedTask;
};

// Inspect or transform published messages before delivery
mqttServer.InterceptingPublishAsync += e =>
{
    Console.WriteLine($"Client '{e.ClientId}' published to '{e.ApplicationMessage.Topic}'.");
    return Task.CompletedTask;
};
```

## Publishing Directly from the Broker

The broker can inject messages directly without running a loopback MQTT client:

```csharp
using MQTTnet;
using MQTTnet.Server;

var message = new MqttApplicationMessageBuilder()
    .WithTopic("system/status")
    .WithPayload("online")
    .Build();

await mqttServer.InjectApplicationMessage(
    new InjectedMqttApplicationMessage(message)
    {
        SenderClientId = "broker"
    });
```

## Enabling TLS on the Broker

Configure an encrypted endpoint (port `8883` by default) with an `X509Certificate2`:

```csharp
using System.Security.Cryptography.X509Certificates;

var certificate = X509CertificateLoader.LoadPkcs12FromFile("broker.pfx", "pfx-password");

var options = new MqttServerOptionsBuilder()
    .WithEncryptedEndpoint()
    .WithEncryptionCertificate(certificate)
    .Build();
```

## Full Runnable Samples

- [Samples/Server/Server_Simple_Samples.cs](https://github.com/dotnet/MQTTnet/blob/master/Samples/Server/Server_Simple_Samples.cs)
- [Samples/Server/Server_TLS_Samples.cs](https://github.com/dotnet/MQTTnet/blob/master/Samples/Server/Server_TLS_Samples.cs)
- [Samples/Server/Server_Intercepting_Samples.cs](https://github.com/dotnet/MQTTnet/blob/master/Samples/Server/Server_Intercepting_Samples.cs)
