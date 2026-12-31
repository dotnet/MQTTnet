// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Security.Cryptography.X509Certificates;

namespace MQTTnet.Certificates;

public class BlobCertificateProvider(byte[] blob) : ICertificateProvider
{
    public byte[] Blob { get; } = blob ?? throw new ArgumentNullException(nameof(blob));

    public string Password { get; set; }

    public X509Certificate2 GetCertificate()
    {
        #if NET10_0_OR_GREATER

        // LoadCertificate only reads a single DER or PEM certificate. A PFX (e.g. from Export(X509ContentType.Pfx))
        // has to be loaded via LoadPkcs12, also without a password. Otherwise, the private key is missing.
        if (string.IsNullOrEmpty(Password) && X509Certificate2.GetCertContentType(Blob) != X509ContentType.Pkcs12)
        {
            return X509CertificateLoader.LoadCertificate(Blob);
        }

        return X509CertificateLoader.LoadPkcs12(Blob, Password);

        #else

        if (string.IsNullOrEmpty(Password))
        {
            // Use a different overload when no password is specified. Otherwise, the constructor will fail.
            return new X509Certificate2(Blob);
        }

        return new X509Certificate2(Blob, Password);

        #endif
    }
}