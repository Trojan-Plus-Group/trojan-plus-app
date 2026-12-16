// Copyright (C) 2026 The Trojan Plus Group Authors.
// SPDX-License-Identifier: GPL-3.0-or-later
// Run: dotnet run --project tests/HostEditRegression/HostEditRegression.csproj

using TrojanPlusApp;
using TrojanPlusApp.Models;
using TrojanPlusApp.Resx;
using TrojanPlusApp.Services;
using Microsoft.Maui.Storage;
using TrojanPlusApp.ViewModels;

static void Check(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

static HostModel Host(string name) => new()
{
    HostName = name,
    HostAddress = "example.com",
    Password = "test-only",
};

Check(new SettingsModel().Theme == ThemePreference.FollowSystem, "New settings must follow system");
Preferences.Set(DataStore.SettingsKey, "{\"EnableAndroidNotification\":false}");
var themeStore = new DataStore();
Check(themeStore.Settings.Theme == ThemePreference.FollowSystem && !themeStore.Settings.EnableAndroidNotification,
    "Old settings must follow system and keep saved options");
foreach (var (preference, theme) in new[]
{
    (ThemePreference.Light, AppTheme.Light),
    (ThemePreference.Dark, AppTheme.Dark),
    (ThemePreference.FollowSystem, AppTheme.Unspecified),
    ((ThemePreference)99, AppTheme.Unspecified),
})
{
    themeStore.Settings.Theme = preference;
    await themeStore.StoreToFile();
    var savedSettings = DataStore.LoadSettings();
    Check(savedSettings.Theme == preference && savedSettings.GetAppTheme() == theme, $"Save/load or mapping failed for {preference}");
}

Preferences.Set(DataStore.SettingsKey, string.Empty);
Console.WriteLine("PASS: theme defaults, save/load, AppTheme mapping and unknown value fallback.");

// Reflection keeps pre-feature checks runnable against production sources.
var clearProperty = typeof(HostModel).GetProperty("DebugLogClearOnConnect");
Check(clearProperty != null, "Host must persist DebugLogClearOnConnect");
Check((bool)clearProperty!.GetValue(new HostModel())!, "New host must clear by default");
var oldHost = Newtonsoft.Json.JsonConvert.DeserializeObject<HostModel>("{\"HostName\":\"old\"}")!;
Check((bool)clearProperty.GetValue(oldHost)!, "Saved host without field must clear by default");
foreach (bool clear in new[] { true, false })
{
    var options = Host("clear-options");
    clearProperty.SetValue(options, clear);
    var saved = new DataStore();
    await saved.AddItemAsync(options);
    var loaded = new List<HostModel>();
    new DataStore().FillHosts(loaded);
    Check((bool)clearProperty.GetValue(loaded.Single(h => h.HostName == options.HostName))! == clear,
        "Save/load must retain both clear values");
    Check((bool)clearProperty.GetValue(options.Duplicate("copy"))! == clear, "Clone must retain clear option");
    await saved.DeleteItemAsync(options.HostName);
}
var clearParser = typeof(TrojanPlusApp.Droid.VpnRunConfig).GetMethod("GetDebugLogClearOnConnect");
Check(clearParser != null, "Metadata must parse ClearOnConnect");
foreach (string value in new[] { "true", "false", "null", "\"false\"", "0", "1", "[]", "{}" })
{
    bool parsed = (bool)clearParser!.Invoke(null, new object[] { "{\"ClearOnConnect\":" + value + "}" })!;
    Check(parsed == (value != "false"), "Only boolean false may disable clearing");
}
foreach (string metadata in new[] { "", "{}", "{\"HostName\":\"old\",\"SizeMB\":5}" })
{
    Check((bool)clearParser!.Invoke(null, new object[] { metadata })!, "Missing metadata field defaults true");
}
Console.WriteLine("PASS: clear defaults, legacy data, save/load and clone true/false; strict metadata boolean/default parsing.");

var gsoProperty = typeof(HostModel).GetProperty("EnableQuicGso");
Check(gsoProperty != null, "Host must persist EnableQuicGso");
Check((bool)gsoProperty!.GetValue(new HostModel())!, "New host must enable GSO by default");
Check((bool)gsoProperty.GetValue(oldHost)!, "Old host JSON must enable GSO by default");
var viewModel = new HostsViewModel();
var dataPath = TrojanPlusApp.App.Instance.DataPathParent;
Directory.CreateDirectory(dataPath);
File.WriteAllText(Path.Combine(dataPath, "version"), Microsoft.Maui.Essentials.VersionTracking.CurrentVersion);
var bundledFiles = new (string Name, string Content)[]
{
    ("gfw_list", TextResource.gfwlist),
    ("cn_ips_list", TextResource.cn_mainland_ips),
    ("cacert", TextResource.cacert),
};
Check(!oldHost.UseCustomSNI && oldHost.CustomSNI == string.Empty,
    "Legacy host must default to custom SNI off and empty");
foreach (var (enabled, value, expected) in new[]
{
    (false, "certificate.example", "example.com"),
    (true, "  certificate.example  ", "certificate.example"),
    (true, "", "example.com"),
    (true, "  ", "example.com"),
})
{
    var host = Host("sni");
    host.UseCustomSNI = enabled;
    host.CustomSNI = value;
    var saved = Newtonsoft.Json.JsonConvert.DeserializeObject<HostModel>(Newtonsoft.Json.JsonConvert.SerializeObject(host))!;
    Check(saved.UseCustomSNI == enabled && saved.CustomSNI == value, "Host JSON must retain custom SNI options");
    var config = Newtonsoft.Json.Linq.JObject.Parse(TrojanPlusApp.Droid.VpnRunConfig.Resolve(saved.PrepareConfig(viewModel), 42));
    Check((string?)config["ssl"]!["sni"] == expected && (string?)config["remote_addr"] == host.HostAddress,
        "Custom SNI must not change the connection address");
    Check((bool)config["ssl"]!["verify"]! && (bool)config["ssl"]!["verify_hostname"]!, "Custom SNI must preserve verification");
}
var member = Host("sni-member");
member.EnablePipeline = true;
member.UseCustomSNI = true;
member.CustomSNI = "  member.example  ";
viewModel.Items.Add(member);
var primary = Host("sni-primary");
primary.UseCustomSNI = true;
primary.CustomSNI = "primary.example";
primary.LoadBalance.Add(member.HostName);
var primaryConfig = Newtonsoft.Json.Linq.JObject.Parse(TrojanPlusApp.Droid.VpnRunConfig.Resolve(primary.PrepareConfig(viewModel), 42));
var memberPath = (string)primaryConfig["experimental"]!["pipeline_loadbalance_configs"]![0]!;
var memberConfig = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(memberPath));
Check((string?)primaryConfig["ssl"]!["sni"] == "primary.example" && (string?)memberConfig["ssl"]!["sni"] == "member.example",
    "Primary and load-balance member must each use their own SNI");
