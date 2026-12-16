// Copyright (C) 2026 The Trojan Plus Group Authors.
// SPDX-License-Identifier: GPL-3.0-or-later

namespace TrojanPlusApp.Droid
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading.Tasks;
    using Android.App;
    using Android.Content;
    using Android.Content.PM;
    using Android.Locations;
    using Android.Net;
    using Android.OS;
    using Android.Util;
    using AndroidX.Core.App;
    using Microsoft.Maui.Storage;
    using TrojanPlusApp.Models;
    using TrojanPlusApp.Resx;

    [Service(Name = "com.trojan_plus.android.TrojanPlusAutoSwitchService", Exported = false, ForegroundServiceType = (ForegroundService)0x40000000)]
    public class TrojanPlusAutoSwitchService : Service, TrojanPlusStarter.IActivityCommunicator
    {
        private const string AutoPausedKey = "AutoSwitchPaused";
        private const string ChannelId = "TrojanPlusAutoStartStopChannel";
        private const int NotificationId = 1001;
        private const string Tag = nameof(TrojanPlusAutoSwitchService);
        private readonly Handler handler = new Handler(Looper.MainLooper);
        private readonly Dictionary<long, NetworkCapabilities> networks = new Dictionary<long, NetworkCapabilities>();
        private readonly AutoSwitchSsidCache ssids = new AutoSwitchSsidCache(
            () => Task.Delay(TimeSpan.FromSeconds(5)),
            () => Log.Warn(Tag, "Wi-Fi name could not be read after retry; applying any-Wi-Fi fallback"));
        private LocationModeReceiver locationModeReceiver;
        private Java.Lang.Runnable evaluate;
        private ConnectivityManager connectivity;
        private ConnectivityManager.NetworkCallback callback;
        private TrojanPlusStarter starter;
        private SettingsModel settings;
        private (AutoTransport Transport, long Network) lastNetwork;
        private AutoAction pending;
        private bool autoPaused;
        private (AutoTransport Transport, long Network)? manualOverrideNetwork;
        private bool startFailed;
        private bool evaluating;
        private bool destroyed;
        private string notificationTitle;
        private string notificationHint;

        public override IBinder OnBind(Intent intent) => null;

        public override void OnCreate()
        {
            base.OnCreate();
            autoPaused = Preferences.Get(AutoPausedKey, false);
            evaluate = new Java.Lang.Runnable(Evaluate);
            starter = new TrojanPlusStarter(this, this)
            {
                ForceForeground = true,
                StartNotAllowed = OnStartFailed,
            };
            TrojanPlusStarter.ManualOverrideRequested += OnManualOverride;
            TrojanPlusStarter.VpnChanged += OnVpnChanged;

            var channel = new NotificationChannel(ChannelId, TextResource.Notification_AutoChannelName, NotificationImportance.Low)
            {
                Description = TextResource.Notification_AutoChannelDescription,
            };
            channel.SetShowBadge(false);
            ((NotificationManager)GetSystemService(NotificationService)).CreateNotificationChannel(channel);

            notificationTitle = TextResource.Notification_AutoSwitchOn;
            var notification = BuildNotification();
            if (OperatingSystem.IsAndroidVersionAtLeast(34))
            {
                StartForeground(NotificationId, notification, (ForegroundService)0x40000000);
            }
            else
            {
                StartForeground(NotificationId, notification);
            }

            connectivity = (ConnectivityManager)GetSystemService(ConnectivityService);
            callback = new PhysicalNetworkCallback(this);
            var request = new NetworkRequest.Builder()
                .AddCapability(NetCapability.Internet).AddCapability(NetCapability.NotVpn).Build();
            connectivity.RegisterNetworkCallback(request, callback);
            locationModeReceiver = new LocationModeReceiver(this);
            var locationFilter = new IntentFilter(LocationManager.ModeChangedAction);
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                RegisterReceiver(locationModeReceiver, locationFilter, ReceiverFlags.NotExported);
            }
            else
            {
                RegisterReceiver(locationModeReceiver, locationFilter);
            }
        }

        public override StartCommandResult OnStartCommand(Intent intent, StartCommandFlags flags, int startId)
        {
            settings = TrojanPlusMainActivity.LoadSettings();
            RefreshSsidAccess();
            if (!AutoSwitchDecision.IsEnabled(settings))
            {
                StopSelf();
                return StartCommandResult.NotSticky;
            }

            Schedule();
            return StartCommandResult.Sticky;
        }

        public override void OnDestroy()
        {
            destroyed = true;
            connectivity.UnregisterNetworkCallback(callback);
            UnregisterReceiver(locationModeReceiver);
            handler.RemoveCallbacks(evaluate);
            TrojanPlusStarter.ManualOverrideRequested -= OnManualOverride;
            TrojanPlusStarter.VpnChanged -= OnVpnChanged;
            starter.Unbind();
            StopForeground(StopForegroundFlags.Remove);
            base.OnDestroy();
        }

        public string GetConfigPath() => TrojanPlusMainActivity.PrepareConfigPath;

        public void SetStartBtnEnabled(bool enable)
        {
        }

        public void OnVpnIsRunning(bool running)
        {
            if (destroyed)
            {
                return;
            }

            if (pending != AutoAction.Nothing)
            {
                if (pending == AutoAction.Start)
                {
                    if (running)
                    {
                        SetAutoPaused(false);
                    }
                    else
                    {
                        startFailed = true;
                    }
                }

                pending = AutoAction.Nothing;
                starter.Unbind();
                Schedule();
            }
            else if (evaluating)
            {
                evaluating = false;
                Apply(running);
            }
        }

        internal static void StartFrom(Context context)
        {
            var intent = new Intent(context, typeof(TrojanPlusAutoSwitchService));
            try
            {
                context.StartForegroundService(intent);
            }
            catch (Exception ex) when (OperatingSystem.IsAndroidVersionAtLeast(31)
                && ex is ForegroundServiceStartNotAllowedException)
            {
                Log.Warn(Tag, "Auto-switch foreground start denied; retry on next activity resume");
            }
        }

        private void UpdateNetwork(Network network, NetworkCapabilities caps)
        {
            handler.Post(() =>
            {
                if (destroyed)
                {
                    return;
                }

                if (caps == null)
                {
                    networks.Remove(network.NetworkHandle);
                    ssids.Remove(network.NetworkHandle);
                }
                else
                {
                    networks[network.NetworkHandle] = caps;
                }

                Schedule();
            });
        }

        private void Schedule(int delay = 2000)
        {
            handler.RemoveCallbacks(evaluate);
            handler.PostDelayed(evaluate, delay);
        }

        private bool RefreshSsidAccess()
        {
            // The settings switch reflects Android permissions and system location, not a saved flag.
            var canRead = WifiNetworkName.CanRead(this, background: true);
            ssids.Update(canRead, settings.AutoStopWifi);
            return canRead;
        }

        private (AutoTransport Transport, long Network) SelectNetwork()
        {
            // The default callback sees our VPN. Prefer connected Wi-Fi over cellular from the full
            // non-VPN set, not from callback order. Pick one Wi-Fi consistently during handover.
            var wifi = networks.Where(pair => pair.Value.HasTransport(TransportType.Wifi))
                .OrderByDescending(pair => pair.Value.HasCapability(NetCapability.Validated))
                .ThenBy(pair => pair.Key).FirstOrDefault();
            var cellular = networks.Keys.Where(network => networks[network].HasTransport(TransportType.Cellular))
                .OrderBy(network => network).FirstOrDefault();
            var transport = AutoSwitchDecision.SelectTransport(wifi.Key != 0, cellular != 0);
            return (transport, wifi.Key != 0 ? wifi.Key : cellular);
        }

        private (AutoTransport Transport, long Network, string Ssid, bool CanReadSsid, bool Reading) ReadNetwork()
        {
            var (transport, network) = SelectNetwork();
            var canRead = RefreshSsidAccess();
            var read = ssids.GetOrRead(
                transport == AutoTransport.Wifi ? network : 0,
                () => ReadSsidAsync(network),
                () => !destroyed && RefreshSsidAccess(),
                out var started);
            var reading = read?.IsCompleted == false;
            if (started && reading)
            {
                _ = ScheduleWhenReadAsync(network, read);
            }

            var ssid = !reading && read?.IsCompletedSuccessfully == true ? read.Result : null;
            return (transport, network, ssid, transport == AutoTransport.Wifi && canRead, reading);
        }

        private async Task<string> ReadSsidAsync(long network)
        {
            try
            {
                var ssid = await WifiNetworkName.ReadConnectedAsync(this, network);
                Log.Debug(Tag, "Wi-Fi name read: " + (ssid == null ? "unknown" : "found"));
                return ssid;
            }
            catch (Java.Lang.RuntimeException ex)
            {
                Log.Warn(Tag, $"Wi-Fi name read failed: {ex.GetType().Name}");
                return null;
            }
        }

        private async Task ScheduleWhenReadAsync(long network, Task<string> read)
        {
            try
            {
                await read.ConfigureAwait(false);
            }
            finally
            {
                handler.Post(() =>
                {
                    if (!destroyed && ssids.IsCurrent(network, read) && !handler.HasCallbacks(evaluate))
                    {
                        Evaluate();
                    }
                });
            }
        }

        private void Evaluate()
        {
            if (settings == null || pending != AutoAction.Nothing || evaluating)
            {
                return;
            }

            if (TrojanPlusStarter.VpnProcessStopping)
            {
                // Stop IPC completes before :vpn_remote exits. Never resume in a process with a used native core.
                Schedule(500);
                return;
            }

            var (transport, network, ssid, canReadSsid, reading) = ReadNetwork();
            if (reading)
            {
                return;
            }

            Log.Debug(Tag, $"Network={transport}; paused={autoPaused}; manual={manualOverrideNetwork.HasValue}");
            if (!lastNetwork.Equals((transport, network)))
            {
                lastNetwork = (transport, network);
                if (transport != AutoTransport.None)
                {
                    if (manualOverrideNetwork.HasValue && !manualOverrideNetwork.Value.Equals(lastNetwork))
                    {
                        manualOverrideNetwork = null;
                    }

                    startFailed = false;
                }
            }

            UpdateNotification(transport, ssid, canReadSsid);

            // Probe IPC only when a decision can do work. No permanent VPN binding: it prevents process reset.
            if ((File.Exists(TrojanPlusMainActivity.RunningConfigPath)
                && AutoSwitchDecision.Decide(transport, ssid, canReadSsid, settings, true, autoPaused, manualOverrideNetwork.HasValue) == AutoAction.Pause)
                || (!startFailed && File.Exists(GetConfigPath())
                    && AutoSwitchDecision.Decide(transport, ssid, canReadSsid, settings, false, autoPaused, manualOverrideNetwork.HasValue) == AutoAction.Start))
            {
                evaluating = true;
                starter.Bind();
            }
        }

        private void Apply(bool running)
        {
            var (transport, _, ssid, canReadSsid, reading) = ReadNetwork();
            if (reading)
            {
                starter.Unbind();
                return;
            }

            pending = AutoSwitchDecision.Decide(transport, ssid, canReadSsid, settings, running, autoPaused, manualOverrideNetwork.HasValue);
            if (pending == AutoAction.Pause)
            {
                SetAutoPaused(true);
                Log.Info(Tag, "Pausing VPN on Wi-Fi");
                starter.StopVPNService(automatic: true);
            }
            else if (pending == AutoAction.Start && !startFailed && File.Exists(GetConfigPath()))
            {
                Log.Info(Tag, "Starting VPN on " + transport);
                starter.StartAutomatically(settings);
            }
            else
            {
                pending = AutoAction.Nothing;
                starter.Unbind();
            }

            UpdateNotification(transport, ssid, canReadSsid);
        }

        private void SetAutoPaused(bool paused)
        {
            autoPaused = paused;
            Preferences.Set(AutoPausedKey, paused);
        }

        private void OnManualOverride()
        {
            SetAutoPaused(false);
            if (settings != null)
            {
                manualOverrideNetwork = SelectNetwork();
                lastNetwork = manualOverrideNetwork.Value;
            }

            Schedule();
        }

        private void OnVpnChanged(bool running)
        {
            // Allow a handover to settle, including paired loss/capabilities events, before acting.
            Schedule();
        }

        private void OnStartFailed()
        {
            startFailed = true;
            evaluating = false;
            pending = AutoAction.Nothing;
            starter.Unbind();
            Log.Warn(Tag, "VPN auto start not allowed or consent missing");
        }

        private Notification BuildNotification()
        {
            return new NotificationCompat.Builder(this, ChannelId)
                .SetContentTitle(notificationTitle)
                .SetContentText(notificationHint)
                .SetContentIntent(TrojanPlusVPNService.CreatePendingIntent())
                .SetSmallIcon(Resource.Drawable.notification_small_icon)
                .SetPriority((int)NotificationPriority.Low)
                .SetOngoing(true)
                .Build();
        }

        private void UpdateNotification(AutoTransport transport, string ssid, bool canReadSsid)
        {
            var title = autoPaused && transport == AutoTransport.Wifi
                ? string.Format(TextResource.Notification_AutoPaused, ssid ?? TextResource.Notification_AutoWifi)
                : TextResource.Notification_AutoSwitchOn;
            var hint = canReadSsid && settings.AutoStopWifi.Count > 0 && ssid == null
                ? TextResource.Notification_AutoSsidUnknown : null;
            if (title != notificationTitle || hint != notificationHint)
            {
                notificationTitle = title;
                notificationHint = hint;
                ((NotificationManager)GetSystemService(NotificationService)).Notify(NotificationId, BuildNotification());
            }
        }

        private sealed class LocationModeReceiver : BroadcastReceiver
        {
            private readonly TrojanPlusAutoSwitchService service;

            public LocationModeReceiver(TrojanPlusAutoSwitchService service)
            {
                this.service = service;
            }

            public override void OnReceive(Context context, Intent intent)
            {
                if (!service.destroyed && service.settings != null)
                {
                    service.RefreshSsidAccess();
                    service.Schedule();
                }
            }
        }

        private sealed class PhysicalNetworkCallback : ConnectivityManager.NetworkCallback
        {
            private readonly TrojanPlusAutoSwitchService service;

            public PhysicalNetworkCallback(TrojanPlusAutoSwitchService service)
            {
                this.service = service;
            }

            public override void OnCapabilitiesChanged(Network network, NetworkCapabilities caps) => service.UpdateNetwork(network, caps);

            public override void OnLost(Network network) => service.UpdateNetwork(network, null);
        }
    }
}
