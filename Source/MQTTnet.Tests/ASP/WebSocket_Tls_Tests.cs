// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MQTTnet.AspNetCore;
using MQTTnet.Exceptions;

namespace MQTTnet.Tests.ASP;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class WebSocket_Tls_Tests
{
    [TestMethod]
    public async Task Connect_Fails_With_Untrusted_Certificate()
    {
        await using var server = await StartServer();

        await Assert.ThrowsAsync<MqttCommunicationException>(() => Connect(server.Uri, _ => { }));
    }

    [TestMethod]
    public async Task Connect_With_AllowUntrustedCertificates()
    {
        await using var server = await StartServer();

        await Connect(server.Uri, o => o.WithAllowUntrustedCertificates());
    }

    [TestMethod]
    public async Task Connect_With_TrustChain()
    {
        await using var server = await StartServer();

        await Connect(server.Uri, o => o.WithTrustChain(new X509Certificate2Collection(server.PublicCertificate)));
    }

    [TestMethod]
    public async Task Connect_Fails_With_Other_TrustChain()
    {
        await using var server = await StartServer();
        using var otherCertificate = CreateCertificate();

        await Assert.ThrowsAsync<MqttCommunicationException>(() => Connect(server.Uri, o => o.WithTrustChain(new X509Certificate2Collection(otherCertificate))));
    }

    [TestMethod]
    public async Task Validation_Handler_Gets_Result_Of_TrustChain()
    {
        await using var server = await StartServer();

        await Connect(
            server.Uri,
            o => o.WithTrustChain(new X509Certificate2Collection(server.PublicCertificate))
                .WithCertificateValidationHandler(e => e.SslPolicyErrors == SslPolicyErrors.None));
    }

    static async Task Connect(string uri, Action<MqttClientTlsOptionsBuilder> configureTls)
    {
        using var client = new MqttClientFactory().CreateMqttClient();

        var options = new MqttClientOptionsBuilder()
            .WithWebSocketServer(o => o.WithUri(uri))
            .WithTlsOptions(o =>
            {
                o.UseTls();
                configureTls(o);
            })
            .WithTimeout(TimeSpan.FromSeconds(10))
            .Build();

        await client.ConnectAsync(options);
        await client.DisconnectAsync();
    }

    static X509Certificate2 CreateCertificate()
    {
        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        sanBuilder.AddDnsName("localhost");

        using var rsa = RSA.Create();
        var certRequest = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        certRequest.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        certRequest.CertificateExtensions.Add(sanBuilder.Build());

        using var certificate = certRequest.CreateSelfSigned(DateTimeOffset.Now.AddMinutes(-10), DateTimeOffset.Now.AddMinutes(10));
#pragma warning disable SYSLIB0057
        return new X509Certificate2(certificate.Export(X509ContentType.Pfx), (string)null, X509KeyStorageFlags.MachineKeySet | X509KeyStorageFlags.Exportable);
#pragma warning restore SYSLIB0057
    }

    static async Task<TestServer> StartServer()
    {
        var certificate = CreateCertificate();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0, l => l.UseHttps(certificate)));
        builder.Services.AddHostedMqttServer(o => o.WithoutDefaultEndpoint());
        builder.Services.AddMqttConnectionHandler();
        builder.Services.AddConnections();

        var app = builder.Build();
        app.MapMqtt("/mqtt");
        await app.StartAsync();

        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var port = new Uri(address).Port;

#pragma warning disable SYSLIB0057
        var publicCertificate = new X509Certificate2(certificate.Export(X509ContentType.Cert));
#pragma warning restore SYSLIB0057

        return new TestServer(app, certificate, publicCertificate, $"wss://127.0.0.1:{port}/mqtt");
    }

    sealed class TestServer(WebApplication app, X509Certificate2 certificate, X509Certificate2 publicCertificate, string uri) : IAsyncDisposable
    {
        public X509Certificate2 PublicCertificate { get; } = publicCertificate;

        public string Uri { get; } = uri;

        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
            certificate.Dispose();
            PublicCertificate.Dispose();
        }
    }
}
