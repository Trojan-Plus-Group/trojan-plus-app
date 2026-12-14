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

namespace TrojanPlusApp.Droid
{
    using System.IO;
    using System.Threading.Tasks;
    using Android.App;
    using Android.App.Job;
    using Android.Content;
    using Android.Content.PM;
    using Android.OS;
    using Android.Runtime;
    using Android.Util;
    using AndroidX.Core.View;
    using Microsoft.Maui.Storage;
    using Newtonsoft.Json;
    using TrojanPlusApp.Models;
    using TrojanPlusApp.Services;

    [Activity(
        Name = "com.trojan_plus.android.TrojanPlusMainActivity",
        Label = "@string/app_name",
        Icon = "@mipmap/icon",
        Theme = "@style/MainTheme",
        ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode)]
    public class TrojanPlusMainActivity : global::Microsoft.Maui.MauiAppCompatActivity
    {
        public class Communicator : TrojanPlusStarter.IActivityCommunicator, App.IStart
        {
            private TrojanPlusMainActivity activity;
            public Communicator(TrojanPlusMainActivity act)
            {
                activity = act;
            }

            public void SetStartBtnEnabled(bool enable)
            {
                App.Instance.OnSetStartBtnEnabled(enable);
            }

            public void OnVpnIsRunning(bool running)
            {
                App.Instance.OnVpnIsRunning(running);
            }

            public string GetConfigPath()
            {
                return PrepareConfigPath;
            }

            public void Switch(SettingsModel settings)
            {
                activity.starter.Switch(settings);
            }

            public string GetTrojanPlusLibVersion()
            {
                return TrojanPlusVPNService.GetTrojanPlusLibVersion();
            }

            public Task<string> GetConnectedWifiAsync()
            {
                return WifiNetworkName.ReadConnectedAsync(activity);
            }

            public bool IsLocationEnabled() => WifiNetworkName.IsLocationEnabled(activity);

            public Task<bool> RequestBackgroundLocationAsync() => activity.RequestBackgroundLocationAsync();

            public void SettingsChanged(SettingsModel settings)
            {
                if (activity.resumed)
                {
                    activity.UpdateAutoSwitch(settings);
                }
            }
        }

        public static readonly string PrepareConfigPath = Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.Personal),
                "config.json");

        public static readonly string RunningConfigSuffix = "_running";
        public static readonly string RunningConfigPath = PrepareConfigPath + RunningConfigSuffix;

        private const int BackgroundLocationRequest = 1003;
        private TrojanPlusStarter starter;
        private TaskCompletionSource<bool> backgroundLocationRequest;
        private bool resumed;

        public override void OnRequestPermissionsResult(
            int requestCode,
            string[] permissions,
            [GeneratedEnum] Permission[] grantResults)
        {
            Microsoft.Maui.ApplicationModel.Platform.OnRequestPermissionsResult(requestCode, permissions, grantResults);

            base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
            if (requestCode == BackgroundLocationRequest)
            {
                var request = backgroundLocationRequest;
                backgroundLocationRequest = null;
                request?.TrySetResult(grantResults.Length > 0 && grantResults[0] == Permission.Granted);
            }
        }

        internal static SettingsModel LoadSettings()
        {
            return JsonConvert.DeserializeObject<SettingsModel>(Preferences.Get(DataStore.SettingsKey, string.Empty))
                ?? new SettingsModel();
        }

        protected override void OnCreate(Bundle savedInstanceState)
        {
            base.OnCreate(savedInstanceState);

            const string migration = "CancelledLegacyAutoJob";
            if (!Preferences.Get(migration, false))
            {
                ((JobScheduler)GetSystemService(JobSchedulerService)).Cancel(1001);
                Preferences.Set(migration, true);
            }

            // make status bar dark not black
            if (!System.OperatingSystem.IsAndroidVersionAtLeast(35))
            {
                Window.SetStatusBarColor(Android.Graphics.Color.ParseColor("#212121"));
            }

            var windowInsetsController = new WindowInsetsControllerCompat(Window, Window.DecorView);
            windowInsetsController.AppearanceLightStatusBars = false;

            // start MAUI
            Microsoft.Maui.ApplicationModel.Platform.Init(this, savedInstanceState);

            var com = new Communicator(this);
            starter = new TrojanPlusStarter(this, com);
            App.Instance.Initialize(PrepareConfigPath, com);

            if (Build.VERSION.SdkInt >= (BuildVersionCodes)33)
            {
                if (CheckSelfPermission("android.permission.POST_NOTIFICATIONS") != Permission.Granted)
                {
                    RequestPermissions(new string[] { "android.permission.POST_NOTIFICATIONS" }, 0);
                }
            }
        }

        protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
        {
            if (starter.OnActivityResult(requestCode, resultCode, data))
            {
                return;
            }

            base.OnActivityResult(requestCode, resultCode, data);
        }

        protected override void OnResume()
        {
            base.OnResume();
            resumed = true;
            TrojanPlusStarter.VpnChanged += starter.UpdateRunningStatus;
            starter.Bind();
            UpdateAutoSwitch(LoadSettings());
        }

        protected override void OnPause()
        {
            resumed = false;
            TrojanPlusStarter.VpnChanged -= starter.UpdateRunningStatus;
            base.OnPause();
        }

        protected override void OnStop()
        {
            starter.Unbind();
            base.OnStop();
        }

        private Task<bool> RequestBackgroundLocationAsync()
        {
            if (!System.OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                return Task.FromResult(true);
            }

            if (backgroundLocationRequest == null)
            {
                backgroundLocationRequest = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                RequestPermissions(new[] { Android.Manifest.Permission.AccessBackgroundLocation }, BackgroundLocationRequest);
            }

            return backgroundLocationRequest.Task;
        }

        private void UpdateAutoSwitch(SettingsModel settings)
        {
            var intent = new Intent(this, typeof(TrojanPlusAutoSwitchService));
            if (!AutoSwitchDecision.IsEnabled(settings))
            {
                StopService(intent);
            }
            else if (System.OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                try
                {
                    StartForegroundService(intent);
                }
                catch (System.Exception ex) when (System.OperatingSystem.IsAndroidVersionAtLeast(31)
                    && ex is ForegroundServiceStartNotAllowedException)
                {
                    Log.Warn(nameof(TrojanPlusMainActivity), "Auto-switch foreground start denied; retry on next resume");
                }
            }
            else
            {
                StartService(intent);
            }
        }
    }
}
