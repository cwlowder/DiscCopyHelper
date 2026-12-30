// Reads a picture's size and the date the camera recorded, without decoding the image.
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace DiscCopyHelper
{
    public struct PhotoInfo
    {
        public DateTime? Taken;
        public int LongSide;     // 0 if unknown
        public Exception Error;  // set if the file couldn't be understood
        public string Head;      // fingerprint of the start of the file

        public static PhotoInfo Read(string path)
        {
            var info = new PhotoInfo();
            try
            {
                var head = new byte[64 * 1024];   // camera information is at the very start
                int length = 0, n;
                using (var f = File.OpenRead(path))
                    while (length < head.Length && (n = f.Read(head, length, head.Length - length)) > 0) length += n;
                Array.Resize(ref head, length);
                using (var sha = System.Security.Cryptography.SHA256.Create())
                    info.Head = Convert.ToBase64String(sha.ComputeHash(head));
                if (length < 26) return info;

                if (head[0] == 0xFF && head[1] == 0xD8) ReadJpeg(head, ref info);
                else if (head[0] == 0x89 && head[1] == 'P')
                    info.LongSide = Math.Max(head[18] << 8 | head[19], head[22] << 8 | head[23]);
                else if (head[0] == 'G' && head[1] == 'I')
                    info.LongSide = Math.Max(head[6] | head[7] << 8, head[8] | head[9] << 8);
                else if (head[0] == 'B' && head[1] == 'M')
                    info.LongSide = Math.Max(Math.Abs(BitConverter.ToInt32(head, 18)), Math.Abs(BitConverter.ToInt32(head, 22)));
                else if ((head[0] == 'I' && head[1] == 'I') || (head[0] == 'M' && head[1] == 'M'))
                    info.Taken = TiffDate(head, 0);
            }
            catch (Exception ex) { info.Error = ex; }   // reported by the caller
            return info;
        }

        static void ReadJpeg(byte[] d, ref PhotoInfo info)
        {
            int i = 2;
            while (i + 9 < d.Length && d[i] == 0xFF)
            {
                int marker = d[i + 1], size = d[i + 2] << 8 | d[i + 3];
                if (marker == 0xDA) break;
                if (marker == 0xE1 && Encoding.ASCII.GetString(d, i + 4, 4) == "Exif") info.Taken = TiffDate(d, i + 10);
                if (marker >= 0xC0 && marker <= 0xC3)
                    info.LongSide = Math.Max(d[i + 5] << 8 | d[i + 6], d[i + 7] << 8 | d[i + 8]);
                i += 2 + size;
            }
        }

        static DateTime? TiffDate(byte[] d, int start)
        {
            bool little = d[start] == 'I';
            Func<int, int> u16 = o => little ? d[o] | d[o + 1] << 8 : d[o] << 8 | d[o + 1];
            Func<int, int> u32 = o => little ? u16(o) | u16(o + 2) << 16 : u16(o) << 16 | u16(o + 2);
            string modified = null, original = null;
            int ifd = start + u32(start + 4), sub = 0;
            for (int pass = 0; pass < 2 && ifd > start && ifd + 2 <= d.Length; pass++)
            {
                int count = u16(ifd);
                for (int e = ifd + 2; count > 0 && e + 12 <= d.Length; count--, e += 12)
                {
                    int tag = u16(e);
                    if (tag == 0x8769) sub = start + u32(e + 8);
                    if (tag != 0x0132 && tag != 0x9003) continue;
                    int at = start + u32(e + 8);
                    if (at < 0 || at + 19 > d.Length) continue;
                    var text = Encoding.ASCII.GetString(d, at, 19);
                    if (tag == 0x9003) original = text; else modified = text;
                }
                ifd = sub;
            }
            DateTime when;
            if (DateTime.TryParseExact(original ?? modified, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out when) && when.Year >= 1990 && when <= DateTime.Now)
                return when;
            return null;
        }
    }
}
