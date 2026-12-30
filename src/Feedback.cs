// "Report a problem or idea": sends a report, or saves it as a text file she can send herself.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    class FeedbackForm : Form
    {
        readonly Library library;
        readonly string home, lastResult;
        readonly ComboBox kind;
        readonly TextBox message;

        public FeedbackForm(Library library, string home, string lastResult)
        {
            this.library = library;
            this.home = home;
            this.lastResult = lastResult;
            Theme.Prepare(this);
            Text = "Report a problem or idea";
            ClientSize = new Size(640, 470);
            MinimizeBox = MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16), AutoScroll = true };
            kind = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 590 };
            kind.Items.AddRange(new object[] { "Something went wrong", "I have an idea", "I have a question" });
            kind.SelectedIndex = 0;
            message = new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Width = 590, Height = 210, Margin = new Padding(3, 8, 3, 8) };
            bool online = Reporter.Current != null;
            var save = new Button { Text = online ? "Send report" : "Save report", AutoSize = true, Padding = new Padding(12, 6, 12, 6) };
            save.Click += (s, e) => Save();
            layout.Controls.AddRange(new Control[]
            {
                kind,
                new Label { Text = "Tell us what happened, or what you'd like:", AutoSize = true, Margin = new Padding(3, 12, 3, 0) },
                message,
                new Label { Text = (online ? "The report is sent to the person who helps you." : "The report is saved to your Desktop. Send it to the person who helps you.") + " It also lists your drives, folder names and recent problems.", AutoSize = true, MaximumSize = new Size(590, 0), Margin = new Padding(3, 0, 3, 12) },
                save
            });
            Controls.Add(layout);
            Theme.Finish(this);
        }

        string Report()
        {
            var text = new StringBuilder();
            text.AppendLine("Disc Copy Helper report, " + DateTime.Now);
            text.AppendLine("Kind: " + kind.SelectedItem);
            text.AppendLine().AppendLine(message.Text).AppendLine();
            text.AppendLine("--- Details ---");
            text.AppendLine("Version: " + Application.ProductVersion + " (built " + Reporter.Built + ")");
            text.AppendLine("Windows: " + Environment.OSVersion.VersionString);
            foreach (var d in DriveInfo.GetDrives())
                text.AppendLine("Drive " + d.Name + " " + d.DriveType + (d.IsReady ? ", " + d.AvailableFreeSpace / (1L << 30) + " GB free" : ", not ready"));
            foreach (var f in library.Folders)
                text.AppendLine("Saving to: " + f.Path + (library.Locate(f) == null ? " (not plugged in)" : ""));
            text.AppendLine("Backup: " + (library.Backup == null ? "none" : library.Backup.Path));
            text.AppendLine("Last copy: " + (lastResult ?? "none since the program was opened"));
            var log = Path.Combine(home, "problems.txt");
            if (File.Exists(log))
            {
                var lines = File.ReadAllLines(log);
                text.AppendLine().AppendLine("--- Recent problems ---");
                foreach (var line in lines.Skip(Math.Max(0, lines.Length - 100))) text.AppendLine(line);
            }
            return text.ToString();
        }

        void Save()
        {
            if (message.Text.Trim() == "")
            {
                MessageBox.Show("Please type a few words first.", Text);
                return;
            }
            var report = Report();
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                                    "Disc Copy Helper report " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") + ".txt");
            if (Reporter.Current == null)
            {
                if (!SaveToDesktop(path, report)) return;
                MessageBox.Show("Saved to your Desktop:\n" + Path.GetFileName(path), Text);
                Close();
                return;
            }
            try
            {
                Reporter.Current.Queue(Reporter.Current.FeedbackReport(Application.ProductVersion, (string)kind.SelectedItem, message.Text, report));
            }
            catch (Exception ex)
            {
                SaveToDesktop(path, report);
                ErrorDialog.Show(home, new[] { new Problem(601, path, ex) });
                return;
            }
            Enabled = false;
            Reporter.Current.FlushInBackground(error =>
            {
                if (IsDisposed) return;
                BeginInvoke((Action)(() =>
                {
                    if (error == null) MessageBox.Show("Sent. Thank you!", Text);
                    else
                    {
                        // Offline or the server is down: it stays queued, and she has a copy too.
                        SaveToDesktop(path, report);
                        ErrorDialog.Show(home, new[] { new Problem(605, path, error) });
                    }
                    Close();
                }));
            });
        }

        bool SaveToDesktop(string path, string report)
        {
            try { File.WriteAllText(path, report, Encoding.UTF8); return true; }
            catch (Exception ex) { ErrorDialog.Show(home, new[] { new Problem(601, path, ex) }, report); return false; }
        }
    }
}
