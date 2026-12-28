// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using MQTTnet.Adapter;
using MQTTnet.Diagnostics.Logger;
using MQTTnet.Diagnostics.PacketInspection;
using MQTTnet.Exceptions;
using MQTTnet.Formatter;
using MQTTnet.Internal;
using MQTTnet.PacketDispatcher;
using MQTTnet.Packets;
using MQTTnet.Protocol;

namespace MQTTnet;

public sealed class MqttClient : Disposable, IMqttClient
{
    readonly IMqttClientAdapterFactory _adapterFactory;

    readonly object _disconnectLock = new();
    readonly MqttClientEvents _events = new();
    readonly MqttNetSourceLogger _logger;

    readonly MqttPacketIdentifierProvider _packetIdentifierProvider = new();
    readonly IMqttNetLogger _rootLogger;

    IMqttChannelAdapter _adapter;

    bool _cleanDisconnectInitiated;
    volatile int _connectionStatus;

    // The value for this field can be set from two different enums.
    // They contain the same values but the set is reduced in one case.
    int _disconnectReason;
    string _disconnectReasonString;
    List<MqttUserProperty> _disconnectUserProperties;

    Task _keepAlivePacketsSenderTask;
    DateTime _lastPacketReceivedTimestamp;
    DateTime _lastPacketSentTimestamp;

    CancellationTokenSource _mqttClientAlive;
    MqttPacketDispatcher _packetDispatcher;
    Task _packetReceiverTask;
    AsyncQueue<MqttPublishPacket> _publishPacketReceiverQueue;
    Task _publishPacketReceiverTask;
    MqttDisconnectPacket _unexpectedDisconnectPacket;

    public MqttClient(IMqttClientAdapterFactory channelFactory, IMqttNetLogger logger)
    {
        _adapterFactory = channelFactory ?? throw new ArgumentNullException(nameof(channelFactory));
        _rootLogger = logger ?? throw new ArgumentNullException(nameof(logger));
        _logger = logger.WithSource(nameof(MqttClient));
    }

    public event Func<MqttApplicationMessageReceivedEventArgs, Task> ApplicationMessageReceivedAsync
    {
        add => _events.ApplicationMessageReceivedEvent.AddHandler(value);
        remove => _events.ApplicationMessageReceivedEvent.RemoveHandler(value);
    }

    public event Func<MqttClientConnectedEventArgs, Task> ConnectedAsync
    {
        add => _events.ConnectedEvent.AddHandler(value);
        remove => _events.ConnectedEvent.RemoveHandler(value);
    }

    public event Func<MqttClientConnectingEventArgs, Task> ConnectingAsync
    {
        add => _events.ConnectingEvent.AddHandler(value);
        remove => _events.ConnectingEvent.RemoveHandler(value);
    }

    public event Func<MqttClientDisconnectedEventArgs, Task> DisconnectedAsync
    {
        add => _events.DisconnectedEvent.AddHandler(value);
        remove => _events.DisconnectedEvent.RemoveHandler(value);
    }

    public event Func<InspectMqttPacketEventArgs, Task> InspectPacketAsync
    {
        add => _events.InspectPacketEvent.AddHandler(value);
        remove => _events.InspectPacketEvent.RemoveHandler(value);
    }

    public bool IsConnected => (MqttClientConnectionStatus)_connectionStatus == MqttClientConnectionStatus.Connected;

    public MqttClientOptions Options { get; private set; }