viewModel.Items.Remove(member);
File.Delete(memberPath);

foreach (string valid in new[] { "  bbb.com  ", "localhost", "xn--bcher-kva.example", "192.0.2.1", "2001:db8::1" })
{
    member.CustomSNI = valid;
    Check(member.IsCustomSNIValid(), $"Must accept SNI: {valid}");
}
foreach (string invalid in new[] { "", "  ", "bbb .com", "https://bbb.com", "bbb.com/path", "bbb.com:443", "[2001:db8::1]:443", "a..b", "-a.example" })
{
    member.CustomSNI = invalid;
    Check(!member.IsCustomSNIValid(), $"Must reject SNI: {invalid}");
}
member.UseCustomSNI = false;
Check(member.IsCustomSNIValid(), "Disabled custom SNI must not prevent saving");
Console.WriteLine("PASS: custom SNI legacy defaults, override, fallback, verification, load balance and validation.");

var bundledHost = Host("bundled-files");
foreach (var (name, content) in bundledFiles)
{
    var path = Path.Combine(dataPath, name);
    File.WriteAllText(path, new string('x', content.Length));
    bundledHost.PrepareConfig(viewModel);
    Check(File.ReadAllText(path) == content, $"Refresh stale {name} even when version is unchanged");

    File.SetLastWriteTimeUtc(path, DateTime.UnixEpoch.AddDays(1));
    var oldWriteTime = File.GetLastWriteTimeUtc(path);
    bundledHost.PrepareConfig(viewModel);
    Check(File.GetLastWriteTimeUtc(path) == oldWriteTime, $"Do not rewrite identical {name}");

    File.Delete(path);
    bundledHost.PrepareConfig(viewModel);
    Check(File.ReadAllText(path) == content, $"Restore missing {name}");
}
Console.WriteLine("PASS: stale, identical and missing bundled files with no version change.");

foreach (bool quic in new[] { false, true })
foreach (bool gso in new[] { false, true })
{
    var host = Host("gso");
    host.EnableQuic = quic;
    gsoProperty.SetValue(host, gso);
    var imported = Newtonsoft.Json.JsonConvert.DeserializeObject<HostModel>(Newtonsoft.Json.JsonConvert.SerializeObject(host))!;
    Check((bool)gsoProperty.GetValue(imported)! == gso, "Shared host JSON must retain GSO option");
    Check((bool)gsoProperty.GetValue(host.Duplicate("copy"))! == gso, "Duplicate must retain GSO option");
    var config = Newtonsoft.Json.Linq.JObject.Parse(TrojanPlusApp.Droid.VpnRunConfig.Resolve(imported.PrepareConfig(viewModel), 42));
    Check((bool)config["quic"]!["udp_gso"]! == (quic && gso), "Config GSO must require QUIC and GSO");
}
Console.WriteLine("PASS: GSO defaults, legacy/imported JSON, duplicate and config combinations.");

var tunIPv6Property = typeof(HostModel).GetProperty("EnableTunIPv6");
Check(tunIPv6Property?.PropertyType == typeof(bool), "Host must persist EnableTunIPv6");
Check(tunIPv6Property!.GetValue(new HostModel()) is true, "New host must enable TUN IPv6 by default");
Check(tunIPv6Property.GetValue(oldHost) is true, "Legacy JSON must enable TUN IPv6 by default");

