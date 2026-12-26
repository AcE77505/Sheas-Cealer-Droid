using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Sheas_Cealer_Droid.CealVpn;

internal sealed class CealVpnSocks5Server
{
    private readonly CealVpnRuleMatcher ruleMatcher;
    private readonly CancellationTokenSource stopSource = new();
    private readonly ConcurrentDictionary<string, IPAddress?> ruleAddressCache = new(StringComparer.OrdinalIgnoreCase);
    private TcpListener? listener;

    internal CealVpnSocks5Server(CealVpnRuleMatcher ruleMatcher) => this.ruleMatcher = ruleMatcher;

    internal void Start(int port)
    {
        listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();

        CealVpnLog.Write($"Socks5 listening on 127.0.0.1:{port}");

        _ = Task.Run(AcceptLoopAsync);
    }

    internal void Stop()
    {
        try { stopSource.Cancel(); }
        catch { }

        try { listener?.Stop(); }
        catch { }
    }

    private async Task AcceptLoopAsync()
    {
        while (!stopSource.IsCancellationRequested)
        {
            TcpClient client;

            try { client = await listener!.AcceptTcpClientAsync(stopSource.Token).ConfigureAwait(false); }
            catch { break; }

            _ = Task.Run(() => HandleClientAsync(client));
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        try
        {
            using NetworkStream clientStream = client.GetStream();

            byte[] greetingHeader = new byte[2];

            if (!await ReadExactAsync(clientStream, greetingHeader, 2).ConfigureAwait(false) || greetingHeader[0] != 5)
                return;

            byte[] methods = new byte[greetingHeader[1]];

            if (!await ReadExactAsync(clientStream, methods, methods.Length).ConfigureAwait(false))
                return;

            if (!methods.Contains((byte)0))
            {
                await WriteReplyAsync(clientStream, 0xFF).ConfigureAwait(false);

                return;
            }

            await clientStream.WriteAsync(new byte[] { 5, 0 }, stopSource.Token).ConfigureAwait(false);

            byte[] requestHeader = new byte[4];

            if (!await ReadExactAsync(clientStream, requestHeader, 4).ConfigureAwait(false) || requestHeader[0] != 5)
                return;

            byte command = requestHeader[1];
            byte addressType = requestHeader[3];

            (bool isAddressRead, string host, int port) = await TryReadAddressAsync(clientStream, addressType).ConfigureAwait(false);

            if (!isAddressRead)
                return;

            if (command != 1)
            {
                await WriteReplyAsync(clientStream, 7).ConfigureAwait(false);

                return;
            }

            CealVpnRule? vpnRule = port == 443 ? ruleMatcher.Match(host) : null;

            CealVpnLog.Write($"CONNECT {host}:{port} -> {(vpnRule == null ? "direct" : "mitm sni=" + vpnRule.Sni)}");

            if (vpnRule != null)
                await HandleMitmAsync(clientStream, host, vpnRule).ConfigureAwait(false);
            else
                await HandleDirectAsync(clientStream, host, port).ConfigureAwait(false);
        }
        catch { }
        finally
        {
            try { client.Dispose(); }
            catch { }
        }
    }

    private async Task HandleDirectAsync(NetworkStream clientStream, string host, int port)
    {
        using TcpClient upstream = new();

        try { await upstream.ConnectAsync(host, port, stopSource.Token).ConfigureAwait(false); }
        catch
        {
            await WriteReplyAsync(clientStream, 5).ConfigureAwait(false);

            return;
        }

        await WriteReplyAsync(clientStream, 0).ConfigureAwait(false);

        using NetworkStream upstreamStream = upstream.GetStream();

        Task clientToUpstream = PumpAsync(clientStream, upstreamStream);
        Task upstreamToClient = PumpAsync(upstreamStream, clientStream);

        await Task.WhenAny(upstreamToClient, clientToUpstream).ConfigureAwait(false);
        await Task.WhenAny(Task.WhenAll(upstreamToClient, clientToUpstream), Task.Delay(15000)).ConfigureAwait(false);
    }

    private async Task HandleMitmAsync(NetworkStream clientStream, string host, CealVpnRule vpnRule)
    {
        IPAddress? upstreamAddress = await ResolveRuleAddressAsync(vpnRule.Ip).ConfigureAwait(false);

        if (upstreamAddress == null)
        {
            await WriteReplyAsync(clientStream, 4).ConfigureAwait(false);

            return;
        }

        using TcpClient upstream = new();

        try { await upstream.ConnectAsync(upstreamAddress, 443, stopSource.Token).ConfigureAwait(false); }
        catch
        {
            await WriteReplyAsync(clientStream, 5).ConfigureAwait(false);

            return;
        }

        await WriteReplyAsync(clientStream, 0).ConfigureAwait(false);

        using SslStream clientSsl = new(clientStream, leaveInnerStreamOpen: true);
        using SslStream upstreamSsl = new(upstream.GetStream(), leaveInnerStreamOpen: false);

        try
        {
            X509Certificate2 leafCertificate = CealVpnCertAuthority.GetLeafCertificate(host);

            SslServerAuthenticationOptions serverOptions = new()
            {
                ServerCertificate = leafCertificate,
                ClientCertificateRequired = false,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                EnabledSslProtocols = SslProtocols.None
            };

            SslClientAuthenticationOptions clientOptions = new()
            {
                TargetHost = vpnRule.Sni,
                RemoteCertificateValidationCallback = (_, _, _, _) => true,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                EnabledSslProtocols = SslProtocols.None
            };

            Task serverHandshake = clientSsl.AuthenticateAsServerAsync(serverOptions, stopSource.Token);
            Task clientHandshake = upstreamSsl.AuthenticateAsClientAsync(clientOptions, stopSource.Token);

            await Task.WhenAll(serverHandshake, clientHandshake).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            CealVpnLog.Write($"MITM handshake failed for {host}: {exception.Message}");

            return;
        }

        Task clientToUpstream = PumpAsync(clientSsl, upstreamSsl);
        Task upstreamToClient = PumpAsync(upstreamSsl, clientSsl);

        await Task.WhenAny(upstreamToClient, clientToUpstream).ConfigureAwait(false);
        await Task.WhenAny(Task.WhenAll(upstreamToClient, clientToUpstream), Task.Delay(5000)).ConfigureAwait(false);
    }

    private async Task<IPAddress?> ResolveRuleAddressAsync(string ruleIp)
    {
        string addressText = ruleIp.Trim();

        if (addressText.Length == 0)
            addressText = "127.0.0.1";

        if (addressText.StartsWith('[') && addressText.EndsWith(']'))
            addressText = addressText[1..^1];

        if (IPAddress.TryParse(addressText, out IPAddress? parsedAddress))
            return parsedAddress;

        if (ruleAddressCache.TryGetValue(addressText, out IPAddress? cachedAddress))
            return cachedAddress;

        IPAddress? resolvedAddress = null;

        try
        {
            IPAddress[] addresses = await Dns.GetHostAddressesAsync(addressText, stopSource.Token).ConfigureAwait(false);
            resolvedAddress = addresses.FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork) ?? addresses.FirstOrDefault();
        }
        catch { }

        ruleAddressCache[addressText] = resolvedAddress;

        return resolvedAddress;
    }