    public async Task<MqttClientConnectResult> ConnectAsync(MqttClientOptions options, CancellationToken cancellationToken = default)
    {
        ThrowIfOptionsInvalid(options);
        ThrowIfConnected("It is not allowed to connect with a server after the connection is established.");
        ThrowIfDisposed();

        if (CompareExchangeConnectionStatus(MqttClientConnectionStatus.Connecting, MqttClientConnectionStatus.Disconnected) != MqttClientConnectionStatus.Disconnected)
        {
            throw new InvalidOperationException("Not allowed to connect while connect/disconnect is pending.");
        }

        MqttClientConnectResult connectResult = null;

        try
        {
            Options = options;

            if (_events.ConnectingEvent.HasHandlers)
            {
                await _events.ConnectingEvent.InvokeAsync(new MqttClientConnectingEventArgs(options));
            }

            Cleanup();

            _packetIdentifierProvider.Reset();
            _packetDispatcher = new MqttPacketDispatcher();

            _mqttClientAlive = new CancellationTokenSource();
            var mqttClientAliveToken = _mqttClientAlive.Token;

            var adapter = _adapterFactory.CreateClientAdapter(options, new MqttPacketInspector(_events.InspectPacketEvent, _rootLogger), _rootLogger);
            _adapter = adapter ?? throw new InvalidOperationException("The adapter factory did not provide an adapter.");
            if (adapter.MaximumPacketSize == 0 && options.MaximumPacketSize > 0)
            {
                adapter.MaximumPacketSize = options.MaximumPacketSize;
            }

            _unexpectedDisconnectPacket = null;

            if (cancellationToken.CanBeCanceled)
            {
                connectResult = await ConnectInternal(adapter, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                // Fall back to the general timeout specified in the options if the user passed
                // CancellationToken.None or similar.
                using var timeout = new CancellationTokenSource(Options.Timeout);
                connectResult = await ConnectInternal(adapter, timeout.Token).ConfigureAwait(false);
            }

            if (connectResult.ResultCode != MqttClientConnectResultCode.Success)
            {
                _logger.Warning("Connecting failed: {0}", connectResult.ResultCode);
                await DisconnectInternal(null, null, connectResult).ConfigureAwait(false);
                return connectResult;
            }

            _lastPacketReceivedTimestamp = _lastPacketSentTimestamp = DateTime.UtcNow;

            var keepAliveInterval = Options.KeepAlivePeriod;
            if (connectResult.ServerKeepAlive > 0)
            {
                _logger.Info($"Using keep alive value ({connectResult.ServerKeepAlive}) sent from the server");
                keepAliveInterval = TimeSpan.FromSeconds(connectResult.ServerKeepAlive);
            }

            if (keepAliveInterval != TimeSpan.Zero)
            {
                _keepAlivePacketsSenderTask = Task.Run(() => TrySendKeepAliveMessages(mqttClientAliveToken), mqttClientAliveToken);
            }

            CompareExchangeConnectionStatus(MqttClientConnectionStatus.Connected, MqttClientConnectionStatus.Connecting);

            _logger.Info("Connected");

            await OnConnected(connectResult).ConfigureAwait(false);

            return connectResult;
        }
        catch (Exception exception)
        {
            _disconnectReason = (int)MqttClientDisconnectOptionsReason.UnspecifiedError;

            _logger.Error(exception, "Error while connecting with server");

            await DisconnectInternal(null, exception, connectResult).ConfigureAwait(false);

            throw;
        }
    }

    public async Task DisconnectAsync(MqttClientDisconnectOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        ThrowIfDisposed();

        var clientWasConnected = IsConnected;

        if (DisconnectIsPendingOrFinished())
        {
            return;
        }

        try
        {
            if (!clientWasConnected)
            {
                ThrowNotConnected();
            }

            _disconnectReason = (int)options.Reason;
            _cleanDisconnectInitiated = true;

            if (Options.ValidateFeatures)
            {
                MqttClientDisconnectOptionsValidator.ThrowIfNotSupported(options, _adapter.PacketFormatterAdapter.ProtocolVersion);
            }

            // Sending the DISCONNECT may fail due to connection issues. The resulting exception
            // must be thrown to let the caller know that the disconnect was not clean.
            var disconnectPacket = MqttDisconnectPacketFactory.Create(options);

            if (cancellationToken.CanBeCanceled)
            {
                await Send(disconnectPacket, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                using var timeout = new CancellationTokenSource(Options.Timeout);
                await Send(disconnectPacket, timeout.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            await DisconnectCore(null, null, null, clientWasConnected).ConfigureAwait(false);
        }
    }

    public async Task PingAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ThrowIfDisposed();
        ThrowIfNotConnected();

        if (cancellationToken.CanBeCanceled)
        {
            await Request<MqttPingRespPacket>(MqttPingReqPacket.Instance, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            using var timeout = new CancellationTokenSource(Options.Timeout);
            await Request<MqttPingRespPacket>(MqttPingReqPacket.Instance, timeout.Token).ConfigureAwait(false);
        }
    }

    public Task<MqttClientPublishResult> PublishAsync(MqttApplicationMessage applicationMessage, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        MqttTopicValidator.ThrowIfInvalid(applicationMessage);

        ThrowIfDisposed();
        ThrowIfNotConnected();

        if (Options.ValidateFeatures)
        {
            MqttApplicationMessageValidator.ThrowIfNotSupported(applicationMessage, _adapter.PacketFormatterAdapter.ProtocolVersion);
        }

        var publishPacket = MqttPublishPacketFactory.Create(applicationMessage);

        switch (applicationMessage.QualityOfServiceLevel)
        {
            case MqttQualityOfServiceLevel.AtMostOnce:
            {
                return PublishAtMostOnce(publishPacket, cancellationToken);
            }
            case MqttQualityOfServiceLevel.AtLeastOnce:
            {
                return PublishAtLeastOnce(publishPacket, cancellationToken);
            }
            case MqttQualityOfServiceLevel.ExactlyOnce:
            {
                return PublishExactlyOnce(publishPacket, cancellationToken);
            }
            default:
            {
                throw new NotSupportedException();
            }
        }
    }

    public Task SendEnhancedAuthenticationExchangeDataAsync(MqttEnhancedAuthenticationExchangeData data, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);

        ThrowIfDisposed();
        ThrowIfNotConnected();

        var authPacket = new MqttAuthPacket
        {
            // This must always be equal to the value from the CONNECT packet. So we use it here to ensure that.
            AuthenticationMethod = Options.AuthenticationMethod,
            AuthenticationData = data.AuthenticationData,
            ReasonString = data.ReasonString,
            ReasonCode = data.ReasonCode,
            UserProperties = data.UserProperties
        };

        return Send(authPacket, cancellationToken);
    }

    public async Task<MqttClientSubscribeResult> SubscribeAsync(MqttClientSubscribeOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        foreach (var topicFilter in options.TopicFilters)
        {
            MqttTopicValidator.ThrowIfInvalidSubscribe(topicFilter.Topic);
        }

        ThrowIfDisposed();
        ThrowIfNotConnected();

        if (Options.ValidateFeatures)
        {
            MqttClientSubscribeOptionsValidator.ThrowIfNotSupported(options, _adapter.PacketFormatterAdapter.ProtocolVersion);
        }

        var subscribePacket = MqttSubscribePacketFactory.Create(options);
        subscribePacket.PacketIdentifier = _packetIdentifierProvider.GetNextPacketIdentifier();

        MqttSubAckPacket subAckPacket;
        if (cancellationToken.CanBeCanceled)
        {
            subAckPacket = await Request<MqttSubAckPacket>(subscribePacket, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            using var timeout = new CancellationTokenSource(Options.Timeout);
            subAckPacket = await Request<MqttSubAckPacket>(subscribePacket, timeout.Token).ConfigureAwait(false);
        }

        return MqttClientSubscribeResultFactory.Create(subscribePacket, subAckPacket);
    }

    public async Task<MqttClientUnsubscribeResult> UnsubscribeAsync(MqttClientUnsubscribeOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);

        foreach (var topicFilter in options.TopicFilters)
        {
            MqttTopicValidator.ThrowIfInvalidSubscribe(topicFilter);
        }

        ThrowIfDisposed();
        ThrowIfNotConnected();

        if (Options.ValidateFeatures)
        {
            MqttClientUnsubscribeOptionsValidator.ThrowIfNotSupported(options, _adapter.PacketFormatterAdapter.ProtocolVersion);
        }

        var unsubscribePacket = MqttUnsubscribePacketFactory.Create(options);
        unsubscribePacket.PacketIdentifier = _packetIdentifierProvider.GetNextPacketIdentifier();

        MqttUnsubAckPacket unsubAckPacket;
        if (cancellationToken.CanBeCanceled)
        {
            unsubAckPacket = await Request<MqttUnsubAckPacket>(unsubscribePacket, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            using var timeout = new CancellationTokenSource(Options.Timeout);
            unsubAckPacket = await Request<MqttUnsubAckPacket>(unsubscribePacket, timeout.Token).ConfigureAwait(false);
        }

        return MqttClientUnsubscribeResultFactory.Create(unsubscribePacket, unsubAckPacket);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Cleanup();
        }

        base.Dispose(disposing);
    }

    Task AcknowledgeReceivedPublishPacket(MqttApplicationMessageReceivedEventArgs eventArgs, CancellationToken cancellationToken)
    {
        switch (eventArgs.PublishPacket.QualityOfServiceLevel)
        {
            case MqttQualityOfServiceLevel.AtMostOnce:
            {
                // no response required
                break;
            }
            case MqttQualityOfServiceLevel.AtLeastOnce:
            {
                if (!eventArgs.ProcessingFailed)
                {
                    var pubAckPacket = MqttPubAckPacketFactory.Create(eventArgs);
                    return Send(pubAckPacket, cancellationToken);
                }

                break;
            }
            case MqttQualityOfServiceLevel.ExactlyOnce:
            {
                if (!eventArgs.ProcessingFailed)
                {
                    var pubRecPacket = MqttPubRecPacketFactory.Create(eventArgs);
                    return Send(pubRecPacket, cancellationToken);
                }

                break;
            }
            default:
            {
                throw new MqttProtocolViolationException("Received a not supported QoS level.");
            }
        }

        return CompletedTask.Instance;
    }

    async Task<MqttClientConnectResult> Authenticate(IMqttChannelAdapter channelAdapter, MqttClientOptions options, CancellationToken cancellationToken)
    {
        MqttClientConnectResult result;

        try
        {
            var connectPacket = MqttConnectPacketFactory.Create(options);
            await Send(connectPacket, cancellationToken).ConfigureAwait(false);

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var receivedPacket = await Receive(cancellationToken).ConfigureAwait(false);

                if (receivedPacket is MqttAuthPacket authPacket)
                {
                    await HandleEnhancedAuthentication(authPacket, cancellationToken);
                    continue;
                }

                if (receivedPacket is MqttConnAckPacket connAckPacket)
                {
                    result = MqttClientConnectResultFactory.Create(connAckPacket, channelAdapter.PacketFormatterAdapter.ProtocolVersion);
                    break;
                }

                if (receivedPacket != null)
                {
                    throw new MqttProtocolViolationException($"Received other packet than CONNACK or AUTH while connecting ({receivedPacket}).");
                }

                throw new MqttCommunicationException("Connection closed.");
            }
        }
        catch (Exception exception)
        {
            throw new MqttConnectingFailedException($"Error while authenticating. {exception.Message}", exception);
        }

        _logger.Verbose("Authenticated MQTT connection with server established.");

        return result;
    }

    Task HandleEnhancedAuthentication(MqttAuthPacket authPacket, CancellationToken cancellationToken)
    {
        var eventArgs = new MqttEnhancedAuthenticationEventArgs(authPacket, _adapter, cancellationToken);
        return Options.EnhancedAuthenticationHandler.HandleEnhancedAuthenticationAsync(eventArgs);
    }

    void Cleanup()
    {
        try
        {
            _mqttClientAlive?.Cancel(false);
        }
        finally
        {
            _mqttClientAlive?.Dispose();
            _mqttClientAlive = null;

            _publishPacketReceiverQueue?.Dispose();
            _publishPacketReceiverQueue = null;

            _adapter?.Dispose();
            _adapter = null;

            _packetDispatcher?.Dispose();
            _packetDispatcher = null;
        }
    }

    MqttClientConnectionStatus CompareExchangeConnectionStatus(MqttClientConnectionStatus value, MqttClientConnectionStatus comparand)
    {
        return (MqttClientConnectionStatus)Interlocked.CompareExchange(ref _connectionStatus, (int)value, (int)comparand);
    }

    async Task<MqttClientConnectResult> ConnectInternal(IMqttChannelAdapter channelAdapter, CancellationToken cancellationToken)
    {
        var backgroundCancellationToken = _mqttClientAlive.Token;

        using var effectiveCancellationToken = CancellationTokenSource.CreateLinkedTokenSource(backgroundCancellationToken, cancellationToken);
        _logger.Verbose("Trying to connect with server '{0}'", Options.ChannelOptions);
        await channelAdapter.ConnectAsync(effectiveCancellationToken.Token).ConfigureAwait(false);
        _logger.Verbose("Connection with server established");

        _publishPacketReceiverQueue?.Dispose();
        _publishPacketReceiverQueue = new AsyncQueue<MqttPublishPacket>();

        var connectResult = await Authenticate(channelAdapter, Options, effectiveCancellationToken.Token).ConfigureAwait(false);
        if (connectResult.ResultCode != MqttClientConnectResultCode.Success)
        {
            return connectResult;
        }

        if (Options.ProtocolVersion == MqttProtocolVersion.V500 && connectResult.MaximumPacketSize is > 0)
        {
            channelAdapter.MaximumOutboundPacketSize = connectResult.MaximumPacketSize.Value;
        }

        _publishPacketReceiverTask = Task.Run(() => ProcessReceivedPublishPackets(backgroundCancellationToken), backgroundCancellationToken);
        _packetReceiverTask = Task.Run(() => ReceivePacketsLoop(backgroundCancellationToken), backgroundCancellationToken);

        return connectResult;
    }

    async Task DisconnectCore(Task sender, Exception exception, MqttClientConnectResult connectResult, bool clientWasConnected)
    {
        TryInitiateDisconnect();

        try
        {
            if (_adapter != null)
            {
                _logger.Verbose("Disconnecting [Timeout={0}]", Options.Timeout);

                using var timeout = new CancellationTokenSource(Options.Timeout);
                await _adapter.DisconnectAsync(timeout.Token).ConfigureAwait(false);
            }

            _logger.Verbose("Disconnected from adapter.");
        }
        catch (Exception adapterException)
        {
            _logger.Warning(adapterException, "Error while disconnecting from adapter.");
        }

        try
        {
            _packetDispatcher?.Dispose(new MqttClientDisconnectedException(exception));

            var receiverTask = _packetReceiverTask.WaitAsync(sender, _logger);
            var publishPacketReceiverTask = _publishPacketReceiverTask.WaitAsync(sender, _logger);
            var keepAliveTask = _keepAlivePacketsSenderTask.WaitAsync(sender, _logger);

            await Task.WhenAll(receiverTask, publishPacketReceiverTask, keepAliveTask).ConfigureAwait(false);
        }
        catch (Exception innerException)
        {
            _logger.Warning(innerException, "Error while waiting for internal tasks.");
        }
        finally
        {
            Cleanup();
            _cleanDisconnectInitiated = false;
            CompareExchangeConnectionStatus(MqttClientConnectionStatus.Disconnected, MqttClientConnectionStatus.Disconnecting);

            _logger.Info("Disconnected.");

            var eventArgs = new MqttClientDisconnectedEventArgs(
                clientWasConnected,
                connectResult,
                (MqttClientDisconnectReason)_disconnectReason,
                _disconnectReasonString,
                _disconnectUserProperties,
                exception);

            // This handler must be executed in a new thread to prevent a deadlock
            // that may occur when attempting to reconnect within that handler, etc.
            Task.Run(() => _events.DisconnectedEvent.InvokeAsync(eventArgs)).RunInBackground(_logger);
        }
    }

    Task DisconnectInternal(Task sender, Exception exception, MqttClientConnectResult connectResult)
    {
        var clientWasConnected = IsConnected;

        return !DisconnectIsPendingOrFinished() ? DisconnectCore(sender, exception, connectResult, clientWasConnected) : CompletedTask.Instance;
    }

    bool DisconnectIsPendingOrFinished()
    {
        var connectionStatus = (MqttClientConnectionStatus)_connectionStatus;

        do
        {
            switch (connectionStatus)
            {
                case MqttClientConnectionStatus.Disconnected:
                case MqttClientConnectionStatus.Disconnecting:
                    return true;
                case MqttClientConnectionStatus.Connected:
                case MqttClientConnectionStatus.Connecting:
                    // This will compare the _connectionStatus to old value and set it to "MqttClientConnectionStatus.Disconnecting" afterwards.
                    // So the first caller will get a "false" and all subsequent ones will get "true".
                    var curStatus = CompareExchangeConnectionStatus(MqttClientConnectionStatus.Disconnecting, connectionStatus);
                    if (curStatus == connectionStatus)
                    {
                        return false;
                    }

                    connectionStatus = curStatus;
                    break;
            }
        } while (true);
    }

    void EnqueueReceivedPublishPacket(MqttPublishPacket publishPacket)
    {
        try
        {
            _publishPacketReceiverQueue.Enqueue(publishPacket);
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Error while queueing application message.");
        }
    }

    async Task<MqttApplicationMessageReceivedEventArgs> HandleReceivedApplicationMessage(MqttPublishPacket publishPacket)
    {
        var applicationMessage = MqttApplicationMessageFactory.Create(publishPacket);
        var eventArgs = new MqttApplicationMessageReceivedEventArgs(Options.ClientId, applicationMessage, publishPacket, AcknowledgeReceivedPublishPacket);
        await _events.ApplicationMessageReceivedEvent.InvokeAsync(eventArgs).ConfigureAwait(false);

        return eventArgs;
    }

    Task OnConnected(MqttClientConnectResult connectResult)
    {
        if (!_events.ConnectedEvent.HasHandlers)
        {
            return CompletedTask.Instance;
        }

        var eventArgs = new MqttClientConnectedEventArgs(connectResult);
        return _events.ConnectedEvent.InvokeAsync(eventArgs);
    }

    Task ProcessReceivedAuthPacket(MqttAuthPacket authPacket, CancellationToken cancellationToken)
    {
        if (Options.EnhancedAuthenticationHandler == null)
        {
            // From RFC: If the re-authentication fails, the Client or Server SHOULD send DISCONNECT with an appropriate Reason Code
            // as described in section 4.13, and MUST close the Network Connection [MQTT-4.12.1-2].
            //
            // Since we have no handler there is no chance to fulfil the re-authentication request.
            _ = DisconnectAsync(new MqttClientDisconnectOptions
            {
                Reason = MqttClientDisconnectOptionsReason.ImplementationSpecificError,
                ReasonString = "Unable to handle AUTH packet"
            },
            cancellationToken);

            return CompletedTask.Instance;
        }

        var eventArgs = new MqttEnhancedAuthenticationEventArgs(authPacket, _adapter, cancellationToken);
        return Options.EnhancedAuthenticationHandler.HandleEnhancedAuthenticationAsync(eventArgs);
    }

    Task ProcessReceivedDisconnectPacket(MqttDisconnectPacket disconnectPacket)
    {
        _disconnectReason = (int)disconnectPacket.ReasonCode;
        _disconnectReasonString = disconnectPacket.ReasonString;
        _disconnectUserProperties = disconnectPacket.UserProperties;
        _unexpectedDisconnectPacket = disconnectPacket;

        // Also dispatch disconnect to waiting threads to generate a proper exception.
        _packetDispatcher.Dispose(new MqttClientUnexpectedDisconnectReceivedException(disconnectPacket));

        return DisconnectInternal(_packetReceiverTask, null, null);
    }

    async Task ProcessReceivedPublishPackets(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var publishPacketDequeueResult = await _publishPacketReceiverQueue.TryDequeueAsync(cancellationToken).ConfigureAwait(false);
                if (!publishPacketDequeueResult.IsSuccess)
                {
                    return;
                }

                var publishPacket = publishPacketDequeueResult.Item;
                var eventArgs = await HandleReceivedApplicationMessage(publishPacket).ConfigureAwait(false);

                if (eventArgs.AutoAcknowledge)
                {
                    await eventArgs.AcknowledgeAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch (ObjectDisposedException)
            {
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                _logger.Error(exception, "Error while handling application message");
            }
        }
    }

    Task ProcessReceivedPubRecPacket(MqttPubRecPacket pubRecPacket, CancellationToken cancellationToken)
    {
        if (_packetDispatcher.TryDispatch(pubRecPacket))
        {
            return CompletedTask.Instance;
        }

        // The packet is unknown, probably due to a restart of the client.
        // So we send this to the server to trigger a full resend of the message.
        var pubRelPacket = MqttPubRelPacketFactory.Create(pubRecPacket, MqttApplicationMessageReceivedReasonCode.PacketIdentifierNotFound);
        return Send(pubRelPacket, cancellationToken);
    }

    Task ProcessReceivedPubRelPacket(MqttPubRelPacket pubRelPacket, CancellationToken cancellationToken)
    {
        var pubCompPacket = MqttPubCompPacketFactory.Create(pubRelPacket, MqttApplicationMessageReceivedReasonCode.Success);
        return Send(pubCompPacket, cancellationToken);
    }

    async Task<MqttClientPublishResult> PublishAtLeastOnce(MqttPublishPacket publishPacket, CancellationToken cancellationToken)
    {
        publishPacket.PacketIdentifier = _packetIdentifierProvider.GetNextPacketIdentifier();

        var pubAckPacket = await Request<MqttPubAckPacket>(publishPacket, cancellationToken).ConfigureAwait(false);
        return MqttClientPublishResultFactory.Create(pubAckPacket);
    }

    async Task<MqttClientPublishResult> PublishAtMostOnce(MqttPublishPacket publishPacket, CancellationToken cancellationToken)
    {
        try
        {
            // No packet identifier is used for QoS 0 [3.3.2.2 Packet Identifier]
            await Send(publishPacket, cancellationToken).ConfigureAwait(false);

            return MqttClientPublishResultFactory.Create(null);
        }
        catch (Exception exception)
        {
            // We have to check if the server has sent a disconnect packet in response to the published message.
            // Since we are in QoS 0 we do not get a direct response via an PUBACK packet and thus basically no
            // feedback at all.
            var localUnexpectedDisconnectPacket = _unexpectedDisconnectPacket;

            if (localUnexpectedDisconnectPacket != null)
            {
                throw new MqttClientUnexpectedDisconnectReceivedException(localUnexpectedDisconnectPacket, exception);
            }

            throw;
        }
    }

    async Task<MqttClientPublishResult> PublishExactlyOnce(MqttPublishPacket publishPacket, CancellationToken cancellationToken)
    {
        publishPacket.PacketIdentifier = _packetIdentifierProvider.GetNextPacketIdentifier();

        var pubRecPacket = await Request<MqttPubRecPacket>(publishPacket, cancellationToken).ConfigureAwait(false);

        var pubRelPacket = MqttPubRelPacketFactory.Create(pubRecPacket, MqttApplicationMessageReceivedReasonCode.Success);

        var pubCompPacket = await Request<MqttPubCompPacket>(pubRelPacket, cancellationToken).ConfigureAwait(false);

        return MqttClientPublishResultFactory.Create(pubRecPacket, pubCompPacket);
    }

    async Task<MqttPacket> Receive(CancellationToken cancellationToken)
    {
        var packetTask = _adapter.ReceivePacketAsync(cancellationToken);

        MqttPacket packet;
        if (packetTask.IsCompleted)
        {
            packet = packetTask.Result;
        }
        else
        {
            packet = await packetTask.ConfigureAwait(false);
        }

        if (packet != null)
        {
            _lastPacketReceivedTimestamp = DateTime.UtcNow;
        }

        return packet;
    }

    async Task ReceivePacketsLoop(CancellationToken cancellationToken)
    {
        try
        {
            _logger.Verbose("Start receiving packets");

            while (!cancellationToken.IsCancellationRequested)
            {
                var packet = await Receive(cancellationToken).ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (packet == null)
                {
                    await DisconnectInternal(_packetReceiverTask, null, null).ConfigureAwait(false);

                    return;
                }

                await TryProcessReceivedPacket(packet, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            if (_cleanDisconnectInitiated)
            {
                return;
            }

            if (exception is AggregateException aggregateException)
            {
                exception = aggregateException.GetBaseException();
            }

            if (exception is OperationCanceledException)
            {
            }
            else if (exception is MqttPacketTooLargeException)
            {
                _logger.Warning(exception, "Received packet exceeds configured maximum packet size.");
                _disconnectReason = (int)MqttClientDisconnectReason.PacketTooLarge;

                if (Options.ProtocolVersion == MqttProtocolVersion.V500)
                {
                    try
                    {
                        using var timeout = new CancellationTokenSource(Options.Timeout);
                        await _adapter.SendPacketAsync(
                            new MqttDisconnectPacket { ReasonCode = MqttDisconnectReasonCode.PacketTooLarge },
                            timeout.Token).ConfigureAwait(false);
                    }
                    catch (Exception sendException)
                    {
                        _logger.Warning(sendException, "Error while sending DISCONNECT packet (PacketTooLarge).");
                    }
                }
            }
            else if (exception is MqttCommunicationException)
            {
                _logger.Warning(exception, "Communication error while receiving packets");
            }
            else
            {
                _logger.Error(exception, "Error while receiving packets");
            }

            // The packet dispatcher is set to null when the client is being disposed so it may already being gone!
            _packetDispatcher?.FailAll(exception);

            await DisconnectInternal(_packetReceiverTask, exception, null).ConfigureAwait(false);
        }
        finally
        {
            _logger.Verbose("Stopped receiving packets");
        }
    }

    async Task<TResponsePacket> Request<TResponsePacket>(MqttPacket requestPacket, CancellationToken cancellationToken) where TResponsePacket : MqttPacket
    {
        cancellationToken.ThrowIfCancellationRequested();

        ushort packetIdentifier = 0;
        if (requestPacket is MqttPacketWithIdentifier packetWithIdentifier)
        {
            packetIdentifier = packetWithIdentifier.PacketIdentifier;
        }

        using var packetAwaitable = _packetDispatcher.AddAwaitable<TResponsePacket>(packetIdentifier);
        try
        {
            await Send(requestPacket, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.Warning(exception, "Error when sending {0} request packet", requestPacket.GetType().Name);
            packetAwaitable.Fail(exception);
        }

        try
        {
            return await packetAwaitable.WaitOneAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            if (exception is MqttCommunicationTimedOutException)
            {
                _logger.Warning("Timeout while waiting for {0} response packet", typeof(TResponsePacket).Name);
            }

            throw;
        }
    }

    Task Send(MqttPacket packet, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // The adapter is removed when the connection is closed. This happens e.g. when a deferred
        // acknowledgement is sent after the client was disconnected.
        var adapter = _adapter ?? throw new MqttClientNotConnectedException();

        _lastPacketSentTimestamp = DateTime.UtcNow;

        return adapter.SendPacketAsync(packet, cancellationToken);
    }

    void ThrowIfConnected(string message)
    {
        if (IsConnected)
        {
            throw new InvalidOperationException(message);
        }
    }

    void ThrowIfNotConnected()
    {
        if (!IsConnected)
        {
            ThrowNotConnected();
        }
    }

    static void ThrowIfOptionsInvalid(MqttClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.ChannelOptions == null)
        {
            throw new ArgumentException("ChannelOptions are not set.");
        }

        if (options.ValidateFeatures)
        {
            MqttClientOptionsValidator.ThrowIfNotSupported(options);
        }
    }

    static void ThrowNotConnected()
    {
        throw new MqttClientNotConnectedException();
    }

    void TryInitiateDisconnect()
    {
        lock (_disconnectLock)
        {
            try
            {
                _mqttClientAlive?.Cancel(false);
            }
            catch (Exception exception)
            {
                _logger.Warning(exception, "Error while initiating disconnect");
            }
        }
    }

    async Task TryProcessReceivedPacket(MqttPacket packet, CancellationToken cancellationToken)
    {
        try
        {
            switch (packet)
            {
                case MqttPublishPacket publishPacket:
                    EnqueueReceivedPublishPacket(publishPacket);
                    break;
                case MqttPubAckPacket _:
                case MqttPubCompPacket _:
                case MqttSubAckPacket _:
                case MqttUnsubAckPacket _:
                    // Acknowledgement packets are dispatched to the awaiter that issued the
                    // matching request. If no awaiter is registered (for example because the
                    // request was cancelled or timed out client-side before the broker replied)
                    // the late acknowledgement is harmless and must NOT terminate the connection.
                    // See issues #2078 and #2079.
                    if (!_packetDispatcher.TryDispatch(packet))
                    {
                        _logger.Warning("Received {0} for an unknown packet identifier. Probably the matching request was cancelled or timed out.", packet.GetType().Name);
                    }

                    break;
                case MqttPubRecPacket pubRecPacket:
                    await ProcessReceivedPubRecPacket(pubRecPacket, cancellationToken).ConfigureAwait(false);
                    break;
                case MqttPubRelPacket pubRelPacket:
                    await ProcessReceivedPubRelPacket(pubRelPacket, cancellationToken).ConfigureAwait(false);
                    break;
                case MqttDisconnectPacket disconnectPacket:
                    await ProcessReceivedDisconnectPacket(disconnectPacket).ConfigureAwait(false);
                    break;
                case MqttAuthPacket authPacket:
                    await ProcessReceivedAuthPacket(authPacket, cancellationToken).ConfigureAwait(false);
                    break;
                case MqttPingRespPacket _:
                    _packetDispatcher.TryDispatch(packet);
                    break;
                case MqttPingReqPacket _:
                    throw new MqttProtocolViolationException("The PINGREQ Packet is sent from a client to the server only.");
                default:
                {
                    if (!_packetDispatcher.TryDispatch(packet))
                    {
                        throw new MqttProtocolViolationException($"Received packet '{packet}' at an unexpected time.");
                    }

                    break;
                }
            }
        }
        catch (Exception exception)
        {
            if (_cleanDisconnectInitiated)
            {
                return;
            }

            switch (exception)
            {
                case OperationCanceledException _:
                    break;
                case MqttCommunicationException _:
                    _logger.Warning(exception, "Communication error while receiving packets");
                    break;
                default:
                    _logger.Error(exception, "Error while processing received {0} packet", packet.GetType().Name);
                    break;
            }

            // The packet dispatcher may already be gone due to disconnect etc.!
            _packetDispatcher?.FailAll(exception);

            await DisconnectInternal(_packetReceiverTask, exception, null).ConfigureAwait(false);
        }
    }

    async Task TrySendKeepAliveMessages(CancellationToken cancellationToken)
    {
        try
        {
            _logger.Verbose("Start sending keep alive packets");

            var keepAlivePeriod = Options.KeepAlivePeriod;

            while (!cancellationToken.IsCancellationRequested)
            {
                // Values described here: [MQTT-3.1.2-24].
                var currentTimestamp = DateTime.UtcNow;
                var timeWithoutPacketReceived = currentTimestamp - _lastPacketReceivedTimestamp;
                var timeWithoutPacketSent = currentTimestamp - _lastPacketSentTimestamp;

                // Outbound traffic satisfies the MQTT keep-alive requirement, but inbound silence still requires
                // a ping to detect a half-open connection.
                if (timeWithoutPacketReceived > keepAlivePeriod || timeWithoutPacketSent > keepAlivePeriod)
                {
                    using var pingTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

                    // We already reached the keep alive timeout. Due to the RFC part [MQTT-3.1.2-24] the server will wait another
                    // 1/2 of the keep alive time. So we can also use this value as the timeout.
                    pingTimeout.CancelAfter(keepAlivePeriod / 2);

                    await PingAsync(pingTimeout.Token).ConfigureAwait(false);
                }

                // Wait a fixed time in all cases. Calculation of the remaining time is complicated
                // due to some edge cases and was buggy in the past. Now we wait several ms because the
                // min keep alive value is one second so that the server will wait 1.5 seconds for a PING
                // packet.
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            if (_cleanDisconnectInitiated)
            {
                return;
            }

            switch (exception)
            {
                case OperationCanceledException:
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    break;
                case MqttCommunicationException:
                    _logger.Warning(exception, "Communication error while sending/receiving keep alive packets");
                    break;
                default:
                    _logger.Error(exception, "Error exception while sending/receiving keep alive packets");
                    break;
            }

            await DisconnectInternal(_keepAlivePacketsSenderTask, exception, null).ConfigureAwait(false);
        }
        finally
        {
            _logger.Verbose("Stopped sending keep alive packets");
        }
    }
}
