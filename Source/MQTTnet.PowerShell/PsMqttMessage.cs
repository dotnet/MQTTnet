// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics.CodeAnalysis;
using MQTTnet.Packets;

namespace MQTTnet.PowerShell;

public class PsMqttPublishResult
{

}

public class PsMqttConnectResult
{

}

// Inherits from EventArgs so that PowerShell fills $EventArgs in event actions.
[SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "The type is also the output of Receive-MqttMessage.")]
public class PsMqttMessage : EventArgs
{
    public required string? ContentType { get; init; }
    public required string Payload { get; init; }
    public int QoS { get; init; }
    public required byte[] RawPayload { get; init; }
    public string? ResponseTopic { get; init; }
    public bool Retain { get; init; }
    public required string Topic { get; init; }
    public required List<MqttUserProperty>? UserProperties { get; init; }
}