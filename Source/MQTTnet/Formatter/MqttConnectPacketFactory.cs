// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using MQTTnet.Packets;

namespace MQTTnet.Formatter;

public static class MqttConnectPacketFactory
{
    public static MqttConnectPacket Create(MqttClientOptions clientOptions)
    {
        ArgumentNullException.ThrowIfNull(clientOptions);

        var connectPacket = new MqttConnectPacket
        {
            ClientId = clientOptions.ClientId,
            Username = clientOptions.Credentials?.GetUserName(clientOptions),
            Password = clientOptions.Credentials?.GetPassword(clientOptions),
            CleanSession = clientOptions.CleanSession,
            KeepAlivePeriod = (ushort)clientOptions.KeepAlivePeriod.TotalSeconds,
            AuthenticationMethod = clientOptions.AuthenticationMethod,
            AuthenticationData = clientOptions.AuthenticationData,
            WillDelayInterval = clientOptions.WillDelayInterval,
            MaximumPacketSize = clientOptions.MaximumPacketSize,
            ReceiveMaximum = clientOptions.ReceiveMaximum,
            RequestProblemInformation = clientOptions.RequestProblemInformation,
            RequestResponseInformation = clientOptions.RequestResponseInformation,
            SessionExpiryInterval = clientOptions.SessionExpiryInterval,
            TopicAliasMaximum = clientOptions.TopicAliasMaximum,
            UserProperties = clientOptions.UserProperties,
            TryPrivate = clientOptions.TryPrivate
        };

        #pragma warning disable MQTTNET0001 // A topic may consist of spaces only, just not be empty [MQTT-4.7.3-1].
        if (string.IsNullOrEmpty(clientOptions.WillTopic))
        #pragma warning restore MQTTNET0001
        {
            return connectPacket;
        }

        connectPacket.WillFlag = true;
        connectPacket.WillTopic = clientOptions.WillTopic;
        connectPacket.WillQoS = clientOptions.WillQualityOfServiceLevel;
        connectPacket.WillMessage = clientOptions.WillPayload;
        connectPacket.WillRetain = clientOptions.WillRetain;
        connectPacket.WillDelayInterval = clientOptions.WillDelayInterval;
        connectPacket.WillContentType = clientOptions.WillContentType;
        connectPacket.WillCorrelationData = clientOptions.WillCorrelationData;
        connectPacket.WillResponseTopic = clientOptions.WillResponseTopic;
        connectPacket.WillMessageExpiryInterval = clientOptions.WillMessageExpiryInterval;
        connectPacket.WillPayloadFormatIndicator = clientOptions.WillPayloadFormatIndicator;
        connectPacket.WillUserProperties = clientOptions.WillUserProperties;

        return connectPacket;
    }
}