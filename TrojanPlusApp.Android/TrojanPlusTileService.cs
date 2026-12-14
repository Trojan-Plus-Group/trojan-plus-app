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
    using System;
    using System.IO;
    using Android.App;
    using Android.Content;
    using Android.Net;
    using Android.Service.QuickSettings;
    using Android.Util;

    /// <summary>
    /// Quick Settings tile that toggles the VPN. Runs in the main app process and talks to
    /// <see cref="TrojanPlusVPNService"/> (process ":vpn_remote") through <see cref="TrojanPlusStarter"/>.
    /// </summary>
    // ACTIVE_TILE: the system binds the tile only when it is visible and we ask for it (RequestRefresh from
    // the VPN process), instead of keeping the service bound for the whole time the tile is in the shade.
    [Service(
        Name = JavaName,
        Label = "@string/tile_label",
        Icon = "@drawable/notification_small_icon",
        Permission = "android.permission.BIND_QUICK_SETTINGS_TILE",
        Exported = true)]
    [IntentFilter(new[] { "android.service.quicksettings.action.QS_TILE" })]
    [MetaData("android.service.quicksettings.ACTIVE_TILE", Value = "true")]
    public class TrojanPlusTileService : TileService, TrojanPlusStarter.IActivityCommunicator
    {
        private const string JavaName = "com.trojan_plus.android.TrojanPlusTileService";
        private static readonly string TAG = typeof(TrojanPlusTileService).Name;

        private TrojanPlusStarter starter;
        private bool running;
        private bool listening;
        private bool togglePending;

        /// <summary>
        /// Asks the system to rebind the tile and call OnStartListening so it re-reads the VPN state.
        /// Called from the VPN process; some OEM builds throw, which must never take the VPN down.
        /// </summary>
        /// <param name="context">Any context of this package.</param>
        public static void RequestRefresh(Context context)
        {
            try
            {
                RequestListeningState(context, new ComponentName(context, JavaName));
            }
            catch (Exception ex)
            {
                Log.Warn(TAG, "RequestListeningState failed: " + ex.GetType().Name);
            }
        }

        public override void OnStartListening()
        {
            base.OnStartListening();

            listening = true;
            if (starter == null)
            {
                starter = new TrojanPlusStarter(this, this);

                // The tile is a legitimate start trigger, but if the system still refuses the foreground
                // service start (Android 12+ background restrictions), let the user finish in the app.
                starter.StartNotAllowed = () =>
                {
                    togglePending = false;
                    Log.Warn(TAG, "Foreground service start not allowed from the tile; opening the app");
                    OpenApp();
                };
            }

            // Active tiles only listen briefly (a few ms after RequestListeningState), usually shorter than the
            // IPC round trip to the VPN process, so the reply below can arrive after OnStopListening. Paint the
            // state synchronously from the marker file; the status reply corrects it if the VPN process died.
            running = File.Exists(TrojanPlusMainActivity.RunningConfigPath);
            UpdateTile();

            // Bind only (OnResume would also report "not running" before the reply). Binding makes the VPN
            // process answer VPN_STATUS_ASK; the reply updates the tile through OnVpnIsRunning.
            starter.Bind();
        }

        public override void OnStopListening()
        {
            listening = false;
            if (!togglePending)
            {
                starter?.Unbind();
            }

            base.OnStopListening();
        }

        public override void OnClick()
        {
            base.OnClick();

            if (IsLocked)
            {
                UnlockAndRun(new Java.Lang.Runnable(Toggle));
            }
            else
            {
                Toggle();
            }
        }

        public void SetStartBtnEnabled(bool enable)
        {
            // The tile has no busy state; the state only flips when the VPN process reports back.
        }

        // Called after every status reply, including the ones the VPN process sends once a start or stop
        // triggered by a tap has finished, so the tile follows the real state after each toggle.
        public void OnVpnIsRunning(bool running)
        {
            this.running = running;
            UpdateTile();

            if (togglePending)
            {
                togglePending = false;
                ToggleKnownState();
            }
        }

        public string GetConfigPath()
        {
            return TrojanPlusMainActivity.PrepareConfigPath;
        }

        private void Toggle()
        {
            // Automation can change VPN state while the shade is closed or an old bind is still cached.
            // Every tap gets a fresh status reply before choosing start or stop.
            if (!togglePending)
            {
                togglePending = true;
                starter.Bind();
            }
        }

        private void ToggleKnownState()
        {
            if (running)
            {
                starter.StopVPNService();
                return;
            }

            // VPN permission not granted yet, or the app never prepared a config: only the app can fix that.
            if (!File.Exists(TrojanPlusMainActivity.PrepareConfigPath) || VpnService.Prepare(this) != null)
            {
                starter.Unbind();
                OpenApp();
                return;
            }

            starter.Switch(TrojanPlusMainActivity.LoadSettings());
        }

        private void OpenApp()
        {
            var intent = new Intent(this, typeof(TrojanPlusMainActivity));
            intent.AddFlags(ActivityFlags.NewTask);

            if (OperatingSystem.IsAndroidVersionAtLeast(34))
            {
                // API 34 deprecated the Intent overload (it throws for apps targeting 34+).
                var pending = PendingIntent.GetActivity(this, 0, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
                StartActivityAndCollapse(pending);
            }
            else
            {
#pragma warning disable CA1422 // The PendingIntent overload only exists on API 34+.
                StartActivityAndCollapse(intent);
#pragma warning restore CA1422
            }
        }

        private void UpdateTile()
        {
            var tile = QsTile;
            if (!listening || tile == null)
            {
                return;
            }

            tile.State = running ? TileState.Active : TileState.Inactive;
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                tile.SubtitleFormatted = new Java.Lang.String(running ? Resx.TextResource.Tile_Connected : Resx.TextResource.Tile_Disconnected);
            }

            tile.UpdateTile();
        }
    }
}
