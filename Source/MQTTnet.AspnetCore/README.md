# MQTTnet.AspNetCore

Hosts the MQTTnet server in ASP.NET Core. Clients connect over MQTT on TCP through a Kestrel endpoint or over
WebSockets through a mapped route.

## Example

```csharp
using MQTTnet.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(o =>
{
    o.ListenAnyIP(1883, l => l.UseMqtt()); // MQTT over TCP
    o.ListenAnyIP(5000); // HTTP, MQTT over WebSockets on /mqtt
});

builder.Services.AddHostedMqttServer(o => o.WithoutDefaultEndpoint());
builder.Services.AddMqttConnectionHandler();
builder.Services.AddConnections();

var app = builder.Build();

app.MapMqtt("/mqtt");

app.UseMqttServer(server =>
{
    server.ClientConnectedAsync += e =>
    {
        Console.WriteLine($"Client '{e.ClientId}' connected.");
        return Task.CompletedTask;
    };
});

app.Run();
```

Attach event handlers in `UseMqttServer`. Inject `MqttServer` to use the server elsewhere, e.g. to publish messages.

## Documentation

See the [ASP.NET Core sample](https://github.com/dotnet/MQTTnet/blob/master/Samples/Server/Server_ASP_NET_Samples.cs).
Source code, issues and release notes are at [github.com/dotnet/MQTTnet](https://github.com/dotnet/MQTTnet).
