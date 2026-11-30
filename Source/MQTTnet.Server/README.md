# MQTTnet.Server

The MQTT server (broker) of MQTTnet. It supports MQTT 3.1.0, 3.1.1 and 5.0.0 over TCP and TLS.
To host the server in ASP.NET Core or to accept MQTT over WebSockets, use
[MQTTnet.AspNetCore](https://www.nuget.org/packages/MQTTnet.AspNetCore).

## Example

```csharp
using MQTTnet.Server;

var mqttServerFactory = new MqttServerFactory();

// The default endpoint listens on port 1883 without encryption.
var mqttServerOptions = new MqttServerOptionsBuilder()
    .WithDefaultEndpoint()
    .Build();

using var mqttServer = mqttServerFactory.CreateMqttServer(mqttServerOptions);

mqttServer.ClientConnectedAsync += e =>
{
    Console.WriteLine($"Client '{e.ClientId}' connected.");
    return Task.CompletedTask;
};

await mqttServer.StartAsync();
```

## Documentation

More examples (TLS, validating connections, intercepting messages, retained messages) are in the
[server samples](https://github.com/dotnet/MQTTnet/tree/master/Samples/Server). Source code, issues and release notes
are at [github.com/dotnet/MQTTnet](https://github.com/dotnet/MQTTnet).
