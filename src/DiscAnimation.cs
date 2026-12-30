// The disc picture on the copy page. It turns while the drive is being checked or read.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    class DiscAnimation : Control
    {
        readonly Timer timer = new Timer { Interval = 30 };
        float angle;

        /// Shown when the disc is still.
        public Image Still;

        public DiscAnimation()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = SystemColors.Window;
            Size = new Size(88, 88);
            timer.Tick += (s, e) => { angle = (angle + 11) % 360; Invalidate(); };
        }

        public bool Spinning
        {
            get { return timer.Enabled; }
            set
            {
                if (timer.Enabled == value) return;
                timer.Enabled = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float size = Math.Min(Width, Height) - 4;
            if (!Spinning && Still != null)
            {
                g.DrawImage(Still, (Width - size) / 2, (Height - size) / 2, size, size);
                return;
            }
            g.TranslateTransform(Width / 2f, Height / 2f);
            g.RotateTransform(angle);
            var disc = new RectangleF(-size / 2, -size / 2, size, size);
            using (var silver = new SolidBrush(Color.FromArgb(196, 206, 220))) g.FillEllipse(silver, disc);
            // Coloured glints make the turning visible.
            var glints = new[] { Color.FromArgb(150, 205, 255), Color.FromArgb(190, 170, 250), Color.FromArgb(255, 214, 150), Color.FromArgb(170, 232, 190) };
            var starts = new[] { 200, 235, 20, 55 };
            for (int i = 0; i < 4; i++)
                using (var brush = new SolidBrush(glints[i])) g.FillPie(brush, disc.X + 2, disc.Y + 2, disc.Width - 4, disc.Height - 4, starts[i], 35);
            using (var edge = new Pen(Color.FromArgb(70, 82, 104), 2.5f))
            {
                g.DrawEllipse(edge, disc);
                using (var hub = new SolidBrush(Color.FromArgb(235, 240, 246))) g.FillEllipse(hub, -size * .15f, -size * .15f, size * .3f, size * .3f);
                g.DrawEllipse(edge, -size * .15f, -size * .15f, size * .3f, size * .3f);
            }
            using (var hole = new SolidBrush(BackColor)) g.FillEllipse(hole, -size * .055f, -size * .055f, size * .11f, size * .11f);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
