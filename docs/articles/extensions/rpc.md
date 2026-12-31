---
title: MQTT Request/Response (RPC) in C# with MQTTnet.Extensions.Rpc
description: Execute synchronous-style request/response remote procedure calls (RPC) over MQTT in .NET with configurable timeouts using MQTTnet.Extensions.Rpc.
---

# RPC (Request/Response over MQTT)

`MQTTnet.Extensions.Rpc` adds a lightweight request/response pattern on top of a regular `IMqttClient`. The RPC client publishes a request to a correlated topic and awaits the matching response within a configurable timeout.

## Install

```bash
dotnet add package MQTTnet.Extensions.Rpc
```

## Sending an RPC Request

```csharp
using MQTTnet;
using MQTTnet.Extensions.Rpc;
using MQTTnet.Protocol;

var mqttFactory = new MqttClientFactory();
using var mqttClient = mqttFactory.CreateMqttClient();

var options = new MqttClientOptionsBuilder()
    .WithTcpServer("broker.hivemq.com", 1883)
    .Build();

await mqttClient.ConnectAsync(options, CancellationToken.None);

using var mqttRpcClient = mqttFactory.CreateMqttRpcClient(mqttClient);

// Throws an exception if no response arrives within 2 seconds.
byte[] response = await mqttRpcClient.ExecuteAsync(
    TimeSpan.FromSeconds(2),
    methodName: "ping",
    payload: "",
    MqttQualityOfServiceLevel.AtMostOnce);
```

## Topic Convention for Responders

1. The caller publishes requests to `MQTTnet.RPC/<request-id>/<method-name>`.
2. The responding device or service subscribes to `MQTTnet.RPC/+/<method-name>` (e.g., `MQTTnet.RPC/+/deviceA.ping`).
3. The responder publishes its reply to `<request-topic>/response` with `Retain = false`.

Method names may contain `.` or `_` (for example, `deviceA.getTemperature`), but must **not** contain MQTT wildcard or separator characters (`/`, `+`, `#`).

## Full Runnable Sample

See [Samples/RpcClient/RpcClient_Samples.cs](https://github.com/dotnet/MQTTnet/blob/master/Samples/RpcClient/RpcClient_Samples.cs) (includes an embedded C/ESP8266 responder example).
