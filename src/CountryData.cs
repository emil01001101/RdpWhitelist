using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace RdpWhitelist
{
    /// <summary>
    /// The networks registered in one country, downloaded for free and cached on disk.
    /// Only the country code is ever sent; the addresses of clients are not.
    /// </summary>
    public class CountryData
    {
        // Tried in order. URLs separated by a space are combined into one list.
        static readonly string[] Sources =
        {
            "https://stat.ripe.net/data/country-resource-list/data.json?v4_format=prefix&resource={0}",
            "https://www.ipdeny.com/ipblocks/data/aggregated/{0}-aggregated.zone https://www.ipdeny.com/ipv6/ipaddresses/aggregated/{0}-aggregated.zone"
        };
        static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);
        const int TimeoutMs = 30000;

        public readonly string Code;
        public List<Network> Networks = new List<Network>();
        public int Version; // changes whenever Networks changes
        readonly string path;
        DateTime nextTry = DateTime.MinValue;

        public CountryData(string code)
        {
            Code = code;
            path = Path.Combine(App.InstallDir, "country-" + code + ".txt");
            if (!File.Exists(path)) return;
            try
            {
                Networks = Parse(File.ReadAllText(path));
                nextTry = File.GetLastWriteTimeUtc(path) + MaxAge;
            }
            catch (IOException) { }
            catch (InvalidDataException) { } // damaged cache: download again
        }

        /// <summary>Refreshes the list weekly. On failure the last good list stays in use.</summary>
        public void Update()
        {
            if (DateTime.UtcNow < nextTry) return;
            try
            {
                List<Network> fresh = Download(Code);
                // A truncated answer must not lock legitimate users out.
                if (fresh.Count < Networks.Count / 2) throw new InvalidDataException("The new list is implausibly short (" + fresh.Count + ").");
                Networks = fresh;
                Version++;
                nextTry = DateTime.UtcNow + MaxAge;
                App.Log("Country " + Code + ": downloaded " + fresh.Count + " networks.");
                File.WriteAllLines(path, fresh.Select(n => n.ToString()));
            }
            catch (Exception e)
            {
                bool usable = Networks.Count > 0;
                nextTry = DateTime.UtcNow.AddMinutes(usable ? 60 : 1);
                App.Log("Cannot update country " + Code + ": " + e.Message + (usable ? " Keeping the current list." : " The country stays BLOCKED until this succeeds."));
            }
        }

        public static List<Network> Download(string code)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            List<string> errors = new List<string>();
            foreach (string source in Sources)
            {
                try { return Parse(string.Join("\n", string.Format(source, code.ToLowerInvariant()).Split(' ').Select(Fetch))); }
                catch (WebException e) { errors.Add(e.Message); }
                catch (IOException e) { errors.Add(e.Message); }
                catch (InvalidDataException e) { errors.Add(e.Message); }
            }
            throw new InvalidOperationException(string.Join(" ", errors));
        }

        static string Fetch(string url)
        {
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.Timeout = TimeoutMs;
            request.ReadWriteTimeout = TimeoutMs;
            request.UserAgent = "RdpWhitelist";
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (WebResponse response = request.GetResponse())
            using (StreamReader reader = new StreamReader(response.GetResponseStream()))
                return reader.ReadToEnd();
        }

        /// <summary>Collects every CIDR block in the text, whatever the surrounding format.</summary>
        public static List<Network> Parse(string text)
        {
            List<Network> result = new List<Network>();
            double v4 = 0;
            foreach (Match m in Regex.Matches(text, @"(?<![\w.:/])[0-9a-fA-F.:]+/\d{1,3}(?![\w.:/])"))
            {
                Network n;
                if (!Rules.TryParseNetwork(m.Value, out n)) continue;
                result.Add(n);
                if (n.IsV4) v4 += Math.Pow(2, 32 - n.Prefix);
            }
            // A bad source must not open RDP to half of the internet.
            if (v4 == 0) throw new InvalidDataException("The network list is empty.");
            if (v4 > Math.Pow(2, 31)) throw new InvalidDataException("The network list is implausibly large.");
            return result;
        }
    }
}
