---
title: MQTT Topic Templates & Routing in C# (AsyncAPI Mustache Syntax)
description: Use MQTTnet.Extensions.TopicTemplate for type-safe MQTT topic generation, wildcard filter creation, message matching, and parameter extraction in .NET.
---

# Topic Templates (`MQTTnet.Extensions.TopicTemplate`)

`MQTTnet.Extensions.TopicTemplate` provides immutable, AsyncAPI-compatible topic templates using mustache parameter syntax (for example, `app/v1/{deviceId}/telemetry`). It eliminates fragile `string.Format` and `string.Split` logic when generating topics, subscribing to wildcard filters, and extracting parameters from incoming messages.

## Install

```bash
dotnet add package MQTTnet.Extensions.TopicTemplate
```

## Defining, Subscribing, Publishing, and Matching

```csharp
using MQTTnet;
using MQTTnet.Extensions.TopicTemplate;

// Define an immutable template once
var template = new MqttTopicTemplate("app/v1/{deviceId}/telemetry");

// 1. Build a topic filter — unbound parameters automatically become '+' wildcards
var filter = new MqttTopicFilterBuilder()
    .WithTopicTemplate(template) // Topic: "app/v1/+/telemetry"
    .WithAtLeastOnceQoS()
    .Build();

// 2. Bind parameters safely (rejects '/', '+', or '#' inside parameter values)
var concreteTopic = template.WithParameter("deviceId", "sensor-42");

// 3. Publish using the bound template (throws if any parameter was left unbound)
var message = new MqttApplicationMessageBuilder()
    .WithTopicTemplate(concreteTopic) // Topic: "app/v1/sensor-42/telemetry"
    .WithPayload("21.5")
    .Build();

// 4. Match incoming messages and extract parameter values
if (message.MatchesTopicTemplate(template))
{
    var deviceId = template.ParseParameter(message.Topic, "deviceId");
    Console.WriteLine($"Telemetry from {deviceId}");
}
```

## Key Benefits

- **Parameter safety:** Prevents accidental topic injection caused by unescaped `/`, `+`, or `#` characters.
- **Compile-time / fail-fast validation:** Publishing with an unbound template throws immediately instead of sending a malformed topic.
- **AsyncAPI aligned:** Uses the standard `{parameter}` channel address format defined by AsyncAPI.

## Full Runnable Samples

- [Samples/Client/Client_Subscribe_TopicTemplate_Samples.cs](https://github.com/dotnet/MQTTnet/blob/master/Samples/Client/Client_Subscribe_TopicTemplate_Samples.cs)
- [Source/MQTTnet.Extensions.TopicTemplate/README.md](https://github.com/dotnet/MQTTnet/blob/master/Source/MQTTnet.Extensions.TopicTemplate/README.md)
