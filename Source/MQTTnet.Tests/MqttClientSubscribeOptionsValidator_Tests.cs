// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using MQTTnet.Formatter;

namespace MQTTnet.Tests;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class MqttClientSubscribeOptionsValidator_Tests
{
    [TestMethod]
    public void Fail_When_Using_NoLocal_On_Shared_Subscription_And_MQTT_500()
    {
        var options = new MqttClientSubscribeOptionsBuilder().WithTopicFilter(f => f.WithTopic("$share/group/A").WithNoLocal()).Build();

        Assert.ThrowsExactly<ArgumentException>(() => MqttClientSubscribeOptionsValidator.ThrowIfNotSupported(options, MqttProtocolVersion.V500));
    }

    [TestMethod]
    public void Succeed_When_Using_NoLocal_And_MQTT_500()
    {
        var options = new MqttClientSubscribeOptionsBuilder().WithTopicFilter(f => f.WithTopic("A").WithNoLocal()).Build();

        MqttClientSubscribeOptionsValidator.ThrowIfNotSupported(options, MqttProtocolVersion.V500);
    }

    [TestMethod]
    public void Succeed_When_Using_Shared_Subscription_And_MQTT_500()
    {
        var options = new MqttClientSubscribeOptionsBuilder().WithTopicFilter(f => f.WithTopic("$share/group/A")).Build();

        MqttClientSubscribeOptionsValidator.ThrowIfNotSupported(options, MqttProtocolVersion.V500);
    }
}
