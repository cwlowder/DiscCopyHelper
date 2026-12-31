// "A new version is available", with Update and Skip, and the check that leads to it.
using System;
using System.Drawing;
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
            ClientSize = new Size(480, 200);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            var words = new Label { Dock = DockStyle.Fill, Text = "A new version of Disc Copy Helper is available (" + release.Version + "). You have " + Updater.Parse(Application.ProductVersion) + ".\n\nYour pictures and settings stay as they are." };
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
                    catch (Exception ex) { error = ex; }   // passed to the window below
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
            FormClosing += (s, e) => { if (working) e.Cancel = true; };
            buttons.Controls.AddRange(new Control[] { skip, update });
            Padding = new Padding(18);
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
        bool checkingUpdate;
        public bool RestartWanted;

        /// "asked" is true from the menu: then every outcome is said out loud, skipped versions too.
        void CheckForUpdates(bool asked)
        {
            if (checkingUpdate) return;
            checkingUpdate = true;
            new Thread(() =>
            {
                Release found = null;
                Exception error = null;
                try
                {
                    found = updater.Check(Application.ProductVersion);
                    if (found != null && !asked && updater.Skipped(found)) found = null;
                }
                catch (Exception ex) { error = ex; }   // passed to the window below
                try
                {
                    Ui(() =>
                    {
                        checkingUpdate = false;
                        offer = found;
                        if (!asked) return;   // at startup, being offline is not worth mentioning
                        if (error != null) Fail(error is WebException ? 702 : 701, Updater.LatestUrl, error);
                        else if (found == null) MessageBox.Show(this, "You have the newest version.", Text);
                        else OfferUpdate();
                    });
                }
                catch (InvalidOperationException) { }   // expected: the program was closed meanwhile
            }) { IsBackground = true }.Start();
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
