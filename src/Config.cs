using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace VRMonitorSwap
{
    // Settings live in %APPDATA%\VRMonitorSwap\config.ini as plain key=value lines.
    class Config
    {
        public string HeadsetKey = "";          // VID_xxxx&PID_yyyy
        public string HeadsetName = "";
        public List<string> Monitors = new List<string>();   // StableIds to turn off
        public int RestoreDelaySec = 10;
        public bool Paused;

        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VRMonitorSwap");
        static readonly string FilePath = Path.Combine(Dir, "config.ini");
        static readonly string StatePath = Path.Combine(Dir, "monitors-off.flag");
        static readonly string LogPath = Path.Combine(Dir, "log.txt");

        public bool IsComplete { get { return HeadsetKey.Length > 0 && Monitors.Count > 0; } }

        public static Config Load()
        {
            var c = new Config();
            if (!File.Exists(FilePath)) return c;
            foreach (var raw in File.ReadAllLines(FilePath))
            {
                int eq = raw.IndexOf('=');
                if (eq <= 0 || raw.TrimStart().StartsWith("#")) continue;
                string k = raw.Substring(0, eq).Trim(), v = raw.Substring(eq + 1).Trim();
                int n;
                switch (k)
                {
                    case "HeadsetDevice": c.HeadsetKey = v; break;
                    case "HeadsetName": c.HeadsetName = v; break;
                    case "Monitors": c.Monitors = v.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList(); break;
                    case "RestoreDelaySec": if (int.TryParse(v, out n)) c.RestoreDelaySec = Math.Max(0, Math.Min(600, n)); break;
                    case "Paused": c.Paused = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                }
            }
            return c;
        }

        public void Save()
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllLines(FilePath, new[]
            {
                "# VR Monitor Swap settings. Edit with the Settings window, or here while the app is closed.",
                "# HeadsetDevice: USB VID/PID of the headset. Monitors: monitor IDs to turn off, separated by ;",
                "HeadsetDevice=" + HeadsetKey,
                "HeadsetName=" + HeadsetName,
                "Monitors=" + string.Join(";", Monitors),
                "RestoreDelaySec=" + RestoreDelaySec,
                "Paused=" + (Paused ? "1" : "0"),
            });
        }

        // Marks that we turned monitors off, so a restart after a crash knows to bring them back.
        public static bool MonitorsOffFlag
        {
            get { return File.Exists(StatePath); }
            set
            {
                try
                {
                    if (value) { Directory.CreateDirectory(Dir); File.WriteAllText(StatePath, DateTime.Now.ToString("o")); }
                    else if (File.Exists(StatePath)) File.Delete(StatePath);
                }
                catch { }
            }
        }

        // ---- Start with Windows (per user, no admin) ----------------------------------------------
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "VRMonitorSwap";

        public static bool Autostart
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(RunName) != null;
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(RunName, "\"" + System.Windows.Forms.Application.ExecutablePath + "\"");
                    else k.DeleteValue(RunName, false);
                }
            }
        }

        // ---- Log -----------------------------------------------------------------------------------
        public static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 256 * 1024)
                {
                    var keep = File.ReadAllLines(LogPath);
                    File.WriteAllLines(LogPath, keep.Skip(keep.Length / 2));
                }
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + Environment.NewLine);
            }
            catch { }
        }

        public static string LogFile { get { return LogPath; } }
    }
}
