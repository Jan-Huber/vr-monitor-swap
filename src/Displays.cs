using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VRMonitorSwap
{
    class MonitorInfo
    {
        public string StableId;   // EDID maker + serial, e.g. GSM-123ABC456789. Same on every port and after reboots.
        public string Name;
        public int Width, Height, Hz, X, Y;
        public bool Primary;
        public bool Active = true;
        public string Where;      // "left" / "middle" / "right" when that's obvious

        public override string ToString()
        {
            if (!Active) return (Name ?? StableId) + "   (not on right now)";
            var extras = new List<string>();
            if (Where != null) extras.Add(Where);
            if (Primary) extras.Add("main display");
            return string.Format("{0}   {1}x{2} @ {3} Hz{4}", Name, Width, Height, Hz, extras.Count > 0 ? "   (" + string.Join(", ", extras) + ")" : "");
        }
    }

    // Turns monitors off and back on through the Windows display API (QueryDisplayConfig / SetDisplayConfig).
    // "Off" means removed from the desktop: Windows stops driving it and the GPU frees its display heads.
    static class Displays
    {
        static Native.PATH_INFO[] savedPaths;
        static Native.MODE_INFO[] savedModes;

        public static bool HasSnapshot { get { return savedPaths != null; } }

        static int Query(uint flags, out Native.PATH_INFO[] paths, out Native.MODE_INFO[] modes)
        {
            uint np, nm; paths = new Native.PATH_INFO[0]; modes = new Native.MODE_INFO[0];
            int r = Native.GetDisplayConfigBufferSizes(flags, out np, out nm);
            if (r != 0) return r;
            paths = new Native.PATH_INFO[np]; modes = new Native.MODE_INFO[nm];
            r = Native.QueryDisplayConfig(flags, ref np, paths, ref nm, modes, IntPtr.Zero);
            Array.Resize(ref paths, (int)np); Array.Resize(ref modes, (int)nm);
            return r;
        }

        static string DevicePath(Native.PATH_INFO p)
        {
            var t = new Native.TARGET_NAME();
            t.type = 2; // DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME
            t.size = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.TARGET_NAME));
            t.adapterId = p.target.adapterId; t.id = p.target.id;
            return Native.DisplayConfigGetDeviceInfo(ref t) == 0 ? t.devicePath : null;
        }

        // Reads the monitor's EDID that Windows caches in the registry and builds a stable ID from it.
        // Uses maker + serial only: the PnP path changes per GPU port, the product code can change per input,
        // and the full EDID changes with monitor settings. The serial stays the same through all of that.
        static void ReadEdid(string devicePath, MonitorInfo m)
        {
            var match = devicePath == null ? null : Regex.Match(devicePath, @"^\\\\\?\\(.+?)#\{");
            if (match == null || !match.Success) { m.StableId = "UNKNOWN"; return; }
            string pnp = match.Groups[1].Value.Replace('#', '\\');
            byte[] e = null;
            using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + pnp + @"\Device Parameters"))
                if (key != null) e = key.GetValue("EDID") as byte[];

            string model = pnp.Split('\\').Length > 1 ? pnp.Split('\\')[1] : pnp;
            if (e == null || e.Length < 128) { m.StableId = "PORT:" + pnp; m.Name = model; return; }

            int v = (e[8] << 8) | e[9];
            string maker = new string(new[] { (char)(64 + ((v >> 10) & 31)), (char)(64 + ((v >> 5) & 31)), (char)(64 + (v & 31)) });
            uint numSerial = BitConverter.ToUInt32(e, 12);
            string textSerial = null, name = null;
            foreach (int o in new[] { 54, 72, 90, 108 })
            {
                if (e[o] != 0 || e[o + 1] != 0) continue;
                string txt = new string(e.Skip(o + 5).Take(13).Select(b => (char)b).ToArray()).Trim('\n', '\r', '\0', ' ');
                if (e[o + 3] == 0xFC) name = txt;
                if (e[o + 3] == 0xFF) textSerial = txt;
            }
            string serial = !string.IsNullOrEmpty(textSerial) ? textSerial
                          : (numSerial != 0 && numSerial != 0x01010101 && numSerial != 0xFFFFFFFF) ? numSerial.ToString() : null;

            m.Name = name ?? model;
            // No usable serial (some cheap panels and TVs): fall back to model + port. Survives reboots, not port changes.
            m.StableId = serial != null ? maker + "-" + serial : "PORT:" + pnp;
        }

        // Monitors currently showing part of the desktop.
        public static List<MonitorInfo> ListActive()
        {
            Native.PATH_INFO[] paths; Native.MODE_INFO[] modes;
            var list = new List<MonitorInfo>();
            if (Query(Native.QDC_ONLY_ACTIVE_PATHS, out paths, out modes) != 0) return list;
            foreach (var p in paths)
            {
                var m = new MonitorInfo();
                ReadEdid(DevicePath(p), m);
                if (p.source.modeInfoIdx != Native.INVALID_IDX)
                {
                    var s = modes[p.source.modeInfoIdx].sourceMode;
                    m.Width = (int)s.width; m.Height = (int)s.height; m.X = s.x; m.Y = s.y;
                    m.Primary = s.x == 0 && s.y == 0;
                }
                if (p.target.refreshRate.Den != 0) m.Hz = (int)Math.Round((double)p.target.refreshRate.Num / p.target.refreshRate.Den);
                list.Add(m);
            }
            list = list.OrderBy(x => x.X).ThenBy(x => x.Y).ToList();

            // Same model twice looks identical in a list, so say where each one is when they sit in one row.
            bool oneRow = list.All(a => list.All(b => a.Y < b.Y + b.Height && b.Y < a.Y + a.Height));
            if (oneRow && list.Count == 2) { list[0].Where = "left"; list[1].Where = "right"; }
            if (oneRow && list.Count == 3) { list[0].Where = "left"; list[1].Where = "middle"; list[2].Where = "right"; }
            return list;
        }

        // Builds the layout without the given monitors. Returns null if none of them is on, or if that would turn off every display.
        static bool BuildWithout(ICollection<string> ids, out Native.PATH_INFO[] origPaths, out Native.MODE_INFO[] origModes,
                                 out Native.PATH_INFO[] newPaths, out Native.MODE_INFO[] newModes, out string message)
        {
            newPaths = null; newModes = null; message = null;
            int r = Query(Native.QDC_ONLY_ACTIVE_PATHS, out origPaths, out origModes);
            if (r != 0) { message = "QueryDisplayConfig failed: " + r; return false; }

            var remove = new HashSet<int>();
            for (int i = 0; i < origPaths.Length; i++)
            {
                var m = new MonitorInfo(); ReadEdid(DevicePath(origPaths[i]), m);
                if (ids.Contains(m.StableId)) remove.Add(i);
            }
            if (remove.Count == 0) { message = "none of the selected monitors is on"; return false; }
            if (remove.Count == origPaths.Length) { message = "refusing to turn off every display"; return false; }

            var removedRects = new List<Native.SOURCE_MODE>();
            var pl = new List<Native.PATH_INFO>(); var ml = new List<Native.MODE_INFO>(); var map = new Dictionary<uint, uint>();
            for (int i = 0; i < origPaths.Length; i++)
            {
                var p = origPaths[i];
                if (remove.Contains(i))
                {
                    if (p.source.modeInfoIdx != Native.INVALID_IDX) removedRects.Add(origModes[p.source.modeInfoIdx].sourceMode);
                    continue;
                }
                p.source.modeInfoIdx = Remap(p.source.modeInfoIdx, origModes, ml, map);
                p.target.modeInfoIdx = Remap(p.target.modeInfoIdx, origModes, ml, map);
                pl.Add(p);
            }
            newPaths = pl.ToArray(); newModes = ml.ToArray();

            // Close the gaps the removed monitors leave, right-most / bottom-most first.
            foreach (var g in removedRects.OrderByDescending(s => s.x))
                for (int i = 0; i < newModes.Length; i++)
                {
                    if (newModes[i].infoType != Native.MODE_SOURCE) continue;
                    var s = newModes[i].sourceMode;
                    bool rowOverlap = s.y < g.y + (int)g.height && g.y < s.y + (int)s.height;
                    if (rowOverlap && s.x >= g.x + (int)g.width) newModes[i].sourceMode.x -= (int)g.width;
                }
            foreach (var g in removedRects.OrderByDescending(s => s.y))
                for (int i = 0; i < newModes.Length; i++)
                {
                    if (newModes[i].infoType != Native.MODE_SOURCE) continue;
                    var s = newModes[i].sourceMode;
                    bool colOverlap = s.x < g.x + (int)g.width && g.x < s.x + (int)s.width;
                    if (colOverlap && s.y >= g.y + (int)g.height) newModes[i].sourceMode.y -= (int)g.height;
                }

            // Windows treats the display at (0,0) as the main display; make sure one is there.
            int best = -1; long bestDist = long.MaxValue; bool atOrigin = false;
            for (int i = 0; i < newModes.Length; i++)
            {
                if (newModes[i].infoType != Native.MODE_SOURCE) continue;
                var s = newModes[i].sourceMode;
                if (s.x == 0 && s.y == 0) atOrigin = true;
                long d = Math.Abs((long)s.x) + Math.Abs((long)s.y);
                if (d < bestDist) { bestDist = d; best = i; }
            }
            if (!atOrigin && best >= 0)
            {
                int dx = newModes[best].sourceMode.x, dy = newModes[best].sourceMode.y;
                for (int i = 0; i < newModes.Length; i++)
                    if (newModes[i].infoType == Native.MODE_SOURCE) { newModes[i].sourceMode.x -= dx; newModes[i].sourceMode.y -= dy; }
            }
            return true;
        }

        static uint Remap(uint idx, Native.MODE_INFO[] modes, List<Native.MODE_INFO> ml, Dictionary<uint, uint> map)
        {
            if (idx == Native.INVALID_IDX) return idx;
            uint n;
            if (map.TryGetValue(idx, out n)) return n;
            n = (uint)ml.Count; ml.Add(modes[idx]); map[idx] = n;
            return n;
        }

        // Checks whether Windows would accept the layout without these monitors. Changes nothing.
        public static string Validate(ICollection<string> ids)
        {
            Native.PATH_INFO[] op, np; Native.MODE_INFO[] om, nm; string msg;
            if (!BuildWithout(ids, out op, out om, out np, out nm, out msg)) return msg;
            int r = Native.SetDisplayConfig((uint)np.Length, np, (uint)nm.Length, nm, Native.SDC_VALIDATE | Native.SDC_USE_SUPPLIED);
            return r == 0 ? "OK" : "Windows rejected the layout (error " + r + ")";
        }

        // Turns the given monitors off and remembers the current layout for Restore(). Returns null on success, else why not.
        public static string TurnOff(ICollection<string> ids)
        {
            Native.PATH_INFO[] op, np; Native.MODE_INFO[] om, nm; string msg;
            if (!BuildWithout(ids, out op, out om, out np, out nm, out msg)) return msg;
            int r = Native.SetDisplayConfig((uint)np.Length, np, (uint)nm.Length, nm,
                                            Native.SDC_APPLY | Native.SDC_USE_SUPPLIED | Native.SDC_ALLOW_CHANGES);
            if (r != 0) return "SetDisplayConfig failed (error " + r + ")";
            if (savedPaths == null) { savedPaths = op; savedModes = om; } // keep the oldest "normal" layout
            return null;
        }

        // Puts the remembered layout back. Without one (e.g. after a crash), asks Windows for its saved layout
        // for the monitors that are connected, which is the normal one: this app never saves its "off" layout.
        public static string Restore()
        {
            int r = -1;
            if (savedPaths != null)
            {
                r = Native.SetDisplayConfig((uint)savedPaths.Length, savedPaths, (uint)savedModes.Length, savedModes,
                                            Native.SDC_APPLY | Native.SDC_USE_SUPPLIED | Native.SDC_ALLOW_CHANGES);
                savedPaths = null; savedModes = null;
                if (r == 0) return null;
            }
            int r2 = Native.SetDisplayConfig(0, null, 0, null, Native.SDC_APPLY | Native.SDC_USE_DATABASE_CURRENT);
            if (r2 == 0) return null;
            return "restore failed (errors " + r + ", " + r2 + "). Press Win+P and pick Extend.";
        }
    }
}
