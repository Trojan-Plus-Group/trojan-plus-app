// Copyright (C) 2026 The Trojan Plus Group Authors.
// SPDX-License-Identifier: GPL-3.0-or-later

namespace TrojanPlusApp.Droid
{
    using System;
    using System.Threading;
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
            return location.IsLocationEnabled;
        }

        public static bool CanRead(Context context, bool background = false)
        {
            return context.CheckSelfPermission(Android.Manifest.Permission.AccessFineLocation) == Permission.Granted
                && IsLocationEnabled(context)
                && (!background || context.CheckSelfPermission(Android.Manifest.Permission.AccessBackgroundLocation) == Permission.Granted);
        }

        public static string Read(Context context, NetworkCapabilities capabilities, bool background)
        {
            // Android may cache capabilities after a permission/location change. Never use a cached name
            // once its prerequisites are missing.
            if (!CanRead(context, background))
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
#pragma warning disable CA1422 // TransportInfo does not supply the Wi-Fi SSID on API 29–30.
                ssid = wifi?.ConnectionInfo?.SSID;
#pragma warning restore CA1422
            }

            if (ssid?.Length >= 2 && ssid[0] == '"' && ssid[^1] == '"')
            {
                ssid = ssid[1..^1];
            }

            return string.IsNullOrEmpty(ssid) || ssid == "<unknown ssid>" ? null : ssid;
        }

        public static Task<string> ReadConnectedAsync(Context context) => ReadConnectedAsync(context, 0);

        public static async Task<string> ReadConnectedAsync(Context context, long networkHandle)
        {
            var background = networkHandle != 0;
            if (!OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                return Read(context, null, background);
            }

            var conn = (ConnectivityManager)context.GetSystemService(Context.ConnectivityService);
            var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var finished = 0;
            var callback = new SsidCallback((network, caps) =>
            {
                if ((!background || network.NetworkHandle == networkHandle) && Interlocked.Exchange(ref finished, 1) == 0)
                {
                    try
                    {
                        result.TrySetResult(Read(context, caps, background));
                    }
                    catch (Java.Lang.RuntimeException ex)
                    {
                        result.TrySetException(ex);
                    }
                }
            });

            // Android cannot filter a NetworkRequest by handle; accept only the chosen network above.
            var request = new NetworkRequest.Builder().AddTransportType(TransportType.Wifi)
                .AddCapability(NetCapability.Internet).AddCapability(NetCapability.NotVpn).Build();
            conn.RegisterNetworkCallback(request, callback);
            try
            {
                return await result.Task.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return null;
            }
            finally
            {
                Interlocked.Exchange(ref finished, 1);
                conn.UnregisterNetworkCallback(callback);
            }
        }

        [System.Runtime.Versioning.SupportedOSPlatform("android31.0")]
        private sealed class SsidCallback : ConnectivityManager.NetworkCallback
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
