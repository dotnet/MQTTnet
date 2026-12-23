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

    [TestMethod]
    public void Very_Deep_Filter_And_Topic()
    {
        var tree = new MqttWildcardSubscriberTree();
        using var sessions = new SessionFactory();
        var deep = sessions.Create("deep");
        var multiLevel = sessions.Create("multiLevel");

        // 65,535 levels is the most that fits in an MQTT string.
        var topic = new string('/', 65534);
        tree.Add(topic + "+", deep);
        tree.Add(topic + "#", deep);
        tree.Add("/#", multiLevel);

        var candidates = new HashSet<MqttSession>();
        tree.CollectCandidates(topic, candidates);
        Assert.Contains(deep, candidates);
        Assert.Contains(multiLevel, candidates);

        // The session stays a candidate until its last deep filter is removed.
        tree.Remove(topic + "+", deep);
        candidates.Clear();
        tree.CollectCandidates(topic, candidates);
        Assert.Contains(deep, candidates);

        tree.Remove(topic + "#", deep);
        tree.Remove("/#", multiLevel);
        Assert.IsTrue(tree.IsEmpty);
    }

    [TestMethod]
    [DataRow(63)]
    [DataRow(64)]
    [DataRow(65)]
    public void Filters_Around_The_Indexed_Depth_Match(int levels)
    {
        var tree = new MqttWildcardSubscriberTree();
        using var sessions = new SessionFactory();
        var session = sessions.Create("a");
        var topic = string.Join("/", Enumerable.Repeat("a", levels));

        foreach (var filter in new[] { topic[..^1] + "+", topic[..^1] + "#", topic + "/#" })
        {
            Assert.AreEqual(MqttTopicFilterCompareResult.IsMatch, MqttTopicFilterComparer.Compare(topic, filter));
            tree.Add(filter, session);
            var candidates = new HashSet<MqttSession>();
            tree.CollectCandidates(topic, candidates);
            Assert.Contains(session, candidates);
            tree.Remove(filter, session);
            Assert.IsTrue(tree.IsEmpty);
        }
    }

    // The server does not reject a published topic with wildcards. Without the check for a "+" level in the
    // topic, this walk takes 2^60 steps.
    [TestMethod]
    public void Topic_Of_Single_Level_Wildcards_Is_Walked_Once()
    {
        var tree = new MqttWildcardSubscriberTree();
        using var sessions = new SessionFactory();
        var session = sessions.Create("a");
        var path = string.Join("/", Enumerable.Repeat("+", 60));
        tree.Add(path, session);

        var candidates = new HashSet<MqttSession>();
        var walk = Task.Run(() => tree.CollectCandidates(path, candidates));
        Assert.IsTrue(walk.Wait(TimeSpan.FromSeconds(10)), "The walk did not finish.");
        Assert.Contains(session, candidates);
    }

    static string RandomPath(Random random, string[] levels)
    {
        return string.Join("/", Enumerable.Range(0, random.Next(1, 5)).Select(_ => levels[random.Next(levels.Length)]));
    }

    sealed class SessionFactory : IDisposable
    {
        readonly MqttServerEventContainer _events = new();
        readonly MqttServerOptions _options = new MqttServerOptionsBuilder().Build();
        readonly MqttRetainedMessagesManager _retained;
        readonly List<MqttSession> _sessions = [];
        readonly MqttClientSessionsManager _sessionsManager;

        public SessionFactory()
        {
            var logger = new MqttNetNullLogger();
            _retained = new MqttRetainedMessagesManager(_events, logger);
            _sessionsManager = new MqttClientSessionsManager(_options, _retained, _events, logger);
        }

        public MqttSession Create(string clientId)
        {
            var session = new MqttSession(new MqttConnectPacket { ClientId = clientId }, new Hashtable(), _options, _events, _retained, _sessionsManager);
            _sessions.Add(session);
            return session;
        }

        public void Dispose()
        {
            _sessions.ForEach(s => s.Dispose());
            _sessionsManager.Dispose();
            _retained.Dispose();
        }
    }
}
