using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VRMonitorSwap
{
    class UsbDevice
    {
        public string Key;   // "VID_34A4&PID_0044": matches the headset on any USB port
        public string Name;

        public override string ToString() { return Name + "   (" + Key + ")"; }
    }

    // Finds USB devices through the Windows device manager API (cfgmgr32). No WMI, so it's fast.
    static class Devices
    {
        static readonly Regex VidPid = new Regex(@"VID_[0-9A-F]{4}&PID_[0-9A-F]{4}", RegexOptions.IgnoreCase);

        // Turns "USB\VID_34A4&PID_0044\SERIAL" or "\\?\USB#VID_34A4&PID_0044#SERIAL#{guid}" into "VID_34A4&PID_0044".
        public static string KeyFromId(string id)
        {
            if (id == null) return null;
            var m = VidPid.Match(id);
            return m.Success ? m.Value.ToUpperInvariant() : null;
        }

        static List<string> PresentUsbIds()
        {
            uint len;
            var flags = Native.CM_GETIDLIST_FILTER_ENUMERATOR | Native.CM_GETIDLIST_FILTER_PRESENT;
            if (Native.CM_Get_Device_ID_List_SizeW(out len, "USB", flags) != 0 || len == 0) return new List<string>();
            var buf = new char[len];
            if (Native.CM_Get_Device_ID_ListW("USB", buf, len, flags) != 0) return new List<string>();
            return new string(buf).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        }

        // True if a USB device with this VID/PID is connected right now.
        public static bool IsPresent(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return PresentUsbIds().Any(id => string.Equals(KeyFromId(id), key, StringComparison.OrdinalIgnoreCase));
        }

        // Connected USB devices, one entry per VID/PID, with the most useful name Windows has for each.
        public static List<UsbDevice> ListPresent()
        {
            var result = new Dictionary<string, UsbDevice>();
            foreach (var id in PresentUsbIds())
            {
                if (id.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) >= 0) continue; // interfaces of a composite device
                string key = KeyFromId(id);
                if (key == null || result.ContainsKey(key)) continue;
                string name = NameOf(id) ?? "Unknown USB device";
                if (name.IndexOf("Hub", StringComparison.OrdinalIgnoreCase) >= 0) continue; // never a headset, just noise
                result[key] = new UsbDevice { Key = key, Name = name };
            }
            return result.Values.OrderBy(d => d.Name).ToList();
        }

        static readonly Native.DEVPROPKEY BusReportedDesc = new Native.DEVPROPKEY { fmtid = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"), pid = 4 };
        static readonly string[] Generic = { "USB Composite Device", "USB Input Device", "HID-compliant device", "Generic USB Hub", "USB Root Hub" };

        static string NameOf(string id)
        {
            uint dev;
            if (Native.CM_Locate_DevNodeW(out dev, id, 0) != 0) return null;
            // 1. The product name the device itself reports ("Pimax Dream Air", "Index HMD", ...)
            string n = PropString(dev, BusReportedDesc);
            if (Useful(n)) return n;
            // 2. A child with a real name (composite devices hide the name on an interface)
            uint child;
            if (Native.CM_Get_Child(out child, dev, 0) == 0)
            {
                do
                {
                    string cn = RegString(child, Native.CM_DRP_FRIENDLYNAME) ?? RegString(child, Native.CM_DRP_DEVICEDESC);
                    if (Useful(cn)) return cn;
                } while (Native.CM_Get_Sibling(out child, child, 0) == 0);
            }
            // 3. Whatever Windows calls the device
            n = RegString(dev, Native.CM_DRP_FRIENDLYNAME) ?? RegString(dev, Native.CM_DRP_DEVICEDESC);
            return n;
        }

        static bool Useful(string n)
        {
            return !string.IsNullOrWhiteSpace(n) && !Generic.Any(g => n.StartsWith(g, StringComparison.OrdinalIgnoreCase));
        }

        static string PropString(uint dev, Native.DEVPROPKEY key)
        {
            uint type, size = 0;
            Native.CM_Get_DevNode_PropertyW(dev, ref key, out type, null, ref size, 0);
            if (size == 0) return null;
            var buf = new byte[size];
            if (Native.CM_Get_DevNode_PropertyW(dev, ref key, out type, buf, ref size, 0) != 0) return null;
            return Encoding.Unicode.GetString(buf, 0, (int)size).TrimEnd('\0');
        }

        static string RegString(uint dev, uint prop)
        {
            uint type, size = 0;
            Native.CM_Get_DevNode_Registry_PropertyW(dev, prop, out type, null, ref size, 0);
            if (size == 0) return null;
            var buf = new byte[size];
            if (Native.CM_Get_DevNode_Registry_PropertyW(dev, prop, out type, buf, ref size, 0) != 0) return null;
            string s = Encoding.Unicode.GetString(buf, 0, (int)size).TrimEnd('\0');
            return s.Length == 0 ? null : s;
        }
    }
}
