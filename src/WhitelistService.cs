using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;

namespace RdpWhitelist
{
    /// <summary>Keeps the WFP filters in line with the whitelist and checks that they really work.</summary>
    public class WhitelistService : ServiceBase
    {
        const int IntervalMs = 5000, DnsRefreshSeconds = 60;
        const string RdpKey = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp";
        const string RdpLog = "Microsoft-Windows-RemoteDesktopServices-RdpCoreTS/Operational";
        const int ConnectionAccepted = 131;

        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly WfpPortFilter filter = WfpPortFilter.ForRdp();
        readonly Dictionary<string, CountryData> countries = new Dictionary<string, CountryData>();
        readonly Dictionary<string, IPAddress[]> dnsCache = new Dictionary<string, IPAddress[]>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> dnsFailed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<Network> current = new List<Network>();
        DateTime nextDns = DateTime.MinValue, checkedUntil;
        string appliedKey, appliedEntries, breach, monitorError;
        int filterCount;
        bool legacyRemoved;
        Thread worker;

        public WhitelistService() { ServiceName = App.ServiceName; }

        protected override void OnStart(string[] args)
        {
            worker = new Thread(Loop);
            worker.IsBackground = true;
            worker.Start();
        }

        protected override void OnStop()
        {
            stop.Set();
            worker.Join(10000);
            App.Log("Service stopped. The filters stay active.");
        }

