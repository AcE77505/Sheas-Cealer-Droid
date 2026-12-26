using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Sheas_Cealer_Droid.CealVpn;
using System;
using System.Globalization;

namespace Sheas_Cealer_Droid.Convs;

internal class MainVpnImageButtonBackgroundColorConv : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        CealVpnUiState vpnState = (CealVpnUiState)(value ?? CealVpnUiState.Stopped);
        bool isLightTheme = Application.Current!.RequestedTheme == AppTheme.Light;

        return vpnState switch
        {
            CealVpnUiState.Running => Application.Current.Resources[isLightTheme ? "Primary400" : "Primary700"],
            CealVpnUiState.Starting or CealVpnUiState.NoPermission => Application.Current.Resources[isLightTheme ? "Tertiary400" : "Tertiary700"],
            CealVpnUiState.Unavailable or CealVpnUiState.Error => Application.Current.Resources[isLightTheme ? "Gray400" : "Gray700"],
            _ => Application.Current.Resources[isLightTheme ? "Tertiary400" : "Tertiary700"]
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotImplementedException();
}
