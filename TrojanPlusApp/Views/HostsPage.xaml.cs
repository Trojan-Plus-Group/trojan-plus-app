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
    using System.IO;
    using System.Linq;
    using Microsoft.Maui.Controls;
    using TrojanPlusApp.Models;
    using TrojanPlusApp.ViewModels;

    // Learn more about making custom code visible in the Xamarin.Forms previewer
    // by visiting https://aka.ms/xamarinforms-previewer
    [DesignTimeVisible(false)]
    public partial class HostsPage : ContentPage
    {
        private readonly HostsViewModel viewModel;

        public HostsPage()
        {
            InitializeComponent();
            BindingContext = viewModel = new HostsViewModel();
        }

        public async void OnReorderCompleted(object sender, EventArgs args)
        {
            await viewModel.StoreHostOrderAsync();
        }

        public void OnItemSelected(object sender, EventArgs args)
        {
            var layout = (BindableObject)sender;
            var item = (HostModel)layout.BindingContext;
            viewModel.SelectedHostItem(item.HostName);
        }

        public async void OnItemEdit(object sender, EventArgs args)
        {
            var layout = (BindableObject)sender;
            var item = (HostModel)layout.BindingContext;
            await Navigation.PushModalAsync(new NavigationPage(new HostEditPage(viewModel, item)));
        }

        public async void AddItem_Clicked(object sender, EventArgs e)
        {
            await Navigation.PushModalAsync(new NavigationPage(new HostEditPage(viewModel, null)));
        }

        public async void OnConnectBtnClicked(object sender, EventArgs e)
        {
            if (App.Instance.IsVpnServiceRunning)
            {
                App.Instance.Start(viewModel.DataStore.Settings);
                viewModel.IsConnectBtnEnabled = false;
                return;
            }

            var host = viewModel.CurretSelectHost;
            if (host == null)
            {
                await DisplayAlertAsync(
                    Resx.TextResource.Common_AlertTitle,
                    Resx.TextResource.Hosts_PleaseAddHost,
                    Resx.TextResource.Common_OK);

                return;
            }

            if (host.EnablePipeline && host.LoadBalance.Count > 0)
            {
                var hasInvalid = host.LoadBalance.Any(h =>
                {
                    var n = viewModel.FindHostByName(h);
                    return n == null || !n.EnablePipeline;
                });

                if (hasInvalid)
                {
                    await DisplayAlertAsync(
                       Resx.TextResource.Common_AlertTitle,
                       Resx.TextResource.Hosts_LoadBalanceNodeError,
                       Resx.TextResource.Common_OK);

                    return;
                }
            }

            try
            {
                bool isAndroid = Microsoft.Maui.Devices.DeviceInfo.Platform == Microsoft.Maui.Devices.DevicePlatform.Android;
                if (isAndroid)
                {
                    // Revoke previous host opt-in before any fallible config preparation.
                    Directory.CreateDirectory(Path.GetDirectoryName(App.Instance.ConfigPath) ?? ".");
                    File.Delete(App.Instance.ConfigPath + ".log-host");
                }

                string configContent = host.PrepareConfig(viewModel);
                File.WriteAllText(App.Instance.ConfigPath, configContent);
                viewModel.DataStore.Settings.PreparedHostName = host.HostName;
                await viewModel.DataStore.StoreToFile();
                if (isAndroid)
                {
                    // Private session metadata; a failed write must prevent startup.
                    string metadata = host.EnableDebugLog
                        ? Newtonsoft.Json.JsonConvert.SerializeObject(new { HostName = host.HostName, SizeMB = host.DebugLogSizeMB, ClearOnConnect = host.DebugLogClearOnConnect })
                        : string.Empty;
                    File.WriteAllText(App.Instance.ConfigPath + ".log-host", metadata);
                }

                App.Instance.Start(viewModel.DataStore.Settings);

                viewModel.IsConnectBtnEnabled = false;
            }
            catch (Exception)
            {
                Console.WriteLine("VPN configuration preparation failed.");
            }
        }
    }
}