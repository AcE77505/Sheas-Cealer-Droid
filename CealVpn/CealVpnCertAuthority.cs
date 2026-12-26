using Sheas_Cealer_Droid.Consts;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;

namespace Sheas_Cealer_Droid.CealVpn;

internal static class CealVpnCertAuthority
{
    private const string CaInstallLogPath = "/data/local/tmp/cealer_ca_install.log";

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

    internal static byte[] GetCaDerBytes() => GetOrCreateCa().Export(X509ContentType.Cert);

    internal static string GetSubjectHashOld(X509Certificate2 certificate)
    {
        byte[] hash = MD5.HashData(certificate.SubjectName.RawData);
        uint value = (uint)(hash[0] | (hash[1] << 8) | (hash[2] << 16) | (hash[3] << 24));

        return value.ToString("x8");
    }

    internal static async Task<(bool success, string detail)> InstallCaToSystemStoreAsync()
    {
        X509Certificate2 caCertificate = GetOrCreateCa();
        string subjectHash = GetSubjectHashOld(caCertificate);
        string derPath = Path.Combine(MainConst.AppDataPath, CealVpnConst.CaDerFileName);

        await File.WriteAllBytesAsync(derPath, GetCaDerBytes()).ConfigureAwait(false);

        string targetPath = $"{CealVpnConst.CaInstallPath}/{subjectHash}.0";
        string script =
            $"exec >{CaInstallLogPath} 2>&1; " +
            "id; " +
            $"mkdir -p {CealVpnConst.CaInstallPath}; " +
            "mount -o rw,remount /system 2>/dev/null; " +
            "mount -o rw,remount / 2>/dev/null; " +
            $"cp '{derPath}' '{targetPath}' || exit 11; " +
            $"chmod 644 '{targetPath}' || exit 12; " +
            $"chown root:root '{targetPath}' 2>/dev/null; " +
            $"(chcon u:object_r:system_security_cacerts_file:s0 '{targetPath}' 2>/dev/null || restorecon '{targetPath}' 2>/dev/null || true); " +
            "echo CEALER_CA_INSTALL_OK";

        (int exitCode, string log) = await RunSuAsync(script).ConfigureAwait(false);

        if (exitCode == 0 && log.Contains("CEALER_CA_INSTALL_OK", StringComparison.Ordinal))
            return (true, targetPath);

        string detail = log.Trim();

        if (detail.Length == 0)
            detail = $"su exited with code {exitCode}";

        if (detail.Length > 400)
            detail = detail[..400];

        return (false, detail);
    }

    private static async Task<(int exitCode, string log)> RunSuAsync(string script)
    {
        try { if (File.Exists(CaInstallLogPath)) File.Delete(CaInstallLogPath); }
        catch { }

        Java.Lang.Process? process;

        try
        {
            process = Java.Lang.Runtime.GetRuntime()!.Exec(["su", "-c", script]);
        }
        catch (Exception exception)
        {
            return (-1, exception.Message);
        }

        if (process == null)
            return (-1, "Failed to start su.");

        Task waitTask = Task.Run(() =>
        {
            try { process.WaitFor(); }
            catch { }
        });

        if (await Task.WhenAny(waitTask, Task.Delay(20000)).ConfigureAwait(false) != waitTask)
        {
            try { process.Destroy(); }
            catch { }

            return (-2, "su timed out.");
        }

        int exitCode;

        try { exitCode = process.ExitValue(); }
        catch { exitCode = -1; }

        string log = string.Empty;

        try { if (File.Exists(CaInstallLogPath)) log = File.ReadAllText(CaInstallLogPath); }
        catch { }

        try { process.Dispose(); }
        catch { }

        return (exitCode, log);
    }

    private static void TryRestrictFilePermission(string path)
    {
        try { File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        catch { }
    }
}
