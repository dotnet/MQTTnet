// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections;
using MQTTnet.Diagnostics.Logger;
using MQTTnet.Packets;
using MQTTnet.Server;
using MQTTnet.Server.Internal;

namespace MQTTnet.Tests.Server;

// The tree only narrows which sessions a publish checks, so it must return every session whose filter
// matches the topic. Compared against MqttTopicFilterComparer on random filters and topics.
// ReSharper disable InconsistentNaming
[TestClass]
public sealed class Wildcard_Subscriber_Tree_Tests
{
    static readonly string[] FilterLevels = ["a", "b", "", "+", "#", "$SYS", "a+", "#b"];
    static readonly string[] TopicLevels = ["a", "b", "", "c", "$SYS"];

    [TestMethod]
    public void Candidates_Include_Every_Matching_Filter()
    {
        var random = new Random(4711);
        var options = new MqttServerOptionsBuilder().Build();
        var events = new MqttServerEventContainer();
        var logger = new MqttNetNullLogger();
        using var retained = new MqttRetainedMessagesManager(events, logger);
        using var sessionsManager = new MqttClientSessionsManager(options, retained, events, logger);

        for (var round = 0; round < 50; round++)
        {
            var tree = new MqttWildcardSubscriberTree();
            var subscriptions = new List<(string Filter, MqttSession Session)>();
            var sessions = Enumerable.Range(0, 20)
                .Select(i => new MqttSession(new MqttConnectPacket { ClientId = $"c{i}" }, new Hashtable(), options, events, retained, sessionsManager))
                .ToList();

            for (var i = 0; i < 200; i++)
            {
                var filter = RandomPath(random, FilterLevels);
                var session = sessions[random.Next(sessions.Count)];
                tree.Add(filter, session);
                subscriptions.Add((filter, session));
            }

            // Remove a random half, some twice, as unsubscribing an unknown filter may do.
            foreach (var (filter, session) in subscriptions.Where(_ => random.Next(2) == 0).ToList())
            {
                tree.Remove(filter, session);
                tree.Remove(filter, session);
                subscriptions.RemoveAll(s => s.Filter == filter && s.Session == session);
            }

            for (var i = 0; i < 300; i++)
            {
                var topic = RandomPath(random, TopicLevels);
                var candidates = new HashSet<MqttSession>();
                tree.CollectCandidates(topic, candidates);

                foreach (var (filter, session) in subscriptions)
                {
                    if (MqttTopicFilterComparer.Compare(topic, filter) == MqttTopicFilterCompareResult.IsMatch)
                    {
                        Assert.Contains(session, candidates, $"topic '{topic}' filter '{filter}'");
                    }
                }

                // Nothing removed comes back, unless the session still has another filter that may match.
                foreach (var session in candidates)
                {
                    Assert.IsTrue(subscriptions.Any(s => s.Session == session), $"topic '{topic}' returned a session without subscriptions");
                }
            }

            foreach (var (filter, session) in subscriptions)
            {
                tree.Remove(filter, session);
            }

            Assert.IsTrue(tree.IsEmpty);
            sessions.ForEach(s => s.Dispose());
        }
    }

    static string RandomPath(Random random, string[] levels)
    {
        return string.Join("/", Enumerable.Range(0, random.Next(1, 5)).Select(_ => levels[random.Next(levels.Length)]));
    }
}
