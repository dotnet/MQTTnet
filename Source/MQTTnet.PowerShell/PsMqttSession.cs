// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Text;
using System.Threading.Channels;

namespace MQTTnet.PowerShell;

public sealed class PsMqttSession : IDisposable
{
    const int MaxPendingMessages = 10000;

    readonly IMqttClient _client;

    // Keeps the messages which arrive between two calls of Receive-MqttMessage. The size is limited
    // because nobody reads them when only event handlers are used.
    readonly Channel<PsMqttMessage> _pendingMessages = System.Threading.Channels.Channel.CreateBounded<PsMqttMessage>(
        new BoundedChannelOptions(MaxPendingMessages) { FullMode = BoundedChannelFullMode.DropOldest });

    public PsMqttSession()
    {
        var factory = new MqttClientFactory();
        _client = factory.CreateMqttClient();

        _client.ApplicationMessageReceivedAsync += e =>
        {
            var message = new PsMqttMessage
            {
                Topic = e.ApplicationMessage.Topic,
                Payload = Encoding.UTF8.GetString(e.ApplicationMessage.Payload),
                RawPayload = e.ApplicationMessage.Payload.ToArray(),
                UserProperties = e.ApplicationMessage.UserProperties,
                QoS = (int)e.ApplicationMessage.QualityOfServiceLevel,
                ContentType = e.ApplicationMessage.ContentType,
                Retain = e.ApplicationMessage.Retain,
                ResponseTopic = e.ApplicationMessage.ResponseTopic
            };

            _pendingMessages.Writer.TryWrite(message);
            MessageReceived?.Invoke(this, message);

            return Task.CompletedTask;
        };
    }

    public event EventHandler<PsMqttMessage>? MessageReceived;

    public void Dispose()
    {
        _client.Dispose();
    }

    internal ValueTask<PsMqttMessage> ReceiveAsync(CancellationToken cancellationToken)
    {
        return _pendingMessages.Reader.ReadAsync(cancellationToken);
    }

    public IMqttClient GetClient()
    {
        return _client;
    }
}