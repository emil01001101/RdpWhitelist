// Live tests: real WFP filters on a temporary port. They need administrator rights and never touch
// the RDP port. Results go to the console and, if a path is given, to a file.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using RdpWhitelist;

static class LiveTests
{
    static readonly WfpPortFilter Filter = new WfpPortFilter(new Guid("b1f3c0d2-6a57-4e0e-9d43-5c1e7b900000"), "RDP Whitelist TEST");
    static StreamWriter file;
    static int failed;

    static void Log(string s)
    {
        Console.WriteLine(s);
        if (file != null) { file.WriteLine(s); file.Flush(); }
    }

    static void Expect(string name, string actual, string wanted)
    {
        bool ok = actual == wanted;
        if (!ok) failed++;
        Log((ok ? "OK    " : "FAIL  ") + name + ": " + actual + (ok ? "" : ", expected " + wanted));
    }

    static string Connect(IPAddress ip, int port)
    {
        using (TcpClient c = new TcpClient(ip.AddressFamily))
        {
            try { return c.ConnectAsync(ip, port).Wait(2500) && c.Connected ? "connected" : "no answer"; }
            catch (AggregateException) { return "refused"; }
        }
    }

    static int Main(string[] args)
    {
        if (args.Length > 0) file = new StreamWriter(args[0]);
        try { Run(); }
        catch (Exception e) { failed++; Log("FAIL  " + e); }
        finally
        {
            try { Filter.Remove(); }
            catch (Exception e) { failed++; Log("FAIL  cleanup: " + e.Message); }
        }
        Log(failed == 0 ? "ALL PASSED" : failed + " FAILED");
        if (file != null) file.Dispose();
        return failed == 0 ? 0 : 1;
    }

    static void Run()
    {
        // Prefer an address in use on a real network over self-assigned ones.
        IPAddress local = WhitelistService.LocalSubnets().Where(n => n.IsV4).Select(n => n.Address).OrderBy(a => a.ToString().StartsWith("169.254.")).First();
        TcpListener server = new TcpListener(IPAddress.Any, 0);
        server.Start(50);
        ushort port = (ushort)((IPEndPoint)server.LocalEndpoint).Port;

        Expect("no filters", Connect(local, port), "connected");
        int count = Filter.Apply(new Network[0], port);
        Expect("empty list", Connect(local, port), "no answer");
        Expect("loopback", Connect(IPAddress.Loopback, port), "connected");
        Expect("filter count", Filter.Count().ToString(), count.ToString());
        Filter.Apply(new[] { Network.Single(local) }, port);
        Expect("address on the list", Connect(local, port), "connected");
        Filter.Apply(new[] { Network.Single(IPAddress.Parse("203.0.113.7")) }, port);
        Expect("address not on the list", Connect(local, port), "no answer");

        List<Network> countries = CountryData.Download("ES").Concat(CountryData.Download("RO")).ToList();
        Stopwatch w = Stopwatch.StartNew();
        count = Filter.Apply(countries, port);
        Log("      " + countries.Count + " networks in " + count + " filters, " + w.ElapsedMilliseconds + " ms");
        Expect("two countries, private address", Connect(local, port), "no answer");
        Filter.Apply(countries.Concat(new[] { Network.Single(local) }), port);
        Expect("two countries plus this address", Connect(local, port), "connected");

        Filter.Remove();
        Expect("filters after removal", Filter.Count().ToString(), "0");
        Expect("connection after removal", Connect(local, port), "connected");
        GC.KeepAlive(server); // otherwise the listener may be collected and closed during the test
    }
}
