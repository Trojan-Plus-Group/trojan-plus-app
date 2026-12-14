// Copyright (C) 2026 The Trojan Plus Group Authors.
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using Newtonsoft.Json;
using TrojanPlusApp.Droid;
using TrojanPlusApp.Models;

var settings = JsonConvert.DeserializeObject<SettingsModel>("{\"AutoStartCellur\":true,\"AutoStopWifi\":[\"AndroidWifi\"]}");
if (settings.AutoPauseAnyWifi || !settings.AutoStartCellur || !settings.AutoStopWifi.Contains("AndroidWifi"))
{
    throw new InvalidOperationException("Legacy settings changed on load.");
}

var wifi = AutoTransport.Wifi;
var cell = AutoTransport.Cellular;
Expect("both transports", AutoAction.Pause, AutoSwitchDecision.SelectTransport(true, true), "AndroidWifi", running: true);
Expect("matching SSID", AutoAction.Pause, wifi, "AndroidWifi", running: true);
Expect("unknown SSID", AutoAction.Nothing, wifi, null, running: true);
Expect("other SSID", AutoAction.Nothing, wifi, "Other", running: true);
Expect("cellular auto start", AutoAction.Start, cell, null);
Expect("manual stop", AutoAction.Nothing, cell, null, manual: true);
Expect("manual stop overrides resume", AutoAction.Nothing, cell, null, paused: true, manual: true);
Expect("no network", AutoAction.Nothing, AutoSwitchDecision.SelectTransport(false, false), null, paused: true);
settings.AutoStartCellur = false;
Expect("leave paused Wi-Fi for cellular", AutoAction.Start, cell, null, paused: true);
Expect("leave paused Wi-Fi for unlisted Wi-Fi", AutoAction.Start, wifi, "Other", paused: true);
Expect("remain paused on listed Wi-Fi", AutoAction.Nothing, wifi, "AndroidWifi", paused: true);
Expect("cellular start disabled", AutoAction.Nothing, cell, null);
settings.AutoStopWifi.Clear();
Expect("no options", AutoAction.Nothing, cell, null, paused: true);
settings.AutoPauseAnyWifi = true;
Expect("any Wi-Fi", AutoAction.Pause, wifi, null, running: true);
Expect("any Wi-Fi resume", AutoAction.Start, cell, null, paused: true);
Expect("manual start prevents pause on the same Wi-Fi", AutoAction.Nothing, wifi, null, running: true, manual: true);
Expect("network change restores auto pause", AutoAction.Pause, wifi, null, running: true);
Console.WriteLine("PASS: Wi-Fi auto-switch decisions and legacy settings.");

void Expect(string name, AutoAction expected, AutoTransport transport, string ssid, bool running = false, bool paused = false, bool manual = false)
{
    var actual = AutoSwitchDecision.Decide(transport, ssid, settings, running, paused, manual);
    if (actual != expected)
    {
        throw new InvalidOperationException($"{name}: expected {expected}, got {actual}.");
    }
}
