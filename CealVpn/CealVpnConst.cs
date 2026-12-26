namespace Sheas_Cealer_Droid.CealVpn;

internal static class CealVpnConst
{
    internal const int Mtu = 8500;
    internal const string TunAddress = "198.18.0.1";
    internal const int TunPrefixLength = 30;
    internal const string DnsAddress = "198.18.0.2";
    internal const string RouteAllV4 = "0.0.0.0";
    internal const string RouteAllV6 = "::";
    internal const string ConfigFileName = "hev-socks5-tunnel.yml";

    internal const string TunnelConfigTemplate =
        "tunnel:\n" +
        "  mtu: 8500\n" +
        "  ipv4: 198.18.0.1\n" +
        "socks5:\n" +
        "  port: {0}\n" +
        "  address: 127.0.0.1\n" +
        "  udp: 'udp'\n" +
        "mapdns:\n" +
        "  address: 198.18.0.2\n" +
        "  port: 53\n" +
        "  network: 100.64.0.0\n" +
        "  netmask: 255.192.0.0\n" +
        "  cache-size: 10000\n";

    internal const string CaCertFileName = "CealVpnCa.crt";
    internal const string CaKeyFileName = "CealVpnCa.key";
    internal const string CaDerFileName = "CealVpnCa.der";
    internal const string CaInstallPath = "/system/etc/security/cacerts";
}
