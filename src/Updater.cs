// Looks for a newer release on GitHub and installs it. Only releases signed with the project's
// key are installed. No user interface here.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;

namespace DiscCopyHelper
{
    public class Release
    {
        public Version Version;
        public string ExeUrl, SignatureUrl;
        public string Notes = "";   // what's new in every version since the installed one
        public Exception NotesError;   // why there is no list, if that is the program's fault
    }

    public class Updater
    {
        // A fork needs its own address and key: see "Releases and updates" in the README.
        public const string LatestUrl = "https://api.github.com/repos/cwlowder/DiscCopyHelper/releases/latest";
        public const string ListUrl = "https://api.github.com/repos/cwlowder/DiscCopyHelper/releases?per_page=100";
        public const string DownloadPrefix = "https://github.com/cwlowder/DiscCopyHelper/releases/download/";
        const string Modulus = "rzThCglQGOCjb0rrEzo0Vql3ToWSskr9ZFy3NMWFv2IXjVCxzvhQ2j4rnebVLbW8wrOTmCsSgK16AzF7uI09jB7Fr2x7fBUDnV5RQ+4klxZzQ1MCKaMnfgdNyi2AfAwoB6+6UyOSJrBvr0hTAxJdCXt2HT6NuBvbHOS3ScGf1k+h3gJ3YOCwQweRo+AeFL3eRW1zXKC7N141RzHdXhlVxb/0V6rPhN/EA94iOZP9DsLFEYrx9sdegw3zAevmbyNS79Z68JzBMLQpBCIQXGjBnW/z4gNAv4elNesSPIdiw7DONwCjhmSh4zQMo2sF3Q3xyQ2kPnBC4KniBpWAqsABWhZ+1lXrxQtJ22kxDcF5VlYUMkTxoeQUJaPYEABre3rZ0UAZTe3FJIjeWA+yU4fYcTAIpMZP50UOEc2lCdwwPDHOz20xkcHEOWGl84MAFjfo1Q0COwMCm9u6lROXQ5Pfc6VXJNfCv4N3wWeeCNH25yOtuSfq5k5H3iiAwpM8ZuE3";   // matches release/public-key.pem
        const string Exponent = "AQAB";

        public const string ExeName = "DiscCopyHelper.exe", SignatureName = "DiscCopyHelper.exe.sig";
        const int Largest = 50 * 1024 * 1024;

        // Changed only by the tests.
        public string Latest = LatestUrl, All = ListUrl, Downloads = DownloadPrefix;
        public RSAParameters Key = new RSAParameters { Modulus = Convert.FromBase64String(Modulus), Exponent = Convert.FromBase64String(Exponent) };
        public Func<string, string> ReadVersion = path => System.Diagnostics.FileVersionInfo.GetVersionInfo(path).ProductVersion;

        readonly string home;
        public Updater(string homeFolder) { home = homeFolder; }

        [DataContract] class Asset
        {
            [DataMember(Name = "name")] public string Name = null;
            [DataMember(Name = "browser_download_url")] public string Url = null;
        }

        [DataContract] class Answer
        {
            [DataMember(Name = "tag_name")] public string Tag = null;
            [DataMember(Name = "draft")] public bool Draft = false;
            [DataMember(Name = "prerelease")] public bool Prerelease = false;
            [DataMember(Name = "body")] public string Body = null;
            [DataMember(Name = "assets")] public List<Asset> Assets = null;
        }

        /// "v1.2.3" or "1.2.3-4-gabc" as 1.2.3, or null if it isn't a version.
        public static Version Parse(string text)
        {
            if (text == null) return null;
            var parts = text.TrimStart('v').Split('-', '+')[0].Split('.');
            int major, minor, patch;
            return parts.Length == 3 && int.TryParse(parts[0], out major) && int.TryParse(parts[1], out minor) && int.TryParse(parts[2], out patch)
                ? new Version(major, minor, patch) : null;
        }

        /// The newest release, if it is newer than "current". Throws WebException if GitHub can't be reached.
        public Release Check(string current)
        {
            Answer answer;
            try
            {
                answer = Read<Answer>(Latest);
            }
            catch (WebException ex)
            {
                var response = ex.Response as HttpWebResponse;
                if (response != null && response.StatusCode == HttpStatusCode.NotFound) return null;   // expected: nothing released yet
                throw;
            }
            var version = Parse(answer.Tag);
            var mine = Parse(current);
            if (answer.Draft || answer.Prerelease || version == null || mine == null || version <= mine || answer.Assets == null) return null;
            var exe = answer.Assets.FirstOrDefault(a => a.Name == ExeName);
            var signature = answer.Assets.FirstOrDefault(a => a.Name == SignatureName);
            if (exe == null || signature == null) return null;
            var release = new Release { Version = version, ExeUrl = exe.Url, SignatureUrl = signature.Url };
            try { release.Notes = NotesBetween(mine, version); }
            catch (WebException) { }   // expected: a poor connection; the update is offered without the list
            catch (Exception ex) { release.NotesError = ex; }   // the window records it, and still offers the update
            return release;
        }

        T Read<T>(string url, TimeSpan? limit = null)
        {
            using (var stream = new MemoryStream(Get(url, limit)))
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }

