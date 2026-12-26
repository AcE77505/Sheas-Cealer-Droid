using Microsoft.Maui.Controls;
using Sheas_Cealer_Droid.CealVpn;
using Sheas_Cealer_Droid.Consts;
using System;
using System.Globalization;

namespace Sheas_Cealer_Droid.Convs;

internal class MainVpnImageButtonTooltipConv : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (CealVpnUiState)(value ?? CealVpnUiState.Stopped) switch
        {
            CealVpnUiState.Running => MainConst.VpnImageButtonRunningTooltip,
            CealVpnUiState.Starting => MainConst.VpnImageButtonStartingTooltip,
            CealVpnUiState.NoPermission => MainConst.VpnImageButtonNoPermissionTooltip,
            CealVpnUiState.Unavailable => MainConst.VpnImageButtonUnavailableTooltip,
            CealVpnUiState.Error => MainConst.VpnImageButtonErrorTooltip,
            _ => MainConst.VpnImageButtonStoppedTooltip
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}
