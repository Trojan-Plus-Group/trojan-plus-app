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
    using TrojanPlusApp.Models;
    using TrojanPlusApp.Resx;
    using TrojanPlusApp.ViewModels;

    // Learn more about making custom code visible in the Xamarin.Forms previewer
    // by visiting https://aka.ms/xamarinforms-previewer
    [DesignTimeVisible(false)]
    public partial class SettingsPage : ContentPage
    {
        private readonly SettingsViewModel viewModel;
        private bool addingWifi;
        private bool changingWifiLocation;
        private bool refreshingWifiLocation;

        public SettingsPage()
        {
            InitializeComponent();

            BindingContext = viewModel = new SettingsViewModel();
            ThemePicker.SelectedIndex = (int)viewModel.Settings.Theme;
            if (ThemePicker.SelectedIndex < 0)
            {
                ThemePicker.SelectedIndex = (int)ThemePreference.FollowSystem;
            }

            ThemePicker.SelectedIndexChanged += OnThemeChanged;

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

        public async void OnAddWifiClicked(object sender, EventArgs e)
        {
            if (addingWifi || changingWifiLocation)
            {
                return;
            }

            addingWifi = true;
            try
            {
                await UpdateWifiLocationStatusAsync();
                var networks = viewModel.Settings.AutoStopWifi;
                var ssid = WifiUseLocation.IsToggled ? await App.Instance.Starter.GetConnectedWifiAsync() : null;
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

        public async void OnWifiUseLocationToggled(object sender, ToggledEventArgs e)
        {
            if (refreshingWifiLocation || changingWifiLocation)
            {
                return;
            }

            changingWifiLocation = true;
            WifiUseLocation.IsEnabled = false;
            try
            {
                // MAUI queues writes to IsToggled until the current Toggled event returns.
                await Task.Yield();
                await UpdateWifiLocationStatusAsync();
                if (addingWifi || e.Value == WifiUseLocation.IsToggled)
                {
                    return;
                }

                if (e.Value)
                {
                    await RequestWifiLocationAsync();
                }
                else if (await DisplayAlertAsync(
                    TextResource.Settings_WifiPermissions,
                    TextResource.Settings_WifiLocationRevoke,
                    TextResource.Common_OK,
                    TextResource.Common_Cancel))
                {
                    AppInfo.ShowSettingsUI();
                }
            }
            finally
            {
                await UpdateWifiLocationStatusAsync();
                WifiUseLocation.IsEnabled = true;
                changingWifiLocation = false;
            }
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

        private async void OnThemeChanged(object? sender, EventArgs e)
        {
            if (ThemePicker.SelectedIndex < 0)
            {
                return;
            }

            viewModel.Settings.Theme = (ThemePreference)ThemePicker.SelectedIndex;
            App.Instance.ApplyTheme(viewModel.Settings);
            await viewModel.DataStore.StoreToFile();
        }

        private async Task RequestWifiLocationAsync()
        {
            // Android rejects combined foreground/background requests.
            if (await Permissions.RequestAsync<Permissions.LocationWhenInUse>() != PermissionStatus.Granted)
            {
                return;
            }

            var starter = App.Instance.Starter;
            if (await Permissions.CheckStatusAsync<Permissions.LocationAlways>() != PermissionStatus.Granted
                && (!await DisplayAlertAsync(
                    TextResource.Settings_WifiPermissions,
                    TextResource.Settings_WifiBackgroundLocation,
                    TextResource.Common_OK,
                    TextResource.Common_Cancel)
                    || !await starter.RequestBackgroundLocationAsync()))
            {
                return;
            }

            if (!starter.IsLocationEnabled() && await DisplayAlertAsync(
                TextResource.Settings_WifiPermissions,
                TextResource.Settings_WifiEnableSystemLocation,
                TextResource.Common_OK,
                TextResource.Common_Cancel))
            {
                starter.ShowSystemLocationSettings();
            }
        }

        private async Task UpdateWifiLocationStatusAsync()
        {
            if (DeviceInfo.Platform != DevicePlatform.Android)
            {
                return;
            }

            var foregroundGranted = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>() == PermissionStatus.Granted;
            var backgroundGranted = foregroundGranted
                && await Permissions.CheckStatusAsync<Permissions.LocationAlways>() == PermissionStatus.Granted;
            var locationEnabled = App.Instance.Starter.IsLocationEnabled();
            var permission = !foregroundGranted ? TextResource.Settings_WifiPreciseLocationMissing
                : !backgroundGranted ? TextResource.Settings_WifiBackgroundLocationMissing : TextResource.Settings_WifiLocationGranted;

            WifiLocationStatus.Text = string.Format(
                TextResource.Settings_WifiLocationStatus,
                permission,
                locationEnabled ? TextResource.Settings_WifiLocationOn : TextResource.Settings_WifiLocationOff);
            refreshingWifiLocation = true;
            try
            {
                WifiUseLocation.IsToggled = backgroundGranted && locationEnabled;
            }
            finally
            {
                refreshingWifiLocation = false;
            }
        }

        private async void OnWindowResumed(object? sender, EventArgs e)
        {
            await UpdateWifiLocationStatusAsync();
            await viewModel.DataStore.StoreToFile();
        }
    }
}