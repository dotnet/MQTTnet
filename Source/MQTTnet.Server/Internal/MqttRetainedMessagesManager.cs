// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using MQTTnet.Diagnostics.Logger;
using MQTTnet.Internal;
using MQTTnet.Packets;

namespace MQTTnet.Server.Internal;

public sealed class MqttRetainedMessagesManager : IDisposable
{
    readonly MqttServerEventContainer _eventContainer;
    readonly MqttNetSourceLogger _logger;
    readonly Dictionary<string, MqttApplicationMessage> _messages = new(4096);
    readonly AsyncLock _storageAccessLock = new();

    public MqttRetainedMessagesManager(MqttServerEventContainer eventContainer, IMqttNetLogger logger)
    {
        _eventContainer = eventContainer ?? throw new ArgumentNullException(nameof(eventContainer));

        ArgumentNullException.ThrowIfNull(logger);

        _logger = logger.WithSource(nameof(MqttRetainedMessagesManager));
    }

    public async Task ClearMessages()
    {
        lock (_messages)
        {
            _messages.Clear();
        }

        using (await _storageAccessLock.EnterAsync().ConfigureAwait(false))
        {
            await _eventContainer.RetainedMessagesClearedEvent.InvokeAsync(EventArgs.Empty).ConfigureAwait(false);
        }
    }

    public void Dispose()
    {
        _storageAccessLock.Dispose();
    }

    public Task<MqttApplicationMessage> GetMessage(string topic)
    {
        lock (_messages)
        {
            if (_messages.TryGetValue(topic, out var message))
            {
                return Task.FromResult(message);
            }
        }

        return Task.FromResult<MqttApplicationMessage>(null);
    }

    public Task<IList<MqttApplicationMessage>> GetMessages()
    {
        lock (_messages)
        {
            var result = new List<MqttApplicationMessage>(_messages.Values);
            return Task.FromResult((IList<MqttApplicationMessage>)result);
        }
    }

    public async Task Start()
    {
        try
        {
            var eventArgs = new LoadingRetainedMessagesEventArgs();
            await _eventContainer.LoadingRetainedMessagesEvent.InvokeAsync(eventArgs).ConfigureAwait(false);

            lock (_messages)
            {
                _messages.Clear();

                if (eventArgs.LoadedRetainedMessages != null)
                {
                    foreach (var retainedMessage in eventArgs.LoadedRetainedMessages)
                    {
                        _messages[retainedMessage.Topic] = retainedMessage;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Unhandled exception while loading retained messages.");
        }
    }

    public async Task UpdateMessage(string clientId, MqttApplicationMessage applicationMessage)
    {
        ArgumentNullException.ThrowIfNull(applicationMessage);

        try
        {
            List<MqttApplicationMessage> messagesForSave = null;
            var saveIsRequired = false;

            lock (_messages)
            {
                var hasHandlers = _eventContainer.RetainedMessageChangedEvent.HasHandlers;
                var payload = applicationMessage.Payload;
                var hasPayload = payload.Length > 0;

                if (!hasPayload)
                {
                    saveIsRequired = _messages.Remove(applicationMessage.Topic);
                    _logger.Verbose("Client '{0}' cleared retained message for topic '{1}'.", clientId, applicationMessage.Topic);
                }
                else
                {
                    // Saving is only skipped when nothing has changed. The message itself is always replaced [MQTT-3.3.1-5].
                    saveIsRequired = !_messages.TryGetValue(applicationMessage.Topic, out var existingMessage) || !AreEqual(existingMessage, applicationMessage);
                    _messages[applicationMessage.Topic] = applicationMessage;

                    _logger.Verbose("Client '{0}' set retained message for topic '{1}'.", clientId, applicationMessage.Topic);
                }

                if (saveIsRequired && hasHandlers)
                {
                    messagesForSave = new List<MqttApplicationMessage>(_messages.Values);
                }
            }

            if (saveIsRequired)
            {
                if (_eventContainer.RetainedMessageChangedEvent.HasHandlers)
                {
                    using (await _storageAccessLock.EnterAsync().ConfigureAwait(false))
                    {
                        var eventArgs = new RetainedMessageChangedEventArgs(clientId, applicationMessage, messagesForSave);
                        await _eventContainer.RetainedMessageChangedEvent.InvokeAsync(eventArgs).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Unhandled exception while handling retained messages.");
        }
    }

    static bool AreEqual(MqttApplicationMessage left, MqttApplicationMessage right)
    {
        return left.QualityOfServiceLevel == right.QualityOfServiceLevel &&
               left.PayloadFormatIndicator == right.PayloadFormatIndicator &&
               left.MessageExpiryInterval == right.MessageExpiryInterval &&
               string.Equals(left.ContentType, right.ContentType, StringComparison.Ordinal) &&
               string.Equals(left.ResponseTopic, right.ResponseTopic, StringComparison.Ordinal) &&
               (left.CorrelationData == null) == (right.CorrelationData == null) && // Absent and empty are different on the wire.
               left.CorrelationData.AsSpan().SequenceEqual(right.CorrelationData) &&
               MqttMemoryHelper.SequenceEqual(left.Payload, right.Payload) &&
               (left.UserProperties ?? Enumerable.Empty<MqttUserProperty>()).SequenceEqual(right.UserProperties ?? Enumerable.Empty<MqttUserProperty>());
    }
}