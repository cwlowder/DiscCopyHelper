// The turning "please wait" circle, and a panel that shows it over a page.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    class Spinner : Control
    {
        readonly Timer timer = new Timer { Interval = 80 };
        int step;

        public Spinner()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                     | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Color.Transparent;
            Size = new Size(40, 40);
            timer.Tick += (s, e) => { step = (step + 1) % 12; Invalidate(); };
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            timer.Enabled = Visible;   // only animate while it can be seen
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float size = Math.Min(Width, Height), dot = size / 7f, radius = size / 2f - dot;
            for (int i = 0; i < 12; i++)
            {
                int age = (step - i + 12) % 12;
                double angle = i * Math.PI / 6;
                using (var brush = new SolidBrush(Color.FromArgb(Math.Max(35, 255 - age * 22), 0, 102, 204)))
                    e.Graphics.FillEllipse(brush, (float)(Width / 2.0 + radius * Math.Cos(angle)) - dot / 2,
                                           (float)(Height / 2.0 + radius * Math.Sin(angle)) - dot / 2, dot, dot);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }

    class LoadingPanel : TableLayoutPanel
    {
        readonly Label text = new Label { AutoSize = true, Anchor = AnchorStyles.Top };

        public LoadingPanel(string message)
        {
            Dock = DockStyle.Fill;
            BackColor = SystemColors.Window;
            Visible = false;
            ColumnCount = 1;
            RowCount = 2;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            text.Text = message;
            Controls.Add(new Spinner { Anchor = AnchorStyles.Bottom, Size = new Size(48, 48) });
            Controls.Add(text);
        }

        public void Start(string message = null)
        {
            if (message != null) text.Text = message;
            Visible = true;
            BringToFront();
        }

        public void Stop() { Visible = false; }
    }
}
