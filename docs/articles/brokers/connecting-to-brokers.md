---
title: Connecting MQTTnet to Mosquitto, HiveMQ, EMQX, Azure IoT Hub & AWS IoT Core
description: Recommended MQTTnet v5 client settings in C# for Eclipse Mosquitto, HiveMQ, EMQX, Microsoft Azure IoT Hub, and AWS IoT Core.
---

# Connecting to Popular MQTT Brokers

MQTTnet implements the official MQTT 3.1.0, 3.1.1, and 5.0 specifications and interoperates with every standards-compliant broker. Below are the recommended settings for the most widely used open-source and cloud brokers.

## Eclipse Mosquitto

Mosquitto supports MQTT 3.1.1 and 5.0 over TCP (`1883`), TLS (`8883`), mTLS (`8884`), and WebSockets.

```csharp
var options = new MqttClientOptionsBuilder()
    .WithTcpServer("broker.example.com", 8883)
    .WithProtocolVersion(MqttProtocolVersion.V500)
    .WithCredentials("username", "password")
    .WithTlsOptions(tls => tls.UseTls())
    .Build();
```

If your Mosquitto instance uses a private CA or requires client certificates, configure `WithTrustChain(...)` and `WithClientCertificates(...)` as shown in [Connecting, TLS & WebSockets](../client/connecting.md).

## HiveMQ & EMQX

Both HiveMQ (Cloud / Self-Hosted) and EMQX fully support MQTT 5.0 over TLS (`8883`) and WebSockets (`wss://.../mqtt`).

```csharp
var options = new MqttClientOptionsBuilder()
    .WithTcpServer("your-cluster.s1.eu.hivemq.cloud", 8883)
    .WithProtocolVersion(MqttProtocolVersion.V500)
    .WithCredentials("username", "password")
    .WithTlsOptions(tls => tls.UseTls())
    .Build();
```

## AWS IoT Core

AWS IoT Core authenticates devices via **mutual TLS (mTLS)** on port `8883` and requires **disabling packet fragmentation** (`WithoutPacketFragmentation()`):

```csharp
using System.Security.Cryptography.X509Certificates;
using MQTTnet;

using var clientCert = X509CertificateLoader.LoadPkcs12FromFile("device.pfx", "password");

var options = new MqttClientOptionsBuilder()
    .WithTcpServer("your-endpoint-ats.iot.eu-central-1.amazonaws.com", 8883)
    .WithClientId("my-aws-thing")
    .WithTlsOptions(tls => tls.WithClientCertificates([clientCert]))
    // Important for AWS IoT Core: send complete MQTT packets without fragmentation
    .WithoutPacketFragmentation()
    .Build();
```

## Microsoft Azure IoT Hub

Azure IoT Hub accepts MQTT 3.1.1 connections over TLS on port `8883` using the device ID as `ClientId`, `<hub-name>.azure-devices.net/<device-id>/?api-version=2021-04-12` as `UserName`, and a SAS token as `Password` (or X.509 client certificates):

```csharp
var options = new MqttClientOptionsBuilder()
    .WithTcpServer("my-hub.azure-devices.net", 8883)
    .WithProtocolVersion(MqttProtocolVersion.V311)
    .WithClientId("my-device-id")
    .WithCredentials(
        "my-hub.azure-devices.net/my-device-id/?api-version=2021-04-12",
        "SharedAccessSignature sr=...")
    .WithTlsOptions(tls => tls.UseTls())
    .Build();
```

> [!TIP]
> Check the broker's documentation for topic naming rules (for example, Azure IoT Hub telemetry topics follow `devices/{device_id}/messages/events/`).
