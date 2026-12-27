using CommunityToolkit.Mvvm.ComponentModel;
using Sheas_Cealer_Droid.CealVpn;
using Sheas_Cealer_Droid.Utils;

namespace Sheas_Cealer_Droid.Preses;

internal partial class MainPres : GlobalPres
{
    internal static MainPres? Current { get; private set; }

    internal MainPres()
    {
        Current = this;

        (IsCommandLineUtd, StatusMessage) = StatusManager.RefreshCurrentStatus().GetAwaiter().GetResult();
    }

    [ObservableProperty]
    private bool isPageLoading = true;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    [ObservableProperty]
    private double statusProgress = 1;

    [ObservableProperty]
    private bool isHostCollectionAtBottom = false;

    [ObservableProperty]
    private static CealVpnUiState vpnState = CealVpnUiState.Stopped;

    internal static void SetVpnState(CealVpnUiState state)
    {
        if (Current != null)
            Current.VpnState = state;
        else
            MainPres.vpnState = state;
    }
}
