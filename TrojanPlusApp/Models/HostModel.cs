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
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Text;
    using System.Text.RegularExpressions;
    using Microsoft.Maui.Controls;
    using Newtonsoft.Json;
    using TrojanPlusApp.Behaviors;
    using TrojanPlusApp.ViewModels;

    public class HostModel : NotificationModel
    {
        public const string TunGateWayIP = "10.233.233.1";
        public const string TunNetIP = "10.233.233.2";
        public const string TunGateWayIPv6 = "fd00:233:233::1";
        public const string TunNetIPv6 = "fd00:233:233::2";
        public const int TunIPv6Prefix = 64;
        public const int TunMtu = 1500;

        public enum RouteType
        {
            Route_all = 0, // controlled by route table
            Route_bypass_local = 1, // controlled by route table
            Route_bypass_cn_mainland = 2,
            Route_bypass_local_and_cn_mainland = 3,
            Route_gfwlist = 4,
            Route_cn_mainland = 5,
        }

        public string HostName { get; set; } = string.Empty;
        public string HostAddress { get; set; } = string.Empty;
        public ushort HostPort { get; set; } = 443;
        public bool PreferIPv6 { get; set; } = false;
        public string Password { get; set; } = string.Empty;
        public bool SSLVerify { get; set; } = true;
        public bool UseCustomSNI { get; set; } = false;
        public string CustomSNI { get; set; } = string.Empty;
        public RouteType Route { get; set; } = RouteType.Route_all;
        public bool EnableTunIPv6 { get; set; } = true;
        public string UpStreamNS { get; set; } = "114.114.114.114";
        public string GFWUpStreamNS { get; set; } = "8.8.8.8";

        // Experimental Options
        public bool EnablePipeline { get; set; }
        public List<string> LoadBalance { get; set; } = new List<string>();

        public bool EnableTCPFastOpen { get; set; }

        private bool enableQuic;

        public bool EnableQuic
        {
            get => enableQuic;
            set => SetProperty(ref enableQuic, value);
        }

        public bool EnableQuicGso { get; set; } = true;

        // 0 = core default (Chrome, 1250); otherwise 1200..1452.
        public int QuicTxUdpPayloadSize { get; set; } = 0;

        public bool EnableOnlyQuicForDebug { get; set; }

        // Debug Options
        public bool EnableDebugLog { get; set; } = false;
        public bool DebugLogClearOnConnect { get; set; } = true;

        private int debugLogLevel = 2;
        private int debugLogSizeMB = 1;

        public int DebugLogLevel
        {
            get => debugLogLevel;
            set => debugLogLevel = value is 0 or 1 or 2 ? value : 2;
        }

        public int DebugLogSizeMB
        {
            get => debugLogSizeMB;
            set => debugLogSizeMB = Services.RollingLog.NormalizeSizeMB(value);
        }

        [JsonIgnore]
        public int UI_DebugLogLevel
        {
            get => 2 - DebugLogLevel;
            set => DebugLogLevel = value is >= 0 and <= 2 ? 2 - value : 2;
        }

        [JsonIgnore]
        public int UI_DebugLogSize
        {
            get => DebugLogSizeMB switch { 5 => 1, 10 => 2, 20 => 3, 50 => 4, _ => 0 };
            set => DebugLogSizeMB = value switch { 1 => 5, 2 => 10, 3 => 20, 4 => 50, _ => 1 };
        }

        public const int QuicTxUdpPayloadMin = 1200;
        public const int QuicTxUdpPayloadMax = 1452;

        // Picker order: Default, presets..., then Custom (index == length).
        private static readonly int[] QuicTxUdpPayloadPresets = { 0, 1200, 1280, 1350, 1400, 1452 };

        [JsonIgnore]
        private bool quicTxUdpPayloadCustom;

        [JsonIgnore]
        private string quicTxUdpPayloadText = string.Empty;

        [JsonIgnore]
        public bool UI_QuicTxUdpPayloadIsCustom =>
            quicTxUdpPayloadCustom || System.Array.IndexOf(QuicTxUdpPayloadPresets, QuicTxUdpPayloadSize) < 0;

        [JsonIgnore]
        public int UI_QuicTxUdpPayloadIndex
        {
            get => UI_QuicTxUdpPayloadIsCustom
                ? QuicTxUdpPayloadPresets.Length
                : System.Array.IndexOf(QuicTxUdpPayloadPresets, QuicTxUdpPayloadSize);
            set
            {
                if (value < 0 || value > QuicTxUdpPayloadPresets.Length)
                {
                    return;
                }

                quicTxUdpPayloadCustom = value == QuicTxUdpPayloadPresets.Length;
                if (quicTxUdpPayloadCustom)
                {
                    // Keep a stored non-preset value (e.g. 1300) visible; otherwise start empty.
                    if (System.Array.IndexOf(QuicTxUdpPayloadPresets, QuicTxUdpPayloadSize) >= 0)
                    {
                        QuicTxUdpPayloadSize = 0;
                        quicTxUdpPayloadText = string.Empty;
                    }
                    else
                    {
                        quicTxUdpPayloadText = QuicTxUdpPayloadSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
                else
                {
                    QuicTxUdpPayloadSize = QuicTxUdpPayloadPresets[value];
                }

                OnPropertyChanged(nameof(UI_QuicTxUdpPayloadIndex));
                OnPropertyChanged(nameof(UI_QuicTxUdpPayloadIsCustom));
                OnPropertyChanged(nameof(UI_QuicTxUdpPayloadCustom));
            }
        }

        [JsonIgnore]
        public string UI_QuicTxUdpPayloadCustom
        {
            get => quicTxUdpPayloadCustom ? quicTxUdpPayloadText
                : (UI_QuicTxUdpPayloadIsCustom ? QuicTxUdpPayloadSize.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty);
            set
            {
                // Only the Picker selects Custom; the Entry's two-way binding may write back "" at any time.
                if (!UI_QuicTxUdpPayloadIsCustom || (value ?? string.Empty) == UI_QuicTxUdpPayloadCustom)
                {
                    return;
                }

                quicTxUdpPayloadCustom = true;
                quicTxUdpPayloadText = value ?? string.Empty;
                if (int.TryParse(quicTxUdpPayloadText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int size)
                    && size is >= QuicTxUdpPayloadMin and <= QuicTxUdpPayloadMax)
                {
                    QuicTxUdpPayloadSize = size;
                }
                else
                {
                    QuicTxUdpPayloadSize = 0;
                }

                OnPropertyChanged(nameof(UI_QuicTxUdpPayloadCustom));
            }
        }

        // False only when Custom is selected with an empty or out-of-range value.
        public bool IsQuicTxUdpPayloadValid() =>
            !UI_QuicTxUdpPayloadIsCustom || QuicTxUdpPayloadSize is >= QuicTxUdpPayloadMin and <= QuicTxUdpPayloadMax;

        // For UI display
        [JsonIgnore]
        public string UI_Description
        {
            get
            {
                string res = string.Format("{0}:{1}", HostAddress, HostPort);
                if (EnablePipeline)
                {
                    res += " (Pipeline Mode)";
                }

                if (EnableQuic)
                {
                    res += " (QUIC)";
                }

                return res;
            }
        }

        [JsonIgnore]
        private bool uiSelected = false;

        [JsonIgnore]
        public bool UI_Selected
        {
            get { return uiSelected; }
            set { SetProperty(ref uiSelected, value); }
        }

        [JsonIgnore]
        public int UI_Route
        {
            get { return (int)Route; }
            set { Route = (RouteType)value; }
        }

        [JsonIgnore]
        private bool uiNotRunning = true;

        [JsonIgnore]
        public bool UI_NotRunning
        {
            get
            {
                return uiNotRunning;
            }
            set
            {
                if (SetProperty(ref uiNotRunning, value))
                {
                    OnPropertyChanged("UI_NotRunningOpacity");
                }
            }
        }

        public double UI_NotRunningOpacity
        {
            get { return UI_NotRunning ? 1 : 0.3; }
        }

        // Utils
        public HostModel Duplicate(string? newHostName)
        {
            var newOne = (HostModel)MemberwiseClone();
            newOne.HostName = newHostName ?? string.Empty;
            newOne.uiSelected = false;
            newOne.uiNotRunning = true;
            newOne.quicTxUdpPayloadCustom = false;
            newOne.quicTxUdpPayloadText = string.Empty;
            newOne.LoadBalance = new List<string>();
            newOne.LoadBalance.AddRange(LoadBalance);
            return newOne;
        }

        public bool IsValid()
        {
            return HostAddressValidation.IsValid(HostAddress)
                && HostPort > 0
                && !string.IsNullOrEmpty(Password)
                && IPAddressValidation.IsValid(UpStreamNS)
                && IPAddressValidation.IsValid(GFWUpStreamNS);
        }

        public bool IsCustomSNIValid()
        {
            var sni = CustomSNI?.Trim() ?? string.Empty;
            return !UseCustomSNI
                || (sni.IndexOfAny(['[', ']', '%']) < 0 && IPAddress.TryParse(sni, out _))
                || (sni.TrimEnd('.').Length <= 253
                    && Regex.IsMatch(sni, @"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*\.?\z"));
        }

        private static readonly string ConfigTemplate = "{\n" +
        "    \"run_type\": \"${run_type}\",\n" +
        "    \"local_addr\": \"0.0.0.0\",\n" +
        "    \"local_port\": 2062,\n" +
        "    \"remote_addr\": \"${remote_addr}\",\n" +
        "    \"remote_port\": ${remote_port},\n" +
        "    \"prefer_ipv6\": ${prefer_ipv6},\n" +
        "    \"udp_timeout\" : ${udp_timeout}, \n" +
        "    \"udp_socket_buf\": ${udp_socket_buf},\n" +
        "    \"udp_recv_buf\": ${udp_recv_buf},\n" +
        "    \"password\": [\n" +
        "        \"${password}\"\n" +
        "    ],\n" +
        "    \"log_level\": ${log_level},\n" +
        "    \"ssl\": {\n" +
        "        \"verify\": ${ssl.verify},\n" +
        "        \"verify_hostname\": ${ssl.verify_hostname},\n" +
        "        \"cert\": \"${ssl.cert}\",\n" +
        "        \"fingerprint\": \"chrome\",\n" +
        "        \"cipher\": \"\",\n" +
        "        \"cipher_tls13\": \"\",\n" +
        "        \"sni\": ${ssl.sni},\n" +
        "        \"alpn\": [\n" +
        "            \"h2\",\n" +
        "            \"http/1.1\"\n" +
        "        ],\n" +
        "        \"reuse_session\": false,\n" +
        "        \"ssl_shutdown_wait_time\": ${ssl.ssl_shutdown_wait_time},\n" +
        "        \"session_ticket\": true,\n" +
        "        \"curves\": \"\"\n" +
        "    },\n" +
        "    \"tcp\": {\n" +
        "        \"no_delay\": true,\n" +
        "        \"keep_alive\": true,\n" +
        "        \"reuse_port\": true,\n" +
        "        \"fast_open\": ${tcp.fast_open},\n" +
        "        \"fast_open_qlen\": 20,\n" +
        "        \"connect_time_out\": ${tcp.connect_time_out}\n" +
        "    },\n" +
        "    \"quic\": {\n" +
        "        \"enabled\": ${quic.enabled},\n" +
        "        \"udp_gso\": ${quic.udp_gso},\n" +
        "        \"tx_udp_payload_size\": ${quic.tx_udp_payload_size},\n" +
        "        \"debug_disable_tcp\": ${quic.debug_disable_tcp}\n" +
        "    },\n" +
        "    \"experimental\": {\n" +
        "        \"pipeline_num\": ${experimental.pipeline_num},\n" +
        "        \"pipeline_timeout\": ${experimental.pipeline_timeout},\n" +
        "        \"pipeline_ack_window\":  ${experimental.pipeline_ack_window},\n" +
        "        \"pipeline_loadbalance_configs\": [\n" +
        "            ${experimental.pipeline_loadbalance_configs}\n" +
        "        ]" +
        "    },\n" +
        "    \"tun\" : {\n" +
        "        \"tun_name\" : \"tun0\",\n" +
        "        \"net_ip\" : \"${tun.net_ip}\",\n" +
        "${tun.ipv6_settings}" +
        "        \"net_mask\" : \"255.255.255.0\",\n" +
        "        \"mtu\" : ${tun.mtu},\n" +
        "        \"tun_fd\" : ${tun.tun_fd}\n" +
        "    },\n" +
        "    \"dns\": {\n" +
        "        \"enabled\": true,\n" +
        "        \"enable_cached\": true,\n" +
        "        \"port\": 53,\n" +
        "        \"udp_timeout\": 5,\n" +
        "        \"udp_socket_buf\": ${dns.udp_socket_buf},\n" +
        "        \"udp_recv_buf\": ${dns.udp_recv_buf},\n" +
        "        \"up_dns_server\": [\n" +
        "            \"${dns.up_dns_server}\"\n" +
        "        ],\n" +
        "        \"up_gfw_dns_server\": [\n" +
        "            \"${dns.up_gfw_dns_server}\"\n" +
        "        ],\n" +
        "        \"gfwlist\": \"${dns.gfwlist}\"\n" +
        "    },\n" +
        "    \"route\": {\n" +
        "        \"enabled\": true,\n" +
        "        \"proxy_type\": ${route.proxy_type},\n" +
        "        \"cn_mainland_ips_file\": \"${route.cn_mainland_ips_file}\",\n" +
        "        \"proxy_ips\": \"${route.proxy_ips}\",\n" +
        "        \"white_ips\": \"${route.white_ips}\"\n" +
        "    }\n" +
        "}\n";

        public string PrepareConfig(HostsViewModel hosts, bool isLoadBalancePrepare = false)
        {
            string config = ConfigTemplate;

            string gfwlist_path = Path.Combine(App.Instance.DataPathParent, "gfw_list");
            string cn_ips_path = Path.Combine(App.Instance.DataPathParent, "cn_ips_list");
            string cert_path = Path.Combine(App.Instance.DataPathParent, "cacert");

            Directory.CreateDirectory(App.Instance.DataPathParent);

            // Installs without a version bump must still refresh bundled files.
            WriteIfDifferent(gfwlist_path, Resx.TextResource.gfwlist);
            WriteIfDifferent(cn_ips_path, Resx.TextResource.cn_mainland_ips);
            WriteIfDifferent(cert_path, Resx.TextResource.cacert);

            config = config.Replace("${run_type}", "client_tun");
            config = config.Replace("${remote_addr}", HostAddress);
            config = config.Replace("${remote_port}", HostPort.ToString());
            config = config.Replace("${prefer_ipv6}", PreferIPv6.ToLowerString());
            config = config.Replace("${password}", Password);

            // Apps keep QUIC flows idle longer than 10 s; a shorter timeout tears them down and breaks them.
            config = config.Replace("${udp_timeout}", "60");
            config = config.Replace("${udp_socket_buf}", "16384");
            config = config.Replace("${udp_recv_buf}", "4096");

            config = config.Replace("${log_level}", EnableDebugLog ? DebugLogLevel.ToString(System.Globalization.CultureInfo.InvariantCulture) : "5");

            config = config.Replace("${ssl.verify}", SSLVerify.ToLowerString());
            config = config.Replace("${ssl.verify_hostname}", SSLVerify.ToLowerString());
            config = config.Replace("${ssl.ssl_shutdown_wait_time}", "3");
            config = config.Replace("${ssl.cert}", cert_path);

            config = config.Replace("${tcp.fast_open}", EnableTCPFastOpen ? "true" : "false");
            config = config.Replace("${tcp.connect_time_out}", "5");

            config = config.Replace("${quic.enabled}", EnableQuic ? "true" : "false");
            config = config.Replace("${quic.udp_gso}", EnableQuic && EnableQuicGso ? "true" : "false");
            config = config.Replace("${quic.tx_udp_payload_size}", (QuicTxUdpPayloadSize == 0 || IsQuicTxUdpPayloadValid() ? QuicTxUdpPayloadSize : 0).ToString(System.Globalization.CultureInfo.InvariantCulture));
            config = config.Replace("${quic.debug_disable_tcp}", EnableOnlyQuicForDebug ? "true" : "false");

            config = config.Replace("${experimental.pipeline_num}", EnablePipeline ? "5" : "0");
            config = config.Replace("${experimental.pipeline_timeout}", "60");
            config = config.Replace("${experimental.pipeline_ack_window}", "100");

            if (!isLoadBalancePrepare && LoadBalance.Count > 0)
            {
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < LoadBalance.Count; i++)
                {
                    var h = hosts.FindHostByName(LoadBalance[i]);
                    if (h != null && h.EnablePipeline)
                    {
                        string loadConfig = h.PrepareConfig(hosts, true);
                        string path = Path.Combine(App.Instance.DataPathParent, "balance_config" + i);
                        File.WriteAllText(path, loadConfig);

                        if (sb.Length > 0)
                        {
                            sb.Append(",");
                        }

                        sb.Append($"\"{path}\"");
                    }
                }

                config = config.Replace("${experimental.pipeline_loadbalance_configs}", sb.ToString());
            }
            else
            {
                config = config.Replace("${experimental.pipeline_loadbalance_configs}", string.Empty);
                if (isLoadBalancePrepare)
                {
                    config = config.Replace("${tun.tun_fd}", "-1");
                }
            }

            config = config.Replace("${tun.net_ip}", TunNetIP);
            string ipv6Settings = EnableTunIPv6
                ? FormattableString.Invariant($"        \"net_ipv6\" : \"{TunNetIPv6}\",\n        \"net_ipv6_prefix\" : {TunIPv6Prefix},\n")
                : string.Empty;
            config = config.Replace("${tun.ipv6_settings}", ipv6Settings);
            config = config.Replace("${tun.mtu}", TunMtu.ToString());

            config = config.Replace("${dns.udp_socket_buf}", "8192");
            config = config.Replace("${dns.udp_recv_buf}", "1024");

            config = config.Replace("${dns.up_dns_server}", UpStreamNS);
            config = config.Replace("${dns.up_gfw_dns_server}", GFWUpStreamNS);

            config = config.Replace("${dns.gfwlist}", gfwlist_path);
            config = config.Replace("${route.cn_mainland_ips_file}", cn_ips_path);
            config = config.Replace("${route.proxy_type}", ((int)Route).ToString());

            string proxy_ips_path = Path.Combine(App.Instance.DataPathParent, "proxy_ips");
            string white_ips_path = Path.Combine(App.Instance.DataPathParent, "white_ips");
            File.WriteAllText(proxy_ips_path, string.Empty);
            File.WriteAllText(white_ips_path, string.Empty);

            config = config.Replace("${route.proxy_ips}", proxy_ips_path);
            config = config.Replace("${route.white_ips}", white_ips_path);

            var customSni = CustomSNI?.Trim();
            var sni = UseCustomSNI && !string.IsNullOrEmpty(customSni) ? customSni : HostAddress;
            return config.Replace("${ssl.sni}", JsonConvert.ToString(sni));
        }

        private static void WriteIfDifferent(string path, string content)
        {
            if (!File.Exists(path) || File.ReadAllText(path) != content)
            {
                File.WriteAllText(path, content);
            }
        }
    }
}