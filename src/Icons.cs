// The pictures on the rotate and mirror buttons, drawn here so there are no image files.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace DiscCopyHelper
{
    static class Icons
    {
        public const int Size = 32;
        static readonly Color Ink = Color.FromArgb(30, 30, 30);

        static Bitmap Draw(Action<Graphics> paint)
        {
            var image = new Bitmap(Size, Size);
            using (var g = Graphics.FromImage(image))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                paint(g);
            }
            return image;
        }

        /// A nearly complete circle with an arrowhead, turning clockwise.
        public static Bitmap RotateRight()
        {
            return Draw(g =>
            {
                const float middle = 16, radius = 10;
                using (var pen = new Pen(Ink, 3.2f))
                    g.DrawArc(pen, middle - radius, middle - radius, radius * 2, radius * 2, -20, 290);
                // The head sits at the top, where the line ends, pointing the way it turns.
                using (var brush = new SolidBrush(Ink))
                    g.FillPolygon(brush, new[] { new PointF(middle + 8, middle - radius), new PointF(middle - 1, middle - radius - 6), new PointF(middle - 1, middle - radius + 6) });
            });
        }

        public static Bitmap RotateLeft()
        {
            var image = RotateRight();
            image.RotateFlip(RotateFlipType.RotateNoneFlipX);
            return image;
        }

        /// A shape and its reflection either side of a dashed line.
        public static Bitmap Mirror()
        {
            return Draw(g =>
            {
                using (var line = new Pen(Ink, 2) { DashPattern = new[] { 2f, 1.5f } }) g.DrawLine(line, 16, 2, 16, 30);
                using (var brush = new SolidBrush(Ink)) g.FillPolygon(brush, new[] { new Point(12, 6), new Point(12, 26), new Point(2, 26) });
                using (var pen = new Pen(Ink, 2)) g.DrawPolygon(pen, new[] { new Point(20, 7), new Point(20, 25), new Point(29, 25) });
            });
        }
    }
}
