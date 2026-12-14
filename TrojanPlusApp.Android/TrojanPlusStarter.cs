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

namespace TrojanPlusApp.Droid
{
    using System;
    using Android.App;
    using Android.Content;
    using Android.Net;
    using Android.OS;
    using Android.Util;
    using Microsoft.AppCenter.Crashes;
    using TrojanPlusApp.Models;

    public class TrojanPlusStarter
    {
        public interface IActivityCommunicator
        {
            void SetStartBtnEnabled(bool enable);
            void OnVpnIsRunning(bool running);
            string GetConfigPath();
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.NamingRules", "SA1310", Justification = "Public IPC message identifier; preserve interop name.")]
        public const int VPN_START = 1000;

        [System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.NamingRules", "SA1310", Justification = "Public IPC message identifier; preserve interop name.")]
        public const int VPN_STOP = 1001;

        [System.Diagnostics.CodeAnalysis.SuppressMessage("StyleCop.CSharp.NamingRules", "SA1310", Justification = "Public IPC message identifier; preserve interop name.")]
        public const int VPN_STATUS_ASK = 1002;

        private static readonly string TAG = typeof(TrojanPlusStarter).Name;

        internal static event Action ManualOverrideRequested;

        internal static event Action<bool> VpnChanged;

        private static event Action ReleaseBindings;

        // A stopped instance cannot restart its native core. Wait for its binder to die, not just
        // for the stop reply (which precedes OnDestroy and the delayed process kill).
        private static IBinder stoppedBinder;

        internal static bool VpnProcessStopping => stoppedBinder?.PingBinder() == true;

        private readonly IActivityCommunicator communicator;
        private readonly Context context;
        private readonly Activity activity;
        private readonly VPNServiceConnection serviceConnection;
        private readonly Messenger messengerHandler;

        private SettingsModel settings;
        private bool serviceIsBound = false;
        private bool serviceIsRunning = false;
        private bool needSendStartMsg = false;
        private bool needSendStopMsg = false;

        public TrojanPlusStarter(Context context, IActivityCommunicator communicator)
        {
            this.communicator = communicator;
            this.context = context;
            activity = context as Activity;
            serviceConnection = new VPNServiceConnection(this);
            messengerHandler = new Messenger(new VPNMessageHandler(this));
        }

        // Non-activity callers cannot prompt for VPN consent or rely on being allowed to start a foreground service.
        public Action StartNotAllowed { get; set; }

        internal bool ForceForeground { get; set; }

        public void Switch(SettingsModel settings)
        {
            this.settings = settings;

            if (serviceIsRunning)
            {
                StopVPNService();
            }
            else
            {
                ManualOverrideRequested?.Invoke();
                StartVPNService();
            }
        }

        public void StopVPNService(bool automatic = false)
        {
            if (!automatic)
            {
                ManualOverrideRequested?.Invoke();
            }

            SendStopMessage();
        }

        public void Bind()
        {
            if (serviceConnection.Messenger != null)
            {
                SendAskStatusMessage();
            }
            else
            {
                BindVpnService();
            }
        }

        public void Unbind()
        {
            UnbindVpnService();
        }

        public bool OnActivityResult(int requestCode, Result resultCode, Intent data)
        {
            if (requestCode == VPN_START && resultCode == Result.Ok)
            {
                communicator.SetStartBtnEnabled(false);
                if (serviceIsBound && serviceConnection.Messenger != null)
                {
                    SendStartMessage();
                }
                else
                {
                    // Bound but not connected yet (e.g. a tile tap right after the VPN process cold-starts):
                    // OnServiceConnected sends the start once the messenger exists, instead of dropping it.
                    needSendStartMsg = true;
                    BindVpnService();
                }

                return true;
            }

            return false;
        }

        internal void StartAutomatically(SettingsModel settings)
        {
            this.settings = settings;
            StartVPNService();
        }

        internal void UpdateRunningStatus(bool running)
        {
            serviceIsRunning = running;
            communicator.OnVpnIsRunning(running);
        }

        private void SendStopMessage()
        {
            if (!serviceIsBound || serviceConnection.Messenger == null)
            {
                // Same race as the start path: a tile tap can land before the bind completes.
                needSendStopMsg = true;
                BindVpnService();
                return;
            }

            Log.Debug(TAG, "StopVPNService " + context.GetType().Name);

            try
            {
                var msg = Message.Obtain(null, VPN_STOP);
                msg.ReplyTo = messengerHandler;

                serviceConnection.Messenger.Send(msg);
                stoppedBinder = serviceConnection.Messenger.Binder;
                communicator.SetStartBtnEnabled(false);
            }
            catch (DeadObjectException)
            {
                Log.Warn(TAG, "StopVPNService: service process is dead; rebinding");
                needSendStopMsg = true;
                RebindAfterDeadService();
            }
            catch (RemoteException ex)
            {
                Crashes.TrackError(ex);
                Log.Error(TAG, ex.Message + "\n" + ex.StackTrace);
            }
        }

        private void BindVpnService()
        {
            if (!serviceIsBound)
            {
                serviceIsBound = true;

                Log.Debug(TAG, "BindVpnService " + context.GetType().Name);

                Intent serviceToStart = new Intent(context, typeof(TrojanPlusVPNService));
                serviceIsBound = context.BindService(serviceToStart, serviceConnection, Android.Content.Bind.AutoCreate);
                if (serviceIsBound)
                {
                    ReleaseBindings += UnbindVpnService;
                }
                else
                {
                    StartNotAllowed?.Invoke();
                }
            }
        }

        private void UnbindVpnService()
        {
            if (serviceIsBound && serviceConnection != null)
            {
                Log.Debug(TAG, "UnbindVpnService " + context.GetType().Name);

                context.UnbindService(serviceConnection);
                serviceIsBound = false;
                ReleaseBindings -= UnbindVpnService;

                // An explicit unbind does not call OnServiceDisconnected, and ":vpn_remote" kills itself after a
                // stop. Keeping the old Messenger would make the next bind send into a dead process; clearing it
                // makes every pending start/stop wait for OnServiceConnected with a fresh binder.
                serviceConnection.Messenger = null;
            }
        }

        // The process behind the Messenger died while we still held it (e.g. killed between our last unbind and
        // now, or the bind raced the kill). Keep the request: remember it, drop the dead binder and bind once
        // more; OnServiceConnected then delivers the request through the new process.
        private void RebindAfterDeadService()
        {
            UnbindVpnService();
            serviceConnection.Messenger = null;
            BindVpnService();
        }

        private void RefreshRunningStatus()
        {
            communicator.OnVpnIsRunning(serviceIsRunning);
        }

        private void SendStartMessage()
        {
            if (serviceConnection.Messenger != null)
            {
                Intent serviceToStart = new Intent(context, typeof(TrojanPlusVPNService));
                try
                {
                    if (System.OperatingSystem.IsAndroidVersionAtLeast(26)
                        && (ForceForeground || settings == null || settings.EnableAndroidNotification))
                    {
                        context.StartForegroundService(serviceToStart);
                    }
                    else
                    {
                        context.StartService(serviceToStart);
                    }
                }
                catch (Exception ex) when (StartNotAllowed != null
                    && System.OperatingSystem.IsAndroidVersionAtLeast(31)
                    && ex is ForegroundServiceStartNotAllowedException)
                {
                    Log.Warn(TAG, "SendStartMessage: " + ex.GetType().Name);
                    communicator.SetStartBtnEnabled(true);
                    StartNotAllowed();
                    UnbindVpnService();
                    return;
                }

                Log.Debug(TAG, "SendStartMessage " + context.GetType().Name);

                try
                {
                    Bundle data = new Bundle();
                    data.PutString("config", communicator.GetConfigPath());
                    data.PutBoolean("showNotification", ForceForeground || settings == null || settings.EnableAndroidNotification);

                    var msg = Message.Obtain(null, VPN_START);
                    msg.Data = data;
                    msg.ReplyTo = messengerHandler;

                    serviceConnection.Messenger.Send(msg);
                    communicator.SetStartBtnEnabled(false);
                }
                catch (DeadObjectException)
                {
                    Log.Warn(TAG, "SendStartMessage: service process is dead; rebinding");
                    needSendStartMsg = true;
                    RebindAfterDeadService();
                }
                catch (RemoteException ex)
                {
                    Crashes.TrackError(ex);
                    Log.Error(TAG, ex.Message + "\n" + ex.StackTrace);
                }
            }
        }

        private void SendAskStatusMessage()
        {
            if (serviceConnection.Messenger != null)
            {
                Log.Debug(TAG, "SendAskStatusMessage " + context.GetType().Name);

                try
                {
                    var msg = Message.Obtain(null, VPN_STATUS_ASK);
                    msg.ReplyTo = messengerHandler;

                    serviceConnection.Messenger.Send(msg);
                }
                catch (DeadObjectException)
                {
                    // OnServiceConnected asks for the status again on the new connection.
                    Log.Warn(TAG, "SendAskStatusMessage: service process is dead; rebinding");
                    RebindAfterDeadService();
                }
                catch (RemoteException ex)
                {
                    Crashes.TrackError(ex);
                    Log.Error(TAG, ex.Message + "\n" + ex.StackTrace);
                }
            }
        }

        private void StartVPNService()
        {
            Log.Debug(TAG, "StartVPNService");

            Intent intent = VpnService.Prepare(context);
            if (intent != null)
            {
                if (activity != null)
                {
                    activity.StartActivityForResult(intent, VPN_START);
                }
                else
                {
                    StartNotAllowed?.Invoke();
                }
            }
            else
            {
                OnActivityResult(VPN_START, Result.Ok, null);
            }
        }

        private class VPNServiceConnection : Java.Lang.Object, IServiceConnection
        {
            private readonly TrojanPlusStarter starter;
            public Messenger Messenger { get; set; }

            public VPNServiceConnection(TrojanPlusStarter starter)
            {
                this.starter = starter;
            }

            public void OnServiceConnected(ComponentName name, IBinder service)
            {
                Log.Debug(TAG, "OnServiceConnected " + starter.context.GetType().Name);

                if (service != null)
                {
                    Messenger = new Messenger(service);

                    if (starter.needSendStartMsg)
                    {
                        starter.needSendStartMsg = false;
                        starter.SendStartMessage();
                    }
                    else if (starter.needSendStopMsg)
                    {
                        starter.needSendStopMsg = false;
                        starter.SendStopMessage();
                    }
                    else
                    {
                        starter.SendAskStatusMessage();
                    }
                }
            }

            public void OnServiceDisconnected(ComponentName name)
            {
                Log.Debug(TAG, "OnServiceDisconnected " + starter.context.GetType().Name);

                starter.UnbindVpnService();
                starter.needSendStartMsg = false;
                starter.needSendStopMsg = false;
                starter.communicator.SetStartBtnEnabled(true);
                starter.UpdateRunningStatus(false);
                VpnChanged?.Invoke(false);
            }
        }

        private class VPNMessageHandler : Handler
        {
            private readonly TrojanPlusStarter starter;
            public VPNMessageHandler(TrojanPlusStarter starter)
            {
                this.starter = starter;
            }

            public override void HandleMessage(Message msg)
            {
                int what = msg.What;
                switch (what)
                {
                    case VPN_START:
                    case VPN_STATUS_ASK:
                        {
                            Log.Debug(TAG, $"HandleMessage {what} " + starter.context.GetType().Name);

                            if (what == VPN_STATUS_ASK && !starter.serviceIsBound)
                            {
                                return;
                            }

                            starter.serviceIsRunning = msg.Data.GetBoolean("start");

                            if (starter.activity != null)
                            {
                                starter.activity.RunOnUiThread(() => ProcessMessage(what));
                            }
                            else
                            {
                                ProcessMessage(what);
                            }
                        }

                        break;
                    default:
                        Log.Warn(TAG, $"Unknown msg.what value: {msg.What} . Ignoring this message.");
                        break;
                }
            }

            private void ProcessMessage(int what)
            {
                starter.communicator.SetStartBtnEnabled(true);
                starter.RefreshRunningStatus();
                if (what == VPN_START)
                {
                    if (!starter.serviceIsRunning)
                    {
                        stoppedBinder = starter.serviceConnection.Messenger?.Binder ?? stoppedBinder;

                        // Any remaining client binding would keep the stopped service alive and prevent reset.
                        ReleaseBindings?.Invoke();
                    }

                    VpnChanged?.Invoke(starter.serviceIsRunning);
                }
            }
        }
    }
}