// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using MQTTnet.AspNetCore;
using MQTTnet.Exceptions;
using MQTTnet.Formatter;
using MQTTnet.Packets;

namespace MQTTnet.Tests.ASP;

[TestClass]
public sealed class ReaderExtensionsTest
{
    [TestMethod]
    public void TestTryDeserializeThrowsImmediatelyWhenPacketExceedsMaximumPacketSize()
    {
        var serializer = new MqttPacketFormatterAdapter(MqttProtocolVersion.V500, new MqttBufferWriter(4096, 65535));

        // Only 5 header bytes claiming ~256 MB (no payload buffered yet).
        var headerOnly = new byte[] { 0x30, 0xFF, 0xFF, 0xFF, 0x7F };
        var sequence = new ReadOnlySequence<byte>(headerOnly);

        Assert.ThrowsExactly<MqttPacketTooLargeException>(() =>
            serializer.TryDecode(sequence, 1024, out _, out _, out _, out _));
    }

    [TestMethod]
    public void TestTryDeserializeRejectsNonConnectFirstPacketWhenProtocolUnknown()
    {
        var serializer = new MqttPacketFormatterAdapter(new MqttBufferWriter(4096, 65535));

        var headerOnly = new byte[] { 0x30, 0xFF, 0xFF, 0xFF, 0x7F };
        var sequence = new ReadOnlySequence<byte>(headerOnly);

        Assert.ThrowsExactly<MqttProtocolViolationException>(() =>
            serializer.TryDecode(sequence, 0, out _, out _, out _, out _));
    }

    [TestMethod]
    public void TestTryDeserialize()
    {
        var serializer = new MqttPacketFormatterAdapter(MqttProtocolVersion.V311, new MqttBufferWriter(4096, 65535));

        var buffer = serializer.Encode(new MqttPublishPacket { Topic = "a", PayloadSegment = new byte[5] }).Join();

        var sequence = new ReadOnlySequence<byte>(buffer.Array, buffer.Offset, buffer.Count);

        var part = sequence.Slice(sequence.Start, 0); // empty message should fail
        var result = serializer.TryDecode(part, out _, out _, out _, out _);
        Assert.IsFalse(result);

        part = sequence.Slice(sequence.Start, 1); // partial fixed header should fail
        result = serializer.TryDecode(part, out _, out _, out _, out _);
        Assert.IsFalse(result);

        part = sequence.Slice(sequence.Start, 4); // partial body should fail
        result = serializer.TryDecode(part, out _, out _, out _, out _);
        Assert.IsFalse(result);

        part = sequence; // complete msg should work
        result = serializer.TryDecode(part, out _, out _, out _, out _);
        Assert.IsTrue(result);
    }
}