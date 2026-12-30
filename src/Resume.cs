// Remembers how far a copy got, so a disc that was stopped, or had pictures skipped, can be
// finished later into the same folder. No user interface here.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace DiscCopyHelper
{
    public class Unfinished
    {
        public string FolderId, Folder;   // the picture folder, and the disc's folder inside it
        public int Total;                 // different files on the disc
        public Dictionary<string, string> Done = new Dictionary<string, string>();   // place on the disc -> hash
        public HashSet<string> Stuck = new HashSet<string>();   // gave trouble, so tried last
    }

    public partial class Library
    {
        // One file per disc, added to as the copy goes, so it survives the program closing.
        string UnfinishedFile(string fingerprint) { return Path.Combine(home, "unfinished-" + fingerprint + ".txt"); }

        static string OnDisc(Disc disc, string path) { return path.Substring(disc.Root.Length).TrimStart('\\', '/').Replace('\\', '/'); }

        public static bool SavedBefore(Unfinished earlier, Disc disc, string file)
        {
            return earlier != null && earlier.Done.ContainsKey(OnDisc(disc, file));
        }

        /// What is known about a disc that was only partly copied, or null.
        public Unfinished PartlyCopied(string fingerprint)
        {
            if (fingerprint == null) return null;
            Unfinished found = null;
            foreach (var p in ReadTable("unfinished-" + fingerprint + ".txt"))
            {
                int total;
                if (p.Length >= 4 && p[0] == "folder" && int.TryParse(p[3], out total))
                {
                    if (found == null) found = new Unfinished();
                    found.FolderId = p[1];
                    found.Folder = p[2];
                    found.Total = total;
                }
                else if (found != null && p.Length >= 3 && p[0] == "done") found.Done[p[1]] = p[2];
                else if (found != null && p.Length >= 2 && p[0] == "stuck") found.Stuck.Add(p[1]);
            }
            return found;
        }

        void Note(Disc disc, CopyResult result, params string[] fields)
        {
            if (disc.Fingerprint == null) return;
            var path = UnfinishedFile(disc.Fingerprint);
            try { File.AppendAllText(path, string.Join("\t", fields) + Environment.NewLine, Encoding.UTF8); }
            catch (Exception ex)
            {
                if (!result.Problems.Any(p => p.Number == 217)) result.Problems.Add(new Problem(217, path, ex));
            }
        }

        void RenameUnfinished(string folderId, string old, string name)
        {
            foreach (var path in Directory.GetFiles(home, "unfinished-*.txt"))
                WriteSafely(path, File.ReadAllLines(path, Encoding.UTF8).Select(line =>
                {
                    var p = line.Split('\t');
                    if (p.Length >= 4 && p[0] == "folder" && p[1] == folderId && string.Equals(p[2], old, StringComparison.OrdinalIgnoreCase)) p[2] = name;
                    return string.Join("\t", p);
                }).ToList());
        }
    }
}
