using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using Microsoft.Win32;

namespace LoadBar
{
    enum Level { Calm, High, Critical }

    /// Last 60 seconds and the warning level of one metric.
    sealed class Track
    {
        public const double HighAt = 80, CriticalAt = 92, SustainSeconds = 30;
        public readonly Queue<KeyValuePair<double, double>> Points = new Queue<KeyValuePair<double, double>>();
        public double Current = -1;
        public double Now;
        public Level Level = Level.Calm;
        double since = -1;
        bool notified;
        public double HotSeconds { get { return since < 0 ? 0 : Now - since; } }

        /// Returns true once, when a critical episode starts.
        public bool Add(double t, double v, bool canBeCritical)
        {
            if (t - Now > 15) { since = -1; Points.Clear(); }   // computer was asleep
            Now = t; Current = v;
            if (v < 0) { Points.Clear(); Level = Level.Calm; since = -1; return false; }
            Points.Enqueue(new KeyValuePair<double, double>(t, v));
            while (Points.Count > 2 && t - Points.Peek().Key > 61) Points.Dequeue();

            if (v >= CriticalAt) { if (since < 0) since = t; }
            else if (Level != Level.Critical || v < CriticalAt - 4) since = -1;

            if (canBeCritical && since >= 0 && t - since >= SustainSeconds) Level = Level.Critical;
            else if (v >= HighAt || (Level != Level.Calm && v >= HighAt - 4)) Level = Level.High;
            else Level = Level.Calm;

            if (Level == Level.Calm) notified = false;
            if (Level == Level.Critical && !notified) { notified = true; return true; }
            return false;
        }

        public PointF[] Line(RectangleF r)
        {
            List<PointF> pts = new List<PointF>();
            foreach (KeyValuePair<double, double> p in Points)
            {
                float x = r.Right - (float)((Now - p.Key) / 60 * r.Width);
                if (x >= r.Left - 0.5f) pts.Add(new PointF(x, r.Bottom - (float)(p.Value / 100 * r.Height)));
            }
            return pts.ToArray();
        }
    }

    sealed class Theme
    {
        public Color Text, Label, Muted, High, CriticalFill, CriticalText, Hover, Panel, Line, Accent, Capsule, CapsuleBorder;
        public bool Light;

        static readonly Theme Dark = new Theme
        {
            Text = Color.White, Label = C(0xC3CAD4), Muted = C(0xAAB4C2), High = C(0xFFC06A),
            CriticalFill = C(0xFF9D8F), CriticalText = C(0x3A0B07), Hover = Color.FromArgb(28, 255, 255, 255),
            Panel = C(0x242830), Line = C(0x3A414C), Accent = C(0x7CC7FF), Capsule = C(0x2A303B), CapsuleBorder = C(0x566072)
        };
        static readonly Theme Bright = new Theme
        {
            Light = true,
            Text = C(0x1A1F27), Label = C(0x4A5361), Muted = C(0x5B6676), High = C(0x8A4A00),
            CriticalFill = C(0xB3261E), CriticalText = Color.White, Hover = Color.FromArgb(120, 255, 255, 255),
            Panel = C(0xF7F8FA), Line = C(0xD5DAE1), Accent = C(0x0A62A8), Capsule = C(0xF7F8FA), CapsuleBorder = C(0xB4BCC8)
        };
        static Color C(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }

        public static Theme Current()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object v = k == null ? null : k.GetValue("SystemUsesLightTheme");
                return v is int && (int)v == 1 ? Bright : Dark;
            }
        }
        public static Theme For(bool light) { return light ? Bright : Dark; }

        static string family;
        public static Font Font(float px, bool bold)
        {
            if (family == null)
            {
                family = "Segoe UI";
                using (Font f = new Font("Segoe UI Variable Text", 12)) if (f.Name == "Segoe UI Variable Text") family = f.Name;
            }
            return new Font(family, px, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }
    }

    sealed class Settings
    {
        public bool ShowGpu = true, Notify = true, Floating;
        public int Seconds = 1, TaskbarOffset, FloatX = int.MinValue, FloatY;

        static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LoadBar", "settings.ini"); }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                foreach (string line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('='), v;
                    if (eq < 1 || !int.TryParse(line.Substring(eq + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v)) continue;
                    switch (line.Substring(0, eq))
                    {
                        case "gpu": s.ShowGpu = v != 0; break;
                        case "notify": s.Notify = v != 0; break;
                        case "floating": s.Floating = v != 0; break;
                        case "seconds": s.Seconds = v == 2 || v == 5 ? v : 1; break;
                        case "offset": s.TaskbarOffset = v; break;
                        case "x": s.FloatX = v; break;
                        case "y": s.FloatY = v; break;
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, string.Format(CultureInfo.InvariantCulture,
                    "gpu={0}\r\nnotify={1}\r\nfloating={2}\r\nseconds={3}\r\noffset={4}\r\nx={5}\r\ny={6}\r\n",
                    ShowGpu ? 1 : 0, Notify ? 1 : 0, Floating ? 1 : 0, Seconds, TaskbarOffset, FloatX, FloatY));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static bool StartsWithWindows
        {
            get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("LoadBar") != null; }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue("LoadBar", "\"" + System.Windows.Forms.Application.ExecutablePath + "\"");
                    else k.DeleteValue("LoadBar", false);
            }
        }
    }

    static class Shell
    {
        public static void OpenTaskManager()
        {
            try { Process p = Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); if (p != null) p.Dispose(); }
            catch (Exception) { }       // the user may cancel the elevation prompt
        }

        public static void ShowFile(string path)
        {
            try { Process p = Process.Start("explorer.exe", "/select,\"" + path + "\""); if (p != null) p.Dispose(); }
            catch (Exception) { }
        }

        /// Sends only the file or service name to the search engine.
        public static void SearchWeb(string what)
        {
            try
            {
                Process p = Process.Start(new ProcessStartInfo("https://www.google.com/search?q=" + Uri.EscapeDataString("what is " + what + " windows")) { UseShellExecute = true });
                if (p != null) p.Dispose();
            }
            catch (Exception) { }
        }
    }
}
