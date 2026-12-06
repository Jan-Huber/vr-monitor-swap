using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace VRMonitorSwap
{
    // The whole UI: pick the headset, pick the monitors, done.
    class SettingsForm : Form
    {
        public event Action<Config> Saved;

        readonly Config cfg;
        readonly ComboBox headsetBox = new ComboBox();
        readonly Label headsetHint = new Label();
        readonly CheckedListBox monitorList = new CheckedListBox();
        readonly NumericUpDown delayBox = new NumericUpDown();
        readonly CheckBox autostartBox = new CheckBox();
        readonly Label status = new Label();
        readonly Button testButton = new Button();
        readonly Timer testTimer = new Timer();
        bool detecting;

        public SettingsForm(Config current)
        {
            cfg = new Config
            {
                HeadsetKey = current.HeadsetKey, HeadsetName = current.HeadsetName,
                Monitors = new List<string>(current.Monitors), RestoreDelaySec = current.RestoreDelaySec, Paused = current.Paused
            };

            Text = "VR Monitor Swap";
            Font = SystemFonts.MessageBoxFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            Icon = TrayApp.MakeIcon(Color.FromArgb(34, 160, 90));
            int u = Font.Height;                       // layout unit: scales with the system font / DPI
            Padding = new Padding(u);

            var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
            Controls.Add(root);

            // 1. Headset
            root.Controls.Add(Heading("1.  Your VR headset"));
            headsetBox.DropDownStyle = ComboBoxStyle.DropDownList;
            headsetBox.Width = 24 * u;
            var detect = new Button { Text = "Detect...", AutoSize = true };
            detect.Click += (s, e) => StartDetect();
            root.Controls.Add(Row(headsetBox, detect));
            headsetHint.AutoSize = true;
            headsetHint.MaximumSize = new Size(32 * u, 0);
            headsetHint.ForeColor = SystemColors.GrayText;
            headsetHint.Margin = new Padding(3, 0, 3, u);
            root.Controls.Add(headsetHint);

            // 2. Monitors
            root.Controls.Add(Heading("2.  Monitors to turn off while the headset is on"));
            monitorList.CheckOnClick = true;
            monitorList.IntegralHeight = false;
            monitorList.Width = 32 * u;
            monitorList.Height = (int)(5.5 * u);
            root.Controls.Add(monitorList);
            root.Controls.Add(Hint("Pick the ones that leave no room for the headset on the graphics card, usually the highest resolution or refresh rate one.", u));

            // 3. Timing + autostart
            delayBox.Minimum = 0; delayBox.Maximum = 600; delayBox.Width = 4 * u;
            delayBox.Value = Math.Max(0, Math.Min(600, cfg.RestoreDelaySec));
            root.Controls.Add(Row(Text_("Turn them back on"), delayBox, Text_("seconds after the headset turns off")));
            autostartBox.Text = "Start with Windows";
            autostartBox.AutoSize = true;
            autostartBox.Checked = Config.Autostart;
            autostartBox.Margin = new Padding(3, u / 2, 3, u / 2);
            root.Controls.Add(autostartBox);

            // Buttons
            testButton.Text = "Test (5 s)"; testButton.AutoSize = true;
            testButton.Click += (s, e) => RunTest();
            var save = new Button { Text = "Save", AutoSize = true };
            save.Click += (s, e) => DoSave();
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
            cancel.Click += (s, e) => Close();
            AcceptButton = save; CancelButton = cancel;
            status.AutoSize = true; status.ForeColor = SystemColors.GrayText;
            status.Anchor = AnchorStyles.Left; status.MaximumSize = new Size(16 * u, 0);
            var buttons = new TableLayoutPanel { ColumnCount = 4, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, u / 2, 0, 0) };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            buttons.Controls.Add(status); buttons.Controls.Add(testButton); buttons.Controls.Add(save); buttons.Controls.Add(cancel);
            root.Controls.Add(buttons);

            testTimer.Interval = 5000;
            testTimer.Tick += (s, e) => { testTimer.Stop(); string err = Displays.Restore(); status.Text = err ?? "Test done."; testButton.Enabled = true; };

            RefreshHeadsets(cfg.HeadsetKey);
            RefreshMonitors();
            FormClosed += (s, e) => { if (testTimer.Enabled) { testTimer.Stop(); Displays.Restore(); } };
        }

        static Label Heading(string text)
        {
            var l = new Label { Text = text, AutoSize = true };
            l.Font = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold);
            l.Margin = new Padding(3, 0, 3, 3);
            return l;
        }

        static Label Hint(string text, int u)
        {
            return new Label { Text = text, AutoSize = true, MaximumSize = new Size(32 * u, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(3, 3, 3, u) };
        }

        static Label Text_(string text) { return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) }; }

        static FlowLayoutPanel Row(params Control[] controls)
        {
            var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            p.Controls.AddRange(controls);
            return p;
        }

        void RefreshHeadsets(string select)
        {
            headsetBox.Items.Clear();
            var devices = Devices.ListPresent();
            if (!string.IsNullOrEmpty(select) && !devices.Any(d => d.Key == select))
                devices.Insert(0, new UsbDevice { Key = select, Name = (cfg.HeadsetName.Length > 0 ? cfg.HeadsetName : "Saved headset") + "  [off]" });
            foreach (var d in devices) headsetBox.Items.Add(d);
            var sel = devices.FirstOrDefault(d => d.Key == select);
            if (sel != null) headsetBox.SelectedItem = sel;
            if (!detecting)
                headsetHint.Text = sel == null
                    ? "Turn your headset on so it shows up here, or click Detect and then turn it on."
                    : "Plugged-in USB devices. The headset is matched by its USB ID, on any port.";
        }

        void RefreshMonitors()
        {
            monitorList.Items.Clear();
            var active = Displays.ListActive();
            foreach (var m in active) monitorList.Items.Add(m, cfg.Monitors.Contains(m.StableId));
            // Selected monitors that are off right now (for example because VR is on) still show up.
            foreach (var id in cfg.Monitors.Where(id => !active.Any(m => m.StableId == id)))
                monitorList.Items.Add(new MonitorInfo { StableId = id, Name = id, Active = false }, true);
        }

        void StartDetect()
        {
            detecting = true;
            headsetHint.ForeColor = Color.FromArgb(34, 140, 80);
            headsetHint.Text = "Waiting... turn your headset on now (or unplug it and plug it back in).";
        }

        // Called by the tray app for every USB arrival / removal.
        public void OnUsbChange(string devicePath, bool arrived)
        {
            string key = Devices.KeyFromId(devicePath);
            var current = headsetBox.SelectedItem as UsbDevice;
            if (detecting && arrived && key != null)
            {
                detecting = false;
                RefreshHeadsets(key);
                var d = headsetBox.SelectedItem as UsbDevice;
                headsetHint.ForeColor = SystemColors.GrayText;
                headsetHint.Text = "Found: " + (d != null ? d.Name : key) + ". If that's not your headset, click Detect again.";
                return;
            }
            RefreshHeadsets(current != null ? current.Key : cfg.HeadsetKey);
        }

        List<string> CheckedIds()
        {
            return monitorList.CheckedItems.Cast<MonitorInfo>().Select(m => m.StableId).ToList();
        }

        string CheckChoice()
        {
            var ids = CheckedIds();
            if (ids.Count == 0) return "Pick at least one monitor to turn off.";
            var activeIds = monitorList.Items.Cast<MonitorInfo>().Where(m => m.Active).Select(m => m.StableId).ToList();
            if (activeIds.Count > 0 && activeIds.All(ids.Contains)) return "Leave at least one monitor on.";
            return null;
        }

        void RunTest()
        {
            string problem = CheckChoice();
            if (problem != null) { status.Text = problem; return; }
            if (Displays.HasSnapshot) { status.Text = "Monitors are already off (VR mode)."; return; }
            string err = Displays.TurnOff(CheckedIds());
            if (err != null) { status.Text = "Can't: " + err; return; }
            testButton.Enabled = false;
            status.Text = "Off. Back on in 5 s...";
            testTimer.Start();
        }

        void DoSave()
        {
            var dev = headsetBox.SelectedItem as UsbDevice;
            if (dev == null) { status.Text = "Pick your headset first."; return; }
            string problem = CheckChoice();
            if (problem != null) { status.Text = problem; return; }

            cfg.HeadsetKey = dev.Key;
            cfg.HeadsetName = dev.Name.Replace("  [off]", "");
            cfg.Monitors = CheckedIds();
            cfg.RestoreDelaySec = (int)delayBox.Value;
            try
            {
                cfg.Save();
                if (autostartBox.Checked != Config.Autostart) Config.Autostart = autostartBox.Checked;
            }
            catch (Exception ex) { status.Text = "Could not save: " + ex.Message; return; }
            if (Saved != null) Saved(cfg);
            Close();
        }
    }
}
