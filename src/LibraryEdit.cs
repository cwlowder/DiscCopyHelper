// Renaming folders, changing pictures, and checking that a disc is fully saved.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DiscCopyHelper
{
    /// She can fix this by typing something else, so it is a warning, not an error.
    public class NameTakenException : Exception
    {
        public NameTakenException(string message) : base(message) { }
    }

    public partial class Library
    {
        /// Untouched copies of rotated or mirrored pictures, named by the fingerprint of the edited file.
        public const string OriginalsFolder = "Original pictures";
        const string Edited = "edited";   // in place of a backup id: this exact file no longer exists

        // ---- safe to put away ---------------------------------------------

        /// Null if every file this copy dealt with is saved and has a backup copy, checked by
        /// reading them. Otherwise, why not.
        public string WhyNotSafe(Disc disc, CopyResult result)
        {
            if (!result.Complete || result.Saved.Count < disc.Files.Count || result.Problems.Any(p => p.Number >= 202 && p.Number <= 209))
                return "Some of it could not be copied.";
            var kept = result.Saved.Where(p => p == null || !InFolder(p, DeletedFolder)).Distinct().ToList();   // deleted on purpose
            if (kept.Any(p => p == null || !File.Exists(p))) return "Some saved copies couldn't be checked. Is a drive unplugged?";
            if (disc.Unsupported.Count > 0)
                return "It may have pictures or videos I can't recognize.";
            if (BackupOverlaps) return "The backup folder is inside your pictures, so it is not a second copy. Choose another on \"Where to save\".";
            if (Backup == null) return "There is no backup yet. You can choose one on \"Where to save\".";
            var root = Locate(Backup);
            if (root == null) return "The backup drive is not plugged in.";

            var bySize = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Where(p => !p.EndsWith(".part")).ToLookup(p => new FileInfo(p).Length);
            var known = new Dictionary<string, string>();
            Func<string, string> hashOf = p =>
            {
                string hash;
                if (!known.TryGetValue(p, out hash)) known[p] = hash = HashFile(p);
                return hash;
            };
            int number = 0;
            foreach (var path in kept)
            {
                Stage("Checking that everything is saved", ++number, kept.Count);
                var hash = hashOf(path);
                if (!bySize[new FileInfo(path).Length].Any(other => hashOf(other) == hash))
                    return "Not everything has a backup copy yet.";
            }
            return null;
        }

        static bool InFolder(string path, string folder)
        {
            return path.Replace('\\', '/').Contains("/" + folder + "/");
        }

        /// A DVD often holds files with identical contents. The list of pictures has each once,
        /// so copy any others to the backup here.
        void BackupMovie(IEnumerable<string> saved, List<Problem> problems)
        {
            var root = Locate(Backup);
            if (root == null || BackupOverlaps) return;   // already reported
            foreach (var path in saved.Where(p => p != null && IsMovieFile(p)).Distinct())
                try
                {
                    var home_ = RootHolding(path);
                    if (home_ == null) continue;
                    var target = Path.Combine(root, path.Substring(home_.TrimEnd('\\', '/').Length + 1));
                    if (File.Exists(target)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    File.Copy(path, target + ".part", true);
                    File.Move(target + ".part", target);
                }
                catch (Exception ex) { problems.Add(new Problem(303, path, ex)); }
        }

        // ---- renaming -----------------------------------------------------

        /// Rename a disc's folder, here and on the backup. Returns the new path.
        public string Rename(string folder, string typed)
        {
            var name = CleanName(typed);
            var root = RootHolding(folder);
            if (root == null) throw new IOException("Not inside one of the picture folders.");
            if (name == "" || string.Equals(name, DeletedFolder, StringComparison.OrdinalIgnoreCase) || string.Equals(name, OriginalsFolder, StringComparison.OrdinalIgnoreCase))
                throw new NameTakenException("That name can't be used. Please type a different one.");
            var old = Path.GetFileName(folder);
            var target = Path.Combine(Path.GetDirectoryName(folder), name);
            if (name == old) return folder;
            bool onlyCase = string.Equals(name, old, StringComparison.OrdinalIgnoreCase);
            if (!onlyCase && (Directory.Exists(target) || File.Exists(target))) throw new NameTakenException("There is already a folder with that name. Please type a different one.");
            MoveFolder(folder, target);

            var id = Folders.First(f => Locate(f) == root).Id;
            foreach (var record in catalog.Values.Where(r => r.FolderId == id))
            {
                var parts = record.RelPath.Split('/', '\\');
                int at = parts[0] == DeletedFolder ? 1 : 0;
                if (parts.Length > at + 1 && string.Equals(parts[at], old, StringComparison.OrdinalIgnoreCase))
                {
                    parts[at] = name;
                    record.RelPath = string.Join(Path.DirectorySeparatorChar.ToString(), parts);
                }
            }
            SaveCatalog();
            RenameUnfinished(id, old, name);

            // The same folder among the deleted pictures and on the backup drive.
            var others = new List<string> { Path.Combine(root, DeletedFolder) };
            var backup = Locate(Backup);
            if (backup != null) others.Add(backup);
            foreach (var place in others)
                try
                {
                    var from = Path.Combine(place, old);
                    if (Directory.Exists(from) && (onlyCase || !Directory.Exists(Path.Combine(place, name))))
                        MoveFolder(from, Path.Combine(place, name));
                }
                catch (Exception ex) { Problems.Add(508, place, ex); }

            var discs = Path.Combine(home, "discs.txt");
            if (File.Exists(discs))
                WriteSafely(discs, File.ReadAllLines(discs, Encoding.UTF8).Select(line =>
                {
                    var p = line.Split('\t');
                    if (p.Length >= 3 && p[2] == old) p[2] = name;
                    return string.Join("\t", p);
                }).ToList());
            return target;
        }

        static void MoveFolder(string from, string to)
        {
            // Windows won't move a folder to the same name in different capitals in one step.
            var between = from + ".renaming";
            Directory.Move(from, between);
            try { Directory.Move(between, to); }
            catch (Exception) { Directory.Move(between, from); throw; }   // expected to reach the window, which reports it
        }

        // ---- rotating and mirroring ---------------------------------------

        string OriginalFor(string root, string hash, string path)
        {
            return Path.Combine(root, OriginalsFolder, hash + Ext(path));
        }

        /// Change a picture. change(source, destination) writes the new version. The untouched
        /// original is kept, and the old fingerprint still counts, so discs don't bring it back.
        public void Edit(string path, Action<string, string> change)
        {
            var root = RootHolding(path);
            if (root == null) throw new IOException("Not inside one of the picture folders.");
            var before = HashFile(path);
            var temp = path + ".part";
            try
            {
                change(path, temp);
                var after = HashFile(temp);
                var original = OriginalFor(root, before, path);
                Directory.CreateDirectory(Path.GetDirectoryName(original));
                if (!File.Exists(original)) File.Copy(path, original);
                Swap(temp, path);
                var renamed = OriginalFor(root, after, path);
                if (renamed != original)
                {
                    if (File.Exists(renamed)) File.Delete(original);
                    else File.Move(original, renamed);
                }
                Record old;
                if (catalog.TryGetValue(before, out old)) old.BackupId = Edited;
                Point(after, root, path);
                catalog[after].BackupId = "";
                SaveCatalog();
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        /// Undo all rotating and mirroring. False if this picture was never changed.
        public bool PutOriginalBack(string path)
        {
            var root = RootHolding(path);
            if (root == null) throw new IOException("Not inside one of the picture folders.");
            var current = HashFile(path);
            var original = OriginalFor(root, current, path);
            if (!File.Exists(original)) return false;
            var hash = HashFile(original);
            File.Copy(original, path + ".part", true);
            Swap(path + ".part", path);
            if (current != hash)
            {
                Record record;
                if (catalog.TryGetValue(current, out record)) record.BackupId = Edited;
                File.Delete(original);
            }
            Point(hash, root, path);
            catalog[hash].BackupId = "";
            SaveCatalog();
            return true;
        }

        /// Replace a file, keeping its dates.
        static void Swap(string from, string to)
        {
            DateTime created = File.GetCreationTimeUtc(to), written = File.GetLastWriteTimeUtc(to);
            File.Replace(from, to, null);
            File.SetCreationTimeUtc(to, created);
            File.SetLastWriteTimeUtc(to, written);
        }

        /// Deleting a picture forever removes its untouched original too.
        void ForgetOriginal(string deletedFile)
        {
            var root = Folders.Select(Locate).FirstOrDefault(r => r != null
                && deletedFile.StartsWith(r.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            if (root == null || !Directory.Exists(Path.Combine(root, OriginalsFolder))) return;
            var original = OriginalFor(root, HashFile(deletedFile), deletedFile);
            if (File.Exists(original)) File.Delete(original);
        }

        /// Every entry for a file that moved, including its fingerprint from before an edit.
        void Repoint(string root, string from, string to)
        {
            var id = Folders.First(f => Locate(f) == root).Id;
            int skip = root.TrimEnd('\\', '/').Length + 1;
            foreach (var record in catalog.Values.Where(r => r.FolderId == id
                && string.Equals(r.RelPath, from.Substring(skip), StringComparison.OrdinalIgnoreCase)))
                record.RelPath = to.Substring(skip);
        }
    }
}
