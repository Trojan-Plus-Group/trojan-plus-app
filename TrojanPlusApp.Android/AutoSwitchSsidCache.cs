// Copyright (C) 2026 The Trojan Plus Group Authors.
// SPDX-License-Identifier: GPL-3.0-or-later

namespace TrojanPlusApp.Droid
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;

    internal sealed class AutoSwitchSsidCache
    {
        private readonly Dictionary<long, Entry> reads = new Dictionary<long, Entry>();
        private readonly Func<Task> waitForRetry;
        private readonly Action onUnreadable;
        private string[] names = Array.Empty<string>();
        private bool canRead;

        public AutoSwitchSsidCache(Func<Task> waitForRetry, Action onUnreadable)
        {
            this.waitForRetry = waitForRetry;
            this.onUnreadable = onUnreadable;
        }

        public void Update(bool canRead, ICollection<string> names)
        {
            if (this.canRead != canRead || !this.names.SequenceEqual(names))
            {
                foreach (var entry in reads.Values)
                {
                    entry.Invalidated = true;
                }

                reads.Clear();
                this.canRead = canRead;
                this.names = names.ToArray();
            }
        }

        public Task<string> GetOrRead(long network, Func<Task<string>> read, Func<bool> canRetry, out bool started)
        {
            started = false;
            if (network == 0 || !canRead || names.Length == 0)
            {
                return null;
            }

            // Cache the whole read sequence, including the wait after a first unknown name.
            if (!reads.TryGetValue(network, out var entry))
            {
                reads[network] = entry = new Entry();
                entry.Result = ReadAsync(entry, read, canRetry);
                started = true;
            }

            return entry.Result;
        }

        public bool IsCurrent(long network, Task<string> read) => reads.TryGetValue(network, out var entry) && entry.Result == read;

        public void Remove(long network)
        {
            if (reads.Remove(network, out var entry))
            {
                entry.Invalidated = true;
            }
        }

        private async Task<string> ReadAsync(Entry entry, Func<Task<string>> read, Func<bool> canRetry)
        {
            // Stay on the caller's context so invalidation and the retry gate run on the service's main thread.
            var ssid = await read();
            if (ssid == null && !entry.Invalidated)
            {
                await waitForRetry();
                if (!entry.Invalidated && canRetry())
                {
                    ssid = await read();
                    if (ssid == null && !entry.Invalidated && canRetry())
                    {
                        onUnreadable();
                    }
                }
            }

            return ssid;
        }

        private sealed class Entry
        {
            public Task<string> Result { get; set; }

            public bool Invalidated { get; set; }
        }
    }
}
