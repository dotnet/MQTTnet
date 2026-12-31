// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace MQTTnet;

public static class MqttClientSubscribeOptionsValidator
{
    public static void ThrowIfNotSupported(MqttClientSubscribeOptions options, MqttProtocolVersion protocolVersion)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (protocolVersion == MqttProtocolVersion.V500)
        {
            // MQTT 5.0 [MQTT-3.8.3-4]: It is a Protocol Error to set the No Local bit to 1 on a Shared Subscription.
            // Brokers close the connection in that case, so fail early with a clear message.
            var sharedTopicFilter = options.TopicFilters?.FirstOrDefault(t => t.NoLocal && t.Topic?.StartsWith("$share/", StringComparison.Ordinal) == true);
            if (sharedTopicFilter != null)
            {
                throw new ArgumentException($"NoLocal must not be set for the shared subscription '{sharedTopicFilter.Topic}' [MQTT-3.8.3-4].");
            }

            return;
        }

        if (options.UserProperties?.Count > 0)
        {
            Throw(nameof(options.UserProperties));
        }

        if (options.SubscriptionIdentifier != 0)
        {
            Throw(nameof(options.SubscriptionIdentifier));
        }

        if (options.TopicFilters?.Any(t => t.NoLocal) == true)
        {
            Throw("NoLocal");
        }

        if (options.TopicFilters?.Any(t => t.RetainAsPublished) == true)
        {
            Throw("RetainAsPublished");
        }

        if (options.TopicFilters?.Any(t => t.RetainHandling != MqttRetainHandling.SendAtSubscribe) == true)
        {
            Throw("RetainHandling");
        }
    }

    static void Throw(string featureName)
    {
        throw new NotSupportedException($"Feature {featureName} requires MQTT version 5.0.0.");
    }
}