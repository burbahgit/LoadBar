using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace LoadBar
{
    /// Opens above the strip. Built fresh each time, so it always matches the current DPI and theme.
    sealed class DetailPanel : Form
    {
        const int W = 408, Pad = 20, BlockH = 88, RowH = 42, Rows = 5, FooterH = 48;
        static readonly string[] Titles = { "Processor", "Memory", "Graphics" };
        static readonly string[] Heads = { "CPU", "RAM", "GPU" };

        readonly float s;
        readonly Theme t;
        readonly IList<Track> tracks;
        readonly Button[] heads;
        readonly Font tiny, small, body, bold, big;
        readonly ToolTip tip = new ToolTip { InitialDelay = 500, ReshowDelay = 200, AutoPopDelay = 30000 };
        readonly Button settingsButton;
        List<AppUsage> rows = new List<AppUsage>();
        ContextMenuStrip openMenu;
        int hoverRow = -1;
        string tipText;
        Snapshot snap;
        Metric sort;
        bool closing;

        public event Action SettingsRequested;

        public DetailPanel(IList<Track> tracks, Theme theme, float scale, Metric sort)
        {
            this.tracks = tracks; t = theme; s = scale; this.sort = sort;
            tiny = Theme.Font(11.5f * s, false); small = Theme.Font(12 * s, false); body = Theme.Font(13 * s, false);
            bold = Theme.Font(14 * s, true); big = Theme.Font(26 * s, true);

            Text = "LoadBar";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false; TopMost = true; KeyPreview = true; DoubleBuffered = true;
            BackColor = t.Panel; ForeColor = t.Text;
            ClientSize = new Size(Px(W), Px(TableTop + 34 + Rows * RowH + 10 + FooterH));

            heads = new Button[tracks.Count];
            for (int i = 0; i < heads.Length; i++)
            {
                Metric m = (Metric)i;
                Button b = MakeButton(Heads[i], small, ContentAlignment.MiddleRight);
                b.Padding = Padding.Empty;
                Rectangle c = Column(i);
                b.SetBounds(c.X, Px(TableTop), c.Width, Px(28));
                b.AccessibleName = "Sort by " + Heads[i];
                b.Click += delegate { this.sort = m; SortRows(); ColorHeads(); Invalidate(); };
                heads[i] = b;
                Controls.Add(b);
            }
            ColorHeads();

            int fy = ClientSize.Height - Px(FooterH) + Px(6), fh = Px(FooterH - 12);
            Button tm = MakeButton("Open Task Manager", body, ContentAlignment.MiddleLeft);
            tm.ForeColor = t.Accent;
            tm.SetBounds(Px(Pad - 8), fy, Px(150), fh);
            tm.Click += delegate { Close(); Shell.OpenTaskManager(); };
            Button st = settingsButton = MakeButton("Settings", body, ContentAlignment.MiddleRight);
            st.ForeColor = t.Accent;
            st.SetBounds(ClientSize.Width - Px(Pad - 8) - Px(80), fy, Px(80), fh);
            st.Click += delegate { if (SettingsRequested != null) SettingsRequested(); };
            Controls.Add(tm); Controls.Add(st);
        }

        int TableTop { get { return 18 + tracks.Count * BlockH; } }
        int Px(float v) { return (int)Math.Round(v * s); }

        Rectangle Column(int i)
        {
            const int cw = 64;
            int right = W - Pad - (tracks.Count - 1 - i) * cw;
            return new Rectangle(Px(right - cw), 0, Px(cw), 0);
        }

        Button MakeButton(string text, Font f, ContentAlignment align)
        {
            Button b = new Button { Text = text, Font = f, TextAlign = align, FlatStyle = FlatStyle.Flat, BackColor = t.Panel, ForeColor = t.Label, UseMnemonic = false };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = t.Line;
            b.FlatAppearance.MouseDownBackColor = t.Line;
            return b;
        }

        void ColorHeads()
        {
            for (int i = 0; i < heads.Length; i++)
            {
                bool on = i == (int)sort;
                heads[i].ForeColor = on ? t.Text : t.Label;
                heads[i].Text = on ? Heads[i] + " ↓" : Heads[i];
            }
        }

        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= Native.WS_EX_TOOLWINDOW; cp.ClassStyle |= 0x20000; return cp; }
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.RoundCorners(Handle); }
        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (!closing && IsHandleCreated && openMenu == null) BeginInvoke((Action)Close); }
        protected override void OnFormClosing(FormClosingEventArgs e) { closing = true; base.OnFormClosing(e); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Escape) Close(); }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { tip.Dispose(); tiny.Dispose(); small.Dispose(); body.Dispose(); bold.Dispose(); big.Dispose(); }
        }

        public void ShowNear(Rectangle strip, Rectangle anchor)
        {
            Rectangle area = Screen.FromRectangle(strip).Bounds;
            int gap = Px(12);
            bool above = strip.Top + strip.Height / 2 > area.Top + area.Height / 2;
            int y = above ? anchor.Top - gap - Height : anchor.Bottom + gap;
            int x = strip.Right - Width;
            x = Math.Max(area.Left + gap, Math.Min(area.Right - Width - gap, x));
            y = Math.Max(area.Top + gap, Math.Min(area.Bottom - Height - gap, y));
            Location = new Point(x, y);
            Show();
            Native.SetForegroundWindow(Handle);
            ActiveControl = null;
        }

        public void Update(Snapshot snapshot)
        {
            snap = snapshot;
            if (openMenu == null) SortRows();       // rows stay put while a menu points at one of them
            Invalidate();
        }

        void SortRows()
        {
            if (snap == null || snap.Apps == null) return;
            rows = new List<AppUsage>(snap.Apps);
            rows.Sort((a, b) => { int d = b.Get(sort).CompareTo(a.Get(sort)); return d != 0 ? d : b.Memory.CompareTo(a.Memory); });
            if (rows.Count > Rows) rows.RemoveRange(Rows, rows.Count - Rows);
            if (hoverRow >= 0) SetTip(hoverRow < rows.Count ? rows[hoverRow].Details : null);
        }

        // ---- Menus. The panel normally closes when it loses focus; not while its own menu is open,
        // because closing the panel would take the menu down with it.
        public void ShowSettings(ContextMenuStrip menu)
        {
            KeepOpenFor(menu);
            menu.Show(settingsButton, new Point(settingsButton.Width, 0), ToolStripDropDownDirection.AboveLeft);
        }

        void KeepOpenFor(ContextMenuStrip menu)
        {
            SetTip(null);
            openMenu = menu;
            menu.Closed += delegate
            {
                if (openMenu == menu) openMenu = null;
                if (!closing && IsHandleCreated) BeginInvoke((Action)delegate { if (!closing && openMenu == null && ActiveForm != this) Close(); });
            };
        }

        public event Func<ContextMenuStrip> MenuNeeded;

        void ShowRowMenu(AppUsage a, Point at)
        {
            if (MenuNeeded == null) return;
            ContextMenuStrip m = MenuNeeded();
            Action<string, EventHandler> add = delegate(string text, EventHandler run) { m.Items.Add(new ToolStripMenuItem(text, null, run) { ForeColor = t.Text }); };
            if (a.Path != null) add("Open file location", delegate { Shell.ShowFile(a.Path); });
            string what = a.Services != null && a.Services.Count > 0 ? a.Services[0].Title : a.Exe;
            add("Search the web for " + what.Replace("&", "&&"), delegate { Shell.SearchWeb(what); });
            add("Copy details", delegate { try { Clipboard.SetText(a.Details); } catch (System.Runtime.InteropServices.ExternalException) { } });
            KeepOpenFor(m);
            m.Show(this, at);
        }

        int RowTop { get { return Px(TableTop + 30) + Px(4); } }

        int RowAt(Point p)
        {
            if (p.Y < RowTop) return -1;
            int r = (p.Y - RowTop) / Px(RowH);
            return r < rows.Count ? r : -1;
        }

        void SetTip(string text)
        {
            if (text == tipText) return;
            tipText = text;
            tip.SetToolTip(this, text);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int r = RowAt(e.Location);
            Cursor = r >= 0 ? Cursors.Hand : Cursors.Default;
            if (r == hoverRow) return;
            hoverRow = r;
            SetTip(r >= 0 && openMenu == null ? rows[r].Details : null);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverRow = -1; Invalidate(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int r = RowAt(e.Location);
            if (r >= 0 && (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)) ShowRowMenu(rows[r], e.Location);
        }

        static string Gb(double bytes) { return (bytes / (1L << 30)).ToString("0.0", CultureInfo.InvariantCulture); }
        static string MemoryText(long bytes)
        {
            double mb = bytes / 1048576.0;
            return mb >= 1000 ? (mb / 1024).ToString("0.0", CultureInfo.InvariantCulture) + " GB" : Math.Round(mb) + " MB";
        }
        static string Percent(double v) { return v > 0 && v < 1 ? "<1%" : Math.Round(v) + "%"; }

        string Detail(int i)
        {
            if (snap == null) return "";
            if (i == 0) return snap.Ghz > 0 ? snap.Ghz.ToString("0.0", CultureInfo.InvariantCulture) + " GHz" : "";
            if (i == 1) return Gb(snap.UsedBytes) + " of " + Gb(snap.TotalBytes) + " GB used, " + Gb(snap.TotalBytes - snap.UsedBytes) + " free";
            return tracks[2].Current < 0 ? "No reading from this graphics driver" : "Busiest engine";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            int left = Px(Pad), inner = ClientSize.Width - 2 * left;

            using (StringFormat near = new StringFormat(StringFormat.GenericTypographic))
            using (StringFormat far = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Far })
            using (StringFormat clip = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (Brush text = new SolidBrush(t.Text))
            using (Brush label = new SolidBrush(t.Label))
            using (Pen rule = new Pen(t.Line))
            {
                for (int i = 0; i < tracks.Count; i++)
                {
                    Track k = tracks[i];
                    float top = Px(16 + i * BlockH), baseY = top + Px(24);
                    Color c = k.Level == Level.Calm ? t.Accent : k.Level == Level.High ? t.High : t.Light ? t.CriticalFill : Color.FromArgb(0xFF, 0x9D, 0x8F);
                    g.DrawString(Titles[i], bold, text, left, baseY - StripRenderer.Ascent(bold), near);
                    float tw = g.MeasureString(Titles[i], bold, 1000, near).Width;
                    g.DrawString(Detail(i), small, label, left + tw + Px(10), baseY - StripRenderer.Ascent(small), near);
                    using (Brush v = new SolidBrush(k.Level == Level.Calm ? t.Text : c))
                        g.DrawString(k.Current < 0 ? "–" : Math.Round(k.Current) + "%", big, v, new RectangleF(left, baseY - StripRenderer.Ascent(big), inner, Px(40)), far);

                    RectangleF chart = new RectangleF(left, top + Px(34), inner, Px(42));
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    PointF[] pts = k.Line(chart);
                    if (pts.Length > 1)
                    {
                        List<PointF> area = new List<PointF>(pts);
                        area.Add(new PointF(pts[pts.Length - 1].X, chart.Bottom)); area.Add(new PointF(pts[0].X, chart.Bottom));
                        using (Brush b = new SolidBrush(Color.FromArgb(40, c))) g.FillPolygon(b, area.ToArray());
                        using (Pen pen = new Pen(c, 1.75f * s) { LineJoin = LineJoin.Round }) g.DrawLines(pen, pts);
                    }
                    g.SmoothingMode = SmoothingMode.None;
                    g.DrawLine(rule, chart.Left, chart.Bottom, chart.Right, chart.Bottom);
                }

                g.DrawString("Heaviest apps", small, label, left, Px(TableTop) + (Px(28) - small.Height) / 2f, near);
                int y = Px(TableTop + 30);
                g.DrawLine(rule, left, y, left + inner, y);
                y += Px(4);

                if (rows.Count == 0) g.DrawString("Measuring…", body, label, left, y + Px(4), near);
                for (int r = 0; r < rows.Count; r++, y += Px(RowH))
                {
                    AppUsage a = rows[r];
                    if (r == hoverRow)
                        using (Brush h = new SolidBrush(t.Line)) g.FillRectangle(h, Px(Pad - 8), y, ClientSize.Width - 2 * Px(Pad - 8), Px(RowH));
                    float line1 = y + Px(17), line2 = y + Px(33);
                    string name = a.Count > 1 ? a.Name + " (" + a.Count + ")" : a.Name;
                    g.DrawString(name, body, text, new RectangleF(left, line1 - StripRenderer.Ascent(body), Column(0).X - left + Px(14), body.Height + 2), clip);
                    g.DrawString(a.About, tiny, label, new RectangleF(left, line2 - StripRenderer.Ascent(tiny), inner, tiny.Height + 2), clip);
                    for (int c = 0; c < tracks.Count; c++)
                    {
                        Rectangle col = Column(c);
                        string v = c == 1 ? MemoryText(a.Memory) : Percent(a.Get((Metric)c));
                        g.DrawString(v, body, c == (int)sort ? text : label, new RectangleF(col.X, line1 - StripRenderer.Ascent(body), col.Width - Px(4), body.Height + 2), far);
                    }
                }
                int fy = ClientSize.Height - Px(FooterH);
                g.DrawLine(rule, 0, fy, ClientSize.Width, fy);
            }
        }
    }
}
