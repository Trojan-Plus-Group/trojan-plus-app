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
    using Android.Views;
    using AndroidX.Core.View;
    using AndroidX.Core.View.Insets;
    using Microsoft.Maui.Storage;
    using TrojanPlusApp.Models;
    using TrojanPlusApp.Services;
    using DialogFragment = AndroidX.Fragment.App.DialogFragment;
    using Fragment = AndroidX.Fragment.App.Fragment;
    using FragmentManager = AndroidX.Fragment.App.FragmentManager;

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

            public void ShowSystemLocationSettings() => activity.StartActivity(new Intent(Android.Provider.Settings.ActionLocationSourceSettings));

            public Task<bool> RequestBackgroundLocationAsync() => activity.RequestBackgroundLocationAsync();

            public void SettingsChanged(SettingsModel settings)
            {
                activity.ApplyNativeTheme(settings.Theme);
                if (activity.visible)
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
        private bool visible;
        private ThemePreference? appliedTheme;

        public override void OnRequestPermissionsResult(
            int requestCode,
            string[] permissions,
            [GeneratedEnum] Permission[] grantResults)
        {
            Microsoft.Maui.ApplicationModel.Platform.OnRequestPermissionsResult(requestCode, permissions, grantResults);

            base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
            if (visible && (System.Array.IndexOf(permissions, Android.Manifest.Permission.AccessFineLocation) >= 0
                || System.Array.IndexOf(permissions, Android.Manifest.Permission.AccessBackgroundLocation) >= 0))
            {
                UpdateAutoSwitch(LoadSettings());
            }

            if (requestCode == BackgroundLocationRequest)
            {
                var request = backgroundLocationRequest;
                backgroundLocationRequest = null;
                request?.TrySetResult(grantResults.Length > 0 && grantResults[0] == Permission.Granted);
            }
        }

        public override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            SetNavigationBar(Window);
            foreach (var fragment in SupportFragmentManager.Fragments)
            {
                ModalBars.Update(fragment);
            }
        }

        internal static SettingsModel LoadSettings() => DataStore.LoadSettings();

        protected override void OnCreate(Bundle savedInstanceState)
        {
            ApplyNativeTheme(LoadSettings().Theme);
            base.OnCreate(savedInstanceState);
            SupportFragmentManager.RegisterFragmentLifecycleCallbacks(new ModalBars(), false);
            SetNavigationBar(Window);

            const string migration = "CancelledLegacyAutoJob";
            if (!Preferences.Get(migration, false))
            {
                ((JobScheduler)GetSystemService(JobSchedulerService)).Cancel(1001);
                Preferences.Set(migration, true);
            }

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

        protected override void OnStart()
        {
            base.OnStart();
            visible = true;
        }

        protected override void OnResume()
        {
            base.OnResume();
            TrojanPlusStarter.VpnChanged += starter.UpdateRunningStatus;
            starter.Bind();
            UpdateAutoSwitch(LoadSettings());
        }

        protected override void OnPause()
        {
            TrojanPlusStarter.VpnChanged -= starter.UpdateRunningStatus;
            base.OnPause();
        }

        protected override void OnStop()
        {
            visible = false;
            starter.Unbind();
            base.OnStop();
        }

        // MAUI presents modal pages in separate full-screen dialog windows.
        private sealed class ModalBars : FragmentManager.FragmentLifecycleCallbacks
        {
            public static void Update(Fragment fragment)
            {
                if (fragment is DialogFragment modal && modal.Dialog?.Window is Window window)
                {
                    SetNavigationBar(window);
                }
            }

            public override void OnFragmentStarted(FragmentManager fm, Fragment f) => Update(f);
        }

        private static void SetNavigationBar(Window window)
        {
            var decor = (ViewGroup)window.DecorView;
            bool light = window.Context.Resources.GetBoolean(Resource.Boolean.light_navigation_bar);
            var color = window.Context.GetColor(Resource.Color.navigation_bar);
            new WindowInsetsControllerCompat(window, decor).AppearanceLightNavigationBars = light;
            window.NavigationBarContrastEnforced = false;
            if (!System.OperatingSystem.IsAndroidVersionAtLeast(35))
            {
                window.SetNavigationBarColor(new Android.Graphics.Color(color));
                return;
            }

            // Android 15 forces edge-to-edge. Paint only the system inset, above the flyout too.
            var bars = decor.FindViewById<ProtectionLayout>(Resource.Id.navigation_bar_protection);
            if (bars == null)
            {
                bars = new ProtectionLayout(window.Context) { Id = Resource.Id.navigation_bar_protection };
                decor.AddView(bars);
            }

            bars.SetProtections([new ColorProtection(WindowInsetsCompat.Side.Bottom, color)]);
        }

        private void ApplyNativeTheme(ThemePreference theme)
        {
            if (!System.OperatingSystem.IsAndroidVersionAtLeast(31) || appliedTheme == theme)
            {
                return;
            }

            appliedTheme = theme;

            // MAUI sets AppCompat's activity mode. Set Android's app-level mode as well so
            // system configuration changes and starting windows respect the same override.
            var manager = (UiModeManager)GetSystemService(UiModeService);
            var mode = theme switch
            {
                ThemePreference.Light => UiNightMode.No,
                ThemePreference.Dark => UiNightMode.Yes,
                _ => UiNightMode.Auto,
            };
            manager.SetApplicationNightMode((int)mode);
        }

        private Task<bool> RequestBackgroundLocationAsync()
        {
            if (backgroundLocationRequest == null)
            {
                backgroundLocationRequest = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                RequestPermissions(new[] { Android.Manifest.Permission.AccessBackgroundLocation }, BackgroundLocationRequest);
            }

            return backgroundLocationRequest.Task;
        }

        private void UpdateAutoSwitch(SettingsModel settings)
        {
            var enabled = AutoSwitchDecision.IsEnabled(settings);
            Log.Debug(nameof(TrojanPlusMainActivity), $"Applying saved auto-switch settings: enabled={enabled}");
            if (enabled)
            {
                TrojanPlusAutoSwitchService.StartFrom(this);
            }
            else
            {
                StopService(new Intent(this, typeof(TrojanPlusAutoSwitchService)));
            }
        }
    }
}
