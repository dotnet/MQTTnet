// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using MQTTnet.Channel;
using MQTTnet.Diagnostics.Logger;
using MQTTnet.Exceptions;
using MQTTnet.Formatter;
using MQTTnet.Internal;
using MQTTnet.Packets;
using MQTTnet.Protocol;

namespace MQTTnet.Adapter;

public sealed class MqttChannelAdapter : Disposable, IMqttChannelAdapter
{
    const uint ErrorOperationAborted = 0x800703E3;
    const int ReadBufferSize = 4096;

    readonly IMqttChannel _channel;
    readonly byte[] _fixedHeaderBuffer = new byte[2];
    readonly MqttNetSourceLogger _logger;
    readonly byte[] _singleByteBuffer = new byte[1];
    readonly AsyncLock _syncRoot = new();

    Statistics _statistics; // mutable struct, don't make readonly!

    public MqttChannelAdapter(IMqttChannel channel, MqttPacketFormatterAdapter packetFormatterAdapter, IMqttNetLogger logger)
    {
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));

        PacketFormatterAdapter = packetFormatterAdapter ?? throw new ArgumentNullException(nameof(packetFormatterAdapter));

        ArgumentNullException.ThrowIfNull(logger);

        _logger = logger.WithSource(nameof(MqttChannelAdapter));
    }

    public bool AllowPacketFragmentation { get; set; } = true;

    public long BytesReceived => Volatile.Read(ref _statistics._bytesReceived);

    public long BytesSent => Volatile.Read(ref _statistics._bytesSent);

    public X509Certificate2 ClientCertificate => _channel.ClientCertificate;

    public EndPoint RemoteEndPoint => _channel.RemoteEndPoint;

    public EndPoint LocalEndPoint => _channel.LocalEndPoint;

    public bool IsSecureConnection => _channel.IsSecureConnection;

    public uint MaximumOutboundPacketSize { get; set; }

    public uint MaximumPacketSize { get; set; }

    public MqttPacketFormatterAdapter PacketFormatterAdapter { get; }

    public MqttPacketInspector PacketInspector { get; set; }

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        try
        {
            /*
             * We have to implement a small workaround here to support connecting in Xamarin
             * with a disabled WiFi network. If the WiFi is disabled the connect method will
             * block forever. Even a cancellation token is not supported properly.
             */

            var timeout = new TaskCompletionSource<object>();
            await using (cancellationToken.Register(() => timeout.TrySetResult(null)))
            {
                var connectTask = Task.Run(
                    async () =>
                    {
                        try
                        {
                            await _channel.ConnectAsync(cancellationToken).ConfigureAwait(false);
                        }
                        catch
                        {
                            // If the timeout is already reached the exception is no longer of interest and
                            // must be catched. Otherwise it will arrive at the TaskScheduler.UnobservedTaskException.
                            if (!timeout.Task.IsCompleted)
                            {
                                throw;
                            }
                        }
                    },
                    CancellationToken.None);

                await Task.WhenAny(connectTask, timeout.Task).ConfigureAwait(false);

                if (timeout.Task.IsCompleted && !connectTask.IsCompleted)
                {
                    throw new OperationCanceledException("MQTT connect canceled.", cancellationToken);
                }

                // Make sure that the exception from the connect task gets thrown.
                await connectTask.ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            if (!WrapAndThrowException(exception))
            {
                throw;
            }
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        try
        {
            await _channel.DisconnectAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            if (!WrapAndThrowException(exception))
            {
                throw;
            }
        }
    }

    public async Task<MqttPacket> ReceivePacketAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        try
        {
            var localPacketInspector = PacketInspector;
            localPacketInspector?.BeginReceivePacket();

            ReceivedMqttPacket receivedPacket;
            var receivedPacketTask = ReceiveAsync(cancellationToken);
            if (receivedPacketTask.IsCompleted)
            {
                receivedPacket = receivedPacketTask.GetAwaiter().GetResult();
            }
            else
            {
                receivedPacket = await receivedPacketTask.ConfigureAwait(false);
            }

            if (receivedPacket.TotalLength == 0 || cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            if (localPacketInspector != null)
            {
                await localPacketInspector.EndReceivePacket().ConfigureAwait(false);
            }

            Interlocked.Add(ref _statistics._bytesSent, receivedPacket.TotalLength);

            if (PacketFormatterAdapter.ProtocolVersion == MqttProtocolVersion.Unknown)
            {
                PacketFormatterAdapter.DetectProtocolVersion(receivedPacket);
            }

            var packet = PacketFormatterAdapter.Decode(receivedPacket);
            if (packet == null)
            {
                throw new MqttProtocolViolationException("Received malformed packet.");
            }

            _logger.Verbose("RX ({0} bytes) <<< {1}", receivedPacket.TotalLength, packet);

            return packet;
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception exception)
        {
            if (!WrapAndThrowException(exception))
            {
                throw;
            }
        }

        return null;
    }

    public void ResetStatistics()
    {
        _statistics.Reset();
    }

    public async Task SendPacketAsync(MqttPacket packet, CancellationToken cancellationToken)
    {
        ThrowIfDisposed();

        // This lock makes sure that multiple threads can send packets at the same time.
        // This is required when a disconnect is sent from another thread while the
        // worker thread is still sending publish packets etc.
        using (await _syncRoot.EnterAsync(cancellationToken).ConfigureAwait(false))
        {
            // Check for cancellation here again because "WaitAsync" might take some time.
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var packetBuffer = PacketFormatterAdapter.Encode(packet);

                var maximumOutboundPacketSize = MaximumOutboundPacketSize;
                if (maximumOutboundPacketSize > 0 && (uint)packetBuffer.Length > maximumOutboundPacketSize)
                {
                    throw new MqttPacketTooLargeException($"Outbound packet size ({packetBuffer.Length} bytes) exceeds the maximum allowed packet size ({maximumOutboundPacketSize} bytes).");
                }

                var localPacketInspector = PacketInspector;
                if (localPacketInspector != null)
                {
                    await localPacketInspector.BeginSendPacket(packetBuffer).ConfigureAwait(false);
                }

                _logger.Verbose("TX ({0} bytes) >>> {1}", packetBuffer.Length, packet);

                if (packetBuffer.Payload.Length == 0 || !AllowPacketFragmentation)
                {
                    await _channel.WriteAsync(new ReadOnlySequence<byte>(packetBuffer.Join()), true, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await _channel.WriteAsync(new ReadOnlySequence<byte>(packetBuffer.Packet), false, cancellationToken).ConfigureAwait(false);
                    await _channel.WriteAsync(packetBuffer.Payload, true, cancellationToken).ConfigureAwait(false);
                }

                Interlocked.Add(ref _statistics._bytesReceived, packetBuffer.Length);
            }
            catch (Exception exception)
            {
                if (!WrapAndThrowException(exception))
                {
                    throw;
                }
            }
            finally
            {
                PacketFormatterAdapter.Cleanup();
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _channel.Dispose();
            _syncRoot.Dispose();
        }

        base.Dispose(disposing);
    }

    async Task<ReadBodyLengthResult> ReadBodyLengthAsync(byte initialEncodedByte, CancellationToken cancellationToken)
    {
        var offset = 0;
        var multiplier = 128;
        var value = initialEncodedByte & 127;
        int encodedByte = initialEncodedByte;

        while ((encodedByte & 128) != 0)
        {
            offset++;
            if (offset > 3)
            {
                throw new MqttProtocolViolationException("Remaining length is invalid.");
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return ReadBodyLengthResult.Canceled;
            }

            var readCount = await _channel.ReadAsync(_singleByteBuffer, 0, 1, cancellationToken).ConfigureAwait(false);

            if (cancellationToken.IsCancellationRequested)
            {
                return ReadBodyLengthResult.Canceled;
            }

            if (readCount == 0)
            {
                return ReadBodyLengthResult.ConnectionClosed;
            }

            PacketInspector?.FillReceiveBuffer(_singleByteBuffer);

            encodedByte = _singleByteBuffer[0];

            value += (encodedByte & 127) * multiplier;

            var minHeaderLength = (encodedByte & 128) != 0 ? 2 + offset + 1 : 2 + offset;
            ThrowIfPacketTooLarge(minHeaderLength + value);

            multiplier *= 128;
        }

        return new ReadBodyLengthResult
        {
            BodyLength = value,
            AdditionalHeaderBytes = offset
        };
    }

    async Task<ReadFixedHeaderResult> ReadFixedHeaderAsync(CancellationToken cancellationToken)
    {
        // The MQTT fixed header contains 1 byte of flags and at least 1 byte for the remaining data length.
        // So in all cases at least 2 bytes must be read for a complete MQTT packet.
        var buffer = _fixedHeaderBuffer;
        var totalBytesRead = 0;

        while (totalBytesRead < buffer.Length)
        {
            // Check two times for cancellation because the call to _ReadAsync_ might block for some time.
            if (cancellationToken.IsCancellationRequested)
            {
                return ReadFixedHeaderResult.Canceled;
            }

            int bytesRead;
            try
            {
                bytesRead = await _channel.ReadAsync(buffer, totalBytesRead, buffer.Length - totalBytesRead, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return ReadFixedHeaderResult.Canceled;
            }
            catch (SocketException)
            {
                return ReadFixedHeaderResult.ConnectionClosed;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return ReadFixedHeaderResult.Canceled;
            }

            if (bytesRead == 0)
            {
                return ReadFixedHeaderResult.ConnectionClosed;
            }

            totalBytesRead += bytesRead;
        }

        PacketInspector?.FillReceiveBuffer(buffer);

        if (PacketFormatterAdapter.ProtocolVersion == MqttProtocolVersion.Unknown && (buffer[0] >> 4) != (int)MqttControlPacketType.Connect)
        {
            throw new MqttProtocolViolationException("First received packet was no 'CONNECT' packet [MQTT-3.1.0-1].");
        }

        var initialBodyLength = buffer[1] & 127;
        var minHeaderLength = (buffer[1] & 128) != 0 ? 3 : 2;
        ThrowIfPacketTooLarge(minHeaderLength + initialBodyLength);

        var hasRemainingLength = buffer[1] != 0;
        if (!hasRemainingLength)
        {
            return new ReadFixedHeaderResult
            {
                FixedHeader = new MqttFixedHeader(buffer[0], 0, totalBytesRead)
            };
        }

        var bodyLengthResult = await ReadBodyLengthAsync(buffer[1], cancellationToken).ConfigureAwait(false);
        if (bodyLengthResult.IsCanceled)
        {
            return ReadFixedHeaderResult.Canceled;
        }

        if (bodyLengthResult.IsConnectionClosed)
        {
            return ReadFixedHeaderResult.ConnectionClosed;
        }

        totalBytesRead += bodyLengthResult.AdditionalHeaderBytes + bodyLengthResult.BodyLength;
        ThrowIfPacketTooLarge(totalBytesRead);

        return new ReadFixedHeaderResult
        {
            FixedHeader = new MqttFixedHeader(buffer[0], bodyLengthResult.BodyLength, totalBytesRead)
        };
    }

    async Task<ReceivedMqttPacket> ReceiveAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ReceivedMqttPacket.Empty;
        }

        var readFixedHeaderResult = await ReadFixedHeaderAsync(cancellationToken).ConfigureAwait(false);

        if (readFixedHeaderResult.IsCanceled || cancellationToken.IsCancellationRequested)
        {
            return ReceivedMqttPacket.Empty;
        }

        if (readFixedHeaderResult.IsConnectionClosed)
        {
            return ReceivedMqttPacket.Empty;
        }

        var fixedHeader = readFixedHeaderResult.FixedHeader;
        ThrowIfPacketTooLarge(fixedHeader.TotalLength);

        if (fixedHeader.RemainingLength == 0)
        {
            return new ReceivedMqttPacket(fixedHeader.Flags, EmptyBuffer.ArraySegment, fixedHeader.TotalLength);
        }

        var bodyLength = fixedHeader.RemainingLength;
        var headerLength = fixedHeader.TotalLength - bodyLength;

        if (bodyLength <= ReadBufferSize)
        {
            var smallBody = GC.AllocateUninitializedArray<byte>(bodyLength);
            var smallBodyOffset = 0;

            while (smallBodyOffset < bodyLength)
            {
                var readBytes = await _channel.ReadAsync(smallBody, smallBodyOffset, bodyLength - smallBodyOffset, cancellationToken).ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested || readBytes == 0)
                {
                    return ReceivedMqttPacket.Empty;
                }

                smallBodyOffset += readBytes;
                ThrowIfPacketTooLarge(headerLength + smallBodyOffset);
            }

            PacketInspector?.FillReceiveBuffer(smallBody);

            return new ReceivedMqttPacket(fixedHeader.Flags, new ArraySegment<byte>(smallBody, 0, bodyLength), fixedHeader.TotalLength);
        }

        // For larger payloads, read in chunks and grow a pooled buffer incrementally as bytes arrive
        // so that a client claiming a large RemainingLength cannot force a huge upfront allocation.
        var rentedBuffer = ArrayPool<byte>.Shared.Rent(ReadBufferSize);
        try
        {
            var bodyOffset = 0;

            while (bodyOffset < bodyLength)
            {
                var chunkSize = Math.Min(ReadBufferSize, bodyLength - bodyOffset);

                if (rentedBuffer.Length - bodyOffset < chunkSize)
                {
                    var newCapacity = (int)Math.Min((long)bodyLength, (long)rentedBuffer.Length * 2);
                    if (newCapacity < bodyOffset + chunkSize)
                    {
                        newCapacity = bodyOffset + chunkSize;
                    }

                    var newBuffer = ArrayPool<byte>.Shared.Rent(newCapacity);
                    Buffer.BlockCopy(rentedBuffer, 0, newBuffer, 0, bodyOffset);
                    ArrayPool<byte>.Shared.Return(rentedBuffer);
                    rentedBuffer = newBuffer;
                }

                var readBytes = await _channel.ReadAsync(rentedBuffer, bodyOffset, chunkSize, cancellationToken).ConfigureAwait(false);

                if (cancellationToken.IsCancellationRequested || readBytes == 0)
                {
                    return ReceivedMqttPacket.Empty;
                }

                bodyOffset += readBytes;
                ThrowIfPacketTooLarge(headerLength + bodyOffset);
            }

            var body = GC.AllocateUninitializedArray<byte>(bodyLength);
            Buffer.BlockCopy(rentedBuffer, 0, body, 0, bodyLength);

            PacketInspector?.FillReceiveBuffer(body);

            var bodySegment = new ArraySegment<byte>(body, 0, bodyLength);
            return new ReceivedMqttPacket(fixedHeader.Flags, bodySegment, fixedHeader.TotalLength);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rentedBuffer);
        }
    }

    void ThrowIfPacketTooLarge(int packetLength)
    {
        var maximumPacketSize = MaximumPacketSize;
        if (maximumPacketSize > 0 && (uint)packetLength > maximumPacketSize)
        {
            throw new MqttPacketTooLargeException($"Packet size ({packetLength} bytes) exceeds the configured maximum packet size ({maximumPacketSize} bytes).");
        }
    }

    static bool WrapAndThrowException(Exception exception)
    {
        if (exception is OperationCanceledException || exception is MqttCommunicationTimedOutException || exception is MqttCommunicationException ||
            exception is MqttProtocolViolationException)
        {
            return false;
        }

        if (exception is IOException && exception.InnerException is SocketException innerException)
        {
            exception = innerException;
        }

        if (exception is SocketException socketException)
        {
            if (socketException.SocketErrorCode == SocketError.OperationAborted)
            {
                throw new OperationCanceledException();
            }

            if (socketException.SocketErrorCode == SocketError.ConnectionAborted)
            {
                throw new MqttCommunicationException(socketException);
            }
        }

        if (exception is COMException comException)
        {
            if ((uint)comException.HResult == ErrorOperationAborted)
            {
                throw new OperationCanceledException();
            }
        }

        throw new MqttCommunicationException(exception);
    }

    readonly struct ReadBodyLengthResult
    {
        public static ReadBodyLengthResult Canceled => new() { IsCanceled = true };

        public static ReadBodyLengthResult ConnectionClosed => new() { IsConnectionClosed = true };

        public int AdditionalHeaderBytes { get; init; }

        public int BodyLength { get; init; }

        public bool IsCanceled { get; init; }

        public bool IsConnectionClosed { get; init; }
    }

    struct Statistics
    {
        public long _bytesReceived;
        public long _bytesSent;

        public void Reset()
        {
            Volatile.Write(ref _bytesReceived, 0);
            Volatile.Write(ref _bytesSent, 0);
        }
    }
}