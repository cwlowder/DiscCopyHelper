// Sends error and feedback reports to the webhook named in report.config (see report.config.example). Reports are saved to disk first,
// so ones made while offline are sent later. No user interface here.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;

namespace DiscCopyHelper
{
    public class Reporter
    {
        const int Keep = 50;            // most unsent reports kept
        const int MaxProblems = 50;     // most problems in one report

        public static Reporter Current;

        readonly string home, outbox, url, token;
        readonly object sending = new object();

        public Reporter(string homeFolder, string url, string token)
        {
            home = homeFolder;
            this.url = url;
            this.token = token;
            outbox = Path.Combine(home, "outbox");
        }

        /// A value stamped into the program by the build, or null.
        static string Stamped(string key)
        {
            return typeof(Reporter).Assembly
                .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
                .Cast<System.Reflection.AssemblyMetadataAttribute>()
                .Where(a => a.Key == key).Select(a => a.Value).FirstOrDefault();
        }

        /// When this copy of the program was built.
        public static readonly string Built = Stamped("Built") ?? "unknown";

        public const string ConfigFile = "report.config";

        /// A reporter for the address in report.config, or null if there is no file or no address.
        public static Reporter FromConfig(string homeFolder)
        {
            var path = Path.Combine(homeFolder, ConfigFile);
            if (!File.Exists(path)) return null;
            string url = null, token = null;
            foreach (var line in File.ReadAllLines(path))
            {
                var parts = line.Split(new[] { '=' }, 2);
                if (parts.Length < 2) continue;   // comments and blank lines
                var key = parts[0].Trim().ToLowerInvariant();
                if (key == "url") url = parts[1].Trim();
                if (key == "token") token = parts[1].Trim();
            }
            return string.IsNullOrEmpty(url) ? null : new Reporter(homeFolder, url, token);
        }

        /// The fields every report has. The computer ID is random, not the computer's name.
        Dictionary<string, object> Header(string type, string version)
        {
            var idFile = Path.Combine(home, "computer-id.txt");
            if (!File.Exists(idFile)) File.WriteAllText(idFile, Guid.NewGuid().ToString("N"));
            var now = DateTimeOffset.Now;
            return new Dictionary<string, object>
            {
                { "app", "DiscCopyHelper" },
                { "version", version },
                { "built", Built },
                { "type", type },
                { "report_id", Guid.NewGuid().ToString() },
                { "computer_id", File.ReadAllText(idFile).Trim() },
                { "created_utc", now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) },
                { "created_local", now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture) },
                { "windows", Environment.OSVersion.VersionString },
            };
        }

        static string Cut(string text, int length)
        {
            return text == null || text.Length <= length ? text : text.Substring(0, length) + "...";
        }

        public string ErrorReport(string version, IList<Problem> problems, string context)
        {
            var report = Header("error", version);
            report["summary"] = Problem.Summary(problems);
            report["context"] = context;
            report["problem_count"] = problems.Count;
            report["codes"] = problems.Select(p => Errors.Code(p.Number)).Distinct().ToList();
            report["problems"] = problems.Take(MaxProblems).Select(p => new Dictionary<string, object>
            {
                { "code", Errors.Code(p.Number) },
                { "message", Errors.Messages[p.Number] },
                { "time_utc", p.When.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) },
                { "about", p.About },
                { "exception_type", p.Cause == null ? null : p.Cause.GetType().FullName },
                { "exception", p.Cause == null ? null : Cut(p.Cause.ToString(), 3000) },
            }).ToList();
            return Json(report);
        }

        public string FeedbackReport(string version, string kind, string message, string details)
        {
            var report = Header("feedback", version);
            report["kind"] = kind;
            report["message"] = Cut(message, 5000);
            report["details"] = Cut(details, 20000);
            return Json(report);
        }

        public static string Json(object value)
        {
            if (value == null) return "null";
            if (value is int) return ((int)value).ToString(CultureInfo.InvariantCulture);
            var text = value as string;
            if (text != null)
            {
                var b = new StringBuilder("\"");
                foreach (var c in text)
                    if (c == '"' || c == '\\') b.Append('\\').Append(c);
                    else if (c < 32) b.Append("\\u").Append(((int)c).ToString("x4"));
                    else b.Append(c);
                return b.Append('"').ToString();
            }
            var map = value as IDictionary;
            if (map != null)
                return "{" + string.Join(",", map.Keys.Cast<string>().Select(k => Json(k) + ":" + Json(map[k]))) + "}";
            return "[" + string.Join(",", ((IEnumerable)value).Cast<object>().Select(Json)) + "]";
        }

        public void Queue(string json)
        {
            Directory.CreateDirectory(outbox);
            var name = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") + ".json";
            File.WriteAllText(Path.Combine(outbox, name), json, new UTF8Encoding(false));
            foreach (var old in Directory.GetFiles(outbox, "*.json").OrderByDescending(f => f).Skip(Keep)) File.Delete(old);
        }

        /// Send everything waiting. Returns null if it all went, otherwise what stopped it.
        public Exception Flush()
        {
            lock (sending)
            {
                try
                {
                    if (!Directory.Exists(outbox)) return null;
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    foreach (var file in Directory.GetFiles(outbox, "*.json").OrderBy(f => f))
                    {
                        var body = File.ReadAllBytes(file);
                        var request = (HttpWebRequest)WebRequest.Create(url);
                        request.Method = "POST";
                        request.ContentType = "application/json";
                        request.UserAgent = "DiscCopyHelper";
                        if (!string.IsNullOrEmpty(token)) request.Headers["Authorization"] = "Bearer " + token;
                        request.AllowAutoRedirect = false;
                        request.Timeout = 15000;
                        using (var stream = request.GetRequestStream()) stream.Write(body, 0, body.Length);
                        using (var response = (HttpWebResponse)request.GetResponse())
                            if ((int)response.StatusCode >= 300) return new IOException("The server answered " + (int)response.StatusCode);
                        File.Delete(file);
                    }
                    return null;
                }
                catch (Exception ex)   // expected when offline: passed to the caller
                {
                    return ex;
                }
            }
        }

        /// Flush without making anyone wait. "done" gets null on success.
        public void FlushInBackground(Action<Exception> done = null)
        {
            new Thread(() =>
            {
                var error = Flush();
                if (error != null)
                    try { File.AppendAllText(Path.Combine(home, "problems.txt"), new Problem(605, url, error) + Environment.NewLine); }
                    catch (Exception ex) { error = new IOException(Errors.Messages[604], ex); }   // expected: passed to "done"
                if (done != null) done(error);
            }) { IsBackground = true }.Start();
        }
    }
}
