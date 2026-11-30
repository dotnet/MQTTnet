# MQTTnet.Extensions.Rpc

Request/response calls over MQTT for [MQTTnet](https://www.nuget.org/packages/MQTTnet). The RPC client publishes a
request and waits for the matching response. Request and response are correlated through the topic.

## Example

```csharp
using MQTTnet;
using MQTTnet.Extensions.Rpc;
using MQTTnet.Protocol;

var mqttFactory = new MqttClientFactory();
using var mqttClient = mqttFactory.CreateMqttClient();

await mqttClient.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("broker.hivemq.com").Build());

using var mqttRpcClient = mqttFactory.CreateMqttRpcClient(mqttClient);

// Throws an exception if no response arrives within the timeout.
var response = await mqttRpcClient.ExecuteAsync(TimeSpan.FromSeconds(2), "ping", "", MqttQualityOfServiceLevel.AtMostOnce);
```

The request is published to `MQTTnet.RPC/<id>/ping`. The receiver subscribes to `MQTTnet.RPC/+/ping` and publishes the
response to the request topic with `/response` appended.

## Documentation

See the [RPC sample](https://github.com/dotnet/MQTTnet/blob/master/Samples/RpcClient/RpcClient_Samples.cs). Source code,
issues and release notes are at [github.com/dotnet/MQTTnet](https://github.com/dotnet/MQTTnet).
