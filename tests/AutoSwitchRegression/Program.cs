// Copyright (C) 2026 The Trojan Plus Group Authors.
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using Newtonsoft.Json;
using TrojanPlusApp.Droid;
using TrojanPlusApp.Models;

var settings = JsonConvert.DeserializeObject<SettingsModel>("{\"AutoStartCellur\":true,\"AutoStopWifi\":[\"AndroidWifi\"],\"AutoPauseAnyWifi\":true}");
if (!settings.AutoStartCellur || !settings.AutoStopWifi.Contains("AndroidWifi"))
{
    throw new InvalidOperationException("Legacy settings changed on load.");
}

var wifi = AutoTransport.Wifi;
var cell = AutoTransport.Cellular;
Expect("both transports", AutoAction.Pause, AutoSwitchDecision.SelectTransport(true, true), "AndroidWifi", running: true);
Expect("matching SSID", AutoAction.Pause, wifi, "AndroidWifi", running: true);
Expect("temporarily unknown SSID", AutoAction.Nothing, wifi, null, running: true);
Expect("temporarily unknown SSID does not resume", AutoAction.Nothing, wifi, null, paused: true);
Expect("other SSID", AutoAction.Nothing, wifi, "Other", running: true);
Expect("missing prerequisites pause on any Wi-Fi", AutoAction.Pause, wifi, null, running: true, canReadSsid: false);
Expect("missing prerequisites ignore a cached name", AutoAction.Pause, wifi, "Other", running: true, canReadSsid: false);
Expect("missing prerequisites do not resume on other Wi-Fi", AutoAction.Nothing, wifi, "Other", paused: true, canReadSsid: false);
Expect("cellular auto start", AutoAction.Start, cell, null);
Expect("manual stop", AutoAction.Nothing, cell, null, manual: true);
Expect("manual stop overrides resume", AutoAction.Nothing, cell, null, paused: true, manual: true);
Expect("no network", AutoAction.Nothing, AutoSwitchDecision.SelectTransport(false, false), null, paused: true);
settings.AutoStartCellur = false;
Expect("leave paused Wi-Fi for cellular", AutoAction.Start, cell, null, paused: true);
Expect("leave paused Wi-Fi for unlisted Wi-Fi", AutoAction.Start, wifi, "Other", paused: true);
Expect("remain paused on listed Wi-Fi", AutoAction.Nothing, wifi, "AndroidWifi", paused: true);
Expect("cellular start disabled", AutoAction.Nothing, cell, null);
Expect("manual start prevents pause on the same Wi-Fi", AutoAction.Nothing, wifi, null, running: true, manual: true, canReadSsid: false);
settings.AutoStopWifi.Clear();
if (AutoSwitchDecision.IsEnabled(settings))
{
    throw new InvalidOperationException("Empty settings enable auto-switching.");
}

Expect("no options", AutoAction.Nothing, cell, null, paused: true);
settings.AutoStartCellur = true;
Expect("empty list with name access", AutoAction.Nothing, wifi, "AndroidWifi", running: true);
Expect("empty list without name access", AutoAction.Nothing, wifi, null, running: true, canReadSsid: false);
Console.WriteLine("PASS: Wi-Fi auto-switch decisions and legacy settings.");

void Expect(string name, AutoAction expected, AutoTransport transport, string ssid, bool running = false, bool paused = false, bool manual = false, bool canReadSsid = true)
{
    var actual = AutoSwitchDecision.Decide(transport, ssid, canReadSsid, settings, running, paused, manual);
    if (actual != expected)
    {
        throw new InvalidOperationException($"{name}: expected {expected}, got {actual}.");
    }
}
