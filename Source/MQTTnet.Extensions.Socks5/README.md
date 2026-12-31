# MQTTnet.Extensions.Socks5

Connects the [MQTTnet](https://www.nuget.org/packages/MQTTnet) client through a SOCKS5 proxy (RFC 1928), optionally
with username/password authentication (RFC 1929). TLS to the broker works through the proxy as well.

## Example

```csharp
using MQTTnet;
using MQTTnet.Extensions.Socks5;

var mqttFactory = new MqttClientFactory();
using var mqttClient = mqttFactory.CreateMqttClient();

var mqttClientOptions = new MqttClientOptionsBuilder()
    .WithTcpServer("broker.internal.example", 1883)
    .WithSocks5Proxy(socks => socks
        .WithHost("proxy.example.com")
        .WithPort(1080)
        .WithCredentials("user", "password"))
    .Build();

await mqttClient.ConnectAsync(mqttClientOptions);
```

By default the proxy resolves the broker host name.

## Documentation

See the [SOCKS5 samples](https://github.com/dotnet/MQTTnet/blob/master/Samples/Client/Client_Socks5_Samples.cs).
Source code, issues and release notes are at [github.com/dotnet/MQTTnet](https://github.com/dotnet/MQTTnet).
