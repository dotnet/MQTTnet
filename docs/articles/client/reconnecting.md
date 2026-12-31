---
title: Auto-Reconnect & Connection Resilience in MQTTnet v5
description: How to implement reliable automatic reconnection in MQTTnet v5 after the removal of ManagedMqttClient, using background timer loops or DisconnectedAsync.
---

# Reconnecting & Resilience

`ManagedMqttClient` (`MQTTnet.Extensions.ManagedClient`) was removed in **MQTTnet v5**. Instead of hiding reconnect and buffering behavior inside a complex wrapper, v5 gives you full control over retry backoff, cancellation, re-subscription, and outbox persistence with the standard `IMqttClient`.

## Recommended Approach: Background Monitor Loop

Running a dedicated background task (for example, inside an ASP.NET Core `BackgroundService`) avoids re-entrancy issues and handles both the **initial connect** and **subsequent reconnects** uniformly:

```csharp
using MQTTnet;

public sealed class MqttWorker(
    IMqttClient mqttClient,
    MqttClientOptions options,
    ILogger<MqttWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        mqttClient.ApplicationMessageReceivedAsync += e =>
        {
            logger.LogInformation("Message on {Topic}: {Payload}",
                e.ApplicationMessage.Topic,
                e.ApplicationMessage.ConvertPayloadToString());
            return Task.CompletedTask;
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await mqttClient.TryPingAsync(stoppingToken))
                {
                    await mqttClient.ConnectAsync(options, stoppingToken);

                    // Re-subscribe after connecting when using a clean session.
                    await mqttClient.SubscribeAsync("devices/+/telemetry", cancellationToken: stoppingToken);

                    logger.LogInformation("MQTT client connected and subscribed.");
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "MQTT connection failed; retrying in 5 seconds.");
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }

        if (mqttClient.IsConnected)
        {
            await mqttClient.DisconnectAsync(cancellationToken: CancellationToken.None);
        }
    }
}
```

### Why `TryPingAsync`?

`TryPingAsync` actively probes the broker connection rather than relying solely on local socket state, which helps detect half-open TCP connections quickly.

## Alternative: `DisconnectedAsync` Event

For simple console tools, you can also trigger reconnection from `DisconnectedAsync`. Be careful to add a delay/backoff and avoid blocking the event dispatcher if other handlers depend on it:

```csharp
mqttClient.DisconnectedAsync += async e =>
{
    if (e.ClientWasConnected)
    {
        await Task.Delay(TimeSpan.FromSeconds(5));
        await mqttClient.ConnectAsync(options, CancellationToken.None);
    }
};
```

> [!TIP]
> For production services, prefer the **background monitor loop** pattern above—it handles initial startup failures cleanly, supports structured cancellation (`CancellationToken`), and avoids deadlock risks inside event callbacks.

## Preserving Subscriptions Across Reconnects

If your broker supports persistent sessions and you want to keep subscriptions and queued QoS 1/2 messages while disconnected, see [Persistent Sessions (MQTT 5)](persistent-sessions.md).

## Full Runnable Samples

See `Reconnect_Using_Timer` and `Reconnect_Using_Event` in [Samples/Client/Client_Connection_Samples.cs](https://github.com/dotnet/MQTTnet/blob/master/Samples/Client/Client_Connection_Samples.cs).
