// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using MQTTnet.Protocol;

namespace MQTTnet.Server.Internal;

public sealed class MqttSubscription
{
    public MqttSubscription(
        string topic,
        bool noLocal,
        MqttRetainHandling retainHandling,
        bool retainAsPublished,
        MqttQualityOfServiceLevel qualityOfServiceLevel,
        uint identifier)
    {
        if (MqttSharedSubscription.TryGetTopicFilter(topic, out var topicFilter))
        {
            // The prefix and the group name are not part of the topic filter which is used for matching.
            SharedSubscription = topic;
            Topic = topicFilter;
        }
        else
        {
            Topic = topic;
        }

        NoLocal = noLocal;
        RetainHandling = retainHandling;
        RetainAsPublished = retainAsPublished;
        GrantedQualityOfServiceLevel = qualityOfServiceLevel;
        Identifier = identifier;

        MqttTopicHash.Calculate(Topic, out var hash, out var hashMask, out var hasWildcard);
        TopicHash = hash;
        TopicHashMask = hashMask;
        TopicHasWildcard = hasWildcard;
    }

    public MqttQualityOfServiceLevel GrantedQualityOfServiceLevel { get; }

    public uint Identifier { get; }

    /// <summary>
    ///     Gets or sets the number of the last message for which this shared subscription was selected.
    ///     It is used to select the subscriber which was not used for the longest time (round robin).
    /// </summary>
    public long LastSharedMessageNumber { get; set; }

    public bool NoLocal { get; }

    public bool RetainAsPublished { get; }

    public MqttRetainHandling RetainHandling { get; }

    /// <summary>
    ///     Gets the full shared subscription ($share/{group}/{filter}) or _null_ if this is not a shared subscription.
    /// </summary>
    public string SharedSubscription { get; }

    public string Topic { get; }

    public ulong TopicHash { get; }

    public ulong TopicHashMask { get; }

    public bool TopicHasWildcard { get; }
}