    private async Task<(bool success, string host, int port)> TryReadAddressAsync(Stream stream, byte addressType)
    {
        string host = string.Empty;
        int port = 0;

        switch (addressType)
        {
            case 1:
            {
                byte[] addressBytes = new byte[4];

                if (!await ReadExactAsync(stream, addressBytes, addressBytes.Length).ConfigureAwait(false))
                    return (false, host, port);

                host = new IPAddress(addressBytes).ToString();

                break;
            }
            case 3:
            {
                byte[] lengthByte = new byte[1];

                if (!await ReadExactAsync(stream, lengthByte, 1).ConfigureAwait(false))
                    return (false, host, port);

                byte[] addressBytes = new byte[lengthByte[0]];

                if (!await ReadExactAsync(stream, addressBytes, addressBytes.Length).ConfigureAwait(false))
                    return (false, host, port);

                host = Encoding.UTF8.GetString(addressBytes);

                break;
            }
            case 4:
            {
                byte[] addressBytes = new byte[16];

                if (!await ReadExactAsync(stream, addressBytes, addressBytes.Length).ConfigureAwait(false))
                    return (false, host, port);

                host = new IPAddress(addressBytes).ToString();

                break;
            }
            default:
                return (false, host, port);
        }

        byte[] portBytes = new byte[2];

        if (!await ReadExactAsync(stream, portBytes, 2).ConfigureAwait(false))
            return (false, host, port);

        port = (portBytes[0] << 8) | portBytes[1];

        return (true, host, port);
    }

    private async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, int count)
    {
        int offset = 0;

        while (offset < count)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), stopSource.Token).ConfigureAwait(false);

            if (read <= 0)
                return false;

            offset += read;
        }

        return true;
    }

    private async Task WriteReplyAsync(Stream stream, byte replyCode)
    {
        byte[] reply = [5, replyCode, 0, 1, 0, 0, 0, 0, 0, 0];

        await stream.WriteAsync(reply, stopSource.Token).ConfigureAwait(false);
    }

    private async Task PumpAsync(Stream source, Stream target)
    {
        byte[] buffer = new byte[8192];

        try
        {
            while (!stopSource.IsCancellationRequested)
            {
                int read = await source.ReadAsync(buffer.AsMemory(), stopSource.Token).ConfigureAwait(false);

                if (read <= 0)
                    break;

                await target.WriteAsync(buffer.AsMemory(0, read), stopSource.Token).ConfigureAwait(false);
            }
        }
        catch { }
    }
}
