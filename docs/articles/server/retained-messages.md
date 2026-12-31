---
title: Persisting Retained Messages in MQTTnet.Server
description: Load, persist, and clear MQTT retained messages across broker restarts in C# using LoadingRetainedMessageAsync, RetainedMessageChangedAsync, and RetainedMessagesClearedAsync.
---

# Retained Messages & Persistence

`MQTTnet.Server` keeps retained messages in memory by default. To survive broker restarts, hook into three lifecycle events on `MqttServer`:

- `LoadingRetainedMessageAsync` — invoked when the broker starts to populate initial retained messages.
- `RetainedMessageChangedAsync` — invoked whenever a retained message is added, updated, or deleted.
- `RetainedMessagesClearedAsync` — invoked when all retained messages are cleared via the server API.

## Persisting to Storage

```csharp
using System.Text.Json;
using MQTTnet.Server;

var storePath = Path.Combine(AppContext.BaseDirectory, "retained-messages.json");

var mqttServerFactory = new MqttServerFactory();
var options = mqttServerFactory.CreateServerOptionsBuilder()
    .WithDefaultEndpoint()
    .Build();

using var server = mqttServerFactory.CreateMqttServer(options);

server.LoadingRetainedMessageAsync += async e =>
{
    if (!File.Exists(storePath))
    {
        return;
    }

    await using var stream = File.OpenRead(storePath);
    var models = await JsonSerializer.DeserializeAsync<List<MyRetainedMessageModel>>(stream);
    if (models is not null)
    {
        e.LoadedRetainedMessages = models.Select(m => m.ToApplicationMessage()).ToList();
    }
};

server.RetainedMessageChangedAsync += async e =>
{
    // e.StoredRetainedMessages holds the full snapshot;
    // e.ChangedRetainedMessage holds only the message that changed.
    var models = e.StoredRetainedMessages.Select(MyRetainedMessageModel.Create);
    var bytes = JsonSerializer.SerializeToUtf8Bytes(models);
    await File.WriteAllBytesAsync(storePath, bytes);
};

server.RetainedMessagesClearedAsync += _ =>
{
    if (File.Exists(storePath))
    {
        File.Delete(storePath);
    }

    return Task.CompletedTask;
};

await server.StartAsync();
```

> [!NOTE]
> Use a dedicated DTO (such as `MyRetainedMessageModel`) instead of serializing `MqttApplicationMessage` directly, because `MqttApplicationMessage.Payload` is a `ReadOnlySequence<byte>` and `MqttUserProperty` contains buffer-backed values.

## Full Runnable Sample

See the complete DTO and file persistence implementation in [Samples/Server/Server_Retained_Messages_Samples.cs](https://github.com/dotnet/MQTTnet/blob/master/Samples/Server/Server_Retained_Messages_Samples.cs).