        /// What's new after "mine" up to "newest", newest first.
        string NotesBetween(Version mine, Version newest)
        {
            var releases = Read<List<Answer>>(All, ListLongest).Where(a => !a.Draft && !a.Prerelease)
                .Select(a => new { Version = Parse(a.Tag), a.Body })
                .Where(a => a.Version != null && a.Version > mine && a.Version <= newest)
                .OrderByDescending(a => a.Version);
            return string.Join("\r\n\r\n", releases.Select(r => "Version " + r.Version + "\r\n" + Plain(r.Body)));
        }

        /// Release notes without the Markdown: one bullet to a line.
        static string Plain(string body)
        {
            var entries = new List<string>();
            foreach (var raw in (body ?? "").Split('\n'))
            {
                var line = raw.Trim();
                if (line == "" || line.StartsWith("#") || line.StartsWith("**Full Changelog")) continue;
                // An indented line that isn't a bullet of its own is the rest of the one above.
                if (entries.Count > 0 && char.IsWhiteSpace(raw[0]) && !line.StartsWith("- ") && !line.StartsWith("* "))
                    entries[entries.Count - 1] += " " + line;
                else entries.Add(line);
            }
            var lines = entries
                .Select(l => l.StartsWith("- ") || l.StartsWith("* ") ? "\u2022 " + l.Substring(2) : l)
                // GitHub's own notes end each line with who and where.
                .Select(l => System.Text.RegularExpressions.Regex.Replace(l, @" by @\S+ in https://\S+$", "").Replace("**", "").Replace("`", ""))
                .ToList();
            return lines.Count == 0 ? "\u2022 Fixes and improvements." : string.Join("\r\n", lines);
        }

        string SkipFile { get { return Path.Combine(home, "skipped-update.txt"); } }

        public void Skip(Release release) { File.WriteAllText(SkipFile, release.Version.ToString()); }

        public bool Skipped(Release release) { return File.Exists(SkipFile) && File.ReadAllText(SkipFile).Trim() == release.Version.ToString(); }

        /// Downloads the release and puts it where "exe" is. The old program is kept as ".old"
        /// until the next start. Nothing changes unless the download is genuine.
        public void Install(Release release, string exe)
        {
            if (!release.ExeUrl.StartsWith(Downloads, StringComparison.Ordinal) || !release.SignatureUrl.StartsWith(Downloads, StringComparison.Ordinal))
                throw new InvalidDataException("The download isn't from the project's releases.");
            var program = Get(release.ExeUrl);
            using (var rsa = RSA.Create())
            {
                rsa.ImportParameters(Key);
                if (!rsa.VerifyData(program, Get(release.SignatureUrl), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                    throw new InvalidDataException("The download isn't signed with the project's key.");
            }
            string fresh = exe + ".new", old = exe + ".old";
            File.WriteAllBytes(fresh, program);
            // An older release is signed too, so make sure it is the version that was promised.
            if (Parse(ReadVersion(fresh)) != release.Version)
            {
                File.Delete(fresh);
                throw new InvalidDataException("The download isn't version " + release.Version + ".");
            }
            if (File.Exists(old)) File.Delete(old);
            Swap(fresh, exe, old);
        }

        /// Puts "fresh" where the running program is. In one step where Windows allows it, so that
        /// switching the computer off can't leave no program at all.
        static void Swap(string fresh, string exe, string old)
        {
            try { File.Replace(fresh, exe, old); return; }
            catch (Exception) { }   // expected on some drives: done in two steps below, which reports failure
            if (File.Exists(exe))
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);   // Windows allows renaming a program that is running
            }
            try { File.Move(fresh, exe); }
            catch (Exception) { File.Move(old, exe); throw; }   // expected to reach the window, which reports it
        }

        /// Removes what the last update left behind.
        public static void Tidy(string exe)
        {
            foreach (var path in new[] { exe + ".old", exe + ".new" })
                try { File.Delete(path); }
                catch (Exception) { }   // expected: the old program is still closing; next time
        }

        public TimeSpan Longest = TimeSpan.FromMinutes(2);   // for one whole download
        // The list of what's new is optional, so it mustn't hold back the offer for long.
        public TimeSpan ListLongest = TimeSpan.FromSeconds(5);

        /// Every way the connection can fail comes out as a WebException.
        byte[] Get(string url, TimeSpan? limit = null)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "DiscCopyHelper";   // GitHub requires one
            var longest = limit ?? Longest;
            request.Timeout = request.ReadWriteTimeout = (int)Math.Min(30000, longest.TotalMilliseconds);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using (var response = request.GetResponse())
                using (var stream = response.GetResponseStream())
                {
                    var all = new MemoryStream();
                    var buffer = new byte[81920];
                    int n;
                    while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        all.Write(buffer, 0, n);
                        if (all.Length > Largest) throw new InvalidDataException("The download is far too big.");
                        if (clock.Elapsed > longest) throw new WebException("The download took too long.", WebExceptionStatus.Timeout);
                    }
                    return all.ToArray();
                }
            }
            catch (IOException ex) { throw new WebException("The connection was lost.", ex); }
        }
    }
}
