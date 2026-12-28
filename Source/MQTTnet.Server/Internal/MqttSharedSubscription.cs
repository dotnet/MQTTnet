// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace MQTTnet.Server.Internal;

public static class MqttSharedSubscription
{
    const string Prefix = "$share/";

    public static bool IsSharedSubscription(string topic)
    {
        return topic != null && topic.StartsWith(Prefix, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Gets the topic filter from a shared subscription ($share/{group}/{filter}).
    ///     Returns _false_ if the topic is not a valid shared subscription.
    /// </summary>
    public static bool TryGetTopicFilter(string topic, out string topicFilter)
    {
        topicFilter = null;

        if (!IsSharedSubscription(topic))
        {
            return false;
        }

        // The group name must have at least one character and must be followed by a topic filter [MQTT-4.8.2-1] [MQTT-4.8.2-2].
        var separatorIndex = topic.IndexOf('/', Prefix.Length);
        if (separatorIndex <= Prefix.Length || separatorIndex == topic.Length - 1)
        {
            return false;
        }

        var groupName = topic.AsSpan(Prefix.Length, separatorIndex - Prefix.Length);
        if (groupName.IndexOfAny('+', '#') != -1)
        {
            return false;
        }

        topicFilter = topic.Substring(separatorIndex + 1);
        return true;
    }
}
