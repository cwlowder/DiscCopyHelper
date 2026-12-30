// The popup for every error: code, message, expandable details and a copy button.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    class ErrorDialog : Form
    {
        ErrorDialog(string summary, string details, bool send)
        {
            var sent = new Label { Dock = DockStyle.Bottom, AutoSize = true, MaximumSize = new Size(600, 0), Text = send ? "Sending a report..." : "" };
            if (send)
                Shown += (s, e) => Reporter.Current.FlushInBackground(error =>
                {
                    if (IsDisposed) return;
                    try
                    {
                        BeginInvoke((Action)(() => sent.Text = error == null
                            ? "A report was sent to the person who helps you."
                            : Errors.Code(605) + ": " + Errors.Messages[605]));
                    }
                    catch (InvalidOperationException) { }   // expected: the popup was just closed
                });
            Theme.Prepare(this);
            Text = "Disc Copy Helper - Problem";
            ClientSize = new Size(640, 260);
            MinimizeBox = MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            var message = new TextBox { Multiline = true, ReadOnly = true, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = summary, TabStop = false, BackColor = SystemColors.Control };
            var box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Bottom, Height = 200, Visible = false, Font = new Font("Consolas", 10), Text = details };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 8, 0, 8) };
            var toggle = new Button { Text = "Show details ▼", AutoSize = true, Padding = new Padding(8, 4, 8, 4) };
            var copy = new Button { Text = "Copy", AutoSize = true, Padding = new Padding(8, 4, 8, 4) };
            var close = new Button { Text = "Close", AutoSize = true, Padding = new Padding(8, 4, 8, 4), DialogResult = DialogResult.OK };
            toggle.Click += (s, e) =>
            {
                bool show = !box.Visible;
                int change = show ? box.Height : -box.Height;
                box.Visible = show;
                Height += change;
                var screen = Screen.FromControl(this).WorkingArea;   // don't run off the bottom
                Top = Math.Max(screen.Top, Math.Min(Top, screen.Bottom - Height));
                toggle.Text = show ? "Hide details ▲" : "Show details ▼";
            };
            copy.Click += (s, e) =>
            {
                try { Clipboard.SetText(details); copy.Text = "Copied!"; }
                catch (Exception ex) { MessageBox.Show(Errors.Code(603) + ": " + Errors.Messages[603] + "\n\n" + ex.Message, Text); }
            };
            buttons.Controls.AddRange(new Control[] { toggle, copy, close });
            Padding = new Padding(16);
            Controls.Add(message);
            Controls.Add(sent);
            Controls.Add(buttons);
            Controls.Add(box);
            AcceptButton = CancelButton = close;
            ActiveControl = close;
            Theme.Finish(this);
        }

        /// Show the problems and add them to the log. Must be called on a window thread.
        public static void Show(string home, IList<Problem> problems, string note = null)
        {
            if (problems.Count == 0) return;
            var warnings = problems.Where(p => Errors.Warnings.Contains(p.Number)).ToList();
            if (warnings.Count > 0)
            {
                try { File.AppendAllLines(Path.Combine(home, "problems.txt"), warnings.Select(p => p.ToString())); }
                catch (Exception ex) { problems = problems.Concat(new[] { new Problem(604, home, ex) }).ToList(); }
                var lines = warnings.Select(p => Errors.Messages[p.Number] + (p.Number == 301 || p.Number == 403 ? "\n" + p.About : "")).Distinct();
                MessageBox.Show(string.Join("\n\n", lines), "Disc Copy Helper", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                problems = problems.Where(p => !Errors.Warnings.Contains(p.Number)).ToList();
                if (problems.Count == 0) return;
            }
            var details = new StringBuilder();
            details.AppendLine("Disc Copy Helper " + Application.ProductVersion + " (built " + Reporter.Built + ") on " + Environment.OSVersion.VersionString);
            if (note != null) details.AppendLine(note);
            foreach (var p in problems.Take(200)) details.AppendLine(p.ToString());
            if (problems.Count > 200) details.AppendLine("... and " + (problems.Count - 200) + " more in problems.txt");

            var summary = Problem.Summary(problems);
            try { File.AppendAllLines(Path.Combine(home, "problems.txt"), problems.Select(p => p.ToString())); }
            catch (Exception ex)
            {
                summary += "\r\n\r\n" + Errors.Code(604) + ": " + Errors.Messages[604];
                details.AppendLine(new Problem(604, home, ex).ToString());
            }

            bool send = false;
            if (Reporter.Current != null)
                try
                {
                    Reporter.Current.Queue(Reporter.Current.ErrorReport(Application.ProductVersion, problems, note));
                    send = true;
                }
                catch (Exception ex) { details.AppendLine(new Problem(605, "saving the report", ex).ToString()); }

            var text = details.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
            try
            {
                using (var dialog = new ErrorDialog(summary.Replace("\r\n", "\n").Replace("\n", "\r\n"), text, send))
                    dialog.ShowDialog();
            }
            catch (Exception ex)   // last resort if the popup itself fails
            {
                MessageBox.Show(summary + "\n\n" + ex.Message + "\n\nPress Ctrl+C to copy this.\n\n" + text, "Disc Copy Helper");
            }
        }
    }
}
