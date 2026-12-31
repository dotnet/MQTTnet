---
title: Persistent Sessions in MQTT 5.0 with MQTTnet
description: Configure CleanStart, ClientId, and SessionExpiryInterval in MQTTnet v5 so brokers retain subscriptions and queue QoS 1/2 messages across disconnects.
---

# Persistent Sessions (MQTT 5)

Persistent sessions allow an MQTT broker to remember a client's subscriptions and queue QoS 1 / QoS 2 messages while the client is temporarily offline.

## MQTT 5.0 Requirement: `SessionExpiryInterval`

In **MQTT 3.1.1**, setting `WithCleanSession(false)` with a stable `ClientId` was enough to keep a session alive.

In **MQTT 5.0**, `CleanStart` alone is **not** sufficient—the default `SessionExpiryInterval` is `0`, which tells the broker to delete the session immediately when the client disconnects. To keep a session alive in MQTT 5.0, set **all three**:

1. A stable, unique `ClientId` (`WithClientId(...)`).
2. `WithCleanSession(false)` (sets MQTT 5 `CleanStart = false`).
3. A non-zero `WithSessionExpiryInterval(...)` in seconds (or `uint.MaxValue` / `0xFFFFFFFF` for "never expire").

```csharp
using MQTTnet;
using MQTTnet.Formatter;

var mqttFactory = new MqttClientFactory();
using var mqttClient = mqttFactory.CreateMqttClient();

var options = new MqttClientOptionsBuilder()
    .WithTcpServer("broker.hivemq.com", 1883)
    .WithProtocolVersion(MqttProtocolVersion.V500)
    .WithClientId("gateway-plant-a-01")
    .WithCleanSession(false)
    .WithSessionExpiryInterval(3600) // Keep session for 1 hour after disconnect
    .Build();

// Attach the message handler BEFORE ConnectAsync so queued messages are captured immediately.
mqttClient.ApplicationMessageReceivedAsync += e =>
{
    Console.WriteLine($"[{e.ApplicationMessage.Topic}] {e.ApplicationMessage.ConvertPayloadToString()}");
    return Task.CompletedTask;
};

var result = await mqttClient.ConnectAsync(options, CancellationToken.None);

if (!result.IsSessionPresent)
{
    // First connect or previous session expired — (re-)establish subscriptions.
    await mqttClient.SubscribeAsync("commands/gateway-plant-a-01/#");
}
```

## Checking `IsSessionPresent`

Always inspect `result.IsSessionPresent` on the `CONNACK` response:

- `true`: The broker restored your previous session and subscriptions.
- `false`: The broker created a new session (first connect, session expired, or broker restarted without persistent state), so your client must subscribe again.

## Disconnecting Without Destroying the Session

When calling `DisconnectAsync`, the session expiry interval from `CONNECT` applies unless you override it on `MqttClientDisconnectOptionsBuilder.WithSessionExpiryInterval(...)`.
