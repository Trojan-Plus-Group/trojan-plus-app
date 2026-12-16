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
            return view is ReorderableItemsView { CanReorderItems: true }
                ? new DragRow(context) { OutlineProvider = ViewOutlineProvider.Bounds }
                : new ItemContentView(context);
        });
    }

    private sealed class DragRow : ItemContentView
    {
        public DragRow(Android.Content.Context context)
            : base(context)
        {
        }

        // ItemTouchHelper raises the wrapper on drag and restores its elevation in ClearView.
        public override float Elevation
        {
            get => base.Elevation;
            set
            {
                base.Elevation = value;
                Foreground = value > 0 ? Context.GetDrawable(Resource.Drawable.host_drag_border) : null;
            }
        }

        protected override void OnConfigurationChanged(Android.Content.Res.Configuration newConfig)
        {
            base.OnConfigurationChanged(newConfig);
            if (Elevation > 0)
            {
                Foreground = Context.GetDrawable(Resource.Drawable.host_drag_border);
            }
        }
    }
}
