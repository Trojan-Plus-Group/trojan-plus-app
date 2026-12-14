// Copyright (C) 2026 The Trojan Plus Group Authors.
// SPDX-License-Identifier: GPL-3.0-or-later

namespace TrojanPlusApp.Droid
{
    using Android.App;
    using Android.Content;

    [BroadcastReceiver(Name = "com.trojan_plus.android.AutoSwitchReceiver", Exported = false)]
    [IntentFilter(new[] { Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced })]
    public class AutoSwitchReceiver : BroadcastReceiver
    {
        public override void OnReceive(Context context, Intent intent)
        {
            if ((intent.Action == Intent.ActionBootCompleted || intent.Action == Intent.ActionMyPackageReplaced)
                && AutoSwitchDecision.IsEnabled(TrojanPlusMainActivity.LoadSettings()))
            {
                // Both broadcasts exempt background FGS starts. Android 15's boot restrictions do not include specialUse.
                TrojanPlusAutoSwitchService.StartFrom(context);
            }
        }
    }
}
