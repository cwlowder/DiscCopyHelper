using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace DiscCopyHelper
{
    // Pictures are drawn directly; for videos, Windows is asked for the preview File Explorer shows.
    static class Thumbnail
    {
        static Bitmap Fit(Image source, Size box)
        {
            var result = new Bitmap(box.Width, box.Height);
            using (var g = Graphics.FromImage(result))
            {
                var scale = Math.Min((float)box.Width / source.Width, (float)box.Height / source.Height);
                float w = source.Width * scale, h = source.Height * scale;
                g.DrawImage(source, (box.Width - w) / 2, (box.Height - h) / 2, w, h);
            }
            return result;
        }

        public static bool IsVideo(string path) { return Library.IsVideo(path); }

        /// A round "play" button in the middle of the area, so videos look like videos.
        public static void DrawPlay(Graphics g, Rectangle area, int size)
        {
            var before = g.SmoothingMode;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float x = area.X + area.Width / 2f, y = area.Y + area.Height / 2f, r = size / 2f;
            using (var shade = new SolidBrush(Color.FromArgb(175, 0, 0, 0))) g.FillEllipse(shade, x - r, y - r, size, size);
            using (var ring = new Pen(Color.White, Math.Max(2f, size / 18f))) g.DrawEllipse(ring, x - r, y - r, size, size);
            g.FillPolygon(Brushes.White, new[] { new PointF(x - r * .3f, y - r * .48f), new PointF(x - r * .3f, y + r * .48f), new PointF(x + r * .52f, y) });
            g.SmoothingMode = before;
        }

        /// Marks a small preview of a video. Pictures are left alone.
        public static Bitmap Badge(Bitmap image, string path)
        {
            if (IsVideo(path))
                using (var g = Graphics.FromImage(image)) DrawPlay(g, new Rectangle(Point.Empty, image.Size), image.Height * 2 / 5);
            return image;
        }

        /// What a video shows until (or if) Windows can make a preview of it.
        public static Bitmap VideoBlank(Size box)
        {
            var blank = new Bitmap(box.Width, box.Height);
            using (var g = Graphics.FromImage(blank))
            {
                g.Clear(Color.FromArgb(70, 70, 76));
                DrawPlay(g, new Rectangle(Point.Empty, box), box.Height * 2 / 5);
            }
            return blank;
        }

        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);

        // Small previews are remembered until the program closes, so going back to a folder is quick.
        const long CacheLimit = 120L * 1024 * 1024;
        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();
        static readonly Queue<string> oldest = new Queue<string>();
        static long cached;

        /// Returns a copy that the caller owns and should dispose.
        public static Bitmap Get(string path, Size box)
        {
            var file = new FileInfo(path);
            // Not the big previews (too large), nor a disc (the next one may use the same names).
            if (box.Width > 200 || !file.Exists || new DriveInfo(Path.GetPathRoot(file.FullName)).DriveType == DriveType.CDRom)
                return Make(path, box);
            var key = path + "|" + box.Width + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks;
            Bitmap found;
            lock (cache)
                if (cache.TryGetValue(key, out found)) return new Bitmap(found);
            var made = Make(path, box);
            lock (cache)
                if (!cache.ContainsKey(key))
                {
                    cache[key] = new Bitmap(made);
                    oldest.Enqueue(key);
                    cached += 4L * box.Width * box.Height;
                    while (cached > CacheLimit && oldest.Count > 0) Drop(oldest.Dequeue());
                }
            return made;
        }

        /// Call after a picture is changed: rotating keeps the file's date.
        public static void Forget(string path)
        {
            lock (cache)
                foreach (var key in cache.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList())
                    Drop(key);
        }

        static void Drop(string key)
        {
            Bitmap image;
            if (!cache.TryGetValue(key, out image)) return;
            cached -= 4L * image.Width * image.Height;
            cache.Remove(key);
            image.Dispose();
        }

        static Bitmap Make(string path, Size box)
        {
            if (Library.Photos.Contains(Library.Ext(path)) && Library.Ext(path) != ".heic" && Library.Ext(path) != ".pcd")
            {
                // Sharing "Delete" means a picture can be deleted while its preview is being made.
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var picture = Image.FromStream(stream, false, false))
                {
                    // Turn sideways phone and camera pictures the right way up.
                    if (picture.PropertyIdList.Contains(274))
                    {
                        int way = picture.GetPropertyItem(274).Value[0];
                        if (way == 3) picture.RotateFlip(RotateFlipType.Rotate180FlipNone);
                        if (way == 6) picture.RotateFlip(RotateFlipType.Rotate90FlipNone);
                        if (way == 8) picture.RotateFlip(RotateFlipType.Rotate270FlipNone);
                    }
                    return Fit(picture, box);
                }
            }

            {
                var id = typeof(IShellItemImageFactory).GUID;
                IShellItemImageFactory item;
                SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out item);
                IntPtr handle;
                int status = item.GetImage(new SIZE { cx = box.Width, cy = box.Height }, 0, out handle);
                if (status != 0) Marshal.ThrowExceptionForHR(status);
                try
                {
                    using (var source = Image.FromHbitmap(handle)) return Fit(source, box);
                }
                finally { DeleteObject(handle); }
            }
        }
    }
}
