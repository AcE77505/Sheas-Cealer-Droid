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

    internal static async Task ToggleAsync()
    {
        if (CealVpnService.IsRunning)
        {
            StopVpnService();

            return;
        }

        if (!IsSupportedAbi)
        {
            MainPres.SetVpnState(CealVpnUiState.Unavailable);

            await Toast.Make(MainConst._VpnAbiUnsupportedToastMsg, ToastDuration.Long).Show();

            return;
        }

        Intent? prepareIntent;

        try { prepareIntent = Android.Net.VpnService.Prepare(Android.App.Application.Context); }
        catch { prepareIntent = null; }

        if (prepareIntent != null)
        {
            Activity? activity = Platform.CurrentActivity;

            if (activity == null)
            {
                MainPres.SetVpnState(CealVpnUiState.Error);

                return;
            }

            MainPres.SetVpnState(CealVpnUiState.NoPermission);

            activity.StartActivityForResult(prepareIntent, PrepareRequestCode);

            return;
        }

        StartVpnService();
    }

    internal static async void HandlePrepareResult(Result resultCode)
    {
        if (resultCode == Result.Ok)
            StartVpnService();
        else
        {
            MainPres.SetVpnState(CealVpnUiState.NoPermission);

            await Toast.Make(MainConst._VpnPermissionDeniedToastMsg, ToastDuration.Long).Show();
        }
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
        }
        catch
        {
            MainPres.SetVpnState(CealVpnUiState.Error);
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
