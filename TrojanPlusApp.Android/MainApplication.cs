using System;
using Android.App;
using Android.Runtime;
using Microsoft.Maui;
using Microsoft.Maui.Hosting;

namespace TrojanPlusApp.Droid;

[Application(Icon = "@mipmap/icon", RoundIcon = "@mipmap/icon_round")]
public class MainApplication : MauiApplication
{
    public MainApplication(IntPtr handle, JniHandleOwnership ownership)
        : base(handle, ownership)
    {
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp(handlers =>
    {
        handlers.AddHandler<TrojanPlusApp.Views.HostTextLabel, HostTextLabelHandler>();
        handlers.AddHandler<Microsoft.Maui.Controls.CollectionView, HostReorderCollectionViewHandler>();
    });
}