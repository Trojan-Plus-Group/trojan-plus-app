// Copyright (C) 2026 The Trojan Plus Group Authors.
// SPDX-License-Identifier: GPL-3.0-or-later

namespace TrojanPlusApp.Droid
{
    using TrojanPlusApp.Models;

    internal enum AutoTransport
    {
        None,
        Wifi,
        Cellular,
    }

    internal enum AutoAction
    {
        Nothing,
        Start,
        Pause,
    }

    internal static class AutoSwitchDecision
    {
        public static bool IsEnabled(SettingsModel settings)
        {
            return settings.AutoStopWifi.Count > 0 || settings.AutoStartCellur;
        }

        public static AutoTransport SelectTransport(bool wifi, bool cellular)
        {
            return wifi ? AutoTransport.Wifi : cellular ? AutoTransport.Cellular : AutoTransport.None;
        }

        public static AutoAction Decide(AutoTransport transport, string ssid, bool canReadSsid, SettingsModel settings, bool vpnRunning, bool autoPaused, bool manualOverride)
        {
            if (manualOverride || transport == AutoTransport.None || !IsEnabled(settings))
            {
                return AutoAction.Nothing;
            }

            if (transport == AutoTransport.Wifi && settings.AutoStopWifi.Count > 0)
            {
                if (canReadSsid && ssid == null)
                {
                    return AutoAction.Nothing;
                }

                if (!canReadSsid || settings.AutoStopWifi.Contains(ssid))
                {
                    return vpnRunning ? AutoAction.Pause : AutoAction.Nothing;
                }
            }

            return !vpnRunning && (autoPaused || (transport == AutoTransport.Cellular && settings.AutoStartCellur))
                ? AutoAction.Start : AutoAction.Nothing;
        }
    }
}