var preferIPv6Property = typeof(HostModel).GetProperty("PreferIPv6");
Check(preferIPv6Property?.PropertyType == typeof(bool), "Host must persist PreferIPv6");
Check(preferIPv6Property!.GetValue(new HostModel()) is false, "New host must not prefer IPv6 by default");
Check(preferIPv6Property.GetValue(oldHost) is false, "Missing PreferIPv6 must default to false");
var oldQuicHost = Newtonsoft.Json.JsonConvert.DeserializeObject<HostModel>("{\"QuicPreferIPv6\":true}")!;
Check(preferIPv6Property.GetValue(oldQuicHost) is false, "Old QUIC IPv6 preference must not migrate");
Check(!Newtonsoft.Json.Linq.JObject.FromObject(oldQuicHost).ContainsKey("QuicPreferIPv6"), "Old QUIC IPv6 preference must not be saved");

foreach (bool tunIPv6 in new[] { false, true })
foreach (bool preferIPv6 in new[] { false, true })
foreach (bool quic in new[] { false, true })
{
    var host = Host("ipv6");
    host.EnableQuic = quic;
    tunIPv6Property!.SetValue(host, tunIPv6);
    preferIPv6Property!.SetValue(host, preferIPv6);
    var imported = Newtonsoft.Json.JsonConvert.DeserializeObject<HostModel>(Newtonsoft.Json.JsonConvert.SerializeObject(host))!;
    foreach (var copy in new[] { imported, host.Duplicate("copy") })
    {
        Check((bool)tunIPv6Property.GetValue(copy)! == tunIPv6 && (bool)preferIPv6Property.GetValue(copy)! == preferIPv6,
            "Host JSON and duplicate must retain both IPv6 switches");
    }

    string template = imported.PrepareConfig(viewModel);
    Check(TrojanPlusApp.Droid.VpnRunConfig.HasTunIPv6(template) == tunIPv6, "Android must detect IPv6 from the TUN config");
    var config = Newtonsoft.Json.Linq.JObject.Parse(TrojanPlusApp.Droid.VpnRunConfig.Resolve(template, 42));
    var tun = (Newtonsoft.Json.Linq.JObject)config["tun"]!;
    Check(tunIPv6
        ? (string?)tun["net_ipv6"] == "fd00:233:233::2" && (int?)tun["net_ipv6_prefix"] == 64
        : !tun.ContainsKey("net_ipv6") && !tun.ContainsKey("net_ipv6_prefix"), "TUN IPv6 address and prefix must match switch");
    Check(config["prefer_ipv6"]?.Type == Newtonsoft.Json.Linq.JTokenType.Boolean &&
        (bool)config["prefer_ipv6"]! == preferIPv6, "Top-level IPv6 preference must match switch regardless of QUIC");
    Check(!((Newtonsoft.Json.Linq.JObject)config["quic"]!).ContainsKey("prefer_ipv6"), "QUIC config must not contain prefer_ipv6");
}
Console.WriteLine("PASS: IPv6 defaults, legacy and round-trip JSON, duplicate and all eight config combinations.");

foreach (var route in Enum.GetValues<HostModel.RouteType>())
{
    var expected = route is HostModel.RouteType.Route_all or HostModel.RouteType.Route_bypass_cn_mainland
        ? new[] { ("::", 0) }
        : new[] { ("2000::", 3), ("fd00:233:233::2", 128) };
    Check(TrojanPlusApp.Droid.VpnRunConfig.GetTunIPv6Routes(route, true).SequenceEqual(expected), $"Wrong IPv6 routes for {route}");
    Check(!TrojanPlusApp.Droid.VpnRunConfig.GetTunIPv6Routes(route, false).Any(), $"Disabled IPv6 must add no routes for {route}");
}
Console.WriteLine("PASS: IPv6 routes for every Android route mode, with IPv6 on and off.");

var txProperty = typeof(HostModel).GetProperty("QuicTxUdpPayloadSize");
Check(txProperty != null && txProperty.PropertyType == typeof(int), "Host must persist QuicTxUdpPayloadSize");
Check((int)txProperty!.GetValue(new HostModel())! == 0, "New host must default tx payload to 0");
Check(oldHost.QuicTxUdpPayloadSize == 0 && oldHost.UI_QuicTxUdpPayloadIndex == 0 && !oldHost.UI_QuicTxUdpPayloadIsCustom,
    "Old host JSON must load tx payload as 0/Default");
