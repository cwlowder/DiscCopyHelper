// Scanning, duplicate detection, naming and copying. No user interface here.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace DiscCopyHelper
{
    public class NoSpaceException : Exception
    {
        public NoSpaceException() : base("There is no room left on the drives you chose.") { }
    }

    public class NoDriveException : Exception
    {
        public NoDriveException() : base("None of the picture drives is plugged in.") { }
    }

    public class ArchiveFolder
    {
        public string Id;
        public string Path;
    }

    public class Disc
    {
        public List<string> Files = new List<string>();
        // Store discs often hold every photo twice. Maps the second copy to the first.
        public Dictionary<string, string> Twins = new Dictionary<string, string>();
        public List<string> Unsupported = new List<string>();   // pictures or videos of types that aren't copied
        public int ViewerImages;   // the viewer program's own artwork, left behind
        public int Distinct { get { return Files.Count - Twins.Count; } }
        public string Fingerprint;       // recognizes this disc next time
        public string Root;              // where it was read from
        public List<Problem> Problems = new List<Problem>();
        public int Thumbnails;
        public DateTime? Taken;          // earliest camera date on the disc
        public DateTime? FileDate;       // earliest file date, for scans with no camera date
        public DateTime? Date { get { return Taken ?? FileDate; } }
        public bool IsMovie { get { return Files.Any(Library.IsMovieFile); } }
    }

    /// A file that was not copied because it is already saved.
    public class Skipped
    {
        public string Source, Kept;      // Kept is null if its drive is not plugged in
        public bool FullyCompared;       // false: a second copy on the disc that was not read to the end
        public long Size;
        public DateTime Written;
    }

    public class CopyResult
    {
        public List<Skipped> Skipped = new List<Skipped>();
        public List<string> Saved = new List<string>();   // where each file of the disc is kept
        public List<string> New = new List<string>();     // the files that were copied just now
        public int Copied, Duplicates, BackupWaiting;
        public int Repeats;              // extra copies of the same file on this one disc
        public int Earlier;              // saved the last time, before the copy was interrupted
        public bool Cancelled;
        public bool Complete;            // everything on the disc was dealt with
        public string Folder;            // null when nothing new was found
        public List<Problem> Problems = new List<Problem>();
        public List<string> LeftDeleted = new List<string>();   // not copied because she deleted them before
    }

    public partial class Library
    {
        public static readonly string[] Photos = { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".heic", ".pcd" };
        public static readonly string[] Videos = { ".mp4", ".mov", ".avi", ".mpg", ".mpeg", ".wmv", ".m4v", ".3gp", ".mts", ".m2ts", ".mkv" };
        // Pictures and videos this program doesn't copy. Said out loud, so a disc isn't thrown away.
        static readonly string[] Uncopied = { ".vro", ".mod", ".tod", ".asf", ".flv", ".webm", ".divx", ".rm", ".rmvb", ".ogv", ".dv",
            ".3g2", ".mxf", ".m1v", ".m2v", ".mpe", ".qt", ".psd", ".webp", ".avif", ".dng", ".cr2", ".nef", ".arw", ".orf", ".rw2" };

        const int SmallestMedia = 10 * 1024;   // anything smaller can't hold a picture or a video

        static bool IsUncopied(string path)
        {
            var parent = (Path.GetFileName(Path.GetDirectoryName(path)) ?? "").ToUpperInvariant();
            // .dat is a video only in a Video CD's folders.
            return Uncopied.Contains(Ext(path)) || (Ext(path) == ".dat" && (parent == "MPEGAV" || parent == "MPEG2"));
        }

        static readonly string[] ViewerFolders = { "styles", "template", "viewer" };
        static readonly string[] CameraFolders = { "DCIM", "Pictures" };
        public const string DeletedFolder = "Deleted pictures";
        const string Marker = ".disccopyhelper-id";
        public long Reserve = 2L * 1024 * 1024 * 1024;   // never fill a drive completely

        readonly string home;
        public List<ArchiveFolder> Folders = new List<ArchiveFolder>();   // filled in this order
        public ArchiveFolder Backup;
        public readonly ProblemList Problems = new ProblemList();   // shown by the window
        public Action<int> BytesCopied = bytes => { };               // as the disc is read
        public Action<string, int, int> Stage = (what, done, total) => { };

        class Record { public string FolderId, RelPath, BackupId; }
        readonly Dictionary<string, Record> catalog = new Dictionary<string, Record>();
        ILookup<string, string> onDisk;   // file name -> full paths, to find moved files

        public Library(string homeFolder)
        {
            home = homeFolder;
            Directory.CreateDirectory(home);
            foreach (var p in ReadTable("settings.txt"))
            {
                if (p.Length < 3) continue;
                var folder = new ArchiveFolder { Id = p[1], Path = p[2] };
                if (p[0] == "backup") Backup = folder; else Folders.Add(folder);
            }
            foreach (var p in ReadTable("catalog.txt"))
                if (p.Length >= 4) catalog[p[0]] = new Record { FolderId = p[1], RelPath = p[2], BackupId = p[3] };
        }

        IEnumerable<string[]> ReadTable(string name)
        {
            var path = Path.Combine(home, name);
            return File.Exists(path) ? File.ReadAllLines(path, Encoding.UTF8).Select(l => l.Split('\t')) : new string[0][];
        }

        static void WriteSafely(string path, IEnumerable<string> lines)
        {
            File.WriteAllLines(path + ".new", lines, Encoding.UTF8);
            if (File.Exists(path)) File.Replace(path + ".new", path, null);
            else File.Move(path + ".new", path);
        }

        // ---- archive folders ----------------------------------------------

        static ArchiveFolder Register(string path)
        {
            Directory.CreateDirectory(path);
            var marker = Path.Combine(path, Marker);
            if (!File.Exists(marker)) File.WriteAllText(marker, Guid.NewGuid().ToString("N"));
            return new ArchiveFolder { Id = File.ReadAllText(marker).Trim(), Path = path };
        }

        public void SetFolders(IEnumerable<string> folders, string backup)
        {
            var list = folders.Select(Register).ToList();
            Backup = backup == null ? null : Register(backup);
            Folders = list;
            SaveSettings();
        }

        void SaveSettings()
        {
            var lines = Folders.Select(f => "folder\t" + f.Id + "\t" + f.Path).ToList();
            if (Backup != null) lines.Add("backup\t" + Backup.Id + "\t" + Backup.Path);
            WriteSafely(Path.Combine(home, "settings.txt"), lines);
        }

        bool Matches(string path, string id, bool report)
        {
            try { return File.ReadAllText(Path.Combine(path, Marker)).Trim() == id; }
            catch (FileNotFoundException) { return false; }        // expected: not this drive
            catch (DirectoryNotFoundException) { return false; }   // expected: unplugged
            catch (Exception ex)
            {
                if (report) Problems.Add(402, path, ex);   // other drive letters are just guesses
                return false;
            }
        }

        /// Current path of a folder (a USB drive may change letter), or null if unplugged.
        public string Locate(ArchiveFolder folder)
        {
            if (folder == null) return null;
            if (Matches(folder.Path, folder.Id, true)) return folder.Path;
            if (folder.Path.Length > 3 && folder.Path[1] == ':')
                for (char c = 'A'; c <= 'Z'; c++)
                {
                    var other = c + folder.Path.Substring(1);
                    if (Matches(other, folder.Id, false)) { folder.Path = other; SaveSettings(); return other; }
                }
            return null;
        }

        ArchiveFolder PickFolder(long bytes)
        {
            foreach (var f in Folders)
            {
                var root = Locate(f);
                if (root != null && FreeSpace(root) - bytes > Reserve) return f;
            }
            if (Folders.All(f => Locate(f) == null)) throw new NoDriveException();
            throw new NoSpaceException();
        }

        public static long FreeSpace(string path)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))).AvailableFreeSpace; }
            catch (ArgumentException) { return long.MaxValue; }   // expected for a network path
        }

        // ---- looking at a disc --------------------------------------------

        public static string Ext(string path) { return Path.GetExtension(path).ToLowerInvariant(); }

        public static bool IsMovieFile(string path)
        {
            var folder = Path.GetFileName(Path.GetDirectoryName(path)) ?? "";
            return folder.Equals("VIDEO_TS", StringComparison.OrdinalIgnoreCase)
                && new[] { ".vob", ".ifo", ".bup" }.Contains(Ext(path));
        }

        public static Disc Scan(string source, Action<List<string>, string> looking = null)
        {
            var disc = new Disc { Root = source };
            try { disc.Fingerprint = Fingerprint(source); }
            catch (Exception ex) { disc.Problems.Add(new Problem(216, source, ex)); }
            var seenFiles = new Dictionary<string, string>();
            var pending = new Stack<string>();
            pending.Push(source);
            while (pending.Count > 0)
            {
                var folder = pending.Pop();
                try
                {
                    // Store discs carry their own viewer program. Its folders hold buttons and
                    // backgrounds, not her pictures.
                    bool hasViewer = folder == source && File.Exists(Path.Combine(source, "autorun.inf"))
                        && Directory.GetFiles(source, "*.exe").Length > 0;
                    var subfolders = Directory.GetDirectories(folder).OrderByDescending(s => s).ToArray();
                    var files = Directory.GetFiles(folder).OrderBy(s => s).ToArray();
                    if (hasViewer)
                    {
                        // If the store put the photos in the usual camera folders, take only those.
                        // Everything else on the disc belongs to the viewer program.
                        var camera = subfolders.Where(s => CameraFolders.Contains(Path.GetFileName(s), StringComparer.OrdinalIgnoreCase)).ToArray();
                        var wanted = camera.Length > 0 ? camera
                            : subfolders.Where(s => !ViewerFolders.Contains(Path.GetFileName(s), StringComparer.OrdinalIgnoreCase)).ToArray();
                        var ignored = subfolders.Except(wanted).SelectMany(s => Directory.GetFiles(s, "*", SearchOption.AllDirectories));
                        if (camera.Length > 0)
                        {
                            ignored = ignored.Concat(files);
                            files = new string[0];
                        }
                        disc.ViewerImages += ignored.Count(f => Photos.Contains(Ext(f)));
                        subfolders = wanted;
                    }
                    foreach (var sub in subfolders) pending.Push(sub);
                    foreach (var path in files)
                    {
                        var ext = Ext(path);
                        if (looking != null) looking(disc.Files, Path.GetFileName(path));
                        if (IsUncopied(path) && !Path.GetFileName(path).StartsWith("._") && SizeOf(path) >= SmallestMedia) disc.Unsupported.Add(path);
                        if (IsMovieFile(path)) { disc.Files.Add(path); NoteFileDate(disc, path); }
                        else if ((Photos.Contains(ext) || Videos.Contains(ext)) && !Path.GetFileName(path).StartsWith("._"))
                        {
                            var info = PhotoInfo.Read(path);
                            if (!Photos.Contains(ext)) info = new PhotoInfo { Head = info.Head };
                            if (info.Error != null) disc.Problems.Add(new Problem(213, path, info.Error));
                            var parent = (Path.GetFileName(folder) ?? "").ToLowerInvariant();
                            bool tiny = info.LongSide > 0 && info.LongSide <= 200 && info.Taken == null;
                            if (Photos.Contains(ext) && (tiny || parent == "thumbs" || parent == "thumbnails")) disc.Thumbnails++;
                            else
                            {
                                disc.Files.Add(path);
                                NoteFileDate(disc, path);
                                if (info.Head != null)
                                {
                                    // Same name, size, date and beginning: the same file.
                                    var file = new FileInfo(path);
                                    var key = file.Name.ToLowerInvariant() + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks + "|" + info.Head;
                                    string first;
                                    if (seenFiles.TryGetValue(key, out first)) disc.Twins[path] = first;
                                    else seenFiles[key] = path;
                                }
                                if (info.Taken != null && (disc.Taken == null || info.Taken < disc.Taken)) disc.Taken = info.Taken;
                            }
                        }
                    }
                }
                catch (Exception ex) { disc.Problems.Add(new Problem(202, folder, ex)); }
            }
            return disc;
        }

        static void NoteFileDate(Disc disc, string path)
        {
            var when = File.GetLastWriteTime(path);
            if (when.Year >= 1990 && when <= DateTime.Now && (disc.FileDate == null || when < disc.FileDate)) disc.FileDate = when;
        }

        // ---- discs already copied -----------------------------------------

        public class PastDisc
        {
            public DateTime When;
            public string Folder;        // "" if nothing on it was new
        }

        /// Identifies a disc from its list of files (names, sizes and dates).
        /// Only the list is read, so it is quick, and nothing is written to the disc.
        public static string Fingerprint(string source)
        {
            var lines = Directory.GetFiles(source, "*", SearchOption.AllDirectories).Select(path =>
            {
                var info = new FileInfo(path);
                return path.Substring(source.Length).TrimStart('\\', '/').Replace('\\', '/') + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
            }).OrderBy(l => l, StringComparer.Ordinal);
            using (var sha = SHA256.Create())
                return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", lines))));
        }

        /// When this disc was copied before, or null.
        public PastDisc Recall(string fingerprint)
        {
            foreach (var p in ReadTable("discs.txt").Reverse())
            {
                DateTime when;
                if (p.Length >= 3 && p[0] == fingerprint
                    && DateTime.TryParse(p[1], CultureInfo.InvariantCulture, DateTimeStyles.None, out when))
                    return new PastDisc { When = when, Folder = p[2] };
            }
            return null;
        }

        void Remember(string fingerprint, string folder)
        {
            var before = Recall(fingerprint);
            if (folder == "" && before != null) return;   // keep pointing at where it went the first time
            File.AppendAllText(Path.Combine(home, "discs.txt"),
                fingerprint + "\t" + DateTime.Now.ToString("s", CultureInfo.InvariantCulture) + "\t" + folder + Environment.NewLine, Encoding.UTF8);
        }

        // ---- naming -------------------------------------------------------

        /// Make typed text safe to use in a Windows folder name.
        public static string CleanName(string text)
        {
            var kept = new string((text ?? "").Select(c => c < 32 || "<>:\"/\\|?*".IndexOf(c) >= 0 ? ' ' : c).ToArray());
            kept = string.Join(" ", kept.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            if (kept.Length > 60) kept = kept.Substring(0, 60);
            return kept.Trim(' ', '.');
        }

        /// "2008-07-04 Lake trip": the date of the photos (or of the disc), or today if there is neither.
        public static string FolderName(DateTime? taken, string typed, DateTime today)
        {
            var name = CleanName(typed);
            return (taken ?? today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + (name == "" ? "Disc" : name);
        }

        // ---- copying ------------------------------------------------------

        static string Hex(byte[] bytes) { return BitConverter.ToString(bytes).Replace("-", ""); }

        public static string HashFile(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return Hex(sha.ComputeHash(stream));
        }

        class DiscReadException : IOException
        {
            public DiscReadException(Exception inner) : base(inner.Message, inner) { }
        }

        /// Copy and return the hash of what was read, so the disc is only read once.
        static string CopyHashing(string source, string target, Action<int> read = null, Func<string, Stream> open = null)
        {
            using (var sha = SHA256.Create())
            {
                using (var input = OpenSource(source, open ?? File.OpenRead))
                using (var output = File.Create(target))
                {
                    var buffer = new byte[1 << 20];
                    int n;
                    while ((n = ReadSource(input, buffer)) > 0)
                    {
                        sha.TransformBlock(buffer, 0, n, null, 0);
                        output.Write(buffer, 0, n);
                        if (read != null) read(n);
                    }
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                return Hex(sha.Hash);
            }
        }

        static void FlushToDisk(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write)) stream.Flush(true);
        }

        static Stream OpenSource(string path, Func<string, Stream> open)
        {
            try { return open(path); }
            catch (Exception ex) { throw new DiscReadException(ex); }
        }

        static int ReadSource(Stream input, byte[] buffer)
        {
            try { return input.Read(buffer, 0, buffer.Length); }
            catch (Exception ex) { throw new DiscReadException(ex); }
        }

        /// A path that won't overwrite a different file.
        static string FreeName(string folder, string name, string hash)
        {
            var path = Path.Combine(folder, name);
            for (int n = 2; File.Exists(path) && HashFile(path) != hash; n++)
                path = Path.Combine(folder, Path.GetFileNameWithoutExtension(name) + " (" + n + ")" + Path.GetExtension(name));
            return path;
        }

        string FullPath(Record record)
        {
            var root = Locate(Folders.FirstOrDefault(f => f.Id == record.FolderId));
            return root == null ? null : Path.Combine(root, record.RelPath);
        }

        public static bool IsVideo(string path)
        {
            var ext = Ext(path);
            return ext == ".vob" || Videos.Contains(ext);
        }

        /// "3 photos and 1 video". The other parts of a DVD movie are not counted.
        public static string Count(IEnumerable<string> paths)
        {
            var list = paths.ToList();
            int videos = list.Count(IsVideo), photos = list.Count(p => Photos.Contains(Ext(p)));
            var parts = new List<string>();
            if (photos > 0 || videos == 0) parts.Add(photos + (photos == 1 ? " photo" : " photos"));
            if (videos > 0) parts.Add(videos + (videos == 1 ? " video" : " videos"));
            return string.Join(" and ", parts);
        }

        public static bool SameContents(string first, string second) { return HashFile(first) == HashFile(second); }

        string SavedAt(string hash)
        {
            Record record;
            return catalog.TryGetValue(hash, out record) ? FullPath(record) : null;
        }

        static Skipped Skip(string source, string kept, bool fullyCompared)
        {
            var file = new FileInfo(source);
            return new Skipped { Source = source, Kept = kept, FullyCompared = fullyCompared,
                Size = file.Exists ? file.Length : 0, Written = file.LastWriteTimeUtc };
        }

        bool AlreadyHave(string hash, string fileName)
        {
            Record record;
            if (!catalog.TryGetValue(hash, out record)) return false;
            if (Folders.All(f => f.Id != record.FolderId)) return false;   // folder was removed
            if (IsDeleted(record)) return true;                            // she deleted it on purpose
            var path = FullPath(record);
            if (path == null || File.Exists(path)) return true;            // unplugged: trust the record

            // She may have renamed or moved it. Look for it before copying it again.
            if (onDisk == null)
                onDisk = Folders.Select(f => new { f.Id, Root = Locate(f) }).Where(f => f.Root != null)
                    .SelectMany(f => Directory.EnumerateFiles(f.Root, "*", SearchOption.AllDirectories))
                    .ToLookup(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);
            foreach (var other in onDisk[fileName])
            {
                if (!File.Exists(other) || HashFile(other) != hash) continue;
                var owner = Folders.First(f => Locate(f) != null && other.StartsWith(Locate(f), StringComparison.OrdinalIgnoreCase));
                record.FolderId = owner.Id;
                record.RelPath = other.Substring(Locate(owner).Length).TrimStart('\\', '/');
                return true;
            }
            return false;
        }

        // ---- deleting -----------------------------------------------------

        public class Moved
        {
            public string From, To, Hash;
        }

        static bool IsDeleted(Record r)
        {
            return r.RelPath.StartsWith(DeletedFolder + "/") || r.RelPath.StartsWith(DeletedFolder + "\\");
        }

        string RootHolding(string path)
        {
            return Folders.Select(Locate).FirstOrDefault(r => r != null
                && path.StartsWith(r.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        }

        void Point(string hash, string root, string path)
        {
            var folder = Folders.First(f => Locate(f) == root);
            Record record;
            if (!catalog.TryGetValue(hash, out record)) catalog[hash] = record = new Record { BackupId = "" };
            record.FolderId = folder.Id;
            record.RelPath = path.Substring(root.Length).TrimStart('\\', '/');
        }

        /// Move files into "Deleted pictures" on the same drive. Nothing is destroyed,
        /// and the backup copy is left alone. Returns what was moved, for Undo.
        public List<Moved> Delete(IEnumerable<string> paths)
        {
            var moved = new List<Moved>();
            foreach (var path in paths)
                try
                {
                    var root = RootHolding(path);
                    if (root == null) throw new IOException("Not inside one of the picture folders.");
                    var hash = HashFile(path);
                    var relative = path.Substring(root.TrimEnd('\\', '/').Length + 1);
                    var folder = Path.Combine(root, DeletedFolder, Path.GetDirectoryName(relative));
                    Directory.CreateDirectory(folder);
                    var target = Path.Combine(folder, Path.GetFileName(path));
                    for (int n = 2; File.Exists(target); n++)
                        target = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + " (" + n + ")" + Path.GetExtension(path));
                    File.Move(path, target);
                    moved.Add(new Moved { From = path, To = target, Hash = hash });
                    Repoint(root, path, target);
                    Point(hash, root, target);
                    RemoveIfEmpty(Path.GetDirectoryName(path), root);
                }
                catch (Exception ex) { Problems.Add(505, path, ex); }
            SaveCatalog();
            return moved;
        }

        public void Restore(IEnumerable<Moved> moved)
        {
            foreach (var item in moved)
                try
                {
                    var root = RootHolding(item.To);
                    if (root == null) throw new IOException("That drive is not plugged in.");
                    Directory.CreateDirectory(Path.GetDirectoryName(item.From));
                    File.Move(item.To, item.From);
                    Repoint(root, item.To, item.From);
                    Point(item.Hash, root, item.From);
                    RemoveIfEmpty(Path.GetDirectoryName(item.To), Path.Combine(root, DeletedFolder));
                }
                catch (Exception ex) { Problems.Add(506, item.To, ex); }
            SaveCatalog();
        }

        /// Put files in "Deleted pictures" back where they came from.
        public void RestoreDeleted(IEnumerable<string> paths)
        {
            var items = new List<Moved>();
            foreach (var path in paths)
                try
                {
                    var bin = DeletedFolderHolding(path);
                    if (bin == null) throw new IOException("Not a deleted picture.");
                    var from = Path.Combine(Path.GetDirectoryName(bin), path.Substring(bin.Length + 1));
                    var wanted = from;
                    for (int n = 2; File.Exists(from) || items.Any(i => i.From == from); n++)
                        from = Path.Combine(Path.GetDirectoryName(wanted), Path.GetFileNameWithoutExtension(wanted) + " (" + n + ")" + Path.GetExtension(wanted));
                    items.Add(new Moved { From = from, To = path, Hash = HashFile(path) });
                }
                catch (Exception ex) { Problems.Add(506, path, ex); }
            Restore(items);
        }

        /// Permanently remove chosen files. Only works inside "Deleted pictures".
        public void DeleteForever(IEnumerable<string> paths)
        {
            foreach (var path in paths)
                try
                {
                    var bin = DeletedFolderHolding(path);
                    if (bin == null) throw new IOException("Not a deleted picture.");
                    ForgetOriginal(path);
                    File.Delete(path);
                    RemoveIfEmpty(Path.GetDirectoryName(path), bin);
                }
                catch (Exception ex) { Problems.Add(507, path, ex); }
        }

        string DeletedFolderHolding(string path)
        {
            return DeletedFolders().FirstOrDefault(f => path.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                && Path.GetFullPath(path) == path);
        }

        static void RemoveIfEmpty(string folder, string root)
        {
            while (folder.Length > root.Length && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
                folder = Path.GetDirectoryName(folder);
            }
        }

        public List<string> DeletedFolders()
        {
            return Folders.Select(Locate).Where(r => r != null).Select(r => Path.Combine(r, DeletedFolder))
                .Where(Directory.Exists).ToList();
        }

        /// Permanently remove everything in "Deleted pictures". Backups are kept.
        public void EmptyDeleted()
        {
            foreach (var folder in DeletedFolders())
                try
                {
                    foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) ForgetOriginal(file);
                    Directory.Delete(folder, true);
                }
                catch (Exception ex) { Problems.Add(507, folder, ex); }
        }

        bool WasDeleted(string hash)
        {
            Record record;
            return catalog.TryGetValue(hash, out record) && IsDeleted(record);
        }

        /// bringBack is asked, at most once, when the disc has something she deleted earlier.
        public CopyResult Copy(Disc disc, string folderName, Action<int, int, string> progress, Func<bool> cancelled, Func<bool> bringBack = null)
        {
            bool? answer = null;
            Func<bool> again = () => (answer ?? (answer = bringBack != null && bringBack())).Value;
            var result = new CopyResult();
            result.Problems.AddRange(disc.Problems);
            onDisk = null;
            var seen = new HashSet<string>();
            var handled = new HashSet<string>();   // files safely dealt with
            int step = 0;

            // A movie only plays if all its files are together, so it is skipped only as a whole.
            var movie = disc.Files.Where(IsMovieFile).ToList();
            // A disc that was partly copied before carries on where it left off.
            var earlier = PartlyCopied(disc.Fingerprint);
            bool haveMovie = movie.Count > 0 && earlier == null;
            var movieKept = new Dictionary<string, string>();
            var keptAt = new Dictionary<string, string>();   // where each disc file is saved
            try
            {
                haveMovie = haveMovie && movie.All(f =>
                {
                    var hash = HashFile(f);
                    if (!AlreadyHave(hash, Path.GetFileName(f)) || (WasDeleted(hash) && again())) return false;
                    movieKept[f] = SavedAt(hash);
                    return true;
                });
            }
            catch (Exception ex) { haveMovie = false; result.Problems.Add(new Problem(203, "checking the movie", ex)); }

            // What was saved last time and is still there, or was deleted on purpose. Not read again.
            var already = new Dictionary<string, string>();   // disc file -> hash
            if (earlier != null)
                foreach (var file in disc.Files)
                {
                    string hash;
                    if (earlier.Done.TryGetValue(OnDisc(disc, file), out hash) && AlreadyHave(hash, Path.GetFileName(file)))
                        already[file] = hash;
                }

            // One folder per disc, all on one drive: the same one as last time if it can be used.
            var needed = disc.Files.Where(f => !disc.Twins.ContainsKey(f) && !already.ContainsKey(f)).Sum(f => SizeOf(f));
            var target = earlier == null || earlier.Done.Count == 0 ? null : Folders.FirstOrDefault(f => f.Id == earlier.FolderId
                && Locate(f) != null && FreeSpace(Locate(f)) - needed > Reserve);
            var name = target != null ? earlier.Folder : folderName;
            if (target == null)
            {
                target = PickFolder(needed);
                var roots = Folders.Select(Locate).Where(r => r != null).ToList();
                for (int n = 2; roots.Any(r => Directory.Exists(Path.Combine(r, name))); n++) name = folderName + " (" + n + ")";
            }
            var targetRoot = Locate(target);
            var destination = Path.Combine(targetRoot, name);
            var temp = Path.Combine(targetRoot, ".copying.part");
            int abandoned = 0;
            foreach (var old in Directory.GetFiles(targetRoot, ".copying*.part"))
                try { File.Delete(old); }
                catch (Exception) { }   // expected: still held by a read that was given up on

            Note(disc, result, "folder", target.Id, name, disc.Distinct.ToString(CultureInfo.InvariantCulture));
            // Files that gave trouble last time go last, so they don't hold up the rest.
            var order = earlier == null ? disc.Files : disc.Files.OrderBy(f => earlier.Stuck.Contains(OnDisc(disc, f))).ToList();

            try
            {
                foreach (var source in order)
                {
                    if (cancelled()) { result.Cancelled = true; break; }
                    bool isMovie = IsMovieFile(source);
                    string saved;
                    if (already.TryGetValue(source, out saved))
                    {
                        step++;
                        result.Earlier++;
                        seen.Add(saved);
                        handled.Add(source);
                        keptAt[source] = SavedAt(saved);
                        if (WasDeleted(saved)) result.LeftDeleted.Add(source);
                        else result.Folder = destination;
                        continue;
                    }
                    // Don't spend time reading a second copy if the first one was fine.
                    // If the first was scratched, this one is read in its place.
                    string twin;
                    if (!disc.Twins.TryGetValue(source, out twin) || !handled.Contains(twin))   // or the other way about
                        twin = disc.Twins.Where(t => t.Value == source && handled.Contains(t.Key)).Select(t => t.Key).FirstOrDefault();
                    if (twin != null)
                    {
                        result.Repeats++;
                        keptAt[source] = keptAt[twin];
                        result.Skipped.Add(Skip(source, keptAt[twin], false));
                        continue;
                    }
                    WaitForDrive(cancelled);
                    if (cancelled()) { result.Cancelled = true; break; }
                    progress(Math.Min(step++, disc.Distinct - 1), disc.Distinct, Path.GetFileName(source));
                    if (isMovie && haveMovie)
                    {
                        result.Duplicates++;
                        if (movieKept[source] != null && InFolder(movieKept[source], DeletedFolder)) result.LeftDeleted.Add(source);
                        keptAt[source] = movieKept[source];
                        result.Skipped.Add(Skip(source, movieKept[source], true));
                        continue;
                    }
                    try
                    {
                        var hash = CopyFromDisc(source, temp, cancelled);
                        if (hash == null)   // given up on: the abandoned read still owns that temporary file
                        {
                            temp = Path.Combine(targetRoot, ".copying" + ++abandoned + ".part");
                            if (cancelled())
                            {
                                if (leftBehind != null && leftBehind.WasStuck) Note(disc, result, "stuck", OnDisc(disc, source));
                                result.Cancelled = true;
                                break;
                            }
                            result.Problems.Add(new Problem(219, source));
                            Note(disc, result, "stuck", OnDisc(disc, source));
                            continue;
                        }
                        bool known = AlreadyHave(hash, Path.GetFileName(source));
                        bool repeat = !seen.Add(hash);
                        if (known && WasDeleted(hash))
                        {
                            if (again()) known = false;
                            else if (!isMovie) result.LeftDeleted.Add(source);
                        }
                        if (known && !isMovie)
                        {
                            if (repeat) result.Repeats++; else result.Duplicates++;
                            handled.Add(source);
                            keptAt[source] = SavedAt(hash);
                            result.Skipped.Add(Skip(source, keptAt[source], true));
                            Note(disc, result, "done", OnDisc(disc, source), hash);
                            continue;
                        }
                        if (HashFile(temp) != hash)
                        {
                            result.Problems.Add(new Problem(204, source));
                            continue;
                        }
                        var folder = isMovie ? Path.Combine(destination, "VIDEO_TS") : destination;
                        Directory.CreateDirectory(folder);
                        var final = FreeName(folder, Path.GetFileName(source), hash);
                        if (!File.Exists(final))
                        {
                            FlushToDisk(temp);   // only for files being kept: it is slow
                            File.Move(temp, final);
                        }
                        handled.Add(source);
                        keptAt[source] = final;
                        result.Copied++;
                        result.New.Add(source);
                        result.Folder = destination;
                        if (!known)
                        {
                            var record = new Record { FolderId = target.Id, RelPath = final.Substring(targetRoot.Length).TrimStart('\\', '/'), BackupId = "" };
                            catalog[hash] = record;
                            File.AppendAllText(Path.Combine(home, "catalog.txt"), Line(hash, record) + Environment.NewLine, Encoding.UTF8);
                        }
                        Note(disc, result, "done", OnDisc(disc, source), hash);
                    }
                    catch (DiscReadException ex)
                    {
                        result.Problems.Add(new Problem(203, source, ex));
                        Note(disc, result, "stuck", OnDisc(disc, source));
                    }
                    catch (Exception ex) { result.Problems.Add(new Problem(205, source + " -> " + destination, ex)); }
                }
            }
            finally
            {
                try { File.Delete(temp); }
                catch (DirectoryNotFoundException) { }   // expected: the drive was unplugged, already reported
                catch (Exception ex) { result.Problems.Add(new Problem(209, temp, ex)); }
            }
            if (movie.Count > 0 && !haveMovie && !result.Cancelled
                && result.Problems.Any(p => (p.Number == 203 || p.Number == 204 || p.Number == 205 || p.Number == 219) && p.About != null && p.About.IndexOf("VIDEO_TS", StringComparison.OrdinalIgnoreCase) >= 0))
                result.Problems.Add(new Problem(207, destination));
            // A skipped file whose second copy on the disc could be read is not missing after all.
            result.Problems.RemoveAll(p => p.Number == 219 && disc.Twins.Any(t => t.Value == p.About && handled.Contains(t.Key)));
            progress(disc.Distinct, disc.Distinct, "");
            // Only a disc that was fully copied counts, so a scratched one is tried again.
            result.Complete = !result.Cancelled && !result.Problems.Any(p => (p.Number >= 202 && p.Number <= 205) || p.Number == 219);
            if (result.Complete && disc.Fingerprint != null)
                try { Remember(disc.Fingerprint, result.Folder == null ? "" : Path.GetFileName(result.Folder)); }
                catch (Exception ex) { result.Problems.Add(new Problem(217, disc.Fingerprint, ex)); }
            if (result.Complete && disc.Fingerprint != null)
                try { File.Delete(UnfinishedFile(disc.Fingerprint)); }
                catch (Exception ex) { result.Problems.Add(new Problem(217, disc.Fingerprint, ex)); }
            result.Saved.AddRange(keptAt.Values.Concat(movieKept.Where(p => !keptAt.ContainsKey(p.Key)).Select(p => p.Value)));
            result.BackupWaiting = SyncBackup();
            if (Backup != null && movie.Count > 0) BackupMovie(result.Saved, result.Problems);
            Stage("Saving the list of pictures", 0, 0);
            SaveCatalog();
            return result;
        }

        static long SizeOf(string path)
        {
            try { return new FileInfo(path).Length; }
            catch (Exception) { return 0; }   // expected: copying this file reports the real error
        }

        /// How many files the backup is missing, and how big they are.
        public int BackupPending(out long bytes, List<string> names = null)
        {
            bytes = 0;
            if (Backup == null) return 0;
            int count = 0;
            foreach (var record in catalog.Values.Where(r => r.BackupId != Backup.Id && r.BackupId != Edited && !IsDeleted(r)))
            {
                var source = FullPath(record);
                if (source != null && !File.Exists(source)) continue;   // she removed it herself
                if (source != null) bytes += SizeOf(source);
                if (names != null) names.Add(record.RelPath);
                count++;
            }
            return count;
        }

        /// True if one folder is the other, or is inside it.
        public static bool Overlaps(string first, string second)
        {
            Func<string, string> full = p => Path.GetFullPath(p).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            string a = full(first), b = full(second);
            return a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
        }

        public bool BackupOverlaps { get { return Backup != null && Folders.Any(f => Overlaps(f.Path, Backup.Path)); } }

        /// Copy anything not yet on the backup drive. Returns how many are still waiting.
        public int SyncBackup(Func<bool> cancel = null)
        {
            if (Backup == null) return 0;
            var waiting = catalog.Where(p => p.Value.BackupId != Backup.Id && p.Value.BackupId != Edited && !IsDeleted(p.Value)).ToList();
            if (BackupOverlaps) return waiting.Count;   // nothing would really be copied
            var root = Locate(Backup);
            if (root == null)
            {
                Problems.Add(301, Backup.Path + " (" + waiting.Count + " files waiting)");
                return waiting.Count;
            }
            int left = 0;
            int number = 0;
            foreach (var pair in waiting)
            {
                if (cancel != null && cancel()) { left += waiting.Count - number; break; }
                Stage("Making the backup copy", ++number, waiting.Count);
                try
                {
                    var source = FullPath(pair.Value);
                    if (source == null || !File.Exists(source))
                    {
                        // A file she deleted is not an error; an unplugged drive is.
                        if (source == null) { Problems.Add(304, pair.Value.RelPath); left++; }
                        continue;
                    }
                    if (FreeSpace(root) - SizeOf(source) <= Reserve) { Problems.Add(302, source); left++; continue; }
                    var folder = Path.Combine(root, Path.GetDirectoryName(pair.Value.RelPath));
                    Directory.CreateDirectory(folder);
                    var final = FreeName(folder, Path.GetFileName(source), pair.Key);
                    if (!File.Exists(final))
                    {
                        if (CopyHashing(source, final + ".part") != pair.Key)
                        {
                            File.Delete(final + ".part");
                            Problems.Add(303, source + " has changed since it was copied");
                            left++;
                            continue;
                        }
                        FlushToDisk(final + ".part");
                        File.Move(final + ".part", final);
                    }
                    pair.Value.BackupId = Backup.Id;
                }
                catch (Exception ex) { Problems.Add(303, pair.Value.RelPath, ex); left++; }
            }
            SaveCatalog();
            return left;
        }

        static string Line(string hash, Record r) { return hash + "\t" + r.FolderId + "\t" + r.RelPath + "\t" + r.BackupId; }

        void SaveCatalog()
        {
            var path = Path.Combine(home, "catalog.txt");
            WriteSafely(path, catalog.Select(p => Line(p.Key, p.Value)));
            // Keep a copy on each drive in case the computer dies.
            foreach (var root in Folders.Concat(new[] { Backup }).Select(Locate).Where(r => r != null))
                try { File.Copy(path, Path.Combine(root, "catalog-backup.txt"), true); }
                catch (Exception ex) { Problems.Add(305, root, ex); }
        }
    }
}
