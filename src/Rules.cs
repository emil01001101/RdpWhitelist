using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace RdpWhitelist
{
    /// <summary>An IP network. A single address has the maximum prefix length.</summary>
    public struct Network
    {
        public readonly IPAddress Address;
        public readonly int Prefix;

        public Network(IPAddress address, int prefix) { Address = address; Prefix = prefix; }

        public static Network Single(IPAddress ip) { return new Network(ip, ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128); }

        public bool IsV4 { get { return Address.AddressFamily == AddressFamily.InterNetwork; } }

        public bool Contains(IPAddress ip)
        {
            byte[] a = Address.GetAddressBytes(), b = ip.GetAddressBytes();
            if (a.Length != b.Length) return false;
            for (int i = 0, left = Prefix; left > 0; i++, left -= 8)
            {
                int mask = left >= 8 ? 0xFF : 0xFF << (8 - left) & 0xFF;
                if ((a[i] & mask) != (b[i] & mask)) return false;
            }
            return true;
        }

        public override string ToString() { return Address + "/" + Prefix; }
    }

    /// <summary>Parsing and validation of whitelist entries.</summary>
    public static class Rules
    {
        public const string LocalSubnet = "LocalSubnet";
        public const int MinPrefix = 8; // anything wider would expose RDP to a large part of the internet

        /// <summary>Removes the "# note" part of a line.</summary>
        public static string StripNote(string line)
        {
            int i = line.IndexOf('#');
            return (i >= 0 ? line.Substring(0, i) : line).Trim();
        }

        public static bool IsLocalSubnet(string s) { return s.Equals(LocalSubnet, StringComparison.OrdinalIgnoreCase); }

        public static bool IsHostName(string s)
        {
            return s.Contains(".") && s.Any(char.IsLetter) && !s.Contains(":") && !s.Contains("/")
                && Uri.CheckHostName(s) == UriHostNameType.Dns;
        }

        public static bool TryParseAddress(string s, out IPAddress ip)
        {
            ip = null;
            if (s.Contains("%")) return false;
            // IPAddress.TryParse also accepts "1", "10.1" and octal forms; require four plain decimal parts.
            if (!s.Contains(":") && !Regex.IsMatch(s, @"^(0|[1-9][0-9]{0,2})(\.(0|[1-9][0-9]{0,2})){3}$")) return false;
            return IPAddress.TryParse(s, out ip);
        }

        /// <summary>Accepts "1.2.3.4", "10.0.0.0/8" and the IPv6 equivalents.</summary>
        public static bool TryParseNetwork(string s, out Network network)
        {
            network = default(Network);
            string[] p = s.Split('/');
            IPAddress ip;
            if (p.Length > 2 || !TryParseAddress(p[0], out ip)) return false;
            network = Network.Single(ip);
            if (p.Length == 1) return true;
            int prefix;
            if (!Regex.IsMatch(p[1], "^[0-9]{1,3}$") || !int.TryParse(p[1], out prefix) || prefix < MinPrefix || prefix > network.Prefix) return false;
            network = new Network(ip, prefix);
            return true;
        }

        /// <summary>Recognizes "Country:ES".</summary>
        public static bool TryParseCountry(string s, out string code)
        {
            Match m = Regex.Match(s, "^Country:([A-Z]{2})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            code = m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
            return m.Success;
        }

        public static bool IsValidEntry(string s)
        {
            Network network; string code;
            return IsLocalSubnet(s) || TryParseCountry(s, out code) || TryParseNetwork(s, out network) || IsHostName(s);
        }

        public static bool IsAllowed(IEnumerable<Network> networks, IPAddress ip)
        {
            return IPAddress.IsLoopback(ip) || networks.Any(n => n.Contains(ip));
        }

        /// <summary>Extracts the address from "1.2.3.4:5000" or "[fe80::1%4]:5000".</summary>
        public static bool TryParseEndpoint(string s, out IPAddress ip)
        {
            ip = null;
            Match m = Regex.Match(s ?? "", @"^\[?([0-9a-fA-F.:]+?)(%\w+)?\]?:\d+$");
            if (!m.Success || !IPAddress.TryParse(m.Groups[1].Value, out ip)) return false;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            return true;
        }
    }
}