foreach (int size in new[] { 0, 1400, 9999 })
{
    var host = Host("tx");
    host.QuicTxUdpPayloadSize = size;
    host.EnableQuic = true;
    var imported = Newtonsoft.Json.JsonConvert.DeserializeObject<HostModel>(Newtonsoft.Json.JsonConvert.SerializeObject(host))!;
    Check(imported.QuicTxUdpPayloadSize == size && host.Duplicate("copy").QuicTxUdpPayloadSize == size, "JSON/Duplicate must retain tx payload");
    var config = Newtonsoft.Json.Linq.JObject.Parse(TrojanPlusApp.Droid.VpnRunConfig.Resolve(imported.PrepareConfig(viewModel), 42));
    Check((int)config["quic"]!["tx_udp_payload_size"]! == (size == 9999 ? 0 : size), "Config tx payload must be 0, valid value, or 0 for out of range");
    Check((bool)config["quic"]!["udp_gso"]!, "Config must keep valid quic object with GSO");
}
int[] txPresets = { 0, 1200, 1280, 1350, 1400, 1452 };
for (int index = 0; index < txPresets.Length; index++)
{
    var host = Host("tx-index");
    host.QuicTxUdpPayloadSize = txPresets[index];
    Check(host.UI_QuicTxUdpPayloadIndex == index && !host.UI_QuicTxUdpPayloadIsCustom, "Preset must map to picker index");
    host.UI_QuicTxUdpPayloadIndex = index;
    Check(host.QuicTxUdpPayloadSize == txPresets[index] && host.IsQuicTxUdpPayloadValid(), "Picker index must map to preset");
}
var txHost = Host("tx-custom");
txHost.QuicTxUdpPayloadSize = 1300;
Check(txHost.UI_QuicTxUdpPayloadIndex == txPresets.Length && txHost.UI_QuicTxUdpPayloadIsCustom &&
    txHost.UI_QuicTxUdpPayloadCustom == "1300" && txHost.IsQuicTxUdpPayloadValid(), "1300 must open as Custom with 1300");
var raised = new List<string>();
txHost.PropertyChanged += (_, e) => raised.Add(e.PropertyName!);
txHost.UI_QuicTxUdpPayloadIndex = 2;
Check(txHost.QuicTxUdpPayloadSize == 1280 && !txHost.UI_QuicTxUdpPayloadIsCustom &&
    raised.Contains("UI_QuicTxUdpPayloadIsCustom") && raised.Contains("UI_QuicTxUdpPayloadCustom"), "Picker change must raise helper PropertyChanged");
txHost.UI_QuicTxUdpPayloadIndex = txPresets.Length;
Check(txHost.UI_QuicTxUdpPayloadIsCustom && txHost.UI_QuicTxUdpPayloadCustom == string.Empty && !txHost.IsQuicTxUdpPayloadValid(),
    "Custom with empty value must be invalid");
foreach (string text in new[] { "1199", "1453", "99999999999", "abc", "-1", "" })
{
    txHost.UI_QuicTxUdpPayloadCustom = text;
    Check(txHost.UI_QuicTxUdpPayloadIsCustom && !txHost.IsQuicTxUdpPayloadValid(), $"Custom '{text}' must be invalid");
}
foreach (string text in new[] { "1200", "1400", "1452" })
{
    txHost.UI_QuicTxUdpPayloadCustom = text;
    Check(txHost.UI_QuicTxUdpPayloadIsCustom && txHost.IsQuicTxUdpPayloadValid() &&
        txHost.QuicTxUdpPayloadSize == int.Parse(text) && txHost.UI_QuicTxUdpPayloadIndex == txPresets.Length, $"Custom '{text}' must be valid and stay Custom");
}
Check(!Newtonsoft.Json.JsonConvert.SerializeObject(txHost).Contains("UI_QuicTxUdpPayload"), "Tx payload UI helpers must not persist");
Console.WriteLine("PASS: QUIC tx UDP payload default, legacy JSON, config 0/1400/9999, picker/custom round-trips, validation.");

// Entry write-back must never switch the mode; edit copies must not inherit transient UI state.
var entryHost = Host("tx-entry");
entryHost.UI_QuicTxUdpPayloadCustom = string.Empty;
Check(entryHost.UI_QuicTxUdpPayloadIndex == 0 && !entryHost.UI_QuicTxUdpPayloadIsCustom && entryHost.IsQuicTxUdpPayloadValid(),
    "Entry write-back of '' must keep Default");
foreach (int preset in new[] { 0, 1400 })
{
    var saved = Host("tx-flow");
    saved.QuicTxUdpPayloadSize = preset;
    var edit = saved.Duplicate("tx-flow");
    edit.UI_QuicTxUdpPayloadCustom = string.Empty;
    Check(edit.UI_QuicTxUdpPayloadIndex == Array.IndexOf(txPresets, preset), $"Preset {preset} must survive Entry write-back");
    var reopened = edit.Duplicate("tx-flow");
    Check(reopened.UI_QuicTxUdpPayloadIndex == Array.IndexOf(txPresets, preset) && !reopened.UI_QuicTxUdpPayloadIsCustom &&
        reopened.IsQuicTxUdpPayloadValid() && reopened.QuicTxUdpPayloadSize == preset, $"Preset {preset} must reopen as preset");
}
var storedCustom = Host("tx-stored");
storedCustom.QuicTxUdpPayloadSize = 1300;
var storedCopy = storedCustom.Duplicate("tx-stored");
Check(storedCopy.UI_QuicTxUdpPayloadIsCustom && storedCopy.UI_QuicTxUdpPayloadCustom == "1300" && storedCopy.IsQuicTxUdpPayloadValid(),
    "Stored 1300 must reopen as Custom with 1300");
