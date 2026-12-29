// Unit tests. They need internet access for the country data, but change nothing on the system.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using RdpWhitelist;

static class UnitTests
{
    static int passed, failed;

    static void Check(string name, bool ok)
    {
        if (ok) { passed++; return; }
        failed++;
        Console.WriteLine("FAIL  " + name);
    }

    static Network Net(string s)
    {
        Network n;
        if (!Rules.TryParseNetwork(s, out n)) throw new ArgumentException(s);
        return n;
    }

    static bool Allowed(IEnumerable<Network> nets, string ip) { return Rules.IsAllowed(nets, IPAddress.Parse(ip)); }

    [STAThread]
    static int Main(string[] args)
    {
        Entries();
        Matching();
        Endpoints();
        Status();
        Commands();
        Countries();
        Check("WFP structure sizes", Marshal.SizeOf(typeof(WfpPortFilter.Filter)) == 200 && Marshal.SizeOf(typeof(WfpPortFilter.Condition)) == 40
            && Marshal.SizeOf(typeof(WfpPortFilter.SubLayer)) == 72);
        Check("local subnets found", WhitelistService.LocalSubnets().Count > 0);
        Window(args.Length > 0 ? args[0] : null);
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    static void Entries()
    {
        foreach (string s in new[] { "LocalSubnet", "localsubnet", "203.0.113.7", "10.0.0.0/8", "100.64.0.0/10", "2001:db8::1", "fe80::/10", "home.example.org", "Country:ES", "country:ro" })
            Check("valid: " + s, Rules.IsValidEntry(s));
        foreach (string s in new[] { "", "1", "10.1", "256.1.1.1", "010.1.1.1", "0.0.0.0/0", "10.0.0.0/7", "::/0", "1.2.3.4/33", "1.2.3.4/x", "1.2.3.4/+8", "1.2.3.4/8/8", "fe80::1%4", "a b.com", "1.2.3.4,5.6.7.8", "Country:ESP", "Country:", "Country:E1" })
            Check("rejected: " + s, !Rules.IsValidEntry(s));
        Check("note removed", Rules.StripNote(" 203.0.113.7 # office") == "203.0.113.7" && Rules.StripNote("# only a note") == "");
    }

    static void Matching()
    {
        Check("an empty list blocks everything but loopback", !Allowed(new Network[0], "8.8.8.8") && !Allowed(new Network[0], "2001:db8::1") && Allowed(new Network[0], "127.0.0.1"));
        Network[] list = new[] { "203.0.113.7", "192.0.2.77/24", "100.64.0.0/10", "2001:db8:1::/64" }.Select(Net).ToArray();
        foreach (string s in new[] { "203.0.113.7", "192.0.2.0", "192.0.2.255", "100.64.0.0", "100.127.255.255", "2001:db8:1::ffff" }) Check("allowed: " + s, Allowed(list, s));
        foreach (string s in new[] { "203.0.113.6", "203.0.113.8", "192.0.1.255", "192.0.3.0", "100.128.0.0", "2001:db8:1:1::" }) Check("blocked: " + s, !Allowed(list, s));
    }

    static void Endpoints()
    {
        IPAddress ip;
        Check("IPv4 endpoint", Rules.TryParseEndpoint("203.0.113.7:11513", out ip) && ip.ToString() == "203.0.113.7");
        Check("IPv6 endpoint", Rules.TryParseEndpoint("[fe80::1%4]:11513", out ip) && ip.ToString() == "fe80::1");
        Check("mapped endpoint", Rules.TryParseEndpoint("[::ffff:203.0.113.7]:1", out ip) && ip.ToString() == "203.0.113.7");
        Check("invalid endpoint", !Rules.TryParseEndpoint("LOCAL", out ip) && !Rules.TryParseEndpoint(null, out ip));
    }

    static void Status()
    {
        DateTime now = DateTime.UtcNow;
        string t = "";
        Check("fresh OK status", App.ParseStatus(new[] { now.Ticks.ToString(), "OK", "x" }, now, ref t));
        Check("error status", !App.ParseStatus(new[] { now.Ticks.ToString(), "ERROR", "x" }, now, ref t));
        Check("outdated status is not trusted", !App.ParseStatus(new[] { now.AddMinutes(-10).Ticks.ToString(), "OK", "x" }, now, ref t));
        Check("damaged status", !App.ParseStatus(new string[0], now, ref t) && !App.ParseStatus(new[] { "x", "OK", "x" }, now, ref t) && !App.ParseStatus(new[] { "-5", "OK", "x" }, now, ref t));
    }

    static void Commands()
    {
        string tmp = Path.GetTempFileName();
        try
        {
            Check("--export", App.Main(new[] { "--export", tmp }) == 0 && File.ReadAllLines(tmp).Length > 0);
            Check("--check accepts the exported list", App.Main(new[] { "--check", tmp }) == 0);
            File.WriteAllText(tmp, "1.2.3.4\r\nwrong\r\n");
            Check("--check rejects an invalid entry", App.Main(new[] { "--check", tmp }) == 3);
            File.WriteAllText(tmp, "# only a note\r\n");
            Check("--check rejects an empty list", App.Main(new[] { "--check", tmp }) == 3);
            Check("unknown command", App.Main(new[] { "--unknown" }) == 2);
        }
        finally { File.Delete(tmp); }
    }

    static void Countries()
    {
        foreach (string bad in new[] { "", "error", "<html>404</html>", "0.0.0.0/0", string.Join("\n", Enumerable.Range(1, 200).Select(n => n + ".0.0.0/8")) })
            try { CountryData.Parse(bad); Check("bad country list rejected", false); }
            catch (InvalidDataException) { Check("bad country list rejected", true); }
        List<Network> es = CountryData.Download("ES"), ro = CountryData.Download("RO");
        Console.WriteLine("Networks: ES " + es.Count + ", RO " + ro.Count);
        Check("country size", es.Count > 1000 && ro.Count > 1000 && es.Any(n => !n.IsV4) && ro.Any(n => !n.IsV4));
        // Large allocations of national operators.
        Check("Spanish address", Allowed(es, "80.58.61.250") && !Allowed(ro, "80.58.61.250"));
        Check("Romanian address", Allowed(ro, "193.231.252.1") && !Allowed(es, "193.231.252.1"));
        Check("other addresses", !Allowed(es.Concat(ro), "8.8.8.8") && !Allowed(es.Concat(ro), "10.0.0.1"));
    }

    static void Window(string image)
    {
        Application.EnableVisualStyles();
        using (MainForm f = new MainForm())
        {
            f.ShowInTaskbar = false;
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-5000, -5000);
            f.Show();
            Application.DoEvents();
            Check("window opens", f.Visible);
            if (image == null) return;
            using (Bitmap b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(Point.Empty, f.Size)); b.Save(image); }
        }
    }
}
