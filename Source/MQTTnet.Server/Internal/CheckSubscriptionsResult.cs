// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using MQTTnet.Protocol;

namespace MQTTnet.Server.Internal;

public sealed class CheckSubscriptionsResult
{
    public static CheckSubscriptionsResult NotSubscribed { get; } = new CheckSubscriptionsResult();

    public bool IsSubscribed { get; set; }

    public bool RetainAsPublished { get; set; }

    /// <summary>
    ///     Gets or sets the matching shared subscriptions or _null_ if there are none.
    ///     They are not covered by the other properties because only one client of each group will receive the message.
    /// </summary>
    public List<MqttSubscription> SharedSubscriptions { get; set; }

    public List<uint> SubscriptionIdentifiers { get; set; }

    public MqttQualityOfServiceLevel QualityOfServiceLevel { get; set; }
}