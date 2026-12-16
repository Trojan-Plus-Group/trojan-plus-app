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

namespace TrojanPlusApp.ViewModels
{
    using System;
    using System.Collections.ObjectModel;
    using System.Linq;
    using System.Threading.Tasks;
    using TrojanPlusApp.Models;

    public class HostsViewModel : BaseViewModel
    {
        private static WeakReference<HostsViewModel>? current;

        static HostsViewModel()
        {
            Messenger.Subscribe<bool>("Starter_OnSetStartBtnEnabled", _ =>
            {
                if (current?.TryGetTarget(out var model) == true)
                {
                    model.OnPropertyChanged(nameof(IsConnectBtnEnabled));
                }
            });

            Messenger.Subscribe<bool>("Starter_OnVpnIsRunning", running =>
            {
                if (current?.TryGetTarget(out var model) == true)
                {
                    model.ApplyVpnStatus(running);
                }
            });
        }

        public ObservableCollection<HostModel> Items { get; set; }
        public int CurrSelectHostIdx
        {
            get { return DataStore.Settings.HostSelectedIdx; }
            set { DataStore.SetCurrSelectHostIdx(value); }
        }

        public HostModel? CurretSelectHost
        {
            get { return CurrSelectHostIdx < Items.Count ? Items[CurrSelectHostIdx] : null; }
        }

        public string ConnectBtnText
        {
            get
            {
                return App.Instance.IsVpnServiceRunning ?
                  Resx.TextResource.Hosts_BtnDisconnect :
                  Resx.TextResource.Hosts_BtnConnect;
            }
        }

        public bool IsConnectBtnEnabled
        {
            get { return App.Instance.IsStartBtnEnabled; }
            set { OnPropertyChanged(); }
        }

        public HostsViewModel()
        {
            Title = Resx.TextResource.Menu_HostsViewTitle;
            Items = new ObservableCollection<HostModel>();
            DataStore.FillHosts(Items);

            if (CurrSelectHostIdx < Items.Count)
            {
                Items[CurrSelectHostIdx].UI_Selected = true;
            }

            if (App.Instance.IsVpnServiceRunning)
            {
                ApplyVpnStatus(true);
            }

            current = new WeakReference<HostsViewModel>(this);
        }

        public Task StoreHostOrderAsync()
        {
            return DataStore.ReorderHostsAsync(Items.Select(host => host.HostName));
        }

        public async Task AddItemAsync(HostModel item)
        {
            if (DataStore.HasHost(item.HostName))
            {
                return;
            }

            Items.Add(item);
            if (Items.Count == 1)
            {
                SelectedHostItem(item.HostName);
            }

            await DataStore.AddItemAsync(item);
        }

        public async Task DeleteItemAsync(string? hostName)
        {
            var item = FindHostByName(hostName);
            if (item == null || !DataStore.HasHost(item.HostName))
            {
                return;
            }

            Items.Remove(item);
            if (item.UI_Selected && Items.Count > 0)
            {
                SelectedHostItem(Items[0].HostName);
            }

            await DataStore.DeleteItemAsync(item.HostName);
        }

        public async Task UpdateItemAsync(string? originalName, HostModel item)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i].HostName.Equals(originalName))
                {
                    item.UI_Selected = Items[i].UI_Selected;
                    item.UI_NotRunning = Items[i].UI_NotRunning;
                    await DataStore.UpdateItemAsync(originalName, item);
                    Items[i] = item;
                    return;
                }
            }
        }

        public void SelectedHostItem(string? hostName)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i].HostName.Equals(hostName))
                {
                    CurrSelectHostIdx = i;
                    Items[i].UI_Selected = true;
                }
                else
                {
                    Items[i].UI_Selected = false;
                }
            }
        }

        public HostModel? FindHostByName(string? hostName)
        {
            return Items.FindOrNull(i => i.HostName.Equals(hostName));
        }

        private void ApplyVpnStatus(bool running)
        {
            var host = running ? FindHostByName(DataStore.Settings.PreparedHostName ?? DataStore.Settings.HostRunningName) : null;
            foreach (var item in Items)
            {
                item.UI_NotRunning = host == null || (item != host && !host.LoadBalance.Contains(item.HostName));
            }

            DataStore.SetHostRunningName(host?.HostName ?? string.Empty);
            OnPropertyChanged(nameof(ConnectBtnText));

            // Export gating must observe settled host-running metadata, not previous session state.
            OnPropertyChanged(nameof(IsConnectBtnEnabled));
        }
    }
}