        void Loop()
        {
            App.Log("Service started, version " + typeof(App).Assembly.GetName().Version.ToString(3) + ".");
            string lastError = null;
            do
            {
                try { Tick(); lastError = null; }
                catch (Exception e)
                {
                    // The filters already in place are untouched; try again on the next cycle.
                    if (e.Message != lastError) App.Log("ERROR: " + e.Message);
                    lastError = e.Message;
                    try { App.WriteStatus(false, "Error: " + e.Message); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            } while (!stop.WaitOne(IntervalMs));
        }

        void Tick()
        {
            string[] entries = File.ReadAllLines(App.ConfigPath).Select(Rules.StripNote).Where(x => x.Length > 0).ToArray();
            bool refreshDns = DateTime.UtcNow >= nextDns;
            if (refreshDns) nextDns = DateTime.UtcNow.AddSeconds(DnsRefreshSeconds);
            List<Network> allowed = new List<Network>();
            List<CountryData> selected = new List<CountryData>();
            foreach (string entry in entries)
            {
                Network network; string code;
                if (Rules.TryParseCountry(entry, out code)) selected.Add(GetCountry(code));
                else if (Rules.IsLocalSubnet(entry)) allowed.AddRange(LocalSubnets());
                else if (Rules.TryParseNetwork(entry, out network)) allowed.Add(network);
                else if (Rules.IsHostName(entry)) allowed.AddRange(Resolve(entry, refreshDns).Select(Network.Single));
                // Invalid lines never widen access: they are ignored.
            }

            ushort port = Convert.ToUInt16(Registry.GetValue(RdpKey, "PortNumber", 3389) ?? 3389);
            string key = port + "|" + string.Join(",", allowed) + "|" + string.Join(",", selected.Select(c => c.Code + c.Version));
            if (key != appliedKey || filter.Count() != filterCount)
            {
                List<Network> networks = allowed.Concat(selected.SelectMany(c => c.Networks)).ToList();
                filterCount = filter.Apply(networks, port);
                current = networks;
                appliedKey = key;
                checkedUntil = DateTime.UtcNow.AddSeconds(2); // connections made under the previous filters do not count
                string list = entries.Length == 0 ? "(nothing)" : string.Join(", ", entries);
                if (list != appliedEntries) breach = null; // the user has reviewed the list
                appliedEntries = list;
                App.Log("Applied " + filterCount + " filters on port " + port + ". Allowed: " + list);
            }
            if (!legacyRemoved) { LegacyRules.Remove(); legacyRemoved = true; }

            CheckForBreach();
            string missing = string.Join(", ", selected.Where(c => c.Networks.Count == 0).Select(c => c.Code));
            App.WriteStatus(breach == null, breach ?? "Blocking active: " + filterCount + " filters"
                + (missing.Length > 0 ? "; no data for " + missing + " (blocked)" : "")
                + (monitorError != null ? "; connection monitoring unavailable" : ""));
        }

        CountryData GetCountry(string code)
        {
            CountryData country;
            if (!countries.TryGetValue(code, out country)) countries[code] = country = new CountryData(code);
            country.Update();
            return country;
        }

        /// <summary>
        /// Independent check: did an address that should be blocked reach RDP anyway?
        /// Existing filters prove nothing if another product overrides them, as the 1.x firewall rules showed.
        /// </summary>
        void CheckForBreach()
        {
            DateTime now = DateTime.UtcNow;
            if (now <= checkedUntil) return;
            EventLogQuery query = new EventLogQuery(RdpLog, PathType.LogName,
                "*[System[EventID=" + ConnectionAccepted + " and TimeCreated[@SystemTime>='" + checkedUntil.ToString("o") + "' and @SystemTime<'" + now.ToString("o") + "']]]");
            try
            {
                using (EventLogReader reader = new EventLogReader(query))
                    for (EventRecord e; (e = reader.ReadEvent()) != null; )
                        using (e)
                        {
                            IPAddress ip;
                            if (e.Properties.Count < 2 || !Rules.TryParseEndpoint(Convert.ToString(e.Properties[1].Value), out ip) || Rules.IsAllowed(current, ip)) continue;
                            breach = "WARNING: " + ip + " reached RDP although it is not allowed";
                            App.Log(breach);
                        }
                monitorError = null;
            }
            catch (EventLogException e)
            {
                // Blocking does not depend on the event log, so this is not a protection failure.
                if (monitorError != e.Message) App.Log("Connection monitoring unavailable: " + e.Message);
                monitorError = e.Message;
                return;
            }
            checkedUntil = now;
        }

        IPAddress[] Resolve(string host, bool refresh)
        {
            IPAddress[] known;
            if (!dnsCache.TryGetValue(host, out known)) known = null;
            if (!refresh && (known != null || dnsFailed.Contains(host))) return known ?? new IPAddress[0];
            try
            {
                // Sorted, because DNS servers rotate the order and that is not a change.
                known = Dns.GetHostAddresses(host).Where(a => !IPAddress.IsLoopback(a)).OrderBy(a => a.ToString(), StringComparer.Ordinal).ToArray();
                dnsCache[host] = known;
                dnsFailed.Remove(host);
            }
            catch (SocketException)
            {
                if (dnsFailed.Add(host)) App.Log("Cannot resolve " + host + (known != null ? "; keeping its last known address." : "; it stays blocked."));
            }
            return known ?? new IPAddress[0];
        }

        public static List<Network> LocalSubnets()
        {
            List<Network> result = new List<Network>();
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (UnicastIPAddressInformation a in nic.GetIPProperties().UnicastAddresses)
                    if (a.PrefixLength >= Rules.MinPrefix) result.Add(new Network(new IPAddress(a.Address.GetAddressBytes()), a.PrefixLength));
            }
            return result;
        }
    }

    /// <summary>Removes the Windows Firewall rules created by versions 1.0 to 1.2.</summary>
    public static class LegacyRules
    {
        public static void Remove()
        {
            dynamic rules = ((dynamic)Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true))).Rules;
            // The original (Romanian) names, exactly as those versions wrote them.
            foreach (string name in new[] { "RDP Whitelist - blocare TCP", "RDP Whitelist - blocare UDP" })
                for (int part = 1; ; part++)
                {
                    string full = part == 1 ? name : name + " (" + part + ")";
                    if (!Exists(rules, full)) break;
                    while (Exists(rules, full)) rules.Remove(full);
                }
        }

        static bool Exists(dynamic rules, string name)
        {
            try { return rules.Item(name) != null; }
            catch (FileNotFoundException) { return false; }
        }
    }
}