var flowHost = Host("tx-picker");
flowHost.UI_QuicTxUdpPayloadIndex = txPresets.Length;
flowHost.UI_QuicTxUdpPayloadCustom = "1350";
Check(flowHost.QuicTxUdpPayloadSize == 1350 && flowHost.UI_QuicTxUdpPayloadIsCustom, "Custom then Entry 1350 must set size");
flowHost.UI_QuicTxUdpPayloadIndex = 0;
Check(flowHost.QuicTxUdpPayloadSize == 0 && !flowHost.UI_QuicTxUdpPayloadIsCustom, "Picker Default must write 0 and leave Custom");
Check(flowHost.Duplicate("tx-picker").UI_QuicTxUdpPayloadIndex == 0, "Default must reopen as Default after Custom");
Console.WriteLine("PASS: QUIC tx UDP payload Entry write-back and edit-copy state.");

var store = viewModel.DataStore;
var first = Host("first");
var original = Host("original");
var dependent = Host("dependent");
original.LoadBalance.Add("first");
dependent.LoadBalance.AddRange(new[] { "original", "first", "original" });
foreach (var host in new[] { first, original, dependent })
{
    await store.AddItemAsync(host);
    viewModel.Items.Add(host);
}
viewModel.SelectedHostItem("original");
original.UI_NotRunning = false;
store.SetHostRunningName("original");

var cancelled = original.Duplicate(original.HostName);
Check(!ReferenceEquals(cancelled, original), "Edit must clone host");
Check(!ReferenceEquals(cancelled.LoadBalance, original.LoadBalance), "Edit must clone load balance list");
Check(!cancelled.UI_Selected && cancelled.UI_NotRunning, "Clone must reset UI flags");
cancelled.HostAddress = "cancelled.example.com";
cancelled.LoadBalance.Clear();
cancelled.EnableQuic = true;
Check(original.HostAddress == "example.com" && !original.EnableQuic &&
    original.LoadBalance.SequenceEqual(new[] { "first" }), "Cancel must not change original");
Check(original.UI_Selected && !original.UI_NotRunning, "Cloning must not change original UI flags");

// Same-name save must replace both references, not silently leave stale data.
var edited = original.Duplicate(original.HostName);
edited.HostAddress = "edited.example.com";
edited.EnableQuic = true;
await viewModel.UpdateItemAsync(original.HostName, edited);
var stored = new List<HostModel>();
store.FillHosts(stored);
Check(ReferenceEquals(viewModel.Items[1], edited) && ReferenceEquals(stored[1], edited),
    "Save must replace view and store references at original index");
Check(ReferenceEquals(viewModel.CurretSelectHost, edited) && viewModel.CurrSelectHostIdx == 1,
    "Save must keep selection index");
Check(edited.UI_Selected && !edited.UI_NotRunning, "Save must preserve selected/running flags");
Check(ReferenceEquals(viewModel.Items[0], first) && ReferenceEquals(viewModel.Items[2], dependent),
    "Save must preserve other items and order");

store.Settings.PreparedHostName = "original";
var renamed = edited.Duplicate("renamed");
renamed.EnablePipeline = true;
await viewModel.UpdateItemAsync("original", renamed);
Check(viewModel.FindHostByName("original") == null &&
    ReferenceEquals(viewModel.FindHostByName("renamed"), renamed), "Rename must replace name lookup");
Check(dependent.LoadBalance.SequenceEqual(new[] { "renamed", "first", "renamed" }),
    "Rename must update all load balance references without changing order");
Check(store.Settings.HostRunningName == "renamed" && store.Settings.HostSelectedIdx == 1,
    "Rename must preserve settings and update running name");
Check(renamed.UI_Selected && !renamed.UI_NotRunning && viewModel.Items.Count == 3,
    "Rename must preserve flags and item count");

var reloaded = new DataStore();
var restored = new List<HostModel>();
reloaded.FillHosts(restored);
Check(restored.Select(h => h.HostName).SequenceEqual(new[] { "first", "renamed", "dependent" }),
    "Persistence must preserve names and order");
Check(restored[1].HostAddress == "edited.example.com" && restored[1].EnableQuic && restored[1].EnablePipeline,
    "Persistence must preserve edited values");
Check(restored[1].LoadBalance.SequenceEqual(new[] { "first" }) &&
    restored[2].LoadBalance.SequenceEqual(dependent.LoadBalance), "Persistence must preserve load balance rename");
Check(reloaded.Settings.HostRunningName == "renamed" && reloaded.Settings.HostSelectedIdx == 1,
    "Persistence must preserve renamed running name and selection index");
Check(!restored[1].UI_Selected && restored[1].UI_NotRunning,
    "UI flags must not persist");

