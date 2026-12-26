using Sheas_Cealer_Droid.Consts;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Sheas_Cealer_Droid.CealVpn;

internal static class CealVpnCertAuthority
{
    private static readonly object SyncRoot = new();
    private static readonly Dictionary<string, X509Certificate2> LeafCertificateCache = new(StringComparer.OrdinalIgnoreCase);

    private static X509Certificate2? CaCertificate;
    private static RSA? LeafKey;

    internal static string CaCertPath => Path.Combine(MainConst.AppDataPath, CealVpnConst.CaCertFileName);
    internal static string CaKeyPath => Path.Combine(MainConst.AppDataPath, CealVpnConst.CaKeyFileName);

    internal static X509Certificate2 GetOrCreateCa()
    {
        lock (SyncRoot)
            return GetOrCreateCaLocked();
    }

    private static X509Certificate2 GetOrCreateCaLocked()
    {
        if (CaCertificate != null)
            return CaCertificate;

        if (File.Exists(CaCertPath) && File.Exists(CaKeyPath))
        {
            CaCertificate = X509Certificate2.CreateFromPem(File.ReadAllText(CaCertPath), File.ReadAllText(CaKeyPath));

            return CaCertificate;
        }

        Directory.CreateDirectory(MainConst.AppDataPath);

        using RSA caKey = RSA.Create(2048);
        CertificateRequest request = new(new X500DistinguishedName("CN=Cealer VPN CA, O=Cealer, OU=CealVpn"), caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

        DateTimeOffset now = DateTimeOffset.UtcNow;
        X509Certificate2 certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(10));

        File.WriteAllText(CaCertPath, certificate.ExportCertificatePem());
        File.WriteAllText(CaKeyPath, caKey.ExportPkcs8PrivateKeyPem());

        TryRestrictFilePermission(CaKeyPath);

        CaCertificate = certificate;

        return CaCertificate;
    }

    internal static X509Certificate2 GetLeafCertificate(string host)
    {
        lock (SyncRoot)
        {
            if (LeafCertificateCache.TryGetValue(host, out X509Certificate2? cachedCertificate))
                return cachedCertificate;

            X509Certificate2 rootCertificate = GetOrCreateCaLocked();

            LeafKey ??= RSA.Create(2048);

            string commonName = host.Length > 64 ? host[..64] : host;
            CertificateRequest request = new(new X500DistinguishedName($"CN={commonName}"), LeafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, true));

            SubjectAlternativeNameBuilder alternativeNameBuilder = new();

            if (IPAddress.TryParse(host, out IPAddress? ipAddress))
                alternativeNameBuilder.AddIpAddress(ipAddress);
            else
                alternativeNameBuilder.AddDnsName(host);

            request.CertificateExtensions.Add(alternativeNameBuilder.Build());
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

            byte[] serialNumber = new byte[16];
            RandomNumberGenerator.Fill(serialNumber);
            serialNumber[0] &= 0x7F;

            DateTimeOffset now = DateTimeOffset.UtcNow;

            using X509Certificate2 unsignedCertificate = request.Create(rootCertificate, now.AddDays(-1), now.AddDays(90), serialNumber);
            X509Certificate2 signedCertificate = unsignedCertificate.CopyWithPrivateKey(LeafKey);

            LeafCertificateCache[host] = signedCertificate;

            return signedCertificate;
        }
    }

    internal static string GetSubjectHashOld(X509Certificate2 certificate)
    {
        byte[] hash = MD5.HashData(certificate.SubjectName.RawData);
        uint value = (uint)(hash[0] | (hash[1] << 8) | (hash[2] << 16) | (hash[3] << 24));

        return value.ToString("x8");
    }

    internal static byte[] GetCaPemBytes() =>
        System.Text.Encoding.ASCII.GetBytes(GetOrCreateCa().ExportCertificatePem());

    internal static string GetCaExportFileName()
    {
        string subjectHash = GetSubjectHashOld(GetOrCreateCa());

        return $"{subjectHash}.0";
    }

    private static void TryRestrictFilePermission(string path)
    {
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        catch { }
    }
}
