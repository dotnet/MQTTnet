// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace MQTTnet.Server.Internal;

// Sessions by wildcard topic filter, as a tree with one level of the filter per node, so a publish
// only visits the filters that can match its topic instead of every session with a wildcard filter.
// The result is a superset of the matching sessions: the caller still checks each session's own
// subscriptions (which apply the '$' topic rule this tree ignores). Filters the tree cannot represent
// (a wildcard mixed with other characters in one level, '#' before the last level, more than
// MaxIndexedLevels levels) are kept apart and returned for every topic. Not thread safe: the sessions manager guards it with its sessions lock.
public sealed class MqttWildcardSubscriberTree
{
    // Clients choose how many levels a filter and a topic have (up to 65,535). The limit bounds the recursion
    // in Collect, where a stack overflow would end the process, and the nodes that one filter can create.
    const int MaxIndexedLevels = 64;

    readonly Node _root = new();

    // Sessions with a filter the tree cannot represent, with those filters.
    readonly Dictionary<MqttSession, HashSet<string>> _unindexedSessions = [];

    public void Add(string topicFilter, MqttSession session)
    {
        if (!TrySplit(topicFilter, out var levels, out var isMultiLevel))
        {
            if (!_unindexedSessions.TryGetValue(session, out var filters))
            {
                filters = new HashSet<string>(StringComparer.Ordinal);
                _unindexedSessions.Add(session, filters);
            }

            filters.Add(topicFilter);
            return;
        }

        var node = _root;
        foreach (var level in levels)
        {
            node.Children ??= new Dictionary<string, Node>(StringComparer.Ordinal);
            if (!node.Children.TryGetValue(level, out var child))
            {
                child = new Node();
                node.Children.Add(level, child);
            }

            node = child;
        }

        if (isMultiLevel)
        {
            (node.MultiLevelSessions ??= []).Add(session);
        }
        else
        {
            (node.Sessions ??= []).Add(session);
        }
    }

    public void Remove(string topicFilter, MqttSession session)
    {
        if (!TrySplit(topicFilter, out var levels, out var isMultiLevel))
        {
            if (_unindexedSessions.TryGetValue(session, out var filters) && filters.Remove(topicFilter) && filters.Count == 0)
            {
                _unindexedSessions.Remove(session);
            }

            return;
        }

        var path = new Node[levels.Length + 1];
        path[0] = _root;
        for (var i = 0; i < levels.Length; i++)
        {
            if (path[i].Children == null || !path[i].Children.TryGetValue(levels[i], out var child))
            {
                return;
            }

            path[i + 1] = child;
        }

        var node = path[levels.Length];
        if (isMultiLevel)
        {
            node.MultiLevelSessions?.Remove(session);
        }
        else
        {
            node.Sessions?.Remove(session);
        }

        // Drop the nodes left empty, deepest first.
        for (var i = levels.Length; i > 0 && path[i].IsEmpty; i--)
        {
            path[i - 1].Children.Remove(levels[i - 1]);
        }
    }

    // Adds every session with a filter that may match the topic.
    public void CollectCandidates(string topic, HashSet<MqttSession> candidates)
    {
        foreach (var session in _unindexedSessions.Keys)
        {
            candidates.Add(session);
        }

        if (_root.IsEmpty)
        {
            return;
        }

        Collect(_root, topic.Split(MqttTopicFilterComparer.LevelSeparator), 0, candidates);
    }

    public bool IsEmpty => _root.IsEmpty && _unindexedSessions.Count == 0;

    static void Collect(Node node, string[] levels, int index, HashSet<MqttSession> candidates)
    {
        // "a/#" matches "a" and everything below it.
        if (node.MultiLevelSessions != null)
        {
            candidates.UnionWith(node.MultiLevelSessions);
        }

        if (index == levels.Length)
        {
            if (node.Sessions != null)
            {
                candidates.UnionWith(node.Sessions);
            }

            return;
        }

        if (node.Children == null)
        {
            return;
        }

        if (node.Children.TryGetValue(levels[index], out var child))
        {
            Collect(child, levels, index + 1, candidates);
        }

        // A client can publish to a topic with a "+" level. The lookup above has then already visited this
        // child; visiting it again would double the work at every level.
        if (levels[index] != "+" && node.Children.TryGetValue("+", out var singleLevel))
        {
            Collect(singleLevel, levels, index + 1, candidates);
        }
    }

    // Splits a filter into the levels to walk; a trailing "#" is returned as isMultiLevel instead of a level.
    // Returns false for a filter whose wildcards are not whole levels, with "#" before the last level, or with
    // more than MaxIndexedLevels levels.
    static bool TrySplit(string topicFilter, out string[] levels, out bool isMultiLevel)
    {
        levels = topicFilter.Split(MqttTopicFilterComparer.LevelSeparator);
        isMultiLevel = false;

        if (levels.Length > MaxIndexedLevels)
        {
            return false;
        }

        for (var i = 0; i < levels.Length; i++)
        {
            var level = levels[i];
            if (level.Length == 1 && level[0] == MqttTopicFilterComparer.MultiLevelWildcard)
            {
                if (i != levels.Length - 1)
                {
                    return false;
                }

                isMultiLevel = true;
            }
            else if (level.Length != 1 && level.AsSpan().IndexOfAny(MqttTopicFilterComparer.SingleLevelWildcard, MqttTopicFilterComparer.MultiLevelWildcard) >= 0)
            {
                return false;
            }
        }

        if (isMultiLevel)
        {
            Array.Resize(ref levels, levels.Length - 1);
        }

        return true;
    }

    sealed class Node
    {
        public Dictionary<string, Node> Children;

        // Sessions whose filter ends at this node, and sessions whose filter is this node followed by "#".
        public HashSet<MqttSession> MultiLevelSessions;
        public HashSet<MqttSession> Sessions;

        public bool IsEmpty => (Children == null || Children.Count == 0) && (Sessions == null || Sessions.Count == 0) &&
                               (MultiLevelSessions == null || MultiLevelSessions.Count == 0);
    }
}
