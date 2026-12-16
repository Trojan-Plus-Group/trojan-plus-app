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

namespace TrojanPlusApp.Models
{
    using System.Collections.ObjectModel;
    using Microsoft.Maui.ApplicationModel;

    public enum ThemePreference
    {
        FollowSystem = 0,
        Light = 1,
        Dark = 2,
    }

    public class SettingsModel : NotificationModel
    {
        public ThemePreference Theme { get; set; }

        public AppTheme GetAppTheme() => Theme switch
        {
            ThemePreference.Light => AppTheme.Light,
            ThemePreference.Dark => AppTheme.Dark,
            _ => AppTheme.Unspecified,
        };

        public int HostSelectedIdx { get; set; }
        public string? HostRunningName { get; set; }
        public string? PreparedHostName { get; set; }

        public bool EnableAndroidNotification { get; set; } = true;
        public bool AutoStartCellur { get; set; }
        public ObservableCollection<string> AutoStopWifi { get; set; } = new ObservableCollection<string>();
    }
}