// Exercise external start without invoking CONNECT in this session.
const string preparedHost = "renamed";
Check(reloaded.Settings.PreparedHostName == preparedHost, "Rename must persist the updated prepared name");
store.SetHostRunningName(null);
var externalStart = new HostsViewModel();
externalStart.SelectedHostItem("dependent");
void CheckRunningHosts(HostsViewModel model)
{
    Check(!model.FindHostByName(preparedHost)!.UI_NotRunning && !model.FindHostByName("first")!.UI_NotRunning &&
        model.FindHostByName("dependent")!.UI_NotRunning, "External start must lock the prepared host and its load-balance member only");
}

App.Instance.IsVpnServiceRunning = true;
Messenger.Send("Starter_OnVpnIsRunning", true);
CheckRunningHosts(externalStart);
Check(store.Settings.HostRunningName == preparedHost, "Running name must match prepared config, not selected host");
foreach (var host in externalStart.Items)
{
    host.UI_NotRunning = true;
}

var newest = new HostsViewModel();
CheckRunningHosts(newest);
var added = Host("after-recreate");
await newest.AddItemAsync(added);
Check(newest.FindHostByName(added.HostName) == added && externalStart.FindHostByName(added.HostName) == null &&
    new DataStore().HasHost(added.HostName), "Add after recreation must update only the newest list and persist");
await newest.DeleteItemAsync(added.HostName);
Check(newest.FindHostByName(added.HostName) == null && !new DataStore().HasHost(added.HostName),
    "Delete after recreation must update the newest list and persist");

var oldNotifications = new List<string?>();
var newNotifications = new List<string?>();
externalStart.PropertyChanged += (_, args) => oldNotifications.Add(args.PropertyName);
newest.PropertyChanged += (_, args) => newNotifications.Add(args.PropertyName);
Messenger.Send("Starter_OnSetStartBtnEnabled", true);
Check(oldNotifications.Count == 0 && newNotifications.SequenceEqual(new[] { nameof(HostsViewModel.IsConnectBtnEnabled) }),
    "Only the newest host list must receive start button updates");
newNotifications.Clear();
App.Instance.IsVpnServiceRunning = false;
Messenger.Send("Starter_OnVpnIsRunning", false);
Check(newest.Items.All(h => h.UI_NotRunning) && string.IsNullOrEmpty(store.Settings.HostRunningName),
    "Stopping VPN must make all hosts in the newest list editable");
Check(oldNotifications.Count == 0 && newNotifications.SequenceEqual(new[]
    { nameof(HostsViewModel.ConnectBtnText), nameof(HostsViewModel.IsConnectBtnEnabled) }),
    "Only the newest host list must receive VPN status updates");
Check(new DataStore().Settings.PreparedHostName == preparedHost, "Stop must keep the prepared name");
store.SetHostRunningName(preparedHost);
var selected = newest.CurretSelectHost;
Check(selected?.HostName == "dependent", "Reorder fixture must select the last host");
foreach (var move in new[] { (From: 2, To: 0, Index: 0), (From: 2, To: 0, Index: 1), (From: 1, To: 2, Index: 2) })
{
    newest.Items.Move(move.From, move.To);
    await newest.StoreHostOrderAsync();
    var reordered = new DataStore();
    var savedHosts = new List<HostModel>();
    reordered.FillHosts(savedHosts);
    Check(savedHosts.Select(h => h.HostName).SequenceEqual(newest.Items.Select(h => h.HostName)) && savedHosts.Count == 3,
        "Reorder must persist all hosts in display order");
    Check(reordered.Settings.HostSelectedIdx == move.Index && ReferenceEquals(newest.CurretSelectHost, selected) && selected!.UI_Selected,
        "Reorder must keep selection when the selected host moves or another host crosses it");
    Check(reordered.Settings.PreparedHostName == preparedHost && reordered.Settings.HostRunningName == preparedHost &&
        savedHosts.Single(h => h.HostName == "dependent").LoadBalance.SequenceEqual(dependent.LoadBalance),
        "Reorder must not change VPN host names or load-balance references");
}
var expectedHostNames = newest.Items.Select(h => h.HostName).ToArray();
foreach (var invalid in new[] { expectedHostNames[..2], new[] { "first", "first", "dependent" }, new[] { "missing", "renamed", "dependent" } })
{
    await store.ReorderHostsAsync(invalid);
    var savedHosts = new List<HostModel>();
    new DataStore().FillHosts(savedHosts);
    Check(savedHosts.Select(h => h.HostName).SequenceEqual(expectedHostNames), "Invalid reorder must not change stored hosts");
}
Console.WriteLine("PASS: drag order persists, selection follows host identity, and invalid orders are ignored.");
await store.DeleteItemAsync(preparedHost);
Check(new DataStore().Settings.PreparedHostName == null, "Delete must clear the prepared name");
Console.WriteLine("PASS: recreated host list add/delete and VPN notifications, external VPN start, VPN stop and prepared name persistence.");

