using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace JableTop20Tracker
{
    static class AppTheme
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
        const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        public static string ThemeMode { get; private set; } // "system", "light", "dark"
        public static bool IsDark { get; private set; }

        public static Color WindowBg { get { return IsDark ? Color.FromArgb(15, 23, 42) : Color.FromArgb(248, 250, 252); } }
        public static Color SurfaceBg { get { return IsDark ? Color.FromArgb(30, 41, 59) : Color.White; } }
        public static Color SubPanelBg { get { return IsDark ? Color.FromArgb(22, 32, 50) : Color.FromArgb(241, 245, 249); } }
        public static Color AltRowBg { get { return IsDark ? Color.FromArgb(24, 34, 52) : Color.FromArgb(248, 250, 252); } }
        public static Color InputBg { get { return IsDark ? Color.FromArgb(15, 23, 42) : Color.White; } }
        public static Color CoverBg { get { return IsDark ? Color.FromArgb(2, 6, 23) : Color.FromArgb(15, 23, 42); } }
        public static Color TextPrimary { get { return IsDark ? Color.FromArgb(248, 250, 252) : Color.FromArgb(15, 23, 42); } }
        public static Color TextBody { get { return IsDark ? Color.FromArgb(226, 232, 240) : Color.FromArgb(51, 65, 85); } }
        public static Color TextMuted { get { return IsDark ? Color.FromArgb(148, 163, 184) : Color.FromArgb(100, 116, 139); } }
        public static Color Border { get { return IsDark ? Color.FromArgb(51, 65, 85) : Color.FromArgb(203, 213, 225); } }
        public static Color GridLine { get { return IsDark ? Color.FromArgb(51, 65, 85) : Color.FromArgb(226, 232, 240); } }
        public static Color GridHeaderBg { get { return IsDark ? Color.FromArgb(11, 17, 32) : Color.FromArgb(30, 41, 59); } }
        public static Color GridHeaderFg { get { return IsDark ? Color.FromArgb(226, 232, 240) : Color.White; } }
        public static Color GridSelBg { get { return IsDark ? Color.FromArgb(30, 64, 175) : Color.FromArgb(219, 234, 254); } }
        public static Color GridSelFg { get { return IsDark ? Color.White : Color.FromArgb(15, 23, 42); } }
        public static Color BtnNeutralBg { get { return IsDark ? Color.FromArgb(51, 65, 85) : Color.FromArgb(241, 245, 249); } }
        public static Color BtnNeutralFg { get { return IsDark ? Color.FromArgb(241, 245, 249) : Color.FromArgb(30, 41, 59); } }
        public static Color BtnCardBg { get { return IsDark ? Color.FromArgb(30, 41, 59) : Color.White; } }
        public static Color AccentPrimary { get { return IsDark ? Color.FromArgb(59, 130, 246) : Color.FromArgb(37, 99, 235); } }
        public static Color AccentGreen { get { return Color.FromArgb(16, 185, 129); } }
        public static Color AccentDanger { get { return Color.FromArgb(220, 38, 38); } }
        public static Color AccentAmber { get { return Color.FromArgb(217, 119, 6); } }
        public static Color AccentGoldFg { get { return IsDark ? Color.FromArgb(250, 204, 21) : Color.FromArgb(202, 138, 4); } }
        public static Color BadgeSubFg { get { return IsDark ? Color.FromArgb(56, 189, 248) : Color.FromArgb(2, 132, 199); } }
        public static Color BadgeNewFg { get { return IsDark ? Color.FromArgb(74, 222, 128) : Color.FromArgb(22, 163, 74); } }
        public static Color CodeAccentFg { get { return IsDark ? Color.FromArgb(96, 165, 250) : Color.FromArgb(37, 99, 235); } }
        public static Color MenuHoverBg { get { return IsDark ? Color.FromArgb(51, 65, 85) : Color.FromArgb(226, 232, 240); } }

        static AppTheme()
        {
            ThemeMode = "system";
            Refresh();
        }

        public static bool SetMode(string mode)
        {
            if (mode != "light" && mode != "dark") mode = "system";
            ThemeMode = mode;
            return Refresh();
        }

        public static bool Refresh()
        {
            bool dark = false;
            if (ThemeMode == "dark")
            {
                dark = true;
            }
            else if (ThemeMode == "light")
            {
                dark = false;
            }
            else
            {
                try
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    {
                        if (key != null)
                        {
                            object val = key.GetValue("AppsUseLightTheme");
                            if (val is int) dark = ((int)val) == 0;
                        }
                    }
                }
                catch { }
            }
            bool changed = (dark != IsDark);
            IsDark = dark;
            return changed;
        }

        public static void ApplyTitleBar(Form form)
        {
            if (form == null || !form.IsHandleCreated) return;
            try
            {
                int dark = IsDark ? 1 : 0;
                if (DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)) != 0)
                    DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref dark, sizeof(int));
            }
            catch { }
        }

        public static void StyleMenuStrip(ContextMenuStrip cms)
        {
            if (cms == null) return;
            cms.Renderer = new ThemedMenuRenderer();
            cms.BackColor = SurfaceBg;
            cms.ForeColor = TextPrimary;
            StyleToolStripItems(cms.Items);
        }

        static void StyleToolStripItems(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                item.BackColor = SurfaceBg;
                item.ForeColor = TextPrimary;
                var dd = item as ToolStripDropDownItem;
                if (dd != null && dd.HasDropDownItems)
                {
                    if (dd.DropDown != null)
                    {
                        dd.DropDown.BackColor = SurfaceBg;
                        dd.DropDown.ForeColor = TextPrimary;
                    }
                    StyleToolStripItems(dd.DropDownItems);
                }
            }
        }

        public static void ClampFormToScreen(Form form)
        {
            if (form == null || form.WindowState == FormWindowState.Maximized) return;
            try
            {
                Rectangle wa = Screen.FromControl(form).WorkingArea;
                if (wa.Width <= 0 || wa.Height <= 0) wa = Screen.PrimaryScreen.WorkingArea;
                int maxW = Math.Max(360, (int)(wa.Width * 0.94));
                int maxH = Math.Max(280, (int)(wa.Height * 0.92));

                if (form.MinimumSize.Width > maxW || form.MinimumSize.Height > maxH)
                {
                    form.MinimumSize = new Size(
                        Math.Min(form.MinimumSize.Width, maxW),
                        Math.Min(form.MinimumSize.Height, maxH));
                }

                int w = Math.Min(form.Width, maxW);
                int h = Math.Min(form.Height, maxH);
                if (w != form.Width || h != form.Height)
                {
                    form.Size = new Size(w, h);
                }
            }
            catch { }
        }

        public static void ApplyToForm(Form form)
        {
            if (form == null) return;
            ClampFormToScreen(form);
            form.BackColor = WindowBg;
            form.ForeColor = TextPrimary;
            ApplyToControlTree(form);
            if (form.IsHandleCreated)
                ApplyTitleBar(form);
            else
                form.HandleCreated += (s, e) => ApplyTitleBar(form);
        }

        public static void ApplyToControlTree(Control root)
        {
            if (root == null) return;
            foreach (Control c in root.Controls)
            {
                StyleControl(c);
                if (c.ContextMenuStrip != null) StyleMenuStrip(c.ContextMenuStrip);
                if (c.HasChildren) ApplyToControlTree(c);
            }
        }

        static void StyleControl(Control c)
        {
            string tag = c.Tag as string;

            if (c is TextBox)
            {
                var tb = (TextBox)c;
                tb.BackColor = InputBg;
                tb.ForeColor = TextPrimary;
            }
            else if (c is ComboBox)
            {
                var cb = (ComboBox)c;
                cb.BackColor = InputBg;
                cb.ForeColor = TextPrimary;
            }
            else if (c is ListBox)
            {
                var lb = (ListBox)c;
                lb.BackColor = InputBg;
                lb.ForeColor = TextPrimary;
            }
            else if (c is ListView)
            {
                var lv = (ListView)c;
                lv.BackColor = SurfaceBg;
                lv.ForeColor = TextPrimary;
            }
            else if (c is CheckBox)
            {
                var chk = (CheckBox)c;
                if (tag == "accent") chk.ForeColor = CodeAccentFg;
                else chk.ForeColor = TextBody;
            }
            else if (c is Label)
            {
                var lbl = (Label)c;
                if (tag == "muted") lbl.ForeColor = TextMuted;
                else if (tag == "accent") lbl.ForeColor = CodeAccentFg;
                else if (tag == "primary") lbl.ForeColor = TextPrimary;
                else lbl.ForeColor = TextBody;
            }
            else if (c is GroupBox)
            {
                var gb = (GroupBox)c;
                gb.ForeColor = TextPrimary;
                gb.BackColor = SurfaceBg;
            }
            else if (c is DataGridView)
            {
                var g = (DataGridView)c;
                g.BackgroundColor = SurfaceBg;
                g.GridColor = GridLine;
                g.DefaultCellStyle.BackColor = SurfaceBg;
                g.DefaultCellStyle.ForeColor = TextBody;
                g.DefaultCellStyle.SelectionBackColor = GridSelBg;
                g.DefaultCellStyle.SelectionForeColor = GridSelFg;
                g.AlternatingRowsDefaultCellStyle.BackColor = AltRowBg;
                g.AlternatingRowsDefaultCellStyle.ForeColor = TextBody;
                g.ColumnHeadersDefaultCellStyle.BackColor = GridHeaderBg;
                g.ColumnHeadersDefaultCellStyle.ForeColor = GridHeaderFg;
            }
            else if (c is Button)
            {
                var b = (Button)c;
                if (tag == "primary")
                {
                    b.BackColor = AccentPrimary;
                    b.ForeColor = Color.White;
                    b.FlatAppearance.BorderSize = 0;
                }
                else if (tag == "green")
                {
                    b.BackColor = AccentGreen;
                    b.ForeColor = Color.White;
                    b.FlatAppearance.BorderSize = 0;
                }
                else if (tag == "danger")
                {
                    b.BackColor = AccentDanger;
                    b.ForeColor = Color.White;
                    b.FlatAppearance.BorderSize = 0;
                }
                else if (tag == "amber")
                {
                    b.BackColor = AccentAmber;
                    b.ForeColor = Color.White;
                    b.FlatAppearance.BorderSize = 0;
                }
                else if (tag == "card")
                {
                    b.BackColor = BtnCardBg;
                    b.ForeColor = TextBody;
                    b.FlatAppearance.BorderColor = Border;
                    b.FlatAppearance.BorderSize = 1;
                }
                else if (tag != "custom")
                {
                    b.BackColor = BtnNeutralBg;
                    b.ForeColor = BtnNeutralFg;
                    b.FlatAppearance.BorderColor = Border;
                    b.FlatAppearance.BorderSize = 1;
                }
            }
            else if (c is SplitContainer)
            {
                var sc = (SplitContainer)c;
                sc.BackColor = GridLine;
                sc.Panel1.BackColor = SurfaceBg;
                sc.Panel2.BackColor = WindowBg;
            }
            else if (c is Panel)
            {
                if (tag == "surface") c.BackColor = SurfaceBg;
                else if (tag == "subpanel") c.BackColor = SubPanelBg;
                else if (tag == "window") c.BackColor = WindowBg;
                else if (tag == "border") c.BackColor = Border;
            }
        }

        public static Button MakeDialogButton(string text, string themeTag)
        {
            var b = new Button
            {
                Text = text,
                Tag = themeTag,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = UiScale.Sz(0, 34),
                Padding = UiScale.P(12, 5, 12, 5),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Margin = UiScale.P(0, 0, 8, 4)
            };
            StyleControl(b);
            return b;
        }

        sealed class ThemedMenuColorTable : ProfessionalColorTable
        {
            public override Color MenuBorder { get { return Border; } }
            public override Color MenuItemBorder { get { return Border; } }
            public override Color MenuItemSelected { get { return MenuHoverBg; } }
            public override Color MenuItemSelectedGradientBegin { get { return MenuHoverBg; } }
            public override Color MenuItemSelectedGradientEnd { get { return MenuHoverBg; } }
            public override Color MenuStripGradientBegin { get { return SurfaceBg; } }
            public override Color MenuStripGradientEnd { get { return SurfaceBg; } }
            public override Color ToolStripDropDownBackground { get { return SurfaceBg; } }
            public override Color ImageMarginGradientBegin { get { return SurfaceBg; } }
            public override Color ImageMarginGradientMiddle { get { return SurfaceBg; } }
            public override Color ImageMarginGradientEnd { get { return SurfaceBg; } }
            public override Color SeparatorDark { get { return Border; } }
            public override Color SeparatorLight { get { return SurfaceBg; } }
        }

        sealed class ThemedMenuRenderer : ToolStripProfessionalRenderer
        {
            public ThemedMenuRenderer() : base(new ThemedMenuColorTable()) { }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? TextPrimary : TextMuted;
                base.OnRenderItemText(e);
            }
        }
    }

    static class UiScale
    {
        public static float Factor { get; private set; }
        static UiScale()
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                Factor = Math.Max(1.0f, g.DpiX / 96f);
        }
        public static int S(int px) { return (int)Math.Round(px * Factor); }
        public static Padding P(int l, int t, int r, int b) { return new Padding(S(l), S(t), S(r), S(b)); }
        public static Size Sz(int w, int h) { return new Size(S(w), S(h)); }
    }
}
