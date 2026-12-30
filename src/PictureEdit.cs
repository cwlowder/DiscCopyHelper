// Rotates and mirrors a picture file.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace DiscCopyHelper
{
    static class PictureEdit
    {
        public const RotateFlipType Left = RotateFlipType.Rotate270FlipNone, Right = RotateFlipType.Rotate90FlipNone, Mirror = RotateFlipType.RotateNoneFlipX;

        public static bool CanEdit(string path)
        {
            var ext = Library.Ext(path);
            return Library.Photos.Contains(ext) && ext != ".heic" && ext != ".pcd";
        }

        public static void Write(string source, string target, RotateFlipType change)
        {
            using (var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var picture = Image.FromStream(stream))
            {
                var format = picture.RawFormat;
                int way = picture.PropertyIdList.Contains(274) ? picture.GetPropertyItem(274).Value[0] : 1;
                bool jpeg = format.Guid == ImageFormat.Jpeg.Guid;
                var codec = jpeg ? ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid) : null;

                // Apply the camera's "this is sideways" note first, then drop it.
                if (way == 2) picture.RotateFlip(RotateFlipType.RotateNoneFlipX);
                if (way == 3) picture.RotateFlip(RotateFlipType.Rotate180FlipNone);
                if (way == 4) picture.RotateFlip(RotateFlipType.RotateNoneFlipY);
                if (way == 5) picture.RotateFlip(RotateFlipType.Rotate90FlipX);
                if (way == 6) picture.RotateFlip(RotateFlipType.Rotate90FlipNone);
                if (way == 7) picture.RotateFlip(RotateFlipType.Rotate270FlipX);
                if (way == 8) picture.RotateFlip(RotateFlipType.Rotate270FlipNone);
                if (picture.PropertyIdList.Contains(274)) picture.RemovePropertyItem(274);
                picture.RotateFlip(change);
                if (!jpeg) { picture.Save(target, format); return; }
                using (var options = new EncoderParameters(1))
                {
                    options.Param[0] = new EncoderParameter(Encoder.Quality, 95L);
                    picture.Save(target, codec, options);
                }
            }
        }
    }
}
