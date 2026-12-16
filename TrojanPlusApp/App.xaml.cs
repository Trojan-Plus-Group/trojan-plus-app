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

namespace TrojanPlusApp
{
    using System.IO;
    using System.Threading.Tasks;
    using Microsoft.Maui.Controls;
    using TrojanPlusApp.Models;
    using TrojanPlusApp.Services;
    using TrojanPlusApp.Views;

    public partial class App : Application
    {
        public interface IStart
        {
            // start libtrojan.so
            void Switch(SettingsModel settings);
            string GetTrojanPlusLibVersion();

            Task<string?> GetConnectedWifiAsync() => Task.FromResult<string?>(null);
            bool IsLocationEnabled() => false;
            void ShowSystemLocationSettings()
            {
            }

            Task<bool> RequestBackgroundLocationAsync() => Task.FromResult(false);
            void SettingsChanged(SettingsModel settings);
        }

        public static App Instance
        {
            get { return (App)Current!; }
        }

        public IStart Starter { get; private set; } = null!;

        public string ConfigPath { get; private set; } = null!;
        public string DataPathParent { get; private set; } = null!;

        public bool IsStartBtnEnabled { get; private set; }
        public bool IsVpnServiceRunning { get; private set; }

        public App()
        {
            InitializeComponent();
            UserAppTheme = DataStore.LoadSettings().GetAppTheme();
        }

        public void Initialize(string configPath, IStart starter)
        {
            Starter = starter;
            DataPathParent = configPath.Substring(0, configPath.LastIndexOf(Path.DirectorySeparatorChar));
            ConfigPath = configPath;
        }

        public void ApplyTheme(SettingsModel settings)
        {
            UserAppTheme = settings.GetAppTheme();

            // MAUI only notifies its native handler when the effective theme changes.
            // Pinning the current system theme still needs to update Android's night-mode policy.
            Handler?.UpdateValue(nameof(UserAppTheme));
        }

        public void Start(SettingsModel settings)
        {
            Starter.Switch(settings);
        }

        public void OnSetStartBtnEnabled(bool enable)
        {
            IsStartBtnEnabled = enable;
            Messenger.Send("Starter_OnSetStartBtnEnabled", enable);
        }

        public void OnVpnIsRunning(bool running)
        {
            IsVpnServiceRunning = running;
            Messenger.Send("Starter_OnVpnIsRunning", running);
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            return new Window(new MainPage());
        }

        /*
        protected override void OnStart()
        {
        }

        protected override void OnSleep()
        {
        }

        protected override void OnResume()
        {
        }
        */
    }
}
