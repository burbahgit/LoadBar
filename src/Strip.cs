using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace LoadBar
{
    static class StripRenderer
    {
        const int Cell = 74, Gap = 16, Pad = 10;
        static readonly string[] Labels = { "CPU", "RAM", "GPU" };

        public static int Width(int cells, float s, bool floating)
        {
            return (int)Math.Round((cells * Cell + (cells - 1) * Gap + 2 * (floating ? Pad + 6 : Pad)) * s);
        }

        /// Which metric is under x.
        public static int HitTest(int x, int width, int cells)
        {
            return Math.Max(0, Math.Min(cells - 1, x * cells / Math.Max(1, width)));
        }

        public static Bitmap Render(IList<Track> tracks, int height, float s, Theme t, bool hover, bool floating)
        {
            int w = Width(tracks.Count, s, floating);
            Bitmap bmp = new Bitmap(w, height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            using (Font small = Theme.Font(11 * s, false))
            using (Font big = Theme.Font(14 * s, true))
            using (StringFormat left = new StringFormat(StringFormat.GenericTypographic))
            using (StringFormat right = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Far })
            {
                // Nearly invisible, but keeps the whole strip clickable.
                g.Clear(floating ? Color.Transparent : Color.FromArgb(1, t.Light ? Color.White : Color.Black));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                RectangleF all = new RectangleF(0.5f, 0.5f, w - 1, height - 1);
                if (floating)
                    using (GraphicsPath p = Round(all, 8 * s))
                    using (Brush b = new SolidBrush(t.Capsule))
                    using (Pen pen = new Pen(t.CapsuleBorder)) { g.FillPath(b, p); g.DrawPath(pen, p); }
                if (hover)
                    using (GraphicsPath p = Round(all, (floating ? 8 : 4) * s))
                    using (Brush b = new SolidBrush(t.Hover)) g.FillPath(b, p);

                float content = 36 * s, top = (height - content) / 2;
                for (int i = 0; i < tracks.Count; i++)
                {
                    Track k = tracks[i];
                    float x = ((floating ? Pad + 6 : Pad) + i * (Cell + Gap)) * s, cw = Cell * s;
                    Color label = t.Label, value = t.Text, line = t.Muted;
                    if (k.Level == Level.High) value = line = t.High;
                    if (k.Level == Level.Critical)
                    {
                        label = value = line = t.CriticalText;
                        using (GraphicsPath p = Round(new RectangleF(x - 7 * s, top - 2 * s, cw + 14 * s, content + 4 * s), 4 * s))
                        using (Brush b = new SolidBrush(t.CriticalFill)) g.FillPath(b, p);
                    }
                    string text = k.Current < 0 ? "–" : (int)Math.Round(k.Current) + "%";
                    float baseY = top + 15 * s;
                    using (Brush b = new SolidBrush(label)) g.DrawString(Labels[i], small, b, x, baseY - Ascent(small), left);
                    using (Brush b = new SolidBrush(value)) g.DrawString(text, big, b, new RectangleF(x, baseY - Ascent(big), cw, 24 * s), right);

                    PointF[] pts = k.Line(new RectangleF(x, top + 21 * s, cw, 13 * s));
                    if (pts.Length > 1)
                        using (Pen pen = new Pen(line, 1.5f * s) { LineJoin = LineJoin.Round }) g.DrawLines(pen, pts);
                }
            }
            return bmp;
        }

        public static float Ascent(Font f)
        {
            FontFamily fam = f.FontFamily;
            return f.Size * fam.GetCellAscent(f.Style) / fam.GetEmHeight(f.Style);
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            float d = radius * 2;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// The strip itself: a child window of the taskbar, or a small window that stays on top.
    sealed class StripWindow : NativeWindow
    {
        public event Action<int> Clicked;
        public event Action MenuRequested;
        public event Action Moved;

        readonly Settings settings;
        IList<Track> tracks;
        Theme theme;
        IntPtr taskbar;
        bool hover, pressed, dragging;
        Point pressAt; int startOffset, startX, startY;
        int width, height, missing;

        public bool Floating { get; private set; }

        public StripWindow(Settings s) { settings = s; }

        public Rectangle ScreenBounds
        {
            get
            {
                Native.RECT r;
                return Handle != IntPtr.Zero && Native.GetWindowRect(Handle, out r) ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : Rectangle.Empty;
            }
        }

        public Rectangle TaskbarBounds
        {
            get
            {
                Native.RECT r;
                return !Floating && Native.GetWindowRect(taskbar, out r) ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : ScreenBounds;
            }
        }

        public float DpiScale { get { return Native.Scale(Floating || taskbar == IntPtr.Zero ? Handle : taskbar); } }

        public void Update(IList<Track> list, Theme t)
        {
            tracks = list; theme = t;
            Ensure();
            if (Handle != IntPtr.Zero) { Draw(); if (!dragging) Place(); }
        }

        /// Creates the window, and recreates it after Explorer restarts (which destroys child windows).
        void Ensure()
        {
            IntPtr bar = Native.FindWindow("Shell_TrayWnd", null);
            bool wantFloat = settings.Floating;
            if (!wantFloat && bar == IntPtr.Zero)
            {
                missing++;
                if (missing < 10 && Handle == IntPtr.Zero) return;      // Explorer is probably restarting
                wantFloat = true;
            }
            else missing = 0;

            bool ok = Handle != IntPtr.Zero && Native.IsWindow(Handle) && Floating == wantFloat && (wantFloat || bar == taskbar);
            if (ok) return;
            Close();
            taskbar = bar;
            Create();
            if (!wantFloat && !Embed()) wantFloat = true;
            Floating = wantFloat;
        }

        void Create()
        {
            CreateParams cp = new CreateParams();
            cp.Caption = "LoadBar";
            cp.Style = Native.WS_POPUP | Native.WS_CLIPSIBLINGS;
            cp.ExStyle = Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            cp.Width = cp.Height = 1;
            CreateHandle(cp);
        }

        bool Embed()
        {
            long style = Native.GetWindowLongPtr(Handle, Native.GWL_STYLE).ToInt64();
            style = (style & ~0x80000000L) | Native.WS_CHILD;
            Native.SetWindowLongPtr(Handle, Native.GWL_STYLE, new IntPtr(style));
            Native.SetParent(Handle, taskbar);
            if (Native.GetAncestor(Handle, 1) == taskbar) return true;
            Close();
            Create();
            return false;
        }

        public void Close()
        {
            hover = pressed = dragging = false;
            if (Handle != IntPtr.Zero) DestroyHandle();
        }

        void Draw()
        {
            float s = DpiScale;
            Native.RECT bar;
            height = Floating || !Native.GetWindowRect(taskbar, out bar)
                ? (int)Math.Round(48 * s)
                : Math.Max(20, Math.Min(bar.Height - 2, (int)Math.Round(44 * s)));

            using (Bitmap bmp = StripRenderer.Render(tracks, height, s, theme, hover, Floating))
            {
                width = bmp.Width;
                IntPtr screen = Native.GetDC(IntPtr.Zero), mem = Native.CreateCompatibleDC(screen);
                IntPtr hb = bmp.GetHbitmap(Color.FromArgb(0)), old = Native.SelectObject(mem, hb);
                Native.SIZE size = new Native.SIZE { W = bmp.Width, H = bmp.Height };
                Native.POINT zero = new Native.POINT();
                Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION { Alpha = 255, Format = 1 };
                Native.UpdateLayeredWindow(Handle, screen, IntPtr.Zero, ref size, mem, ref zero, 0, ref blend, 2);
                Native.SelectObject(mem, old);
                Native.DeleteObject(hb); Native.DeleteDC(mem); Native.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        void Place()
        {
            const uint flags = Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW;
            if (Floating)
            {
                Point p = new Point(settings.FloatX, settings.FloatY);
                Rectangle area = Screen.PrimaryScreen.WorkingArea;
                bool visible = false;
                if (settings.FloatX != int.MinValue)
                    foreach (Screen sc in Screen.AllScreens)
                        if (sc.Bounds.Contains(p.X + width / 2, p.Y + height / 2)) visible = true;
                if (!visible) p = new Point(area.Right - width - 16, area.Top + 16);
                Native.SetWindowPos(Handle, Native.HWND_TOPMOST, p.X, p.Y, width, height, flags);
                return;
            }
            Native.RECT bar;
            if (!Native.GetWindowRect(taskbar, out bar)) return;
            Native.SetWindowPos(Handle, Native.HWND_TOP, TaskbarX(bar), (bar.Height - height + 1) / 2, width, height, flags | Native.SWP_ASYNC);
        }

        /// Where the strip sits without any user offset: just left of the notification area.
        int DefaultX(Native.RECT bar)
        {
            Native.RECT tray;
            IntPtr notify = Native.FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
            bool found = notify != IntPtr.Zero && Native.GetWindowRect(notify, out tray) && tray.Width > 0 && tray.Left > bar.Left;
            if (!found) return bar.Width - (int)(226 * DpiScale) - width;
            Native.GetWindowRect(notify, out tray);
            return tray.Left - bar.Left - width - (int)(6 * DpiScale);
        }

        int TaskbarX(Native.RECT bar)
        {
            return Math.Max(0, Math.Min(bar.Width - width, DefaultX(bar) + settings.TaskbarOffset));
        }

        void Drag()
        {
            Point c = Cursor.Position;
            if (!dragging && Math.Abs(c.X - pressAt.X) + Math.Abs(c.Y - pressAt.Y) < 6) return;
            dragging = true;
            if (Floating) { settings.FloatX = startX + c.X - pressAt.X; settings.FloatY = startY + c.Y - pressAt.Y; }
            else settings.TaskbarOffset = startOffset + c.X - pressAt.X;
            Place();
        }

        /// Keeps the stored offset equal to what is shown, so dragging past an end leaves no dead zone.
        void ClampOffset()
        {
            Native.RECT bar;
            if (Floating || !Native.GetWindowRect(taskbar, out bar)) return;
            settings.TaskbarOffset = TaskbarX(bar) - DefaultX(bar);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x21: m.Result = new IntPtr(3); return;                     // WM_MOUSEACTIVATE: never take focus
                case 0x20: Cursor.Current = Cursors.Arrow; m.Result = new IntPtr(1); return;
                case 0x201:                                                     // left button down
                    pressed = true; dragging = false; pressAt = Cursor.Position;
                    startOffset = settings.TaskbarOffset;
                    Rectangle b = ScreenBounds; startX = b.X; startY = b.Y;
                    Native.SetCapture(Handle);
                    return;
                case 0x200:                                                     // mouse move
                    if (!hover)
                    {
                        hover = true;
                        Native.TRACKMOUSEEVENT e = new Native.TRACKMOUSEEVENT { cbSize = IntPtr.Size == 8 ? 24 : 16, dwFlags = 2, hwnd = Handle };
                        Native.TrackMouseEvent(ref e);
                        if (tracks != null) Draw();
                    }
                    if (pressed) Drag();
                    return;
                case 0x2A3:                                                     // mouse leave
                    hover = false; if (tracks != null) Draw();
                    return;
                case 0x202:                                                     // left button up
                    if (!pressed) return;
                    bool wasDrag = dragging; int x = (short)(m.LParam.ToInt64() & 0xFFFF);
                    pressed = dragging = false;
                    Native.ReleaseCapture();
                    if (wasDrag) { ClampOffset(); if (Moved != null) Moved(); }
                    else if (Clicked != null) Clicked(StripRenderer.HitTest(x, width, tracks.Count));
                    return;
                case 0x215: pressed = dragging = false; break;                   // capture lost
                case 0x205: if (MenuRequested != null) MenuRequested(); return;  // right button up
            }
            base.WndProc(ref m);
        }
    }
}