foreach (var pipeline in new[] { false, true })
{
    foreach (var quic in new[] { false, true })
    {
        var host = Host("description");
        host.EnablePipeline = pipeline;
        host.EnableQuic = quic;
        Check(host.UI_Description == "example.com:443" +
            (pipeline ? " (Pipeline Mode)" : "") + (quic ? " (QUIC)" : ""),
            $"Description mismatch: pipeline={pipeline}, quic={quic}");
    }
}

// Persisted JSON null must fall back to usable empty hosts and default settings.
Preferences.Set(DataStore.HostsKey, "null");
Preferences.Set(DataStore.SettingsKey, "null");
var nullStore = new DataStore();
var nullHosts = new List<HostModel>();
nullStore.FillHosts(nullHosts);
Check(nullHosts.Count == 0 && nullStore.Settings.EnableAndroidNotification,
    "JSON null must produce empty hosts and default settings");
await nullStore.AddItemAsync(Host("fallback"));
Check(nullStore.HasHost("fallback"), "Fallback host collection must accept new hosts");

Preferences.Set(DataStore.HostsKey, "[]");
Preferences.Set(DataStore.SettingsKey, "{}");
var emptyStore = new DataStore();
Check(await emptyStore.DeleteItemAsync("missing"), "Missing delete on empty store must remain successful");
await emptyStore.AddItemAsync(Host("remaining"));
try
{
    await emptyStore.DeleteItemAsync("missing");
    throw new InvalidOperationException("Missing delete on nonempty store must fail when reading old host");
}
catch (NullReferenceException)
{
}

Console.WriteLine("PASS: clone cancel isolation; update references/flags/index; rename references/settings; persistence; QUIC descriptions; JSON null fallbacks and missing deletes.");

// Old saved hosts retain safe defaults; picker indexes never become persisted options.
var legacy = Newtonsoft.Json.JsonConvert.DeserializeObject<HostModel>("{\"HostName\":\"legacy\"}")!;
Check(!legacy.EnableDebugLog && legacy.DebugLogLevel == 2 && legacy.DebugLogSizeMB == 1 &&
    legacy.UI_DebugLogLevel == 0 && legacy.UI_DebugLogSize == 0, "Old JSON must default to Warning and 1 MB");
int[] levels = { 2, 1, 0 };
int[] sizes = { 1, 5, 10, 20, 50 };
for (int index = 0; index < levels.Length; index++)
{
    legacy.DebugLogLevel = levels[index];
    Check(legacy.UI_DebugLogLevel == index, "Level must map to picker index");
    legacy.UI_DebugLogLevel = index;
    Check(legacy.DebugLogLevel == levels[index], "Picker must map to native level");
}
for (int index = 0; index < sizes.Length; index++)
{
    legacy.DebugLogSizeMB = sizes[index];
    Check(legacy.UI_DebugLogSize == index, "Size must map to picker index");
    legacy.UI_DebugLogSize = index;
    Check(legacy.DebugLogSizeMB == sizes[index], "Picker must map to size in MB");
}
foreach (int invalid in new[] { int.MinValue, -1, 3, 4, 6, 51, int.MaxValue })
{
    legacy.DebugLogLevel = invalid;
    legacy.DebugLogSizeMB = invalid;
    Check(legacy.DebugLogLevel == 2 && legacy.DebugLogSizeMB == 1, "Invalid model values must reset to defaults");
    var invalidJson = Newtonsoft.Json.JsonConvert.DeserializeObject<HostModel>(
        $"{{\"DebugLogLevel\":{invalid},\"DebugLogSizeMB\":{invalid}}}")!;
    Check(invalidJson.DebugLogLevel == 2 && invalidJson.DebugLogSizeMB == 1,
        "Invalid persisted values must reset to defaults");
}
foreach (int invalid in new[] { int.MinValue, -1, 5, int.MaxValue })
{
    legacy.DebugLogLevel = 0;
    legacy.DebugLogSizeMB = 50;
    legacy.UI_DebugLogLevel = invalid;
    legacy.UI_DebugLogSize = invalid;
    Check(legacy.DebugLogLevel == 2 && legacy.DebugLogSizeMB == 1, "Invalid picker indexes must reset to defaults");
}
foreach (int level in levels)
{
    foreach (int size in sizes)
    {
        var options = Host("options");
        options.EnableDebugLog = true;
        options.DebugLogLevel = level;
        options.DebugLogSizeMB = size;
        var duplicate = options.Duplicate("options-copy");
        Check(duplicate.EnableDebugLog && duplicate.DebugLogLevel == level && duplicate.DebugLogSizeMB == size,
            "Duplicate must retain log options");
        duplicate.EnableDebugLog = false;
        duplicate.DebugLogLevel = (level + 1) % 3;
        duplicate.DebugLogSizeMB = size == 50 ? 1 : 50;
        Check(options.EnableDebugLog && options.DebugLogLevel == level && options.DebugLogSizeMB == size,
            "Cancelled option edits must not change original");
        string json = Newtonsoft.Json.JsonConvert.SerializeObject(options);
        Check(!json.Contains("UI_DebugLogLevel") && !json.Contains("UI_DebugLogSize"), "Picker properties must not persist");
        var roundtrip = Newtonsoft.Json.JsonConvert.DeserializeObject<HostModel>(json)!;
        Check(roundtrip.EnableDebugLog && roundtrip.DebugLogLevel == level && roundtrip.DebugLogSizeMB == size,
            "JSON roundtrip must retain every level and size");
    }
}

