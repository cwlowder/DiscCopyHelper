using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DiscCopyHelper;

class Tests
{
    static int failures;
    static string tmp;

    static void Check(string what, object expected, object actual)
    {
        if (Equals(expected, actual)) return;
        failures++;
        Console.WriteLine("FAIL " + what + ": expected " + expected + ", got " + actual);
    }

    // A minimal JPEG: size, optional camera date, and filler so files differ.
    static void Photo(string path, string filler, string taken = null, int size = 640)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var b = new List<byte> { 0xFF, 0xD8 };
        if (taken != null)
        {
            var exif = new List<byte>(Encoding.ASCII.GetBytes("Exif\0\0II*\0"));
            exif.AddRange(new byte[] { 8, 0, 0, 0, 1, 0, 0x32, 1, 2, 0, 20, 0, 0, 0, 26, 0, 0, 0, 0, 0, 0, 0 });
            exif.AddRange(Encoding.ASCII.GetBytes(taken + "\0"));
            b.AddRange(new byte[] { 0xFF, 0xE1, 0, (byte)(exif.Count + 2) });
            b.AddRange(exif);
        }
        b.AddRange(new byte[] { 0xFF, 0xC0, 0, 11, 8, (byte)(size >> 8), (byte)size, (byte)(size >> 8), (byte)size, 1, 1, 0x11, 0 });
        b.AddRange(Encoding.ASCII.GetBytes(filler.PadRight(32, '.')));
        File.WriteAllBytes(path, b.ToArray());
        File.SetLastWriteTime(path, new DateTime(1980, 1, 1));   // an unusable file date
    }

    static string Codes(IEnumerable<Problem> problems)
    {
        return string.Join(",", problems.Select(p => p.Number).Distinct().OrderBy(n => n));
    }

    static string P(params string[] parts) { return Path.Combine(tmp, Path.Combine(parts)); }

    static List<string> Media(string root)
    {
        return Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(p => Library.Ext(p) == ".jpg" || Library.Ext(p) == ".vob")
            .Select(p => p.Substring(root.Length + 1).Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    static CopyResult Run(Library lib, string source, string name)
    {
        var disc = Library.Scan(source);
        return lib.Copy(disc, Library.FolderName(disc.Date, name, new DateTime(2026, 1, 2)), (a, b, c) => { }, () => false);
    }

    // A file on a scratched disc: reading it waits until the "drive" is released.
    class StuckStream : MemoryStream
    {
        readonly System.Threading.ManualResetEvent release;
        public StuckStream(System.Threading.ManualResetEvent release) { this.release = release; }
        public override int Read(byte[] buffer, int offset, int count) { release.WaitOne(); throw new IOException("CRC error"); }
    }

    // A big healthy file: data keeps arriving, a little at a time.
    class SlowStream : MemoryStream
    {
        int chunks = 60;
        public override int Read(byte[] buffer, int offset, int count)
        {
            System.Threading.Thread.Sleep(50);
            return chunks-- > 0 ? 1 : 0;
        }
    }

    static void StuckDiscs()
    {
        var lib = Fresh();
        Photo(P("disc", "a.jpg"), "a");
        Photo(P("disc", "b.jpg"), "b");
        Photo(P("disc", "c.jpg"), "c");
        var release = new System.Threading.ManualResetEvent(false);
        int offers = 0;
        var notes = new List<string>();
        var sent = new List<string>();
        lib.StuckNote = (history, report) =>
        {
            var latest = history.TrimEnd().Split('\n').Last();
            lock (notes) { notes.Add(latest); if (report) sent.Add(latest); }
        };
        lib.StuckAfter = TimeSpan.FromMilliseconds(300);
        lib.OpenDisc = path => path.EndsWith("b.jpg") ? new StuckStream(release) : (Stream)File.OpenRead(path);
        lib.Stuck = stuck =>
        {
            if (!stuck) return;
            offers++;
            lib.SkipFile();
            new System.Threading.Timer(o => release.Set(), null, 800, -1);   // the drive gives up later
        };
        var r = Run(lib, P("disc"), "Scratched");
        Check("skip: others copied", 2, r.Copied);
        Check("skip: logged stuck, gave up, let go", 3, notes.Count);
        Check("skip: two reports", 2, sent.Count);
        Check("skip: says why it gave up", true, sent[0].Contains("Skip was pressed"));
        Check("skip: says what the drive answered", true, sent[1].Contains("the drive let go") && sent[1].Contains("CRC error"));
        Check("skip: offered only for the stuck file", 1, offers);
        Check("skip: reported", "219", Codes(r.Problems));
        Check("skip: disc not complete", false, r.Complete);
        Check("skip: nothing half copied", 0, Directory.GetFiles(P("main"), "*.part", SearchOption.AllDirectories).Length);
        lib.OpenDisc = File.OpenRead;
        Check("skip: tried again later", 1, Run(lib, P("disc"), "Again").Copied);

        // "Stop" works even though the read never comes back.
        lib = Fresh();
        Photo(P("disc", "a.jpg"), "a");
        Photo(P("disc", "b.jpg"), "b");
        var never = new System.Threading.ManualResetEvent(false);
        bool stop = false;
        lib.StuckAfter = TimeSpan.FromMilliseconds(200);
        lib.StopGrace = TimeSpan.FromMilliseconds(200);
        lib.OpenDisc = path => path.EndsWith("b.jpg") ? new StuckStream(never) : (Stream)File.OpenRead(path);
        lib.Stuck = stuck => { if (stuck) stop = true; };
        var disc = Library.Scan(P("disc"));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        r = lib.Copy(disc, "Stopped", (a, b, c) => { }, () => stop);
        Check("stop while stuck: stopped", true, r.Cancelled && clock.Elapsed.TotalSeconds < 10);
        Check("stop while stuck: earlier files kept", 1, r.Copied);
        never.Set();

        // Stopping part way through a healthy file is nothing to report.
        lib = Fresh();
        Photo(P("disc", "a.jpg"), "a");
        var noted = new List<string>();
        stop = false;
        lib.StopGrace = TimeSpan.FromMilliseconds(200);
        lib.OpenDisc = path => new SlowStream();
        lib.BytesCopied = n => stop = true;
        lib.StuckNote = (history, report) => noted.Add(history);
        r = lib.Copy(Library.Scan(P("disc")), "Video", (a, b, c) => { }, () => stop);
        System.Threading.Thread.Sleep(500);   // let the abandoned read end
        Check("stop on a healthy file: stopped", true, r.Cancelled && r.Copied == 0);
        Check("stop on a healthy file: nothing noted", 0, noted.Count);
        Check("stop on a healthy file: nothing half copied", 0, Directory.GetFiles(P("main"), "*.part", SearchOption.AllDirectories).Length);
    }

    static void Resuming()
    {
        var lib = Fresh();
        foreach (var n in new[] { "a", "b", "c", "d" }) Photo(P("disc", n + ".jpg"), n);
        var read = new List<string>();
        Func<string, Stream> open = path => { lock (read) read.Add(Path.GetFileName(path)); return File.OpenRead(path); };
        lib.OpenDisc = open;
        int files = 0;
        var disc = Library.Scan(P("disc"));
        var r = lib.Copy(disc, "Trip", (a, b, c) => { if (c != "") files = a; }, () => files >= 2);
        var part = lib.PartlyCopied(disc.Fingerprint);
        Check("resume: stopped part way", true, r.Cancelled && r.Copied > 0 && r.Copied < 4);
        Check("resume: remembered", r.Copied, part.Done.Count);
        Check("resume: total", 4, part.Total);

        int first = r.Copied;
        lib = new Library(P("home")) { Reserve = 0 };   // restart the program
        lib.OpenDisc = open;
        read.Clear();
        r = lib.Copy(Library.Scan(P("disc")), "Another name", (a, b, c) => { }, () => false);
        Check("resume: only the rest read", 4 - first, read.Count);
        Check("resume: rest copied", 4 - first, r.Copied);
        Check("resume: counted from last time", first, r.Earlier);
        Check("resume: one folder", "Trip", string.Join(",", Directory.GetDirectories(P("main")).Select(Path.GetFileName).Where(n => n != Library.DeletedFolder)));
        Check("resume: all there", 4, Media(P("main")).Count);
        Check("resume: safe to put away", null, lib.WhyNotSafe(disc, r));
        Check("resume: forgotten once complete", true, lib.PartlyCopied(disc.Fingerprint) == null);

        // A file that failed is tried last, and one removed by hand is copied again.
        lib = Fresh();
        foreach (var n in new[] { "a", "b", "c" }) Photo(P("disc", n + ".jpg"), n);
        lib.OpenDisc = path => path.EndsWith("a.jpg") ? throw new IOException("CRC") : (Stream)File.OpenRead(path);
        disc = Library.Scan(P("disc"));
        r = lib.Copy(disc, "Bad", (a, b, c) => { }, () => false);
        Check("resume: failed file remembered", "a.jpg", string.Join(",", lib.PartlyCopied(disc.Fingerprint).Stuck));
        var renamed = lib.Rename(P("main", "Bad"), "Better");
        File.Delete(Path.Combine(renamed, "b.jpg"));
        read.Clear();
        lib.OpenDisc = open;
        r = lib.Copy(Library.Scan(P("disc")), "x", (a, b, c) => { }, () => false);
        Check("resume: removed one again, failed one last", "b.jpg,a.jpg", string.Join(",", read));
        Check("resume: follows a rename", "Better/a.jpg,Better/b.jpg,Better/c.jpg", string.Join(",", Media(P("main"))));
    }

    // Updates, from a pretend GitHub on this computer with a key made for the test.
    static void Updates()
    {
        Fresh();
        var key = System.Security.Cryptography.RSA.Create(2048);
        var program = Encoding.ASCII.GetBytes("new program");
        var signature = key.SignData(program, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        const string at = "http://127.0.0.1:47614/";
        string tag = "v1.2.0";
        var served = program;
        var listener = new System.Net.HttpListener();
        listener.Prefixes.Add(at);
        listener.Start();
        var server = System.Threading.Tasks.Task.Run(() =>
        {
            while (listener.IsListening)
            {
                System.Net.HttpListenerContext c;
                try { c = listener.GetContext(); }
                catch (Exception) { return; }   // expected: stopped
                var path = c.Request.Url.AbsolutePath;
                var body = path == "/exe" ? served : path == "/sig" ? signature : path == "/all" ? Encoding.UTF8.GetBytes(
                    "[{\"tag_name\":\"v1.1.5\",\"body\":\"## What's Changed\\r\\n* Faster **search** by @someone in https://example.invalid/1\\r\\n\\r\\n**Full Changelog**: x\"},"
                    + "{\"tag_name\":\"v1.2.0\",\"body\":\"- New\\r\\n  thing\"},{\"tag_name\":\"v1.1.0\",\"body\":\"- Already have this\"},"
                    + "{\"tag_name\":\"v1.3.0\",\"body\":\"- Not offered yet\"},{\"tag_name\":\"v1.1.7\",\"prerelease\":true,\"body\":\"- Trial\"},"
                    + "{\"tag_name\":\"v1.1.4\",\"body\":null}]") : Encoding.UTF8.GetBytes(
                    "{\"tag_name\":\"" + tag + "\",\"draft\":false,\"prerelease\":false,\"assets\":["
                    + "{\"name\":\"DiscCopyHelper.exe\",\"browser_download_url\":\"" + at + "exe\"},"
                    + "{\"name\":\"DiscCopyHelper.exe.sig\",\"browser_download_url\":\"" + at + "sig\"}]}");
                if (path == "/none") c.Response.StatusCode = 404;
                c.Response.OutputStream.Write(body, 0, body.Length);
                c.Response.Close();
            }
        });
        Directory.CreateDirectory(P("home"));
        var updater = new Updater(P("home")) { Latest = at + "latest", All = at + "all", Downloads = at, Key = key.ExportParameters(false), ReadVersion = p => "1.2.0" };
        var release = updater.Check("1.1.0-3-gabc-dirty");
        Check("update found", "1.2.0", release.Version.ToString());
        Check("notes for every newer version", "Version 1.2.0\r\n\u2022 New thing\r\n\r\nVersion 1.1.5\r\n\u2022 Faster search\r\n\r\nVersion 1.1.4\r\n\u2022 Fixes and improvements.", release.Notes);
        updater.All = at + "none";
        var unlisted = updater.Check("1.1.0");
        Check("offered without notes", "1.2.0 ", unlisted.Version + " " + unlisted.Notes);
        Check("no list is not a fault", true, unlisted.NotesError == null);
        updater.All = at + "sig";   // not JSON
        var garbled = updater.Check("1.1.0");
        Check("unreadable list is recorded", true, garbled.Version != null && garbled.NotesError != null);
        updater.All = at + "all";
        Check("same version", true, updater.Check("1.2.0") == null);
        Check("older release", true, updater.Check("1.10.0") == null);
        tag = "nightly";
        Check("not a version tag", true, updater.Check("1.1.0") == null);
        tag = "v1.2.0";
        updater.Latest = at + "none";
        Check("nothing released", true, updater.Check("1.1.0") == null);
        updater.Latest = at + "latest";
        Check("not skipped yet", false, updater.Skipped(release));
        updater.Skip(release);
        Check("skipped", true, updater.Skipped(release));

        var exe = P("app.exe");
        File.WriteAllText(exe, "old program");
        Func<string> refused = () =>
        {
            try { updater.Install(release, exe); return "installed"; }
            catch (InvalidDataException) { return File.ReadAllText(exe); }   // expected: refused
        };
        served = Encoding.ASCII.GetBytes("tampered");
        Check("unsigned program refused", "old program", refused());
        served = program;
        updater.ReadVersion = p => "1.0.0";
        Check("old program passed off as new refused", "old program", refused());
        updater.ReadVersion = p => "1.2.0";
        updater.Downloads = "https://example.invalid/";
        Check("download from elsewhere refused", "old program", refused());
        updater.Downloads = at;
        updater.Install(release, exe);
        Check("installed", "new program", File.ReadAllText(exe));
        Check("old one kept", "old program", File.ReadAllText(exe + ".old"));
        Updater.Tidy(exe);
        Check("tidied", false, File.Exists(exe + ".old"));
        listener.Stop();

        // A connection that drops part way is a connection problem, not a fault in the program.
        var drop = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 47615);
        drop.Start();
        var dropping = System.Threading.Tasks.Task.Run(() =>
        {
            using (var client = drop.AcceptTcpClient())
            {
                var stream = client.GetStream();
                stream.Read(new byte[4096], 0, 4096);
                var head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 1000\r\n\r\nabc");
                stream.Write(head, 0, head.Length);
            }
        });
        updater.Latest = "http://127.0.0.1:47615/";
        string outcome = "no error";
        try { updater.Check("1.0.0"); }
        catch (System.Net.WebException) { outcome = "connection"; }   // expected
        catch (Exception ex) { outcome = "other: " + ex.GetType().Name; }   // expected to fail the check below
        Check("dropped download", "connection", outcome);
        drop.Stop();

        // The key built into the program is the one the release pipeline checks against.
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(root.FullName, "release"))) root = root.Parent;
        var published = System.Security.Cryptography.RSA.Create();
        published.ImportFromPem(File.ReadAllText(Path.Combine(root.FullName, "release", "public-key.pem")));
        var builtIn = new Updater(".").Key;
        Check("public key matches: modulus", Convert.ToBase64String(published.ExportParameters(false).Modulus), Convert.ToBase64String(builtIn.Modulus));
        Check("public key matches: exponent", Convert.ToBase64String(published.ExportParameters(false).Exponent), Convert.ToBase64String(builtIn.Exponent));
    }

    static void Searching()
    {
        var folder = Path.Combine("x", "Beach 2004");
        var paths = new List<string> { Path.Combine(folder, "IMG_001.jpg"), Path.Combine(folder, "IMG_002.jpg"), Path.Combine(folder, "Dog.jpg") };
        Func<string, string> found = typed => string.Join(",", DiscCopyHelper.Search.Files(typed, folder, paths).ConvertAll(p => Path.GetFileName(p)));
        Check("no search finds all", "IMG_001.jpg,IMG_002.jpg,Dog.jpg", found(""));
        Check("folder name finds all", "IMG_001.jpg,IMG_002.jpg,Dog.jpg", found("beach"));
        Check("file name", "Dog.jpg", found("DOG"));
        Check("folder and file words", "IMG_002.jpg", found("002  beach"));
        Check("nothing", "", found("cat"));
        Check("not the folders above", "", found("x"));
    }

    static void Drives()
    {
        var all = new List<string> { "D:", "E:" };
        var none = new List<string>();
        var d = new List<string> { "D:" };
        var e = new List<string> { "E:" };
        Func<List<string>, List<string>, string, string> pick = (ready, was, current) => DiscCopyHelper.DiscChoice.Pick(all, ready, was, current);
        Check("starts on the drive with a disc", "E:", pick(e, none, null));
        Check("starts on the first when empty", "D:", pick(none, none, null));
        Check("stays when another disc goes in", "E:", pick(all, e, "E:"));
        Check("an empty drive can be picked", "E:", pick(d, d, "E:"));
        Check("taking the disc out stays there", "D:", pick(e, all, "D:"));
        Check("moves to a disc just put in", "E:", pick(e, none, "D:"));
        Check("drive unplugged", "D:", DiscCopyHelper.DiscChoice.Pick(d, d, d, "E:"));
        Check("no drives", true, DiscCopyHelper.DiscChoice.Pick(none, none, none, "D:") == null);
    }

    static Library Fresh()
    {
        tmp = Path.Combine(Path.GetTempPath(), "dch-" + Guid.NewGuid().ToString("N"));
        var lib = new Library(P("home")) { Reserve = 0 };
        lib.SetFolders(new[] { P("main") }, P("backup"));
        return lib;
    }

    static void Movie(string disc, string content)
    {
        Directory.CreateDirectory(P(disc, "VIDEO_TS"));
        File.WriteAllText(P(disc, "VIDEO_TS", "VTS_01_1.VOB"), content);
        File.SetLastWriteTime(P(disc, "VIDEO_TS", "VTS_01_1.VOB"), new DateTime(1980, 1, 1));
    }

    static int Main()
    {
        var lib = Fresh();
        Photo(P("disc", "a.jpg"), "a", "2008:07:04 12:00:00");
        Photo(P("disc", "copy", "renamed.jpg"), "a", "2008:07:04 12:00:00");
        Photo(P("disc", "later.jpg"), "b", "2009:01:01 12:00:00");
        Photo(P("disc", "tiny.jpg"), "t", null, 80);
        var scan = Library.Scan(P("disc"));
        Check("earliest date", new DateTime(2008, 7, 4, 12, 0, 0), scan.Taken);
        Check("thumbnails", 1, scan.Thumbnails);
        var r = Run(lib, P("disc"), "Lake: trip?");
        Check("copied", 2, r.Copied);
        Check("repeats on the disc", 1, r.Repeats);
        Check("already had", 0, r.Duplicates);
        Check("layout", "2008-07-04 Lake trip/a.jpg,2008-07-04 Lake trip/later.jpg", string.Join(",", Media(P("main"))));
        Check("backup", string.Join(",", Media(P("main"))), string.Join(",", Media(P("backup"))));

        lib = new Library(P("home")) { Reserve = 0 };   // restart the program
        r = Run(lib, P("disc"), "again");
        Check("second time copied", 0, r.Copied);
        Check("no empty folder", null, r.Folder);

        Directory.Move(P("main", "2008-07-04 Lake trip"), P("main", "Renamed by her"));
        Check("renamed folder not recopied", 0, Run(lib, P("disc"), "x").Copied);
        File.Delete(P("main", "Renamed by her", "a.jpg"));
        Check("deleted file recopied", 1, Run(lib, P("disc"), "x").Copied);

        lib = Fresh();
        Photo(P("disc", "nodate.jpg"), "n");
        Directory.Move(P("backup"), P("away"));
        Check("backup waiting", 1, Run(lib, P("disc"), "").BackupWaiting);
        Check("backup unplugged code", "301", Codes(lib.Problems.Take()));
        Check("upload date used", "2026-01-02 Disc/nodate.jpg", Media(P("main"))[0]);
        Directory.Move(P("away"), P("backup"));
        Check("backup catches up", 0, lib.SyncBackup());

        lib = Fresh();
        Movie("d1", "one");
        Movie("d2", "two");
        Run(lib, P("d1"), "Wedding");
        Run(lib, P("d2"), "Wedding");
        Check("movies stay apart", "2026-01-02 Wedding (2)/VIDEO_TS/VTS_01_1.VOB,2026-01-02 Wedding/VIDEO_TS/VTS_01_1.VOB",
              string.Join(",", Media(P("main"))));
        Check("same movie skipped", 0, Run(lib, P("d1"), "Other").Copied);

        lib = Fresh();
        lib.SetFolders(new[] { P("first"), P("second") }, null);
        Directory.Delete(P("first"), true);
        Photo(P("disc", "a.jpg"), "a");
        Run(lib, P("disc"), "x");
        Check("uses next drive", 1, Media(P("second")).Count);
        lib.Reserve = long.MaxValue / 2;
        try { Run(lib, P("disc"), "x"); Check("no space", "error", "none"); }
        catch (NoSpaceException) { }

        lib = Fresh();
        Photo(P("disc", "good.jpg"), "g");
        Photo(P("disc", "bad.jpg"), "b");
        var found = Library.Scan(P("disc"));
        File.Delete(P("disc", "bad.jpg"));   // stands in for a scratched file
        var copied = lib.Copy(found, "x", (a, b, c) => { }, () => false);
        Check("good file still copied", 1, copied.Copied);
        Check("unreadable file code", "203", Codes(copied.Problems));

        lib = Fresh();
        Movie("d1", "one");
        File.WriteAllText(P("d1", "VIDEO_TS", "VTS_02_1.VOB"), "two");
        found = Library.Scan(P("d1"));
        File.Delete(P("d1", "VIDEO_TS", "VTS_02_1.VOB"));
        Check("broken movie codes", "203,207", Codes(lib.Copy(found, "m", (a, b, c) => { }, () => false).Problems));

        // The second copy of each photo isn't read at all, unless the first is bad.
        lib = Fresh();
        foreach (var folder in new[] { "DCIM", "Pictures" })
        {
            Photo(P("twins", folder, "1.jpg"), "one");
            Photo(P("twins", folder, "2.jpg"), "two");
        }
        var both = Library.Scan(P("twins"));
        Check("twins found", 2, both.Twins.Count);
        Check("counted once", 2, both.Distinct);
        File.Delete(P("twins", "Pictures", "1.jpg"));   // reading it would be an error
        File.Delete(P("twins", "DCIM", "2.jpg"));       // stands in for a scratched first copy
        var outcome = lib.Copy(both, "t", (a, b, c) => { }, () => false);
        Check("both photos saved", 2, outcome.Copied);
        Check("only the bad one reported", 1, outcome.Problems.Count);
        Check("skipped twin counted", 1, outcome.Repeats);
        var skip = outcome.Skipped.Single();
        Check("skip not fully compared", false, skip.FullyCompared);
        Check("skip points at the kept copy", true, File.Exists(skip.Kept) && skip.Kept.EndsWith("1.jpg"));
        outcome = lib.Copy(Library.Scan(P("twins")), "again", (a, b, c) => { }, () => false);
        Check("already had: listed", true, outcome.Skipped.All(x => x.Kept != null && File.Exists(x.Kept)));
        Check("already had: one row each", outcome.Duplicates + outcome.Repeats, outcome.Skipped.Count);

        // A backup chosen later gets everything already saved.
        lib = Fresh();
        lib.SetFolders(new[] { P("main") }, null);
        Photo(P("late", "1.jpg"), "one");
        Photo(P("late", "2.jpg"), "two");
        Run(lib, P("late"), "x");
        lib.SetFolders(new[] { P("main") }, P("backup"));
        long pendingBytes;
        Check("waiting for backup", 2, lib.BackupPending(out pendingBytes));
        Check("sizes counted", true, pendingBytes > 0);
        Check("stopped right away", 2, lib.SyncBackup(() => true));
        Check("all backed up", 0, lib.SyncBackup());
        Check("nothing waiting", 0, lib.BackupPending(out pendingBytes));

        // The Deleted tab: put back, or remove for good.
        lib = Fresh();
        Photo(P("bin", "1.jpg"), "one");
        Photo(P("bin", "2.jpg"), "two");
        Run(lib, P("bin"), "x");
        var saved = Directory.GetFiles(P("main"), "*.jpg", SearchOption.AllDirectories).OrderBy(f => f).ToArray();
        var binned = lib.Delete(saved);
        lib.RestoreDeleted(new[] { binned[0].To });
        Check("restored to where it was", true, File.Exists(binned[0].From));
        lib.DeleteForever(new[] { binned[1].To });
        Check("gone for good", false, File.Exists(binned[1].To));
        lib.DeleteForever(new[] { binned[0].From });
        Check("never removes a kept picture", true, File.Exists(binned[0].From));

        // Safe to put away only when everything is saved and backed up.
        lib = Fresh();
        Photo(P("safe", "DCIM", "1.jpg"), "one");
        Photo(P("safe", "Pictures", "1.jpg"), "one");
        Photo(P("safe", "DCIM", "2.jpg"), "two");
        var safeDisc = Library.Scan(P("safe"));
        var safeCopy = lib.Copy(safeDisc, "s", (a, b, c) => { }, () => false);
        Check("safe", null, lib.WhyNotSafe(safeDisc, safeCopy));
        var spare = Directory.GetFiles(P("backup"), "2.jpg", SearchOption.AllDirectories)[0];
        File.WriteAllText(spare, "damaged");
        Check("damaged backup noticed", true, lib.WhyNotSafe(safeDisc, safeCopy) != null);
        lib.SetFolders(new[] { P("main") }, null);
        Check("no backup: keep the disc", true, lib.WhyNotSafe(safeDisc, safeCopy) != null);

        // Renaming keeps the records and the backup in step.
        lib = Fresh();
        Photo(P("ren", "1.jpg"), "one");
        var first = Run(lib, P("ren"), "before");
        var renamed = lib.Rename(first.Folder, "After");
        Check("renamed", true, File.Exists(Path.Combine(renamed, "1.jpg")));
        Check("backup renamed", true, File.Exists(P("backup", "After", "1.jpg")));
        Check("still known", 0, Run(lib, P("ren"), "again").Copied);

        // An edited picture keeps its original, and the disc doesn't bring it back.
        var picture = Path.Combine(renamed, "1.jpg");
        var untouched = Library.HashFile(picture);
        lib.Edit(picture, (from, to) => File.WriteAllText(to, "turned"));
        Check("changed", "turned", File.ReadAllText(picture));
        Check("edit not brought back", 0, Run(lib, P("ren"), "again").Copied);
        Check("edit gets backed up", 0, lib.SyncBackup());
        lib.Delete(new[] { picture });
        Check("deleted edit not brought back", 0, Run(lib, P("ren"), "again").Copied);
        lib.RestoreDeleted(Directory.GetFiles(P("main", Library.DeletedFolder), "*", SearchOption.AllDirectories));
        Check("original put back", true, lib.PutOriginalBack(picture));
        Check("same as before", untouched, Library.HashFile(picture));
        Check("nothing left to undo", false, lib.PutOriginalBack(picture));

        Check("counted apart", "2 photos and 1 video", Library.Count(new[] { "a.jpg", "b.PNG", "c.mp4" }));
        Check("only videos", "2 videos", Library.Count(new[] { "a.mov", "VTS_01_1.VOB", "VTS_01_0.IFO" }));
        Check("one photo", "1 photo", Library.Count(new[] { "a.jpg" }));

        // A backup inside the pictures is no backup.
        lib = Fresh();
        lib.SetFolders(new[] { P("main") }, P("main"));
        Photo(P("same", "1.jpg"), "one");
        var sameDisc = Library.Scan(P("same"));
        var sameCopy = lib.Copy(sameDisc, "s", (a, b, c) => { }, () => false);
        Check("same folder is not safe", true, lib.WhyNotSafe(sameDisc, sameCopy) != null);
        Check("nested folders overlap", true, Library.Overlaps(P("main"), P("main", "backup")));
        Check("similar names don't", false, Library.Overlaps(P("main"), P("main backup")));

        // Types that aren't copied stop the all-clear.
        lib = Fresh();
        Photo(P("odd", "1.jpg"), "one");
        Photo(P("odd", "home.vro"), "video");
        File.WriteAllBytes(P("odd", "home.vro"), new byte[20000]);
        File.WriteAllBytes(P("odd", "tiny.mod"), new byte[500]);
        var oddDisc = Library.Scan(P("odd"));
        Check("uncopied noticed", 1, oddDisc.Unsupported.Count);
        Check("keep that disc", true, lib.WhyNotSafe(oddDisc, lib.Copy(oddDisc, "o", (a, b, c) => { }, () => false)) != null);

        // Deleted pictures stay away unless she says otherwise.
        lib = Fresh();
        Photo(P("back", "1.jpg"), "one");
        var one = Run(lib, P("back"), "x");
        lib.DeleteForever(lib.Delete(Directory.GetFiles(one.Folder)).Select(m => m.To).ToList());
        var no = lib.Copy(Library.Scan(P("back")), "y", (a, b, c) => { }, () => false, () => false);
        Check("left deleted, and said so", 1, no.LeftDeleted.Count);
        var yes = lib.Copy(Library.Scan(P("back")), "y", (a, b, c) => { }, () => false, () => true);
        Check("brought back", 1, yes.Copied);
        Check("then known normally", 0, lib.Copy(Library.Scan(P("back")), "z", (a, b, c) => { }, () => false).LeftDeleted.Count);

        lib = Fresh();
        Photo(P("nodrive", "1.jpg"), "one");
        Directory.Delete(P("main"), true);
        string what = "copied";
        try { Run(lib, P("nodrive"), "x"); }
        catch (NoDriveException) { what = "no drive"; }   // expected: that is the check
        Check("unplugged is not 'full'", "no drive", what);

        // The disc spins from when the tray closes until the disc is read, or gives up.
        var watch = new TrayWatch();
        var t = new DateTime(2026, 1, 1);
        Check("empty closed drive", false, watch.Waiting(false, false, t));
        Check("tray open", false, watch.Waiting(true, false, t));
        Check("just closed", true, watch.Waiting(false, false, t.AddSeconds(2)));
        Check("still spinning up", true, watch.Waiting(false, false, t.AddSeconds(10)));
        Check("disc ready", false, watch.Waiting(false, true, t.AddSeconds(12)));
        watch.Waiting(true, false, t.AddSeconds(30));
        watch.Waiting(false, false, t.AddSeconds(31));
        Check("no disc after all", false, watch.Waiting(false, false, t.AddSeconds(60)));

        // A disc that was copied before is recognized; a different or unfinished one isn't.
        lib = Fresh();
        Photo(P("disc", "a.jpg"), "a");
        var print = Library.Fingerprint(P("disc"));
        Check("new disc", null, lib.Recall(print));
        var half = Library.Scan(P("disc"));
        lib.Copy(half, "x", (a, b, c) => { }, () => true);
        Check("stopped copy not remembered", null, lib.Recall(print));
        Run(lib, P("disc"), "Lake");
        lib = new Library(P("home")) { Reserve = 0 };
        Check("recognized after restart", "2026-01-02 Lake", lib.Recall(Library.Fingerprint(P("disc"))).Folder);
        Run(lib, P("disc"), "Again");
        Check("first folder kept", "2026-01-02 Lake", lib.Recall(print).Folder);
        Photo(P("disc", "b.jpg"), "b");
        Check("different disc", null, lib.Recall(Library.Fingerprint(P("disc"))));

        // Deleting is reversible, and deleted pictures don't come back from the disc.
        lib = Fresh();
        Photo(P("disc", "a.jpg"), "a", "2008:07:04 12:00:00");
        Photo(P("disc", "b.jpg"), "b", "2008:07:04 12:00:00");
        Run(lib, P("disc"), "Lake");
        var gone = lib.Delete(new[] { P("main", "2008-07-04 Lake", "a.jpg") });
        Check("moved aside", true, File.Exists(P("main", "Deleted pictures", "2008-07-04 Lake", "a.jpg")));
        Check("backup kept", true, File.Exists(P("backup", "2008-07-04 Lake", "a.jpg")));
        lib = new Library(P("home")) { Reserve = 0 };
        Check("not copied back", 0, Run(lib, P("disc"), "Lake").Copied);
        lib.Restore(gone);
        Check("undo", true, File.Exists(P("main", "2008-07-04 Lake", "a.jpg")));
        lib.Delete(new[] { P("main", "2008-07-04 Lake", "a.jpg"), P("main", "2008-07-04 Lake", "b.jpg") });
        Check("empty folder tidied", false, Directory.Exists(P("main", "2008-07-04 Lake")));
        lib.EmptyDeleted();
        Check("emptied", 0, lib.DeletedFolders().Count);
        Check("not copied back after emptying", 0, Run(lib, P("disc"), "Lake").Copied);
        Check("no delete problems", "", Codes(lib.Problems.Take()));

        // A film scan: no camera date, so the date on the disc is used.
        lib = Fresh();
        Photo(P("scan", "a.jpg"), "a");
        File.SetLastWriteTime(P("scan", "a.jpg"), new DateTime(2008, 8, 29, 17, 14, 0));
        Run(lib, P("scan"), "Lake");
        Check("disc date used", "2008-08-29 Lake/a.jpg", Media(P("main"))[0]);

        // Layout of a real 2008 Walgreens disc.
        lib = Fresh();
        Directory.CreateDirectory(P("wg"));
        File.WriteAllText(P("wg", "autorun.inf"), "x");
        File.WriteAllText(P("wg", "Walgreens.exe"), "x");
        foreach (var folder in new[] { "DCIM", "OTHERS", "Pictures", "styles", "template", "VIEWER" })
            Photo(P("wg", folder, folder + ".jpg"), folder);
        Photo(P("wg", "ShoppingCartWorkspaceIcon.png"), "icon");
        Check("viewer artwork skipped", "DCIM.jpg,Pictures.jpg",
              string.Join(",", Library.Scan(P("wg")).Files.Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)));
        Check("artwork counted", 5, Library.Scan(P("wg")).ViewerImages);
        File.Delete(P("wg", "autorun.inf"));
                Check("ordinary folders untouched", 7, Library.Scan(P("wg")).Files.Count);

        // The report settings file.
        lib = Fresh();
        Directory.CreateDirectory(P("config"));
        Check("no config, no reports", true, Reporter.FromConfig(P("config")) == null);
        File.WriteAllText(P("config", "report.config"), "# comment\r\nurl=\r\ntoken=x\r\n");
        Check("empty address, no reports", true, Reporter.FromConfig(P("config")) == null);
        File.WriteAllText(P("config", "report.config"), " URL = https://example.invalid/hook?a=b \r\n", Encoding.UTF8);
        Check("address read", true, Reporter.FromConfig(P("config")) != null);

        // Reports, against a pretend server on this computer (never the real one).
        lib = Fresh();
        Directory.CreateDirectory(P("home"));
        File.WriteAllText(P("home", "report.config"), "url=http://127.0.0.1:47613/hook\r\ntoken=test-token\r\n");
        var listener = new System.Net.HttpListener();
        listener.Prefixes.Add("http://127.0.0.1:47613/");
        var reporter = Reporter.FromConfig(P("home"));
        var bad = new Problem(203, "E:\\Pictures\\a \"b\".jpg", new IOException("line1\nline2"));
        reporter.Queue(reporter.ErrorReport("1.0", new[] { bad }, null));
        Check("offline keeps the report", true, reporter.Flush() != null && Directory.GetFiles(P("home", "outbox")).Length == 1);
        listener.Start();
        string auth = null, posted = null;
        var server = System.Threading.Tasks.Task.Run(() =>
        {
            var c = listener.GetContext();
            auth = c.Request.Headers["Authorization"];
            posted = new StreamReader(c.Request.InputStream, Encoding.UTF8).ReadToEnd();
            c.Response.Close();
        });
        Check("sent", null, reporter.Flush());
        server.Wait(5000);
        listener.Stop();
        Check("outbox emptied", 0, Directory.GetFiles(P("home", "outbox")).Length);
        Check("has token", "Bearer test-token", auth);
        var json = System.Text.Json.JsonDocument.Parse(posted).RootElement;
        Check("json code", "DCH-203", json.GetProperty("problems")[0].GetProperty("code").GetString());
        Check("json escaping", bad.About, json.GetProperty("problems")[0].GetProperty("about").GetString());
        Check("has timestamp", true, json.GetProperty("created_utc").GetString().EndsWith("Z"));

        StuckDiscs();
        Resuming();
        Updates();
        Searching();
        Drives();

        // Every "catch" must report its problem, pass it on, or say why it is expected.
        var source = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(source.FullName, "src"))) source = source.Parent;
        foreach (var file in Directory.GetFiles(Path.Combine(source.FullName, "src"), "*.cs"))
        {
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(lines[i], @"\bcatch\b\s*(\(|\{|$)")) continue;
                var body = string.Join(" ", lines.Skip(i).Take(10));
                if (!System.Text.RegularExpressions.Regex.IsMatch(body, @"Problem|Fail\(|expected|throw |Error = |MessageBox|ErrorDialog"))
                    Check("silent catch", "reported", Path.GetFileName(file) + ":" + (i + 1));
            }
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(string.Join("\n", lines), @"(?:Problem\(|Problems\.Add\(|Fail\(|Code\()(\d{3})"))
                Check("code " + m.Groups[1].Value + " has a message", true, Errors.Messages.ContainsKey(int.Parse(m.Groups[1].Value)));
        }

        Console.WriteLine(failures == 0 ? "All tests passed." : failures + " failure(s).");
        return failures;
    }
}
