// Copyright (C) 2026 The Trojan Plus Group Authors.
// SPDX-License-Identifier: GPL-3.0-or-later

using Android.Views;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Handlers.Items;

namespace TrojanPlusApp.Droid;

public class HostReorderCollectionViewHandler : CollectionViewHandler
{
    protected override ReorderableItemsViewAdapter<ReorderableItemsView, IGroupableItemsViewSource> CreateAdapter()
    {
        return new ReorderableItemsViewAdapter<ReorderableItemsView, IGroupableItemsViewSource>(VirtualView, (view, context) =>
        {
            var row = new ItemContentView(context);
            if (view is ReorderableItemsView { CanReorderItems: true })
            {
                // ItemTouchHelper elevates this wrapper, not the opaque template inside it.
                row.OutlineProvider = ViewOutlineProvider.Bounds;
            }

            return row;
        });
    }
}
