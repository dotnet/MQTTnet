# MQTTnet

MQTTnet is a high performance .NET library for MQTT based communication. This package contains the MQTT client.
It supports MQTT 3.1.0, 3.1.1 and 5.0.0 over TCP, TLS and WebSockets.

## Example

```csharp
using MQTTnet;

var mqttFactory = new MqttClientFactory();
using var mqttClient = mqttFactory.CreateMqttClient();

var mqttClientOptions = new MqttClientOptionsBuilder()
    .WithTcpServer("broker.hivemq.com")
    .Build();

await mqttClient.ConnectAsync(mqttClientOptions);
await mqttClient.PublishStringAsync("samples/temperature/living_room", "19.5");
```

## Related packages

- [MQTTnet.Server](https://www.nuget.org/packages/MQTTnet.Server): MQTT server (broker)
- [MQTTnet.AspNetCore](https://www.nuget.org/packages/MQTTnet.AspNetCore): hosts the server in ASP.NET Core, including MQTT over WebSockets
- [MQTTnet.Extensions.Rpc](https://www.nuget.org/packages/MQTTnet.Extensions.Rpc): request/response calls over MQTT
- [MQTTnet.Extensions.TopicTemplate](https://www.nuget.org/packages/MQTTnet.Extensions.TopicTemplate): topic templates for routing and dispatch
- [MQTTnet.Extensions.Socks5](https://www.nuget.org/packages/MQTTnet.Extensions.Socks5): connects through a SOCKS5 proxy

## Documentation

More examples are in the [samples](https://github.com/dotnet/MQTTnet/tree/master/Samples). Source code, issues and
release notes are at [github.com/dotnet/MQTTnet](https://github.com/dotnet/MQTTnet).
