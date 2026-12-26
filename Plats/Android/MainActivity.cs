using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Microsoft.Maui;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Platform;
using Sheas_Cealer_Droid.CealVpn;
using Sheas_Cealer_Droid.Pages;
using System.Diagnostics.CodeAnalysis;

namespace Sheas_Cealer_Droid.Plats.Android;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    internal static MainActivity? Current { get; private set; }

    [SuppressMessage("Interoperability", "CA1422"), SuppressMessage("CodeQuality", "IDE0079")]
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);

        Current = this;

        Window?.SetNavigationBarColor(((Color)(Microsoft.Maui.Controls.Application.Current!.RequestedTheme == AppTheme.Light ? Microsoft.Maui.Controls.Application.Current.Resources["Primary50"] : Microsoft.Maui.Controls.Application.Current.Resources["Gray850"])).ToPlatform());
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);

        if (requestCode == CealVpnController.PrepareRequestCode)
            CealVpnController.HandlePrepareResult(resultCode);
        else if (requestCode == SettingsPage.VpnCaExportRequestCode)
            SettingsPage.HandleVpnCaExportResult(resultCode, data);
    }

    protected override void OnDestroy()
    {
        if (ReferenceEquals(Current, this))
            Current = null;

        base.OnDestroy();
    }
}