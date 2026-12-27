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
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Sheas_Cealer_Droid.Plats.Android;

[Register("spacetime/sheas/cealer/CealVpnService")]
public class CealVpnService : global::Android.Net.VpnService
{
    internal const string ActionStart = "spacetime.sheas.cealer.action.START";
    internal const string ActionStop = "spacetime.sheas.cealer.action.STOP";

    private const string NotificationChannelId = "ceal_vpn";
    private const int NotificationId = 2;

    private static readonly object TunnelSyncRoot = new();

    private static Task pendingTeardown = Task.CompletedTask;

    internal static CealVpnService? Instance { get; private set; }

    internal static bool IsRunning { get; private set; }

    internal static bool IsStarting { get; private set; }

    private CealVpnSocks5Server? socks5Server;
    private int tunFileDescriptor = -1;

    [DllImport("libc", EntryPoint = "close", SetLastError = false)]
    private static extern int NativeClose(int fileDescriptor);

    public override void OnCreate()
    {
        base.OnCreate();

        Instance = this;

        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            NotificationChannel channel = new(NotificationChannelId, MainConst.VpnNotificationChannelName, NotificationImportance.Low);
            NotificationManager? notificationManager = (NotificationManager?)GetSystemService(Context.NotificationService);

            notificationManager?.CreateNotificationChannel(channel);
        }
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        string? action = intent?.Action;

        if (action == ActionStop)
        {
            CealVpnLog.Write("Service OnStartCommand: " + ActionStop);
            RequestStop();

            return StartCommandResult.NotSticky;
        }

        if (intent == null)
        {
            // Sticky restart without an intent: the process was recreated by the system, never silently rebuild the tunnel.
            CealVpnLog.Write("Service restarted without an intent, stopping");

            if (IsRunning)
                KillService();

            return StartCommandResult.NotSticky;
        }

        CealVpnLog.Write("Service OnStartCommand: " + action);

        if (IsRunning || IsStarting)
            return StartCommandResult.Sticky;

        IsStarting = true;

        try
        {
            StartForeground(NotificationId, BuildNotification());

            if (!EstablishTunnel())
            {
                IsStarting = false;
                CealVpnLog.Write("EstablishTunnel returned false");
                TearDownTunnel();
                KillService();
                CealVpnController.ReportError("tunnel setup failed");

                return StartCommandResult.NotSticky;
            }

            IsStarting = false;
            IsRunning = true;
            CealVpnLog.Write("Tunnel started");
            MainPres.SetVpnState(CealVpnUiState.Running);
        }
        catch (Exception exception)
        {
            IsStarting = false;
            CealVpnLog.Write("OnStartCommand exception: " + exception);
            TearDownTunnel();
            KillService();
            CealVpnController.ReportError(exception.Message);

            return StartCommandResult.NotSticky;
        }

        return StartCommandResult.Sticky;
    }

    internal static Task WaitForTeardownAsync() => pendingTeardown;

    internal void RequestStop()
    {
        CealVpnLog.Write("Service stop requested");

        // Flip the running flags first, so a following tap is treated as "start" and the caller can wait for the teardown.
        IsStarting = false;
        IsRunning = false;

        lock (TunnelSyncRoot)
        {
            Task previous = pendingTeardown;

            pendingTeardown = Task.Run(async () =>
            {
                try { await previous.ConfigureAwait(false); }
                catch { }

                TearDownTunnel();

                try { StopForeground(StopForegroundFlags.Remove); }
                catch { }

                try { StopSelf(); }
                catch { }

                CealVpnController.NotifyState(CealVpnUiState.Stopped);
            });
        }
    }

    private void KillService()
    {
        try { StopForeground(StopForegroundFlags.Remove); }
        catch { }

        try { StopSelf(); }
        catch { }
    }

    private bool EstablishTunnel()
    {
        if (!CealVpnTProxyBridge.TryLoad())
        {
            CealVpnLog.Write("EstablishTunnel: TProxyBridge.TryLoad failed (native lib or hev/htproxy/TProxyService missing)");

            return false;
        }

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
        catch (Exception exception)
        {
            CealVpnLog.Write("EstablishTunnel: builder.Establish failed: " + exception);

            try { fileDescriptor?.Close(); }
            catch { }

            return false;
        }

        if (fileDescriptor == null)
        {
            CealVpnLog.Write("EstablishTunnel: builder.Establish returned null");

            return false;
        }

        int socks5Port = GetAvailablePort();
        string configPath = Path.Combine(CacheDir!.AbsolutePath, CealVpnConst.ConfigFileName);

        File.WriteAllText(configPath, string.Format(CealVpnConst.TunnelConfigTemplate, socks5Port));

        server.Start(socks5Port);

        CealVpnLog.Write($"EstablishTunnel: tun fd ready, socks5 port {socks5Port}");

        // The fd must be handed to the native tunnel as a raw int, but hev-socks5-tunnel never closes an externally
        // supplied tun fd (tunnel_fini() keeps it when tun_fd_local is 0), so we keep the int ourselves and close it
        // on stop. Detaching hands the ownership to us and makes ParcelFileDescriptor.Close() a no-op, which is why
        // the previous code could never bring the VPN interface down.
        int nativeFileDescriptor = fileDescriptor.DetachFd();

        if (!CealVpnTProxyBridge.StartService(configPath, nativeFileDescriptor))
        {
            CealVpnLog.Write("EstablishTunnel: TProxyStartService failed");
            server.Stop();
            CloseTunFileDescriptor(nativeFileDescriptor);

            return false;
        }

        socks5Server = server;
        tunFileDescriptor = nativeFileDescriptor;

        return true;
    }

    private void TearDownTunnel()
    {
        lock (TunnelSyncRoot)
        {
            if (CealVpnTProxyBridge.IsLoaded)
            {
                try { CealVpnLog.Write("TearDown: TProxyStopService -> " + CealVpnTProxyBridge.StopService()); }
                catch (Exception exception) { CealVpnLog.Write("TearDown: TProxyStopService threw " + exception.Message); }
            }

            try { socks5Server?.Stop(); }
            catch (Exception exception) { CealVpnLog.Write("TearDown: socks5 stop threw " + exception.Message); }

            socks5Server = null;

            int fileDescriptor = tunFileDescriptor;
            tunFileDescriptor = -1;

            CloseTunFileDescriptor(fileDescriptor);

            IsStarting = false;
            IsRunning = false;
        }

        if (CealVpnTProxyBridge.IsLoaded && CealVpnTProxyBridge.IsRunning())
            CealVpnLog.Write("TearDown: the native tunnel still reports running");
    }

    private static void CloseTunFileDescriptor(int fileDescriptor)
    {
        if (fileDescriptor < 0)
            return;

        try { CealVpnLog.Write($"TearDown: closing tun fd {fileDescriptor} -> {NativeClose(fileDescriptor)}"); }
        catch (Exception exception) { CealVpnLog.Write("TearDown: close tun fd threw " + exception.Message); }
    }

    public override void OnRevoke()
    {
        CealVpnLog.Write("Service revoked by the system");
        TearDownTunnel();
        KillService();
        CealVpnController.NotifyState(CealVpnUiState.Stopped);

        base.OnRevoke();
    }

    public override void OnDestroy()
    {
        if (ReferenceEquals(Instance, this))
            Instance = null;

        TearDownTunnel();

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
