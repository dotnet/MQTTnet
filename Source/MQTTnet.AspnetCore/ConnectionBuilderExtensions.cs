// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.AspNetCore.Connections;

namespace MQTTnet.AspNetCore;

public static class ConnectionBuilderExtensions
{
    public static IConnectionBuilder UseMqtt(this IConnectionBuilder builder)
    {
        return builder.UseConnectionHandler<MqttConnectionHandler>();
    }

    /// <summary>
    ///     Reads the PROXY protocol header (version 1 or 2) that a load balancer like HAProxy, AWS NLB or Traefik sends
    ///     in front of each connection and uses the client address from it as the remote endpoint of the connection
    ///     (e.g. <c>ValidatingConnectionEventArgs.RemoteEndPoint</c>). Call it before <see cref="UseMqtt" />.
    ///     Connections without a valid header are closed, so only use it on endpoints that are reachable through the proxy only.
    /// </summary>
    /// <param name="builder">The connection builder of the endpoint.</param>
    /// <param name="headerTimeout">How long to wait for the header. The default is 10 seconds.</param>
    public static IConnectionBuilder UseProxyProtocol(this IConnectionBuilder builder, TimeSpan? headerTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var timeout = headerTimeout ?? TimeSpan.FromSeconds(10);

        return builder.Use(
            next => async connection =>
            {
                bool isValidHeader;
                using (var timeoutToken = CancellationTokenSource.CreateLinkedTokenSource(connection.ConnectionClosed))
                {
                    timeoutToken.CancelAfter(timeout);

                    try
                    {
                        isValidHeader = await ProxyProtocolHeaderReader.TryReadAsync(connection, timeoutToken.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        isValidHeader = false;
                    }
                }

                if (!isValidHeader)
                {
                    connection.Abort(new ConnectionAbortedException("Missing or invalid PROXY protocol header."));
                    return;
                }

                await next(connection).ConfigureAwait(false);
            });
    }
}