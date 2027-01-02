// "A new version is available", with Update and Skip, and the check that leads to it.
using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    class UpdateForm : Form
    {
        public UpdateForm(Updater updater, Release release)
        {
            Theme.Prepare(this);
            Text = "Update available";
            bool listed = release.Notes != "";
            ClientSize = new Size(520, listed ? 470 : 240);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            var words = new Label { Dock = listed ? DockStyle.Top : DockStyle.Fill, Height = 130, Text = "A new version of Disc Copy Helper is available (" + release.Version + "). You have " + Updater.Parse(Application.ProductVersion) + ".\n\nUpdating closes the program and opens it again. You may lose progress on anything you haven't finished.\n\nYour saved pictures and settings stay as they are." };
            var progress = new ProgressBar { Dock = DockStyle.Bottom, Height = 16, Style = ProgressBarStyle.Marquee, Visible = false };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
            var skip = Theme.Button("Skip");
            var update = Theme.Button("Update");
            bool working = false;
            skip.Click += (s, e) =>
            {
                try { updater.Skip(release); }
                catch (Exception ex) { Problem = new Problem(701, "remembering to skip", ex); }
                Close();
            };
            update.Click += (s, e) =>
            {
                working = true;
                update.Enabled = skip.Enabled = false;
                progress.Visible = true;
                words.Text = "Getting the new version. The program will close and open again...";
                var exe = Application.ExecutablePath;
                new Thread(() =>
                {
                    Exception error = null;
                    try { updater.Install(release, exe); }
                    catch (Exception ex) { error = ex; }   // expected when offline: dealt with below
                    BeginInvoke((Action)(() =>
                    {
                        working = false;
                        if (error == null) { DialogResult = DialogResult.OK; return; }
                        // No internet is an everyday thing; anything else is a real fault.
                        Problem = new Problem(error is WebException ? 702 : 701, release.ExeUrl, error);
                        Close();
                    }));
                }) { IsBackground = true }.Start();
            };
            FormClosing += (s, e) =>
            {
                if (working && e.CloseReason != CloseReason.WindowsShutDown && e.CloseReason != CloseReason.TaskManagerClosing) e.Cancel = true;
            };
            buttons.Controls.AddRange(new Control[] { skip, update });
            Padding = new Padding(18);
            if (listed)
            {
                var heading = new Label { Text = "What's new:", Dock = DockStyle.Top, Height = 24 };
                Controls.Add(new TextBox { Text = release.Notes, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = SystemColors.Window });
                Controls.Add(heading);
            }
            Controls.Add(words);
            Controls.Add(progress);
            Controls.Add(buttons);
            AcceptButton = update;
            ActiveControl = update;
            Theme.Finish(this);
        }

        public Problem Problem;   // why the update didn't happen
    }

    partial class MainForm
    {
        Updater updater;
        Release offer;   // found, and waiting for a quiet moment to be shown
        bool checkingUpdate, updateAsked;
        public bool RestartWanted;

        /// "asked" is true from the menu: then every outcome is said out loud, skipped versions too.
        void CheckForUpdates(bool asked)
        {
            updateAsked |= asked;   // if a check is already running, it answers out loud
            if (checkingUpdate) return;
            checkingUpdate = true;
            new Thread(() =>
            {
                Release found = null;
                Exception error = null;
                bool skipped = false;
                try
                {
                    found = updater.Check(Application.ProductVersion);
                    skipped = found != null && updater.Skipped(found);
                }
                catch (Exception ex) { error = ex; }   // expected when offline: dealt with below
                try
                {
                    Ui(() =>
                    {
                        checkingUpdate = false;
                        bool answer = updateAsked;
                        updateAsked = false;
                        offer = skipped && !answer ? null : found;
                        if (found != null && found.NotesError != null) NoteUpdateFault(found.NotesError);
                        if (!answer)
                        {
                            // Being offline is not worth mentioning. A real fault is noted quietly.
                            if (error != null && !(error is WebException)) NoteUpdateFault(error);
                        }
                        else if (error != null) Fail(error is WebException ? 702 : 701, Updater.LatestUrl, error);
                        else if (found == null) MessageBox.Show(this, "You have the newest version.", Text);
                        else if (busy) MessageBox.Show(this, "A new version is available. I'll offer it when I've finished what I'm doing.", Text);
                        else OfferUpdate();
                    });
                }
                catch (InvalidOperationException) { }   // expected: the program was closed meanwhile
            }) { IsBackground = true }.Start();
        }

        /// For the check at startup: into the problem log and a report, with nothing on screen.
        void NoteUpdateFault(Exception error)
        {
            var problem = new Problem(701, Updater.LatestUrl, error);
            var log = Path.Combine(home, "problems.txt");
            try
            {
                File.AppendAllText(log, problem + Environment.NewLine);
                if (Reporter.Current == null) return;
                Reporter.Current.Queue(Reporter.Current.ErrorReport(Application.ProductVersion, new[] { problem }, "checking for an update"));
                Reporter.Current.FlushInBackground();
            }
            catch (Exception ex) { library.Problems.Add(604, log, ex); }   // shown with the next problems
        }

        /// Never in the middle of copying, or on top of another window.
        void OfferUpdate()
        {
            if (offer == null || busy || !CanFocus) return;
            var release = offer;
            offer = null;
            using (var form = new UpdateForm(updater, release))
            {
                if (form.ShowDialog(this) == DialogResult.OK) { RestartWanted = true; Close(); }
                else if (form.Problem != null) Fail(form.Problem.Number, form.Problem.About, form.Problem.Cause);
            }
        }
    }
}
