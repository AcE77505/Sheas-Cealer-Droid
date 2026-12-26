using Android.App;
using Android.Content;
using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using Microsoft.Maui.ApplicationModel;
using Sheas_Cealer_Droid.Consts;
using Sheas_Cealer_Droid.Plats.Android;
using Sheas_Cealer_Droid.Preses;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Sheas_Cealer_Droid.CealVpn;

internal static class CealVpnController
{
    internal const int PrepareRequestCode = 0x564E;

    internal static bool IsSupportedAbi =>
        (Android.OS.Build.SupportedAbis ?? []).Any(abi => string.Equals(abi, "arm64-v8a", StringComparison.OrdinalIgnoreCase));

    internal static CealVpnUiState RefreshState()
    {
        if (CealVpnService.IsRunning)
            return CealVpnUiState.Running;

        if (!IsSupportedAbi)
            return CealVpnUiState.Unavailable;

        try
        {
            return Android.Net.VpnService.Prepare(Android.App.Application.Context) != null ? CealVpnUiState.NoPermission : CealVpnUiState.Stopped;
        }
        catch
        {
            return CealVpnUiState.Error;
        }
    }

    internal static void ReportError(string detail)
    {
        CealVpnLog.Write("ERROR: " + detail);

        MainPres.SetVpnState(CealVpnUiState.Error);

        try { _ = Toast.Make(string.Format(MainConst._VpnStartFailedToastMsg, detail), ToastDuration.Long).Show(); }
        catch { }
    }

    internal static async Task ToggleAsync()
    {
        try
        {
            if (CealVpnService.IsRunning)
            {
                CealVpnLog.Write("Toggle: stopping VPN");
                StopVpnService();

                return;
            }

            if (!IsSupportedAbi)
            {
                CealVpnLog.Write("Toggle: unsupported ABI " + string.Join(',', Android.OS.Build.SupportedAbis ?? []));

                MainPres.SetVpnState(CealVpnUiState.Unavailable);

                await Toast.Make(MainConst._VpnAbiUnsupportedToastMsg, ToastDuration.Long).Show();

                return;
            }

            Intent? prepareIntent;

            try { prepareIntent = Android.Net.VpnService.Prepare(Android.App.Application.Context); }
            catch (Exception exception)
            {
                ReportError("Prepare: " + exception.Message);

                return;
            }

            CealVpnLog.Write("Toggle: Prepare returned " + (prepareIntent == null ? "null (already authorized)" : "intent"));

            if (prepareIntent != null)
            {
                Activity? activity = Platform.CurrentActivity ?? MainActivity.Current;

                if (activity == null)
                {
                    try { activity = await ActivityStateManager.Default.WaitForActivityAsync(); }
                    catch { }
                }

                if (activity == null)
                {
                    ReportError("No current activity");

                    return;
                }

                MainPres.SetVpnState(CealVpnUiState.NoPermission);

                activity.StartActivityForResult(prepareIntent, PrepareRequestCode);

                return;
            }

            StartVpnService();
        }
        catch (Exception exception)
        {
            ReportError("Toggle: " + exception.Message);
        }
    }

    internal static async void HandlePrepareResult(Result resultCode)
    {
        CealVpnLog.Write("Prepare result: " + resultCode);

        if (resultCode == Result.Ok)
        {
            StartVpnService();

            return;
        }

        MainPres.SetVpnState(CealVpnUiState.NoPermission);

        try { await Toast.Make(MainConst._VpnPermissionDeniedToastMsg, ToastDuration.Long).Show(); }
        catch { }
    }

    internal static void StartVpnService()
    {
        try
        {
            Context context = Android.App.Application.Context;
            Intent intent = new(context, typeof(CealVpnService));
            intent.SetAction(CealVpnService.ActionStart);

            MainPres.SetVpnState(CealVpnUiState.Starting);

            if (OperatingSystem.IsAndroidVersionAtLeast(26))
                context.StartForegroundService(intent);
            else
                context.StartService(intent);

            CealVpnLog.Write("StartForegroundService sent");
        }
        catch (Exception exception)
        {
            ReportError("StartService: " + exception.Message);
        }
    }

    internal static void StopVpnService()
    {
        try
        {
            Context context = Android.App.Application.Context;
            Intent intent = new(context, typeof(CealVpnService));
            intent.SetAction(CealVpnService.ActionStop);
            context.StartService(intent);
        }
        catch { }

        MainPres.SetVpnState(CealVpnUiState.Stopped);
    }
}
