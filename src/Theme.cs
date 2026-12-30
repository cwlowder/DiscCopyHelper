// Makes windows and controls look and behave like ordinary Windows ones.
using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    static class Theme
    {
        public static readonly Color Heading = Color.FromArgb(0, 51, 153);   // Windows' own heading blue

        public static Font Font(float size = 11, FontStyle style = FontStyle.Regular)
        {
            return new Font("Segoe UI", size, style);
        }

        /// Call before adding controls, so everything grows properly on high-resolution screens.
        public static void Prepare(Form form)
        {
            form.SuspendLayout();
            form.AutoScaleDimensions = new SizeF(96, 96);
            form.AutoScaleMode = AutoScaleMode.Dpi;
            form.Font = Font();
            form.ShowIcon = false;
        }

        /// Call after adding controls.
        public static void Finish(Form form)
        {
            Apply(form);
            form.ResumeLayout(false);
            form.PerformLayout();
        }

        static void Apply(Control control)
        {
            var button = control as Button;
            if (button != null && button.FlatStyle != FlatStyle.Flat) button.FlatStyle = FlatStyle.System;   // drawn and highlighted by Windows (Flat ones are coloured on purpose)
            var page = control as TabPage;
            if (page != null) page.UseVisualStyleBackColor = true;
            if (control is ListView || control is Panel || control is TabPage) Smooth(control);
            if (control is ListView || control is ListBox) ExplorerStyle(control);
            foreach (Control child in control.Controls) Apply(child);
        }

        static void Smooth(Control control)   // stops flicker while redrawing
        {
            typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(control, true, null);
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr window, string app, string ids);

        static void ExplorerStyle(Control list)   // the hover highlight File Explorer has
        {
            list.HandleCreated += (s, e) => SetWindowTheme(list.Handle, "Explorer", null);
        }

        /// Makes it obvious which tab is showing: solid blue with bold white text.
        public static void HighlightTabs(TabControl tabs)
        {
            float scale;
            using (var g = tabs.CreateGraphics()) scale = g.DpiX / 96f;
            tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
            tabs.SizeMode = TabSizeMode.Fixed;
            tabs.ItemSize = new Size((int)(180 * scale), (int)(40 * scale));
            var normal = Font(12);
            var bold = Font(12, FontStyle.Bold);
            int hover = -1;
            tabs.DrawItem += (s, e) =>
            {
                bool current = e.Index == tabs.SelectedIndex;
                var back = current ? Heading : e.Index == hover ? Color.FromArgb(204, 228, 247) : Color.FromArgb(232, 232, 232);
                using (var brush = new SolidBrush(back)) e.Graphics.FillRectangle(brush, e.Bounds);
                TextRenderer.DrawText(e.Graphics, tabs.TabPages[e.Index].Text, current ? bold : normal, e.Bounds,
                    current ? Color.White : SystemColors.ControlText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            Action<int> over = i => { if (i != hover) { hover = i; tabs.Invalidate(); } };
            tabs.MouseMove += (s, e) => over(Enumerable.Range(0, tabs.TabCount).Where(i => tabs.GetTabRect(i).Contains(e.Location)).DefaultIfEmpty(-1).First());
            tabs.MouseLeave += (s, e) => over(-1);
            tabs.SelectedIndexChanged += (s, e) => tabs.Invalidate();
        }

        /// The white title strip at the top of each page.
        public static Panel Header(string title, string subtitle)
        {
            var header = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = SystemColors.Window, Padding = new Padding(16, 10, 16, 0) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.Controls.Add(new Label { Text = title, AutoSize = true, Font = Font(16), ForeColor = Heading });
            header.Controls.Add(new Label { Text = subtitle, AutoSize = true, ForeColor = SystemColors.GrayText });
            header.Controls.Add(new Label { AutoSize = false, Height = 1, Dock = DockStyle.Fill, BackColor = SystemColors.ControlLight, Margin = new Padding(0, 8, 0, 0) });
            return header;
        }

        public static Button Button(string text, EventHandler click = null)
        {
            var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(110, 34), Padding = new Padding(10, 2, 10, 2), Margin = new Padding(4), FlatStyle = FlatStyle.System };
            if (click != null) b.Click += click;
            return b;
        }
    }
}
