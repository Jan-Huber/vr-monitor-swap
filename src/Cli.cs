using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace VRMonitorSwap
{
    // Command-line helpers for troubleshooting. Nothing here changes your displays.
    static class Cli
    {
        public static int Run(string[] args)
        {
            Native.AttachConsole(-1);
            Console.WriteLine();
            switch (args[0].ToLowerInvariant())
            {
                case "--list": return List();
                case "--validate": return Validate();
                case "--screenshot": return Screenshot(args.Length > 1 ? args[1] : "settings.png");
                default:
                    Console.WriteLine("VRMonitorSwap.exe              run in the tray (normal use)");
                    Console.WriteLine("VRMonitorSwap.exe --list       show monitors (with their IDs) and USB devices");
                    Console.WriteLine("VRMonitorSwap.exe --validate   check that Windows accepts turning off the saved monitors (changes nothing)");
                    return args[0] == "--help" ? 0 : 1;
            }
        }

        static int List()
        {
            Console.WriteLine("Monitors that are on:");
            foreach (var m in Displays.ListActive())
                Console.WriteLine("  {0,-22} {1,-16} {2}x{3} @ {4} Hz at {5},{6}{7}", m.StableId, m.Name, m.Width, m.Height, m.Hz, m.X, m.Y, m.Primary ? "  main" : "");
            Console.WriteLine();
            Console.WriteLine("USB devices:");
            foreach (var d in Devices.ListPresent())
                Console.WriteLine("  {0,-20} {1}", d.Key, d.Name);
            var c = Config.Load();
            Console.WriteLine();
            Console.WriteLine("Settings: headset {0} ({1}), monitors {2}", c.HeadsetKey, c.HeadsetName, string.Join(";", c.Monitors));
            return 0;
        }

        static int Validate()
        {
            var c = Config.Load();
            if (c.Monitors.Count > 0)
            {
                Console.WriteLine("Turning off {0}: {1}", string.Join(";", c.Monitors), Displays.Validate(c.Monitors));
                return 0;
            }
            Console.WriteLine("No monitors saved yet; checking each one on its own:");
            foreach (var m in Displays.ListActive())
                Console.WriteLine("  {0,-22} {1}", m.StableId, Displays.Validate(new[] { m.StableId }));
            return 0;
        }

        // Renders the settings window to a PNG without showing it on screen (used for the README).
        static int Screenshot(string path)
        {
            using (var f = new SettingsForm(Config.Load()))
            {
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-20000, -20000);
                f.ShowInTaskbar = false;
                f.Show();
                Application.DoEvents();
                using (var bmp = new Bitmap(f.Width, f.Height))
                {
                    f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                    bmp.Save(path, ImageFormat.Png);
                }
                Console.WriteLine("saved " + path);
                f.Close();
            }
            return 0;
        }
    }
}