// Real config generator deliberately leaves an unquoted FD placeholder for Android.
foreach (int level in levels)
foreach (bool enabled in new[] { false, true })
{
    var fixture = Host("loopback-log-regression");
    fixture.HostAddress = "127.0.0.1";
    fixture.EnableDebugLog = enabled;
    fixture.DebugLogLevel = level;
    string metadata = Newtonsoft.Json.JsonConvert.SerializeObject(new { fixture.HostName, SizeMB = 1 });
    string template = fixture.PrepareConfig(viewModel);
    Check(template.Contains("${tun.tun_fd}"), "Fixture must retain actual FD placeholder");
    bool oldParseFailed = false;
    try { Newtonsoft.Json.Linq.JObject.Parse(template); }
    catch (Newtonsoft.Json.JsonReaderException) { oldParseFailed = true; }
    Check(oldParseFailed, "Pre-fix parser must fail for enabled and disabled logs");
    string resolved = TrojanPlusApp.Droid.VpnRunConfig.Resolve(template, 42);
    Check(!resolved.Contains("${tun.tun_fd}"), "FD must resolve before parsing");
    Check((int)Newtonsoft.Json.Linq.JObject.Parse(resolved)["log_level"]! == (enabled ? level : 5),
        "Config must emit selected native level or OFF");
    Check(TrojanPlusApp.Droid.VpnRunConfig.GetDebugLogPath(resolved, metadata) ==
        (enabled ? DebugLogFiles.PathForHost(fixture.HostName) : null),
        "Capture requires explicit metadata and selected native level");
    foreach (int size in sizes)
    {
        string sizedMetadata = Newtonsoft.Json.JsonConvert.SerializeObject(new { fixture.HostName, SizeMB = size });
        Check(TrojanPlusApp.Droid.VpnRunConfig.GetDebugLogSizeMB(sizedMetadata) == size,
            "Session metadata must propagate every supported cap");
        Check(TrojanPlusApp.Droid.VpnRunConfig.GetDebugLogPath(resolved, sizedMetadata) ==
            (enabled ? DebugLogFiles.PathForHost(fixture.HostName) : null), "Size must not change host log path or enable OFF capture");
    }
    Check(TrojanPlusApp.Droid.VpnRunConfig.GetDebugLogPath(resolved, "") == null, "Missing metadata disables capture");
    foreach (string invalid in new[] { template, "{", "[]" })
    {
        bool rejected = false;
        try { TrojanPlusApp.Droid.VpnRunConfig.GetDebugLogPath(invalid, metadata); }
        catch (Newtonsoft.Json.JsonException) { rejected = true; }
        Check(rejected, "Invalid or unfinished config must fail closed");
    }
}
bool invalidFd = false;
try { TrojanPlusApp.Droid.VpnRunConfig.Resolve("{}", -1); }
catch (ArgumentOutOfRangeException) { invalidFd = true; }
Check(invalidFd, "Invalid FD must be rejected");
const string hostMetadata = "{\"HostName\":\"host\",\"SizeMB\":5}";
Check(TrojanPlusApp.Droid.VpnRunConfig.GetDebugLogPath("{}", hostMetadata) == null, "Absent level disables capture");
Check(TrojanPlusApp.Droid.VpnRunConfig.GetDebugLogPath("{\"log_level\":\"0\"}", hostMetadata) == null, "Noninteger level disables capture");
foreach (int invalidLevel in new[] { -1, 3, 4, 5, int.MaxValue })
{
    Check(TrojanPlusApp.Droid.VpnRunConfig.GetDebugLogPath($"{{\"log_level\":{invalidLevel}}}", hostMetadata) == null,
        "Unsupported native levels must disable capture");
}
foreach (string metadata in new[] { "", "{}", "{\"SizeMB\":5}", "{\"HostName\":\"\"}" })
{
    Check(TrojanPlusApp.Droid.VpnRunConfig.GetDebugLogPath("{\"log_level\":2}", metadata) == null,
        "Missing host metadata must disable capture");
}
foreach (string metadata in new[] { "", "{}", "{\"SizeMB\":null}", "{\"SizeMB\":\"5\"}", "{\"SizeMB\":1.5}",
    "{\"SizeMB\":-1}", "{\"SizeMB\":0}", "{\"SizeMB\":2}", "{\"SizeMB\":51}" })
{
    Check(TrojanPlusApp.Droid.VpnRunConfig.GetDebugLogSizeMB(metadata) == 1,
        "Missing, noninteger and unsupported metadata sizes must default to 1 MB");
}
Console.WriteLine("PASS: log defaults, clamps, picker mappings, duplicate/cancel isolation and 15 JSON roundtrips; 6 level/OFF configs and 30 metadata size combinations; invalid metadata and levels.");
Directory.Delete(TrojanPlusApp.App.Instance.DataPathParent, true);
