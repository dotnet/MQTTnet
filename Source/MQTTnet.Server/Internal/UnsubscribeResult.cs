// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using MQTTnet.Packets;
using MQTTnet.Protocol;

namespace MQTTnet.Server.Internal;

public sealed class UnsubscribeResult
{
    public UnsubscribeResult(int topicsCount)
    {
        ReasonCodes = new List<MqttUnsubscribeReasonCode>(topicsCount);
    }

    public List<MqttUnsubscribeReasonCode> ReasonCodes { get; }

    public bool CloseConnection { get; set; }

    public List<MqttUserProperty> UserProperties { get; set; }
}