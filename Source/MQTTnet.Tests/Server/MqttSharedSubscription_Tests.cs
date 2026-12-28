// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using MQTTnet.Server.Internal;

namespace MQTTnet.Tests.Server;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class MqttSharedSubscription_Tests
{
    [TestMethod]
    [DataRow("$share/G/A", "A")]
    [DataRow("$share/G/A/B", "A/B")]
    [DataRow("$share/G//A", "/A")]
    [DataRow("$share/G/#", "#")]
    [DataRow("$share/G/+/B", "+/B")]
    public void Get_Topic_Filter(string topic, string expectedTopicFilter)
    {
        Assert.IsTrue(MqttSharedSubscription.IsSharedSubscription(topic));
        Assert.IsTrue(MqttSharedSubscription.TryGetTopicFilter(topic, out var topicFilter));
        Assert.AreEqual(expectedTopicFilter, topicFilter);
    }

    [TestMethod]
    [DataRow("$share/")]
    [DataRow("$share/G")]
    [DataRow("$share/G/")]
    [DataRow("$share//A")]
    [DataRow("$share/+/A")]
    [DataRow("$share/G+/A")]
    [DataRow("$share/G#/A")]
    public void Detect_Invalid_Shared_Subscription(string topic)
    {
        Assert.IsTrue(MqttSharedSubscription.IsSharedSubscription(topic));
        Assert.IsFalse(MqttSharedSubscription.TryGetTopicFilter(topic, out _));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("A")]
    [DataRow("$share")]
    [DataRow("$SHARE/G/A")]
    [DataRow("A/$share/G/A")]
    public void Ignore_Other_Topics(string topic)
    {
        Assert.IsFalse(MqttSharedSubscription.IsSharedSubscription(topic));
        Assert.IsFalse(MqttSharedSubscription.TryGetTopicFilter(topic, out _));
    }
}
