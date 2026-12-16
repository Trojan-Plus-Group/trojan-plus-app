// Copyright (C) 2026 The Trojan Plus Group Authors.
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Threading.Tasks;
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
Expect("unreadable SSID pauses on any Wi-Fi", AutoAction.Pause, wifi, null, running: true);
Expect("unreadable SSID stays paused", AutoAction.Nothing, wifi, null, paused: true);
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
await CheckRetry("Other", AutoAction.Nothing);
await CheckRetry(null, AutoAction.Pause);
await CheckInvalidatedRetry(cache => cache.Remove(99));
await CheckInvalidatedRetry(cache => cache.Update(false, settings.AutoStopWifi));
await CheckInvalidatedRetry(cache => cache.Update(true, new[] { "Other" }));

var cache = new AutoSwitchSsidCache(() => Task.Delay(-1), () => throw new InvalidOperationException("Unexpected fallback."));
var reads = 0;
var answer = new TaskCompletionSource<string>();
cache.Update(true, settings.AutoStopWifi);
_ = Check("empty list", 100, 0);
settings.AutoStopWifi.Add("AndroidWifi");
cache.Update(false, settings.AutoStopWifi);
_ = Check("location off", 100, 0);
cache.Update(true, settings.AutoStopWifi);
_ = Check("no Wi-Fi selected", 0, 0);
var first = Check("first Wi-Fi", 100, 1);
for (var update = 0; update < 5; update++)
{
    cache.Update(true, settings.AutoStopWifi);
    if (Check("capability update while reading", 100, 1) != first)
    {
        throw new InvalidOperationException("In-flight read was not reused.");
    }
}

answer.SetResult(null);
_ = Check("unreadable result is cached", 100, 1);
cache.Update(false, settings.AutoStopWifi);
_ = Check("permission revoked", 100, 1);
cache.Update(true, settings.AutoStopWifi);
answer = new TaskCompletionSource<string>();
var retry = Check("permission grant retries once", 100, 2);
answer.SetResult("AndroidWifi");
_ = Check("readable result is cached", 100, 2);
answer = new TaskCompletionSource<string>();
var second = Check("new Wi-Fi", 101, 3);
_ = Check("old Wi-Fi still cached during handover", 100, 3);
cache.Remove(101);
answer.SetResult("Other");
if (cache.IsCurrent(101, second) || !cache.IsCurrent(100, retry))
{
    throw new InvalidOperationException("Network loss did not invalidate only its own read.");
}

answer = new TaskCompletionSource<string>();
_ = Check("lost handle reused", 101, 4);
settings.AutoStopWifi.Add("Other");
cache.Update(true, settings.AutoStopWifi);
if (cache.IsCurrent(100, retry))
{
    throw new InvalidOperationException("List edit did not invalidate the old read.");
}

_ = Check("edited list", 101, 5);
_ = Check("capability update after edit", 101, 5);
Console.WriteLine("PASS: Wi-Fi auto-switch decisions, legacy settings, and per-network SSID reads.");

Task<string> Check(string name, long network, int expectedReads)
{
    var result = cache.GetOrRead(network, () =>
    {
        reads++;
        return answer.Task;
    }, () => true, out _);
    if (reads != expectedReads)
    {
        throw new InvalidOperationException($"{name}: expected {expectedReads} reads, got {reads}.");
    }

    return result;
}

async Task CheckRetry(string retrySsid, AutoAction expected)
{
    const long network = 99;
    var delay = new TaskCompletionSource();
    var retryRead = new TaskCompletionSource<string>();
    var waits = 0;
    var attempts = 0;
    var fallbacks = 0;
    var retryCache = new AutoSwitchSsidCache(() =>
    {
        waits++;
        return delay.Task;
    }, () => fallbacks++);
    settings.AutoStopWifi.Add("AndroidWifi");
    retryCache.Update(true, settings.AutoStopWifi);
    var result = Get();
    if (result.IsCompleted || attempts != 1 || waits != 1 || fallbacks != 0 || Get() != result)
    {
        throw new InvalidOperationException("First null must leave the decision pending until one retry.");
    }

    delay.SetResult();
    if (result.IsCompleted || Get() != result)
    {
        throw new InvalidOperationException("In-flight retry must leave the decision pending.");
    }

    retryRead.SetResult(retrySsid);
    Expect("decision after retry", expected, wifi, await result, running: true);
    if (Get() != result || Get() != result || attempts != 2 || waits != 1 || fallbacks != (retrySsid == null ? 1 : 0))
    {
        throw new InvalidOperationException("Second result must be cached without another retry or fallback log.");
    }

    settings.AutoStopWifi.Clear();

    Task<string> Get() => retryCache.GetOrRead(network, () => ++attempts == 1 ? Task.FromResult<string>(null) : retryRead.Task, () => true, out _);
}

async Task CheckInvalidatedRetry(Action<AutoSwitchSsidCache> invalidate)
{
    const long network = 99;
    var delay = new TaskCompletionSource();
    var attempts = 0;
    var retryCache = new AutoSwitchSsidCache(() => delay.Task, () => throw new InvalidOperationException("Stale fallback."));
    retryCache.Update(true, new[] { "AndroidWifi" });
    var result = retryCache.GetOrRead(network, () =>
    {
        attempts++;
        return Task.FromResult<string>(null);
    }, () => true, out _);
    invalidate(retryCache);
    delay.SetResult();
    await result;
    if (attempts != 1 || retryCache.IsCurrent(network, result))
    {
        throw new InvalidOperationException("Invalidated read retried or remained current.");
    }
}

void Expect(string name, AutoAction expected, AutoTransport transport, string ssid, bool running = false, bool paused = false, bool manual = false, bool canReadSsid = true)
{
    var actual = AutoSwitchDecision.Decide(transport, ssid, canReadSsid, settings, running, paused, manual);
    if (actual != expected)
    {
        throw new InvalidOperationException($"{name}: expected {expected}, got {actual}.");
    }
}
