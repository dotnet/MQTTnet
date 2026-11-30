// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MQTTnet.Certificates;

namespace MQTTnet.Tests;

// ReSharper disable InconsistentNaming
[TestClass]
public sealed class BlobCertificateProvider_Tests
{
    [TestMethod]
    public void Load_Pfx_Without_Password()
    {
        using var certificate = CreateCertificate();
        var provider = new BlobCertificateProvider(certificate.Export(X509ContentType.Pfx));

        using var loadedCertificate = provider.GetCertificate();

        Assert.AreEqual(certificate.Thumbprint, loadedCertificate.Thumbprint);
        Assert.IsTrue(loadedCertificate.HasPrivateKey);
    }

    [TestMethod]
    public void Load_Pfx_With_Password()
    {
        using var certificate = CreateCertificate();
        var provider = new BlobCertificateProvider(certificate.Export(X509ContentType.Pfx, "secret"))
        {
            Password = "secret"
        };

        using var loadedCertificate = provider.GetCertificate();

        Assert.AreEqual(certificate.Thumbprint, loadedCertificate.Thumbprint);
        Assert.IsTrue(loadedCertificate.HasPrivateKey);
    }

    [TestMethod]
    public void Load_Der_Certificate()
    {
        using var certificate = CreateCertificate();
        var provider = new BlobCertificateProvider(certificate.Export(X509ContentType.Cert));

        using var loadedCertificate = provider.GetCertificate();

        Assert.AreEqual(certificate.Thumbprint, loadedCertificate.Thumbprint);
        Assert.IsFalse(loadedCertificate.HasPrivateKey);
    }

    static X509Certificate2 CreateCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(DateTimeOffset.Now.AddMinutes(-10), DateTimeOffset.Now.AddMinutes(10));
    }
}
