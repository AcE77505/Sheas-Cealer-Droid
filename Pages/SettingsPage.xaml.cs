using Android.App;
using Android.Content;
using CommunityToolkit.Maui.Alerts;
using CommunityToolkit.Maui.Core;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using Microsoft.Maui.Controls;
using Sheas_Cealer_Droid.CealVpn;
using Sheas_Cealer_Droid.Consts;
using Sheas_Cealer_Droid.Preses;
using Sheas_Cealer_Droid.Plats.Android;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;

namespace Sheas_Cealer_Droid.Pages;

public partial class SettingsPage : ContentPage
{
    private readonly SettingsPres SettingsPres;

    public SettingsPage()
    {
        InitializeComponent();

        BindingContext = SettingsPres = new();
    }

    internal static ICommand DoneEntry_CompletedCommand => new Command(sender => DoneEntry_Completed(sender, null!));
    private static void DoneEntry_Completed(object sender, EventArgs e)
    {
        Entry senderEntry = (Entry)sender;

        senderEntry.Unfocus();
    }

    internal static ICommand LinkImageButton_ClickedCommand => new Command(async () => await LinkImageButton_Clicked(null!, null!));
    private static async Task LinkImageButton_Clicked(object sender, EventArgs e)
    {
        await Clipboard.Default.SetTextAsync(GlobalConst.FlagUrl);
        await Toast.Make(GlobalConst._LinkCopiedToastMsg).Show();
    }

    internal static ICommand CommandImageButton_ClickedCommand => new Command(async () => await CommandImageButton_Clicked(null!, null!));
    private static async Task CommandImageButton_Clicked(object sender, EventArgs e)
    {
        await Clipboard.Default.SetTextAsync(GlobalConst.AdbCommand);
        await Toast.Make(GlobalConst._CommandCopiedToastMsg).Show();
    }

    internal const int VpnCaExportRequestCode = 0x564F;

    internal static ICommand VpnCaImageButton_ClickedCommand => new Command(async () => await VpnCaImageButton_Clicked(null!, null!));
    private static async Task VpnCaImageButton_Clicked(object sender, EventArgs e)
    {
        try
        {
            CealVpnCertAuthority.GetOrCreateCa();

            Activity? activity = Platform.CurrentActivity ?? MainActivity.Current;

            if (activity == null)
            {
                await Toast.Make(string.Format(SettingsMultilangConst._VpnCaExportFailedToastMsg, "No current activity"), ToastDuration.Long).Show();

                return;
            }

            string fileName = CealVpnCertAuthority.GetCaExportFileName();
            Intent intent = new(Intent.ActionCreateDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("application/octet-stream");
            intent.PutExtra(Intent.ExtraTitle, fileName);

            activity.StartActivityForResult(intent, VpnCaExportRequestCode);
        }
        catch (Exception exception)
        {
            await Toast.Make(string.Format(SettingsMultilangConst._VpnCaExportFailedToastMsg, exception.Message), ToastDuration.Long).Show();
        }
    }

    internal static async void HandleVpnCaExportResult(Result resultCode, Intent? data)
    {
        if (resultCode != Result.Ok || data?.Data == null)
        {
            await Toast.Make(SettingsMultilangConst._VpnCaExportCanceledToastMsg, ToastDuration.Long).Show();

            return;
        }

        try
        {
            byte[] caPemBytes = CealVpnCertAuthority.GetCaPemBytes();
            string fileName = CealVpnCertAuthority.GetCaExportFileName();
            Context context = Android.App.Application.Context;

            using Stream? outputStream = context.ContentResolver?.OpenOutputStream(data.Data, "wt");

            if (outputStream == null)
            {
                await Toast.Make(string.Format(SettingsMultilangConst._VpnCaExportFailedToastMsg, "Cannot open output stream"), ToastDuration.Long).Show();

                return;
            }

            await outputStream.WriteAsync(caPemBytes);
            await outputStream.FlushAsync();

            string exportedName = GetExportDisplayName(data.Data, fileName);

            await Toast.Make(string.Format(SettingsMultilangConst._VpnCaExportedToastMsg, exportedName), ToastDuration.Long).Show();
        }
        catch (Exception exception)
        {
            await Toast.Make(string.Format(SettingsMultilangConst._VpnCaExportFailedToastMsg, exception.Message), ToastDuration.Long).Show();
        }
    }

    private static string GetExportDisplayName(Android.Net.Uri uri, string fallbackName)
    {
        try
        {
            using Android.Database.ICursor? cursor = Android.App.Application.Context.ContentResolver?.Query(uri, [Android.Provider.IOpenableColumns.DisplayName], null, null, null);

            if (cursor != null && cursor.MoveToFirst())
            {
                int index = cursor.GetColumnIndex(Android.Provider.IOpenableColumns.DisplayName);

                if (index >= 0 && !cursor.IsNull(index))
                {
                    string? displayName = cursor.GetString(index);

                    if (!string.IsNullOrWhiteSpace(displayName))
                        return displayName;
                }
            }
        }
        catch { }

        return fallbackName;
    }
}
