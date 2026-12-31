// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using MQTTnet.Packets;

namespace MQTTnet;

public sealed class MqttClientSubscribeResult
{
    public MqttClientSubscribeResult(
        ushort packetIdentifier,
        IReadOnlyCollection<MqttClientSubscribeResultItem> items,
        string reasonString,
        IReadOnlyCollection<MqttUserProperty> userProperties)
    {
        PacketIdentifier = packetIdentifier;
        Items = items ?? throw new ArgumentNullException(nameof(items));
        ReasonString = reasonString;
        UserProperties = userProperties ?? throw new ArgumentNullException(nameof(userProperties));
    }

    /// <summary>
    ///     Gets a value indicating whether the server has granted all topic filters. The granted QoS level can be lower than
    ///     the requested one.
    ///     The value is _false_ if at least one topic filter was rejected, which does not cause an exception. The other topic
    ///     filters are still subscribed. Check the result codes of the <see cref="Items" /> for details.
    /// </summary>
    public bool IsSuccess => Items.All(
        i => i.ResultCode is MqttClientSubscribeResultCode.GrantedQoS0 or MqttClientSubscribeResultCode.GrantedQoS1 or MqttClientSubscribeResultCode.GrantedQoS2);

    /// <summary>
    ///     Gets the result for every topic filter item.
    /// </summary>
    public IReadOnlyCollection<MqttClientSubscribeResultItem> Items { get; }

    /// <summary>
    ///     Gets the packet identifier which was used.
    /// </summary>
    public ushort PacketIdentifier { get; }

    /// <summary>
    ///     Gets the reason string.
    ///     <remarks>MQTT 5.0.0+ feature.</remarks>
    /// </summary>
    public string ReasonString { get; }

    /// <summary>
    ///     Gets the user properties which were part of the SUBACK packet.
    ///     <remarks>MQTT 5.0.0+ feature.</remarks>
    /// </summary>
    public IReadOnlyCollection<MqttUserProperty> UserProperties { get; }
}