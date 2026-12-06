using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("VR Monitor Swap")]
[assembly: System.Reflection.AssemblyProduct("VR Monitor Swap")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace VRMonitorSwap
{
    static class Program
    {
        public static readonly uint ShowSettingsMsg = Native.RegisterWindowMessage("VRMonitorSwap.ShowSettings");

        [STAThread]
        static int Main(string[] args)
        {
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (args.Length > 0) return Cli.Run(args);

            bool first;
            using (var mutex = new Mutex(true, "VRMonitorSwap.SingleInstance", out first))
            {
                if (!first)
                {
                    // Already running in the tray: ask it to open its settings instead.
                    Native.PostMessage(Native.HWND_BROADCAST, ShowSettingsMsg, IntPtr.Zero, IntPtr.Zero);
                    return 0;
                }
                Application.Run(new TrayApp());
            }
            return 0;
        }
    }

    // Lives in the tray. Turns the chosen monitors off when the headset shows up on USB,
    // and back on a few seconds after it disappears. Waits on Windows device events, no polling.
    class TrayApp : ApplicationContext
    {
        Config cfg = Config.Load();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly EventWindow events;
        readonly System.Windows.Forms.Timer restoreTimer = new System.Windows.Forms.Timer();
        readonly ToolStripMenuItem statusItem, pausedItem;
        SettingsForm settings;
        bool monitorsOff;
        Icon iconIdle, iconActive;

        public TrayApp()
        {
            iconIdle = MakeIcon(Color.FromArgb(120, 120, 120));
            iconActive = MakeIcon(Color.FromArgb(34, 160, 90));

            statusItem = new ToolStripMenuItem("") { Enabled = false };
            pausedItem = new ToolStripMenuItem("Paused", null, (s, e) => { cfg.Paused = !cfg.Paused; cfg.Save(); Log(cfg.Paused ? "paused" : "resumed"); Check(); });
            var menu = new ContextMenuStrip();
            menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Settings...", null, (s, e) => ShowSettings());
            menu.Items.Add("Turn monitors off now", null, (s, e) => { TurnOff("manual"); });
            menu.Items.Add("Turn monitors back on now", null, (s, e) => { Restore("manual"); });
            menu.Items.Add(pausedItem);
            menu.Items.Add("Open log", null, (s, e) => { try { System.Diagnostics.Process.Start("notepad.exe", "\"" + Config.LogFile + "\""); } catch { } });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, e) => ExitThread());
            menu.Opening += (s, e) => UpdateUi();

            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (s, e) => ShowSettings();
            tray.Visible = true;

            restoreTimer.Tick += (s, e) => { restoreTimer.Stop(); if (!HeadsetPresent()) Restore("headset off for " + cfg.RestoreDelaySec + " s"); };

            events = new EventWindow(this);
            Log("started" + (cfg.IsComplete ? ", headset " + cfg.HeadsetKey + ", monitors " + string.Join(";", cfg.Monitors) : ", not set up yet"));

            // Crash or forced exit last time while monitors were off: bring them back unless VR is still on.
            if (Config.MonitorsOffFlag && !HeadsetPresent())
            {
                Log("monitors were left off last time, restoring");
                monitorsOff = true;
                Restore("left off last time");
            }
            Check();
            UpdateUi();
            if (!cfg.IsComplete) ShowSettings();
        }

        bool HeadsetPresent() { return Devices.IsPresent(cfg.HeadsetKey); }

        // Called on every USB arrival/removal that matches the headset, and after settings change.
        public void Check()
        {
            if (cfg.Paused || !cfg.IsComplete) { UpdateUi(); return; }
            if (HeadsetPresent())
            {
                restoreTimer.Stop();
                if (!monitorsOff) TurnOff("headset on");
            }
            else if (monitorsOff && !restoreTimer.Enabled)
            {
                Log("headset off, turning monitors back on in " + cfg.RestoreDelaySec + " s unless it comes back");
                restoreTimer.Interval = Math.Max(1, cfg.RestoreDelaySec) * 1000;
                restoreTimer.Start();
            }
            UpdateUi();
        }

        public void OnUsbChange(string devicePath, bool arrived)
        {
            if (settings != null && !settings.IsDisposed) settings.OnUsbChange(devicePath, arrived);
            if (Devices.KeyFromId(devicePath) == cfg.HeadsetKey)
            {
                Log("headset " + (arrived ? "connected" : "disconnected"));
                Check();
            }
        }

        void TurnOff(string why)
        {
            if (cfg.Monitors.Count == 0) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string err = Displays.TurnOff(cfg.Monitors);
            if (err == null)
            {
                monitorsOff = true;
                Config.MonitorsOffFlag = true;
                Log("monitors off (" + why + ") in " + sw.ElapsedMilliseconds + " ms");
            }
            else Log("could not turn monitors off (" + why + "): " + err);
            UpdateUi();
        }

        void Restore(string why)
        {
            restoreTimer.Stop();
            if (!monitorsOff && !Displays.HasSnapshot) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string err = Displays.Restore();
            monitorsOff = false;
            Config.MonitorsOffFlag = false;
            Log(err == null ? "monitors back on (" + why + ") in " + sw.ElapsedMilliseconds + " ms" : "restore problem: " + err);
            if (err != null) tray.ShowBalloonTip(8000, "VR Monitor Swap", err, ToolTipIcon.Warning);
            UpdateUi();
        }

        public void ShowSettings()
        {
            if (settings != null && !settings.IsDisposed) { settings.Activate(); return; }
            settings = new SettingsForm(cfg);
            settings.Saved += c => { cfg = c; Log("settings saved: headset " + c.HeadsetKey + ", monitors " + string.Join(";", c.Monitors)); Check(); };
            settings.Show();
            settings.Activate();
        }

        void UpdateUi()
        {
            string status;
            if (!cfg.IsComplete) status = "Not set up yet";
            else if (cfg.Paused) status = "Paused";
            else if (monitorsOff) status = restoreTimer.Enabled ? "Headset off, monitors back on soon" : "VR mode: monitors off";
            else status = "Waiting for " + (cfg.HeadsetName.Length > 0 ? cfg.HeadsetName : "headset");
            statusItem.Text = status;
            pausedItem.Checked = cfg.Paused;
            tray.Icon = monitorsOff ? iconActive : iconIdle;
            string tip = "VR Monitor Swap: " + status;
            tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        }

        protected override void ExitThreadCore()
        {
            if (monitorsOff) Restore("exit");
            Log("exit");
            tray.Visible = false;
            tray.Dispose();
            events.DestroyHandle();
            if (settings != null && !settings.IsDisposed) settings.Close();
            base.ExitThreadCore();
        }

        static void Log(string m) { Config.Log(m); }

        // A small headset-shaped icon, drawn at the size Windows wants for the tray.
        public static Icon MakeIcon(Color color)
        {
            int s = SystemInformation.SmallIconSize.Width;
            using (var bmp = new Bitmap(s, s))
            {
                using (var g = Graphics.FromImage(bmp))
                using (var b = new SolidBrush(color))
                using (var hole = new SolidBrush(Color.White))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float w = s, h = s * 0.62f, y = (s - h) / 2f, r = h * 0.45f;
                    using (var path = new GraphicsPath())
                    {
                        path.AddArc(0, y, r * 2, r * 2, 180, 90);
                        path.AddArc(w - r * 2 - 1, y, r * 2, r * 2, 270, 90);
                        path.AddArc(w - r * 2 - 1, y + h - r * 2 - 1, r * 2, r * 2, 0, 90);
                        path.AddArc(0, y + h - r * 2 - 1, r * 2, r * 2, 90, 90);
                        path.CloseFigure();
                        g.FillPath(b, path);
                    }
                    float lens = h * 0.46f;
                    g.FillEllipse(hole, w * 0.27f - lens / 2, y + h / 2 - lens / 2, lens, lens);
                    g.FillEllipse(hole, w * 0.73f - lens / 2, y + h / 2 - lens / 2, lens, lens);
                }
                IntPtr hIcon = bmp.GetHicon();
                var icon = (Icon)Icon.FromHandle(hIcon).Clone();
                Native.DestroyIcon(hIcon);
                return icon;
            }
        }
    }

    // Hidden window that receives USB arrival/removal messages and the "show settings" message.
    class EventWindow : NativeWindow
    {
        readonly TrayApp app;
        readonly IntPtr notifyHandle;

        public EventWindow(TrayApp app)
        {
            this.app = app;
            CreateHandle(new CreateParams());
            notifyHandle = Native.RegisterUsbNotifications(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_DEVICECHANGE)
            {
                int ev = m.WParam.ToInt32();
                if (ev == Native.DBT_DEVICEARRIVAL || ev == Native.DBT_DEVICEREMOVECOMPLETE)
                {
                    string name = Native.DeviceInterfaceName(m.LParam);
                    if (name != null) app.OnUsbChange(name, ev == Native.DBT_DEVICEARRIVAL);
                }
            }
            else if ((uint)m.Msg == Program.ShowSettingsMsg)
            {
                app.ShowSettings();
            }
            base.WndProc(ref m);
        }

        public override void DestroyHandle()
        {
            if (notifyHandle != IntPtr.Zero) Native.UnregisterDeviceNotification(notifyHandle);
            base.DestroyHandle();
        }
    }
}
