using System;
using System.Runtime.InteropServices;
using System.Text;

namespace VRMonitorSwap
{
    // Win32 declarations. Everything here ships with Windows; nothing to install.
    static class Native
    {
        // ---- Display configuration (user32) ------------------------------------------------------
        [StructLayout(LayoutKind.Sequential)] public struct LUID { public uint Low; public int High; }
        [StructLayout(LayoutKind.Sequential)] public struct RATIONAL { public uint Num; public uint Den; }

        [StructLayout(LayoutKind.Sequential)]
        public struct SOURCE_INFO { public LUID adapterId; public uint id; public uint modeInfoIdx; public uint statusFlags; }

        [StructLayout(LayoutKind.Sequential)]
        public struct TARGET_INFO
        {
            public LUID adapterId; public uint id; public uint modeInfoIdx; public uint outputTechnology; public uint rotation;
            public uint scaling; public RATIONAL refreshRate; public uint scanLineOrdering; public int targetAvailable; public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PATH_INFO { public SOURCE_INFO source; public TARGET_INFO target; public uint flags; }

        [StructLayout(LayoutKind.Sequential)] public struct REGION { public uint cx; public uint cy; }

        [StructLayout(LayoutKind.Sequential)]
        public struct VIDEO_SIGNAL_INFO
        {
            public ulong pixelRate; public RATIONAL hSyncFreq; public RATIONAL vSyncFreq; public REGION activeSize; public REGION totalSize;
            public uint videoStandard; public uint scanLineOrdering;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SOURCE_MODE { public uint width; public uint height; public uint pixelFormat; public int x; public int y; }

        [StructLayout(LayoutKind.Explicit)]
        public struct MODE_INFO
        {
            [FieldOffset(0)] public uint infoType;
            [FieldOffset(4)] public uint id;
            [FieldOffset(8)] public LUID adapterId;
            [FieldOffset(16)] public VIDEO_SIGNAL_INFO targetMode;
            [FieldOffset(16)] public SOURCE_MODE sourceMode;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct TARGET_NAME
        {
            public uint type; public uint size; public LUID adapterId; public uint id;
            public uint flags; public uint outputTechnology; public ushort edidManufactureId; public ushort edidProductCodeId; public uint connectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string friendlyName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string devicePath;
        }

        public const uint QDC_ALL_PATHS = 0x1, QDC_ONLY_ACTIVE_PATHS = 0x2;
        public const uint SDC_USE_DATABASE_CURRENT = 0xF, SDC_USE_SUPPLIED = 0x20, SDC_VALIDATE = 0x40, SDC_APPLY = 0x80, SDC_ALLOW_CHANGES = 0x400;
        public const uint MODE_SOURCE = 1, MODE_TARGET = 2;
        public const uint INVALID_IDX = 0xFFFFFFFF;

        [DllImport("user32.dll")] public static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);
        [DllImport("user32.dll")] public static extern int QueryDisplayConfig(uint flags, ref uint numPaths, [Out] PATH_INFO[] paths, ref uint numModes, [Out] MODE_INFO[] modes, IntPtr topologyId);
        [DllImport("user32.dll")] public static extern int SetDisplayConfig(uint numPaths, [In] PATH_INFO[] paths, uint numModes, [In] MODE_INFO[] modes, uint flags);
        [DllImport("user32.dll")] public static extern int DisplayConfigGetDeviceInfo(ref TARGET_NAME req);

        // ---- Device manager (cfgmgr32) -----------------------------------------------------------
        [StructLayout(LayoutKind.Sequential)] public struct DEVPROPKEY { public Guid fmtid; public uint pid; }

        public const uint CM_GETIDLIST_FILTER_ENUMERATOR = 0x1, CM_GETIDLIST_FILTER_PRESENT = 0x100;
        public const uint CM_DRP_DEVICEDESC = 0x1, CM_DRP_FRIENDLYNAME = 0xD;

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] public static extern int CM_Get_Device_ID_List_SizeW(out uint len, string filter, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] public static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint len, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] public static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] public static extern int CM_Get_DevNode_PropertyW(uint devInst, ref DEVPROPKEY key, out uint type, [Out] byte[] buffer, ref uint size, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] public static extern int CM_Get_DevNode_Registry_PropertyW(uint devInst, uint prop, out uint type, [Out] byte[] buffer, ref uint size, uint flags);
        [DllImport("cfgmgr32.dll")] public static extern int CM_Get_Child(out uint child, uint devInst, uint flags);
        [DllImport("cfgmgr32.dll")] public static extern int CM_Get_Sibling(out uint sibling, uint devInst, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] public static extern int CM_Get_Device_IDW(uint devInst, StringBuilder buffer, int len, uint flags);

        // ---- Device notifications ----------------------------------------------------------------
        public const int WM_DEVICECHANGE = 0x219, DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVECOMPLETE = 0x8004, DBT_DEVTYP_DEVICEINTERFACE = 5;
        public static readonly Guid GUID_DEVINTERFACE_USB_DEVICE = new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED");

        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr RegisterDeviceNotification(IntPtr recipient, IntPtr filter, uint flags);
        [DllImport("user32.dll")] public static extern bool UnregisterDeviceNotification(IntPtr handle);

        // Registers hwnd for USB device arrival/removal messages. Returns the handle to unregister later.
        public static IntPtr RegisterUsbNotifications(IntPtr hwnd)
        {
            // DEV_BROADCAST_DEVICEINTERFACE: size, devicetype, reserved, classguid, name[1]
            int size = 4 + 4 + 4 + 16 + 4;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                for (int i = 0; i < size; i++) Marshal.WriteByte(buf, i, 0);
                Marshal.WriteInt32(buf, 0, size);
                Marshal.WriteInt32(buf, 4, DBT_DEVTYP_DEVICEINTERFACE);
                Marshal.Copy(GUID_DEVINTERFACE_USB_DEVICE.ToByteArray(), 0, new IntPtr(buf.ToInt64() + 12), 16);
                return RegisterDeviceNotification(hwnd, buf, 0);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        // Reads the device path (\\?\USB#VID_...#...#{guid}) out of a WM_DEVICECHANGE lParam, or null.
        public static string DeviceInterfaceName(IntPtr lParam)
        {
            if (lParam == IntPtr.Zero || Marshal.ReadInt32(lParam, 4) != DBT_DEVTYP_DEVICEINTERFACE) return null;
            return Marshal.PtrToStringUni(new IntPtr(lParam.ToInt64() + 28));
        }

        // ---- Misc --------------------------------------------------------------------------------
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("kernel32.dll")] public static extern bool AttachConsole(int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr handle);
        public static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);
    }
}
