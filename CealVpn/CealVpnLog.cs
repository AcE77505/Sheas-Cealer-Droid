using Sheas_Cealer_Droid.Consts;
using System;
using System.IO;

namespace Sheas_Cealer_Droid.CealVpn;

internal static class CealVpnLog
{
    private const string LogTag = "CealerVpn";

    private static readonly object SyncRoot = new();

    internal static string LogPath => Path.Combine(MainConst.AppDataPath, "CealVpn.log");

    internal static void Write(string message)
    {
        try { global::Android.Util.Log.Info(LogTag, message); }
        catch { }

        try
        {
            Directory.CreateDirectory(MainConst.AppDataPath);

            lock (SyncRoot)
                File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}");
        }
        catch { }
    }
}
