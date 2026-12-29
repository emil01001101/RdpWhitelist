// RDP Whitelist: allows Remote Desktop only from approved addresses.
// Language level: C# 5, so the compiler shipped with Windows can build it.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("RDP Whitelist")]
[assembly: System.Reflection.AssemblyProduct("RDP Whitelist")]
[assembly: System.Reflection.AssemblyVersion("2.0.0.0")] // the only place the version is defined

namespace RdpWhitelist
{
    /// <summary>Entry point, installation and the files shared by the service and the UI.</summary>
    public static class App
    {
        public const string ServiceName = "RdpWhitelist";
        public const string DisplayName = "RDP Whitelist";
        // Program Files: every user can read these files, only administrators can change them.
        public static readonly string InstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "RdpWhitelist");
        public static readonly string ConfigPath = Path.Combine(InstallDir, "whitelist.txt");
        public static readonly string LogPath = Path.Combine(InstallDir, "service.log");
        public static readonly string StatusPath = Path.Combine(InstallDir, "status.txt");
        public static readonly string ExePath = Path.Combine(InstallDir, "RdpWhitelist.exe");
        const long MaxLogSize = 1000000;
        const int MaxStatusAgeSeconds = 150; // a tick can take up to ~90 s while downloading country data

        [STAThread]
        public static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0] : "";
            if (mode == "--service")
            {
                ServiceBase.Run(new WhitelistService());
                return 0;
            }
            if (mode == "--tray") return RunTray();
            if (mode != "" && mode != "--manage") return Command(args);
            if (!IsElevated())
            {
                if (mode == "") using (Process.Start(Application.ExecutablePath, "--tray")) { }
                return OpenManager() ? 0 : 1;
            }
            Application.EnableVisualStyles();
            Application.Run(new MainForm());
            return 0;
        }

        /// <summary>Commands used by the installer. 0 = success, 1 = failure, 2 = bad usage, 3 = invalid list.</summary>
        static int Command(string[] args)
        {
            try
            {
                if (args[0] == "--stop") { if (IsInstalled()) StopService(); CloseInstances(); return 0; }
                if (args[0] == "--uninstall") { Uninstall(); CloseInstances(); return 0; }
                if (args.Length < 2) return 2;
                if (args[0] == "--export") { File.WriteAllLines(args[1], CurrentLines(), Encoding.UTF8); return 0; }
                string[] lines = File.ReadAllLines(args[1]).Where(l => Rules.StripNote(l).Length > 0).ToArray();
                if (lines.Length == 0 || !lines.All(l => Rules.IsValidEntry(Rules.StripNote(l)))) return 3;
                if (args[0] == "--check") return 0;
                if (args[0] == "--install") { Install(lines); return 0; }
                return 2;
            }
            catch (Exception e) { Log("ERROR " + args[0] + ": " + e.Message); return 1; }
        }

        static bool IsElevated()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        /// <summary>Opens the management window; Windows asks for administrator approval.</summary>
        public static bool OpenManager()
        {
            ProcessStartInfo info = new ProcessStartInfo(Application.ExecutablePath, "--manage");
            info.UseShellExecute = true;
            info.Verb = "runas";
            try { using (Process.Start(info)) return true; }
            catch (Win32Exception) { return false; } // the prompt was declined
        }

        static int RunTray()
        {
            bool first;
            using (Mutex single = new Mutex(true, @"Local\RdpWhitelistTray", out first))
            {
                if (!first) return 0;
                Application.EnableVisualStyles();
                using (TrayContext tray = new TrayContext()) Application.Run(tray);
                GC.KeepAlive(single);
            }
            return 0;
        }

        /// <summary>Closes the installed tray icon and windows so the executable can be replaced or deleted.</summary>
        static void CloseInstances()
        {
            int self = Process.GetCurrentProcess().Id;
            foreach (Process p in Process.GetProcessesByName("RdpWhitelist"))
                using (p)
                {
                    try
                    {
                        if (p.Id == self || !string.Equals(p.MainModule.FileName, ExePath, StringComparison.OrdinalIgnoreCase)) continue;
                        p.Kill();
                        p.WaitForExit(5000);
                    }
                    catch (InvalidOperationException) { } // already exited
                    catch (Win32Exception) { }
                }
        }

        /// <summary>The installed list or, on first run, the default one.</summary>
        public static string[] CurrentLines()
        {
            return File.Exists(ConfigPath) ? File.ReadAllLines(ConfigPath) : new[] { Rules.LocalSubnet + " # Local network" };
        }

        public static void SaveConfig(IEnumerable<string> lines) { WriteAtomic(ConfigPath, lines); }

        /// <summary>Readers see either the old or the new content, never a partial file.</summary>
        static void WriteAtomic(string path, IEnumerable<string> lines)
        {
            string temp = path + ".tmp";
            File.WriteAllLines(temp, lines, Encoding.UTF8);
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        /// <summary>Reads a file without blocking the service that writes it.</summary>
        public static string[] ReadShared(string path)
        {
            using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (StreamReader r = new StreamReader(s))
                return r.ReadToEnd().Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
        }

        public static void Log(string message)
        {
            try
            {
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxLogSize)
                {
                    File.Delete(LogPath + ".old");
                    File.Move(LogPath, LogPath + ".old");
                }
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException) { } // logging must never stop the protection
            catch (UnauthorizedAccessException) { }
        }

        public static void WriteStatus(bool ok, string text)
        {
            WriteAtomic(StatusPath, new[] { DateTime.UtcNow.Ticks.ToString(), ok ? "OK" : "ERROR", text });
        }

        /// <summary>
        /// State as verified by the service. The UI has no access to the WFP engine without elevation,
        /// so it relies on this report and rejects one that is too old.
        /// </summary>
        public static bool GetState(out string text)
        {
            string service = "not installed";
            if (IsInstalled())
                using (ServiceController sc = new ServiceController(ServiceName))
                    service = sc.Status == ServiceControllerStatus.Running ? "running" : "stopped";
            text = "Service: " + service;
            if (service != "running") return false;
            string[] lines = new string[0];
            try { lines = ReadShared(StatusPath); }
            catch (IOException) { }
            return ParseStatus(lines, DateTime.UtcNow, ref text);
        }

        public static bool ParseStatus(string[] lines, DateTime now, ref string text)
        {
            long ticks;
            if (lines.Length < 3 || !long.TryParse(lines[0], out ticks) || ticks < 0 || ticks > DateTime.MaxValue.Ticks)
            {
                text += "   |   checking...";
                return false;
            }
            text += "   |   " + lines[2];
            if (Math.Abs((now - new DateTime(ticks, DateTimeKind.Utc)).TotalSeconds) > MaxStatusAgeSeconds)
            {
                text += " (outdated)";
                return false;
            }
            return lines[1] == "OK";
        }

        public static bool IsInstalled()
        {
            bool found = false;
            foreach (ServiceController s in ServiceController.GetServices())
                using (s) found |= s.ServiceName == ServiceName;
            return found;
        }

        static void Sc(string arguments)
        {
            ProcessStartInfo info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), arguments);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            using (Process p = Process.Start(info))
            {
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0) throw new InvalidOperationException("sc.exe: " + output.Trim());
            }
        }

        static void StopService()
        {
            using (ServiceController sc = new ServiceController(ServiceName))
            {
                if (sc.Status == ServiceControllerStatus.Stopped) return;
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
            }
        }

        public static void Install(IEnumerable<string> lines)
        {
            bool exists = IsInstalled();
            if (exists) StopService();
            Directory.CreateDirectory(InstallDir);
            string self = Application.ExecutablePath;
            if (!string.Equals(self, ExePath, StringComparison.OrdinalIgnoreCase)) File.Copy(self, ExePath, true);
            SaveConfig(lines);
            if (!exists) Sc("create " + ServiceName + " binPath= \"\\\"" + ExePath + "\\\" --service\" start= auto");
            // Applied on every install so that upgrades pick up changes. BFE is the WFP engine.
            Sc("config " + ServiceName + " depend= BFE DisplayName= \"" + DisplayName + "\"");
            Sc("description " + ServiceName + " \"Allows Remote Desktop only from approved addresses.\"");
            Sc("failure " + ServiceName + " reset= 86400 actions= restart/5000/restart/5000/restart/60000");
            if (File.Exists(StatusPath)) File.Delete(StatusPath);
            using (ServiceController sc = new ServiceController(ServiceName))
            {
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
            }
        }

        /// <summary>Removes the service and its filters. RDP becomes reachable from any address again.</summary>
        public static void Uninstall()
        {
            if (IsInstalled())
            {
                StopService();
                Sc("delete " + ServiceName);
            }
            WfpPortFilter.ForRdp().Remove();
            LegacyRules.Remove();
        }
    }
}
