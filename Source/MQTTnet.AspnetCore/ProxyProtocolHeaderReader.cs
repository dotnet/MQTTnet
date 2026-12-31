// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Connections;

namespace MQTTnet.AspNetCore;

/// <summary>
///     Reads the PROXY protocol header (version 1 and 2) which load balancers like HAProxy, AWS NLB or Traefik send
///     before the actual payload. See https://www.haproxy.org/download/2.9/doc/proxy-protocol.txt
/// </summary>
static class ProxyProtocolHeaderReader
{
    // "PROXY " + longest possible v1 line including CRLF.
    const int MaxV1HeaderLength = 107;

    const int V2FixedHeaderLength = 16;

    static readonly byte[] V1Prefix = "PROXY "u8.ToArray();

    static readonly byte[] V2Signature = [0x0D, 0x0A, 0x0D, 0x0A, 0x00, 0x0D, 0x0A, 0x51, 0x55, 0x49, 0x54, 0x0A];

    public enum ParseResult
    {
        NeedMoreData,
        Invalid,
        Complete
    }

    /// <summary>
    ///     Reads and removes the header from the connection. If the header contains addresses, the remote and local
    ///     endpoints of the connection are replaced. Returns false if the header is missing or invalid.
    /// </summary>
    public static async Task<bool> TryReadAsync(ConnectionContext connection, CancellationToken cancellationToken)
    {
        var input = connection.Transport.Input;

        while (true)
        {
            var readResult = await input.ReadAsync(cancellationToken).ConfigureAwait(false);
            var buffer = readResult.Buffer;

            var parseResult = TryParse(buffer, out var headerLength, out var source, out var destination);

            if (parseResult == ParseResult.Complete)
            {
                input.AdvanceTo(buffer.GetPosition(headerLength));

                if (source != null)
                {
                    connection.RemoteEndPoint = source;
                    connection.LocalEndPoint = destination;
                }

                return true;
            }

            // Nothing is consumed but everything is examined so that the next read waits for more data.
            input.AdvanceTo(buffer.Start, buffer.End);

            if (parseResult == ParseResult.Invalid || readResult.IsCompleted)
            {
                return false;
            }
        }
    }

    public static ParseResult TryParse(ReadOnlySequence<byte> buffer, out int headerLength, out IPEndPoint source, out IPEndPoint destination)
    {
        headerLength = 0;
        source = null;
        destination = null;

        if (buffer.IsEmpty)
        {
            return ParseResult.NeedMoreData;
        }

        Span<byte> start = stackalloc byte[V2FixedHeaderLength];
        var startLength = (int)Math.Min(buffer.Length, V2FixedHeaderLength);
        buffer.Slice(0, startLength).CopyTo(start);
        start = start[..startLength];

        if (StartsWith(start, V2Signature))
        {
            return TryParseV2(buffer, start, out headerLength, out source, out destination);
        }

        if (StartsWith(start, V1Prefix))
        {
            return TryParseV1(buffer, out headerLength, out source, out destination);
        }

        return ParseResult.Invalid;
    }

    /// <summary>
    ///     Returns true if the data matches the prefix as far as the data goes (so that more data might complete it).
    /// </summary>
    static bool StartsWith(ReadOnlySpan<byte> data, ReadOnlySpan<byte> prefix)
    {
        var length = Math.Min(data.Length, prefix.Length);
        return length > 0 && data[..length].SequenceEqual(prefix[..length]);
    }

