/*
 * This file is part of the Trojan Plus project.
 * Trojan is an unidentifiable mechanism that helps you bypass GFW.
 * Trojan Plus is derived from original trojan project and writing
 * for more experimental features.
 * Copyright (C) 2026 The Trojan Plus Group Authors.
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <http://www.gnu.org/licenses/>.
 */

namespace TrojanPlusApp.Views
{
    using System;
    using System.ComponentModel;
    using System.Threading.Tasks;
    using Microsoft.Maui.ApplicationModel;
    using Microsoft.Maui.Controls;
    using Microsoft.Maui.Devices;
    using TrojanPlusApp.Resx;
    using TrojanPlusApp.ViewModels;

    // Learn more about making custom code visible in the Xamarin.Forms previewer
    // by visiting https://aka.ms/xamarinforms-previewer
    [DesignTimeVisible(false)]
    public partial class SettingsPage : ContentPage
    {
        private readonly SettingsViewModel viewModel;
        private bool addingWifi;
        public SettingsPage()
        {
            InitializeComponent();

            BindingContext = viewModel = new SettingsViewModel();

            // The static DataStore outlives the activity; unloaded pages must stop observing its SSIDs.
            WifiNetworks.Loaded += (_, _) => BindableLayout.SetItemsSource(WifiNetworks, viewModel.Settings.AutoStopWifi);
            WifiNetworks.Unloaded += (_, _) => BindableLayout.SetItemsSource(WifiNetworks, null);
        }

        public async void OnAutoStartToggled(object sender, ToggledEventArgs e)
        {
            // A nested FlyoutPage detail can receive input before MAUI propagates Window.
            if (viewModel != null && BindingContext == viewModel)
            {
                viewModel.Settings.AutoStartCellur = e.Value;
                await viewModel.DataStore.StoreToFile();
            }
        }

        public async void OnAnyWifiToggled(object sender, ToggledEventArgs e)
        {
            if (viewModel != null && BindingContext == viewModel)
            {
                viewModel.Settings.AutoPauseAnyWifi = e.Value;
                await viewModel.DataStore.StoreToFile();
            }
        }

        public async void OnAddWifiClicked(object sender, EventArgs e)
        {
            if (addingWifi)
            {
                return;
            }

            addingWifi = true;
            try
            {
                if (viewModel.Settings.AutoStopWifi.Count == 0)
                {
                    await RequestWifiLocationAsync();
                }

                await UpdateWifiLocationStatusAsync();
                var networks = viewModel.Settings.AutoStopWifi;
                var ssid = await App.Instance.Starter.GetConnectedWifiAsync();
                if (ssid != null && !networks.Contains(ssid))
                {
                    var useCurrent = await DisplayAlertAsync(
                        TextResource.Settings_AutoStopWifiAdd,
                        string.Format(TextResource.Settings_WifiUseCurrent, ssid),
                        TextResource.Common_Yes,
                        TextResource.Settings_WifiEnterManually);
                    if (useCurrent)
                    {
                        networks.Add(ssid);
                        await viewModel.DataStore.StoreToFile();
                        return;
                    }
                }

                ssid = await DisplayPromptAsync(
                    TextResource.Settings_AutoStopWifiAdd,
                    TextResource.Settings_WifiEnterManually,
                    TextResource.Common_OK,
                    TextResource.Common_Cancel);
                if (!string.IsNullOrWhiteSpace(ssid) && !networks.Contains(ssid))
                {
                    networks.Add(ssid);
                    await viewModel.DataStore.StoreToFile();
                }
            }
            finally
            {
                addingWifi = false;
            }
        }

        public void OnWifiPermissionsClicked(object sender, EventArgs e)
        {
            AppInfo.ShowSettingsUI();
        }

        public async void OnDeleteWifiClicked(object sender, EventArgs e)
        {
            bool response = await DisplayAlertAsync(
               Resx.TextResource.Common_AskTitle,
               Resx.TextResource.Settings_AutoStopWifiDelete,
               Resx.TextResource.Common_Yes,
               Resx.TextResource.Common_No);

            if (response)
            {
                var layout = (BindableObject)sender;
                var ssid = layout.BindingContext as string;
                if (ssid != null)
                {
                    viewModel.Settings.AutoStopWifi.Remove(ssid);
                    await viewModel.DataStore.StoreToFile();
                }
            }
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            if (Window != null)
            {
                Window.Resumed += OnWindowResumed;
            }

            await UpdateWifiLocationStatusAsync();
        }

        protected override void OnDisappearing()
        {
            if (Window != null)
            {
                Window.Resumed -= OnWindowResumed;
            }

            base.OnDisappearing();
            _ = viewModel.DataStore.StoreToFile();
        }

        private async Task RequestWifiLocationAsync()
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(27)
                && await Permissions.RequestAsync<Permissions.LocationWhenInUse>() == PermissionStatus.Granted
                && OperatingSystem.IsAndroidVersionAtLeast(29)
                && await Permissions.CheckStatusAsync<Permissions.LocationAlways>() != PermissionStatus.Granted
                && await DisplayAlertAsync(
                    TextResource.Settings_WifiPermissions,
                    TextResource.Settings_WifiBackgroundLocation,
                    TextResource.Common_OK,
                    TextResource.Common_Cancel))
            {
                // Request precise foreground location first. Android rejects combined foreground/background requests.
                if (!await App.Instance.Starter.RequestBackgroundLocationAsync() && OperatingSystem.IsAndroidVersionAtLeast(30))
                {
                    AppInfo.ShowSettingsUI();
                }
            }
        }

        private async Task UpdateWifiLocationStatusAsync()
        {
            if (DeviceInfo.Platform != DevicePlatform.Android)
            {
                return;
            }

            var permission = TextResource.Settings_WifiLocationNotNeeded;
            if (OperatingSystem.IsAndroidVersionAtLeast(27))
            {
                var foreground = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>();
                var backgroundMissing = foreground == PermissionStatus.Granted && OperatingSystem.IsAndroidVersionAtLeast(29)
                    && await Permissions.CheckStatusAsync<Permissions.LocationAlways>() != PermissionStatus.Granted;
                WifiPermissions.IsVisible = foreground != PermissionStatus.Granted || backgroundMissing;
                permission = foreground != PermissionStatus.Granted ? TextResource.Settings_WifiPreciseLocationMissing
                    : backgroundMissing ? TextResource.Settings_WifiBackgroundLocationMissing : TextResource.Settings_WifiLocationGranted;
            }

            WifiLocationStatus.Text = string.Format(
                TextResource.Settings_WifiLocationStatus,
                permission,
                App.Instance.Starter.IsLocationEnabled() ? TextResource.Settings_WifiLocationOn : TextResource.Settings_WifiLocationOff);
        }

        private async void OnWindowResumed(object? sender, EventArgs e)
        {
            await UpdateWifiLocationStatusAsync();
            await viewModel.DataStore.StoreToFile();
        }
    }
}