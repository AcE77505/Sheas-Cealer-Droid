using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Sheas_Cealer_Droid.CealVpn;
using Sheas_Cealer_Droid.Consts;
using Sheas_Cealer_Droid.Preses;
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace Sheas_Cealer_Droid.Plats.Android;

[Register("spacetime/sheas/cealer/CealVpnService")]
public class CealVpnService : global::Android.Net.VpnService
{
    internal const string ActionStart = "spacetime.sheas.cealer.action.START";
    internal const string ActionStop = "spacetime.sheas.cealer.action.STOP";

    private const string NotificationChannelId = "ceal_vpn";
    private const int NotificationId = 2;

    internal static bool IsRunning { get; private set; }

    private ParcelFileDescriptor? tunFileDescriptor;
    private CealVpnSocks5Server? socks5Server;

    public override void OnCreate()
    {
        base.OnCreate();

        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            NotificationChannel channel = new(NotificationChannelId, MainConst.VpnNotificationChannelName, NotificationImportance.Low);
            NotificationManager? notificationManager = (NotificationManager?)GetSystemService(Context.NotificationService);

            notificationManager?.CreateNotificationChannel(channel);
        }
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent?.Action == ActionStop)
        {
            StopVpn();
            StopForeground(StopForegroundFlags.Remove);
            StopSelf();

            return StartCommandResult.NotSticky;
        }

        if (IsRunning)
            return StartCommandResult.Sticky;

        try
        {
            StartForeground(NotificationId, BuildNotification());

            if (!EstablishTunnel())
            {
                StopVpn();
                StopForeground(StopForegroundFlags.Remove);
                StopSelf();

                MainPres.SetVpnState(CealVpnUiState.Error);

                return StartCommandResult.NotSticky;
            }

            IsRunning = true;
            MainPres.SetVpnState(CealVpnUiState.Running);
        }
        catch
        {
            StopVpn();
            StopForeground(StopForegroundFlags.Remove);
            StopSelf();

            MainPres.SetVpnState(CealVpnUiState.Error);

            return StartCommandResult.NotSticky;
        }

        return StartCommandResult.Sticky;
    }

    private bool EstablishTunnel()
    {
        if (!CealVpnTProxyBridge.TryLoad())
            return false;

        CealVpnRuleMatcher ruleMatcher = CealVpnRuleMatcher.Load();
        CealVpnSocks5Server server = new(ruleMatcher);
        ParcelFileDescriptor? fileDescriptor = null;

        try
        {
            Builder builder = new(this);

            try
            {
                builder.SetMtu(CealVpnConst.Mtu);
                builder.AddAddress(CealVpnConst.TunAddress, CealVpnConst.TunPrefixLength);
                builder.AddDnsServer(CealVpnConst.DnsAddress);
                builder.AddRoute(CealVpnConst.RouteAllV4, 0);
                builder.AddRoute(CealVpnConst.RouteAllV6, 0);
                builder.SetSession(MainConst.VpnNotificationTitle);
                builder.AddDisallowedApplication(PackageName!);

                fileDescriptor = builder.Establish();
            }
            finally
            {
                try { builder.Dispose(); }
                catch { }
            }
        }
        catch
        {
            try { fileDescriptor?.Close(); }
            catch { }

            return false;
        }

        if (fileDescriptor == null)
            return false;

        int socks5Port = GetAvailablePort();
        string configPath = Path.Combine(CacheDir!.AbsolutePath, CealVpnConst.ConfigFileName);

        File.WriteAllText(configPath, string.Format(CealVpnConst.TunnelConfigTemplate, socks5Port));

        server.Start(socks5Port);

        if (!CealVpnTProxyBridge.StartService(configPath, fileDescriptor.DetachFd()))
        {
            server.Stop();

            try { fileDescriptor.Close(); }
            catch { }

            return false;
        }

        socks5Server = server;
        tunFileDescriptor = fileDescriptor;

        return true;
    }

    private void StopVpn()
    {
        if (IsRunning || CealVpnTProxyBridge.IsLoaded)
        {
            try { CealVpnTProxyBridge.StopService(); }
            catch { }
        }

        try { socks5Server?.Stop(); }
        catch { }

        socks5Server = null;

        try { tunFileDescriptor?.Close(); }
        catch { }

        tunFileDescriptor = null;
        IsRunning = false;
    }

    public override void OnRevoke()
    {
        StopVpn();
        StopForeground(StopForegroundFlags.Remove);
        StopSelf();

        MainPres.SetVpnState(CealVpnUiState.Stopped);

        base.OnRevoke();
    }

    public override void OnDestroy()
    {
        StopVpn();

        base.OnDestroy();
    }

    private Notification BuildNotification()
    {
        Notification.Builder builder = Build.VERSION.SdkInt >= BuildVersionCodes.O ?
            new Notification.Builder(this, NotificationChannelId) : new Notification.Builder(this);

        builder.SetContentTitle(MainConst.VpnNotificationTitle);
        builder.SetContentText(MainConst.VpnNotificationContent);
        builder.SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo);
        builder.SetOngoing(true);

        try
        {
            Intent launchIntent = new(this, typeof(MainActivity));
            launchIntent.SetFlags(ActivityFlags.SingleTop);

            PendingIntent? contentIntent = PendingIntent.GetActivity(this, 0, launchIntent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
            builder.SetContentIntent(contentIntent);
        }
        catch { }

        return builder.Build()!;
    }

    private static int GetAvailablePort()
    {
        using TcpListener tcpListener = new(IPAddress.Loopback, 0);

        tcpListener.Start();

        int port = ((IPEndPoint)tcpListener.LocalEndpoint).Port;

        tcpListener.Stop();

        return port;
    }
}
