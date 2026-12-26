using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("LoadBar")]
[assembly: AssemblyDescription("CPU, memory and GPU load in the taskbar")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace LoadBar
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool first;
            using (Mutex one = new Mutex(true, @"Local\LoadBar.SingleInstance", out first))
            {
                if (!first) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (App app = new App()) Application.Run(app);
                GC.KeepAlive(one);
            }
        }
    }

    sealed class App : ApplicationContext
    {
        readonly Settings settings = Settings.Load();
        readonly Track[] tracks = { new Track(), new Track(), new Track() };
        readonly Control ui = new Control();
        readonly Sampler sampler = new Sampler();
        readonly StripWindow strip;
        readonly NotifyIcon icon;
        readonly Icon image;
        readonly Stopwatch clock = Stopwatch.StartNew();
        ContextMenuStrip menu;
        DetailPanel panel;
        Snapshot last;
        DateTime panelClosed = DateTime.MinValue;
        int warned;             // metric of the latest notification

        public App()
        {
            ui.CreateControl();
            IntPtr force = ui.Handle;

            image = MakeIcon();
            icon = new NotifyIcon { Icon = image, Text = "LoadBar", Visible = true };
            icon.MouseUp += delegate(object o, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) TogglePanel(0); else if (e.Button == MouseButtons.Right) ShowMenu();
            };

            icon.BalloonTipClicked += delegate { if (panel != null) panel.Close(); OpenPanel(warned); };

            strip = new StripWindow(settings);
            strip.Clicked += TogglePanel;
            strip.MenuRequested += ShowMenu;
            strip.Moved += settings.Save;

            if (Settings.StartsWithWindows) Settings.StartsWithWindows = true;      // refresh the path if the file was moved
            Apply();
            sampler.Sampled += delegate(Snapshot s)
            {
                try { ui.BeginInvoke((Action)delegate { OnSample(s); }); } catch (InvalidOperationException) { }
            };
            sampler.Start();
        }

        IList<Track> Shown { get { return settings.ShowGpu ? tracks : new[] { tracks[0], tracks[1] }; } }

        void Apply()
        {
            sampler.WantGpu = settings.ShowGpu;
            sampler.IntervalMs = settings.Seconds * 1000;
            sampler.Wake();
        }

        void OnSample(Snapshot s)
        {
            last = s;
            double now = clock.Elapsed.TotalSeconds;
            int alert = -1;
            bool almost = false;
            for (int i = 0; i < 3; i++)
            {
                // A busy GPU is normal while gaming or rendering, so it never raises a critical warning.
                if (tracks[i].Add(now, s.Value[i], i != (int)Metric.Gpu)) alert = i;
                if (i != (int)Metric.Gpu && tracks[i].HotSeconds > 20) almost = true;
            }
            // Per-app numbers cost more, so they are read only while the panel is open or a warning is near.
            if (panel != null || almost) WantApps(); else sampler.WantApps = false;

            strip.Update(Shown, Theme.Current());
            icon.Text = Tip(s);
            if (panel != null) panel.Update(s);
            if (alert >= 0 && settings.Notify) Warn(alert, s);
        }

        /// Starts reading per-app numbers right away instead of at the next interval.
        void WantApps()
        {
            if (sampler.WantApps) return;
            sampler.WantApps = true;
            sampler.Wake();
        }

        string Tip(Snapshot s)
        {
            string t = "CPU " + Math.Round(s.Value[0]) + "%  RAM " + Math.Round(s.Value[1]) + "%";
            return settings.ShowGpu && s.Value[2] >= 0 ? t + "  GPU " + Math.Round(s.Value[2]) + "%" : t;
        }

        void Warn(int i, Snapshot s)
        {
            string title = (i == 0 ? "Processor" : "Memory") + " has been above " + Track.CriticalAt + "% for " + Track.SustainSeconds + " seconds";
            string text = "Click to see which apps are using it.";
            if (s.Apps != null && s.Apps.Count > 0)
            {
                AppUsage top = s.Apps[0];
                foreach (AppUsage a in s.Apps) if (a.Get((Metric)i) > top.Get((Metric)i)) top = a;
                text = "Heaviest app: " + top.Name + " (" + top.Exe + ")" + (i == 0 ? ", " + Math.Round(top.Cpu) + "% CPU" : ", " + Math.Round(top.Memory / 1048576.0).ToString("0") + " MB");
            }
            warned = i;
            icon.ShowBalloonTip(5000, title, text, ToolTipIcon.Warning);
        }

        void TogglePanel(int metric)
        {
            if (panel != null) { panel.Close(); return; }
            if ((DateTime.UtcNow - panelClosed).TotalMilliseconds < 250) return;     // this click just closed it
            OpenPanel(metric);
        }

        void OpenPanel(int metric)
        {
            Rectangle at = strip.ScreenBounds, bar = strip.TaskbarBounds;
            if (at.IsEmpty) { at = new Rectangle(Cursor.Position, new Size(1, 1)); bar = at; }

            float scale = strip.Handle != IntPtr.Zero ? strip.DpiScale : Native.Scale(ui.Handle);
            DetailPanel p = new DetailPanel(Shown, Theme.Current(), scale, (Metric)metric);
            p.SettingsRequested += delegate { BuildMenu(); p.ShowSettings(menu); };
            p.MenuNeeded += NewMenu;
            p.FormClosed += delegate { panel = null; panelClosed = DateTime.UtcNow; sampler.WantApps = false; p.Dispose(); };
            panel = p;
            WantApps();
            if (last != null) p.Update(last);
            p.ShowNear(at, bar);
        }

        /// For the strip and the tray icon.
        void ShowMenu()
        {
            BuildMenu();
            menu.Show(Cursor.Position);
            Native.SetForegroundWindow(menu.Handle);        // so that a click elsewhere closes it
        }

        ContextMenuStrip NewMenu()
        {
            if (menu != null) menu.Dispose();
            menu = new ContextMenuStrip();
            if (!Theme.Current().Light) { menu.Renderer = new ToolStripProfessionalRenderer(new DarkMenu()) { RoundedEdges = false }; menu.ForeColor = Color.White; }
            return menu;
        }

        void BuildMenu()
        {
            NewMenu();
            Item("Show GPU", settings.ShowGpu, delegate { settings.ShowGpu = !settings.ShowGpu; if (panel != null) panel.Close(); Changed(); });
            Item("Warn me about sustained load", settings.Notify, delegate { settings.Notify = !settings.Notify; Changed(); });
            Item("Start with Windows", Settings.StartsWithWindows, delegate { Settings.StartsWithWindows = !Settings.StartsWithWindows; });
            menu.Items.Add(new ToolStripSeparator());
            foreach (int n in new[] { 1, 2, 5 })
            {
                int sec = n;
                Item("Update every " + (n == 1 ? "second" : n + " seconds"), settings.Seconds == n, delegate { settings.Seconds = sec; Changed(); });
            }
            menu.Items.Add(new ToolStripSeparator());
            Item("Show in taskbar", !settings.Floating, delegate { settings.Floating = false; Moving(); });
            Item("Show as floating strip", settings.Floating, delegate { settings.Floating = true; Moving(); });
            Item("Reset position", false, delegate { settings.TaskbarOffset = 0; settings.FloatX = int.MinValue; Moving(); });
            menu.Items.Add(new ToolStripSeparator());
            Item("Open Task Manager", false, delegate { Shell.OpenTaskManager(); });
            Item("Exit LoadBar", false, delegate { ExitThread(); });
        }

        void Item(string text, bool on, EventHandler click)
        {
            ToolStripMenuItem i = new ToolStripMenuItem(text, null, click) { Checked = on };
            if (!Theme.Current().Light) i.ForeColor = Color.White;
            menu.Items.Add(i);
        }

        /// The panel is placed next to the strip, so it closes when the strip moves.
        void Moving() { if (panel != null) panel.Close(); Changed(); }

        void Changed()
        {
            settings.Save();
            Apply();
            if (last != null) strip.Update(Shown, Theme.Current());
        }

        static Icon MakeIcon()
        {
            using (Bitmap b = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(b))
                using (Brush blue = new SolidBrush(Color.FromArgb(0x3B, 0x9C, 0xE8)))
                using (Brush amber = new SolidBrush(Color.FromArgb(0xF0, 0xA0, 0x3C)))
                {
                    g.FillRectangle(blue, 3, 17, 7, 12);
                    g.FillRectangle(amber, 13, 4, 7, 25);
                    g.FillRectangle(blue, 23, 11, 7, 18);
                }
                IntPtr h = b.GetHicon();
                try { using (Icon i = Icon.FromHandle(h)) return (Icon)i.Clone(); }
                finally { Native.DestroyIcon(h); }
            }
        }

        protected override void ExitThreadCore()
        {
            sampler.Dispose();
            if (panel != null) panel.Close();
            strip.Close();
            icon.Visible = false; icon.Dispose(); image.Dispose();
            base.ExitThreadCore();
        }

        sealed class DarkMenu : ProfessionalColorTable
        {
            static readonly Color Bg = Color.FromArgb(0x24, 0x28, 0x30), Hi = Color.FromArgb(0x3A, 0x41, 0x4C);
            public override Color ToolStripDropDownBackground { get { return Bg; } }
            public override Color ImageMarginGradientBegin { get { return Bg; } }
            public override Color ImageMarginGradientMiddle { get { return Bg; } }
            public override Color ImageMarginGradientEnd { get { return Bg; } }
            public override Color MenuItemSelected { get { return Hi; } }
            public override Color MenuItemBorder { get { return Hi; } }
            public override Color MenuBorder { get { return Hi; } }
            public override Color SeparatorDark { get { return Hi; } }
            public override Color SeparatorLight { get { return Bg; } }
            public override Color CheckBackground { get { return Color.FromArgb(0x7C, 0xC7, 0xFF); } }
            public override Color CheckSelectedBackground { get { return Color.FromArgb(0x7C, 0xC7, 0xFF); } }
        }
    }
}