    static ParseResult TryParseV1(ReadOnlySequence<byte> buffer, out int headerLength, out IPEndPoint source, out IPEndPoint destination)
    {
        headerLength = 0;
        source = null;
        destination = null;

        var searchArea = buffer.Slice(0, Math.Min(buffer.Length, MaxV1HeaderLength));
        var lineEnd = searchArea.PositionOf((byte)'\n');
        if (lineEnd == null)
        {
            return buffer.Length >= MaxV1HeaderLength ? ParseResult.Invalid : ParseResult.NeedMoreData;
        }

        var line = Encoding.ASCII.GetString(searchArea.Slice(0, lineEnd.Value));
        if (!line.EndsWith('\r'))
        {
            return ParseResult.Invalid;
        }

        headerLength = line.Length + 1;

        // PROXY TCP4 <source address> <destination address> <source port> <destination port>
        // PROXY UNKNOWN [...]
        var parts = line[..^1].Split(' ');
        if (parts.Length >= 2 && parts[1] == "UNKNOWN")
        {
            return ParseResult.Complete;
        }

        if (parts.Length != 6 || (parts[1] != "TCP4" && parts[1] != "TCP6"))
        {
            return ParseResult.Invalid;
        }

        if (!IPAddress.TryParse(parts[2], out var sourceAddress) ||
            !IPAddress.TryParse(parts[3], out var destinationAddress) ||
            !TryParsePort(parts[4], out var sourcePort) ||
            !TryParsePort(parts[5], out var destinationPort))
        {
            return ParseResult.Invalid;
        }

        source = new IPEndPoint(sourceAddress, sourcePort);
        destination = new IPEndPoint(destinationAddress, destinationPort);
        return ParseResult.Complete;
    }

    static ParseResult TryParseV2(
        ReadOnlySequence<byte> buffer,
        ReadOnlySpan<byte> start,
        out int headerLength,
        out IPEndPoint source,
        out IPEndPoint destination)
    {
        headerLength = 0;
        source = null;
        destination = null;

        if (start.Length < V2FixedHeaderLength)
        {
            return ParseResult.NeedMoreData;
        }

        var versionAndCommand = start[12];
        if (versionAndCommand >> 4 != 2)
        {
            return ParseResult.Invalid;
        }

        var command = versionAndCommand & 0x0F;
        if (command > 1)
        {
            return ParseResult.Invalid;
        }

        var addressFamilyAndProtocol = start[13];
        var addressLength = BinaryPrimitives.ReadUInt16BigEndian(start[14..]);

        if (buffer.Length < V2FixedHeaderLength + addressLength)
        {
            return ParseResult.NeedMoreData;
        }

        headerLength = V2FixedHeaderLength + addressLength;

        // LOCAL (0x0): health checks etc. of the proxy itself, the connection endpoints stay as they are.
        if (command == 0)
        {
            return ParseResult.Complete;
        }

        var addresses = buffer.Slice(V2FixedHeaderLength, addressLength).ToArray();
        switch (addressFamilyAndProtocol)
        {
            // TCP over IPv4
            case 0x11 when addresses.Length >= 12:
                source = new IPEndPoint(new IPAddress(addresses.AsSpan(0, 4)), BinaryPrimitives.ReadUInt16BigEndian(addresses.AsSpan(8)));
                destination = new IPEndPoint(new IPAddress(addresses.AsSpan(4, 4)), BinaryPrimitives.ReadUInt16BigEndian(addresses.AsSpan(10)));
                return ParseResult.Complete;

            // TCP over IPv6
            case 0x21 when addresses.Length >= 36:
                source = new IPEndPoint(new IPAddress(addresses.AsSpan(0, 16)), BinaryPrimitives.ReadUInt16BigEndian(addresses.AsSpan(32)));
                destination = new IPEndPoint(new IPAddress(addresses.AsSpan(16, 16)), BinaryPrimitives.ReadUInt16BigEndian(addresses.AsSpan(34)));
                return ParseResult.Complete;

            case 0x11:
            case 0x21:
                return ParseResult.Invalid;

            // Other families (UNSPEC, UNIX sockets, UDP): the header is consumed, the endpoints stay as they are.
            default:
                return ParseResult.Complete;
        }
    }

    static bool TryParsePort(string value, out int port)
    {
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port <= IPEndPoint.MaxPort;
    }
}
