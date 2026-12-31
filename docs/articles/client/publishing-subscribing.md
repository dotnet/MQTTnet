---
title: Publishing & Subscribing with MQTTnet in C#
description: Publish and subscribe to MQTT topics in C# using MQTTnet v5, including QoS 0/1/2 delivery guarantees, retained messages, wildcards, and MQTT 5.0 user properties.
---

# Publishing & Subscribing

MQTTnet uses builders (`MqttApplicationMessageBuilder`, `MqttClientSubscribeOptionsBuilder`) so your code stays readable and resilient across library updates.

## Publishing Messages

### Quick String Publish

```csharp
await mqttClient.PublishStringAsync("samples/temperature/living_room", "21.5");
```

### Full Control with `MqttApplicationMessageBuilder`

Use `MqttApplicationMessageBuilder` to configure QoS, retain flags, content types, response topics, and MQTT 5.0 user properties:

```csharp
using MQTTnet;
using MQTTnet.Protocol;

var message = new MqttApplicationMessageBuilder()
    .WithTopic("factory/line1/sensor42/telemetry")
    .WithPayload("""{"temperature":21.5,"unit":"C"}""")
    .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
    .WithRetainFlag(true)
    .WithContentType("application/json")
    .WithPayloadFormatIndicator(MqttPayloadFormatIndicator.CharacterData)
    .WithUserProperty("site", "plant-a")
    .Build();

var publishResult = await mqttClient.PublishAsync(message, CancellationToken.None);
if (!publishResult.IsSuccess)
{
    Console.WriteLine($"Publish failed: {publishResult.ReasonCode}");
}
```

### QoS 1 and QoS 2 Delivery Semantics

With **QoS 1** (`AtLeastOnce`) and **QoS 2** (`ExactlyOnce`), `PublishAsync` awaits the broker's acknowledgment (`PUBACK` for QoS 1, `PUBREC`/`PUBCOMP` for QoS 2).

MQTTnet intentionally does **not** persist undelivered messages in an internal queue. If a message must survive network outages or process restarts, store it in your application (for example, in a local database or outbox) until `publishResult.IsSuccess` is `true`, and re-publish it after reconnecting.

## Subscribing to Topics

Attach `ApplicationMessageReceivedAsync` **before** connecting so messages already queued in a persistent session are delivered to your handler:

```csharp
using MQTTnet;
using MQTTnet.Protocol;

mqttClient.ApplicationMessageReceivedAsync += e =>
{
    var topic = e.ApplicationMessage.Topic;
    var payload = e.ApplicationMessage.ConvertPayloadToString();
    Console.WriteLine($"[{topic}] {payload}");
    return Task.CompletedTask;
};

await mqttClient.ConnectAsync(options, CancellationToken.None);

var subscribeOptions = mqttFactory.CreateSubscribeOptionsBuilder()
    .WithTopicFilter(f => f
        .WithTopic("factory/+/sensor42/#")
        .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
        .WithNoLocal(true))
    .Build();

var subscribeResult = await mqttClient.SubscribeAsync(subscribeOptions, CancellationToken.None);
if (!subscribeResult.IsSuccess)
{
    Console.WriteLine("One or more topic subscriptions were rejected by the broker.");
}
```

## Topic Wildcards

- `+` matches a **single** topic level (e.g., `sensors/+/temperature`).
- `#` matches **zero or more** remaining topic levels and must appear at the end (e.g., `sensors/#`).

For type-safe topic generation, wildcard filter creation, and parameter extraction, see [Topic Templates (AsyncAPI)](../extensions/topic-template.md).

## Full Runnable Samples

- [Samples/Client/Client_Publish_Samples.cs](https://github.com/dotnet/MQTTnet/blob/master/Samples/Client/Client_Publish_Samples.cs)
- [Samples/Client/Client_Subscribe_Samples.cs](https://github.com/dotnet/MQTTnet/blob/master/Samples/Client/Client_Subscribe_Samples.cs)
