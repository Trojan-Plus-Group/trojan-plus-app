// Copyright (C) 2026 The Trojan Plus Group Authors.
// SPDX-License-Identifier: GPL-3.0-or-later

namespace TrojanPlusApp.Droid
{
    using System;
    using System.Threading.Tasks;
    using Android.Content;
    using Android.Content.PM;
    using Android.Locations;
    using Android.Net;
    using Android.Net.Wifi;

    internal static class WifiNetworkName
    {
        public static bool IsLocationEnabled(Context context)
        {
            var location = (LocationManager)context.GetSystemService(Context.LocationService);
            return OperatingSystem.IsAndroidVersionAtLeast(28)
                ? location.IsLocationEnabled
                : location.IsProviderEnabled(LocationManager.GpsProvider) || location.IsProviderEnabled(LocationManager.NetworkProvider);
        }

        public static string Read(Context context, NetworkCapabilities capabilities, bool background = false)
        {
            // Android may cache capabilities after a permission/location change. Never use a cached name
            // once its prerequisites are missing.
            if (OperatingSystem.IsAndroidVersionAtLeast(27)
                && (context.CheckSelfPermission(Android.Manifest.Permission.AccessFineLocation) != Permission.Granted
                    || !IsLocationEnabled(context)
                    || (background && OperatingSystem.IsAndroidVersionAtLeast(29)
                        && context.CheckSelfPermission(Android.Manifest.Permission.AccessBackgroundLocation) != Permission.Granted)))
            {
                return null;
            }

            string ssid;
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                ssid = (capabilities?.TransportInfo as WifiInfo)?.SSID;
            }
            else
            {
                var wifi = (WifiManager)context.ApplicationContext.GetSystemService(Context.WifiService);
#pragma warning disable CA1422 // TransportInfo does not supply the Wi-Fi SSID on API 24–30.
                ssid = wifi?.ConnectionInfo?.SSID;
#pragma warning restore CA1422
            }

            if (ssid?.Length >= 2 && ssid[0] == '"' && ssid[^1] == '"')
            {
                ssid = ssid[1..^1];
            }

            return string.IsNullOrEmpty(ssid) || ssid == "<unknown ssid>" ? null : ssid;
        }

        public static async Task<string> ReadConnectedAsync(Context context)
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                return Read(context, null);
            }

            var conn = (ConnectivityManager)context.GetSystemService(Context.ConnectivityService);
            var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var callback = new SsidCallback((_, caps) => result.TrySetResult(Read(context, caps)));
            var request = new NetworkRequest.Builder().AddTransportType(TransportType.Wifi)
                .AddCapability(NetCapability.Internet).AddCapability(NetCapability.NotVpn).Build();
            conn.RegisterNetworkCallback(request, callback);
            try
            {
                return await result.Task.WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch (TimeoutException)
            {
                return null;
            }
            finally
            {
                conn.UnregisterNetworkCallback(callback);
            }
        }

        [System.Runtime.Versioning.SupportedOSPlatform("android31.0")]
        internal sealed class SsidCallback : ConnectivityManager.NetworkCallback
        {
            private readonly Action<Network, NetworkCapabilities> changed;

            // Android 12+ redacts location-sensitive TransportInfo in callbacks unless requested explicitly.
            public SsidCallback(Action<Network, NetworkCapabilities> changed)
                : base((int)NetworkCallbackFlags.IncludeLocationInfo)
            {
                this.changed = changed;
            }

            public override void OnCapabilitiesChanged(Network network, NetworkCapabilities caps)
            {
                changed(network, caps);
            }

            public override void OnLost(Network network)
            {
                changed(network, null);
            }
        }
    }
}
