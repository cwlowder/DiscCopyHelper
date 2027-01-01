using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    partial class MainForm
    {
        Button copyButton, ejectButton, folderButton, stopButton, reviewButton, duplicatesButton, skipButton;
        List<Skipped> lastSkipped = new List<Skipped>();
        Label safeLabel;
        bool hadDisc;
        bool justCopied;   // the disc in the drive is the one she has just copied
        const string Finished = "Finished copying this disc. Eject it when you're ready.";
        string shownFor;   // which disc the results on this page are about
        Label status, discState;
        DiscAnimation disc;
        TrayWatch tray = new TrayWatch();   // for the drive in use
        readonly Stopwatch checkTime = new Stopwatch();
        bool trayCheckFailed;
        ProgressBar bar;
        string lastFolder;
        readonly System.Windows.Forms.Timer discTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        bool checkingDisc, discReady, discCheckFailed;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumeInformation(string root, StringBuilder name, int nameSize, out uint serial,
            out uint maxLength, out uint flags, StringBuilder system, int systemSize);

        // What is known about the disc in the drive, so it is only examined once.
        string discKey;
        // The drive in use, and which drives had a disc at the last look.
        string currentDrive;
        List<string> wasReady = new List<string>(), driveNames = new List<string>();
        ComboBox driveBox;
        Control driveRow;   // only shown when there is more than one drive
        Library.PastDisc copiedBefore;
        Unfinished partlyCopied;

        void BuildCopyPage()
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(24, 18, 24, 12), AutoScroll = true, BackColor = SystemColors.Window };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            disc = new DiscAnimation { Margin = new Padding(3, 0, 3, 6) };
            var logo = GetType().Assembly.GetManifestResourceStream("logo.png");
            if (logo != null) disc.Still = Image.FromStream(logo);
            discState = new Label { Text = "Checking for a disc...", AutoSize = true, Font = Theme.Font(14), Margin = new Padding(10, 0, 10, 14) };
            copyButton = Theme.Button("Copy this disc", (s, e) => CopyDisc());
            copyButton.Font = Theme.Font(17, FontStyle.Bold);
            copyButton.MinimumSize = new Size(320, 68);
            // A soft blue fill, so it isn't mistaken for the smaller buttons below it.
            copyButton.FlatStyle = FlatStyle.Flat;
            copyButton.Cursor = Cursors.Hand;
            copyButton.EnabledChanged += (s, e) => Highlight(copyButton, copyButton.Enabled && !justCopied);
            copyButton.Enabled = copyItem.Enabled = false;   // until a disc is seen
            Highlight(copyButton, false);
            ejectButton = Theme.Button("Eject disc", (s, e) => Eject());
            folderButton = Theme.Button("Copy from a folder...", (s, e) => CopyFolder());
            var others = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            others.Controls.AddRange(new Control[] { ejectButton, folderButton });
            driveBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240, Margin = new Padding(3, 3, 3, 8) };
            driveBox.SelectionChangeCommitted += (s, e) => ChooseDrive();
            driveRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Visible = false, Margin = new Padding(3, 0, 3, 8) };
            driveRow.Controls.Add(new Label { Text = "Disc drive:", AutoSize = true, Margin = new Padding(3, 6, 6, 0) });
            driveRow.Controls.Add(driveBox);
            bar = new ProgressBar { Height = 18, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(80, 10, 80, 10), Visible = false };
            status = new Label { AutoSize = true, TextAlign = ContentAlignment.TopCenter, MaximumSize = new Size(800, 0), UseMnemonic = false, Margin = new Padding(3, 8, 3, 8) };
            if (library.Folders.Count == 0) status.Text = "Before your first disc, open the \"Where to save\" tab and choose where your pictures should go.";
            stopButton = Theme.Button("Stop copying", (s, e) => StopCopying());
            stopButton.Visible = false;
            skipButton = Theme.Button("Skip this picture", (s, e) =>
            {
                library.SkipFile();
                skipButton.Visible = false;
                discState.Text = "Skipping...";
            });
            skipButton.Font = Theme.Font(13);
            skipButton.Visible = false;
            reviewButton = Theme.Button("Review these pictures...", (s, e) => ReviewCopied());
            reviewButton.Font = Theme.Font(13);
            reviewButton.Visible = false;
            reviewButton.FlatStyle = FlatStyle.Flat;   // it only appears after a copy, as the next step
            reviewButton.Cursor = Cursors.Hand;
            Highlight(reviewButton, true);
            duplicatesButton = Theme.Button("See duplicates...", (s, e) => ShowDuplicates());
            duplicatesButton.Visible = false;
            safeLabel = new Label { AutoSize = true, Visible = false, TextAlign = ContentAlignment.MiddleCenter, Padding = new Padding(14, 8, 14, 8), Font = Theme.Font(13, FontStyle.Bold) };
            foreach (Control c in new Control[] { disc, driveRow, discState, copyButton, others, bar, status, safeLabel, reviewButton, duplicatesButton, skipButton, stopButton })
            {
                if (c != bar) c.Anchor = AnchorStyles.None;
                layout.Controls.Add(c);
            }
            layout.Controls.Add(new Label { AutoSize = true });
            copyPage.Controls.Add(layout);
            copyPage.Controls.Add(Theme.Header("Copy a disc", "Put a disc in the computer, then press Copy this disc."));
        }

        /// Logs what a stuck disc did and, if reports are set up, sends it without bothering anyone.
        void NoteStuck(string history, bool report)
        {
            var log = Path.Combine(home, "problems.txt");
            var latest = history.TrimEnd().Split('\n').Last().Trim();
            try
            {
                File.AppendAllText(log, "Disc: " + latest + Environment.NewLine);
                if (!report || Reporter.Current == null) return;
                Reporter.Current.Queue(Reporter.Current.FeedbackReport(Application.ProductVersion, "Stuck picture (automatic)", latest, history));
                Reporter.Current.FlushInBackground();
            }
            catch (Exception ex) { library.Problems.Add(604, log, ex); }   // shown when the copy ends
        }

        /// Stopping can take a moment, so say at once that the press was noticed.
        void StopCopying()
        {
            stop = true;
            stopButton.Text = "Stopping...";
            stopButton.Enabled = skipButton.Visible = false;
            discState.Text = "Stopping...";
        }

        void Eject()
        {
            if (busy) return;
            var drives = Environment.GetLogicalDrives().Where(d => GetDriveType(d) == 5).ToList();   // 5 = CD/DVD, with or without a disc
            // Only the drive in use: another may have a disc waiting.
            if (drives.Contains(currentDrive)) drives = new List<string> { currentDrive };
            if (drives.Count == 0) { Fail(214, "Drives seen: " + string.Join(", ", Environment.GetLogicalDrives())); return; }
            status.Text = "Opening the disc tray...";
            Background(() =>
            {
                foreach (var drive in drives) OpenTray(drive);
                Ui(() => { status.Text = ""; CheckDisc(); ShowProblems(); });
            }, 210, string.Join(", ", drives));
        }

        void OpenTray(string drive)
        {
            int code = mciSendString("open " + drive.Substring(0, 2) + " type cdaudio alias dch", null, 0, IntPtr.Zero);
            if (code == 0)
            {
                code = mciSendString("set dch door open", null, 0, IntPtr.Zero);
                mciSendString("close dch", null, 0, IntPtr.Zero);
            }
            if (code != 0) library.Problems.Add(210, drive + " (Windows media error " + code + ")");
        }

        /// Every CD/DVD drive, with or without a disc.
        static List<string> OpticalDrives()
        {
            return Environment.GetLogicalDrives().Where(d => GetDriveType(d) == 5).ToList();   // 5 = CD/DVD
        }

        /// The drive with the disc to work on, or null if the drive in use has none.
        string DiscDrive()
        {
            var drive = currentDrive ?? OpticalDrives().FirstOrDefault(Directory.Exists);
            return drive != null && Directory.Exists(drive) ? drive : null;
        }

        void ShowDrives(List<string> all, List<string> ready)
        {
            var names = all.Select(d => "Drive " + d.Substring(0, 2) + (ready.Contains(d) ? " (disc ready)" : " (empty)")).ToList();
            if (!names.SequenceEqual(driveNames) && !driveBox.DroppedDown)
            {
                driveNames = names;
                driveBox.Items.Clear();
                driveBox.Items.AddRange(names.ToArray<object>());
            }
            int at = all.IndexOf(currentDrive);
            if (!driveBox.DroppedDown && at < driveBox.Items.Count) driveBox.SelectedIndex = at;
            driveRow.Visible = all.Count > 1;
        }

        void ChooseDrive()
        {
            var all = OpticalDrives();
            int at = driveBox.SelectedIndex;
            if (busy || at < 0 || at >= all.Count || all[at] == currentDrive) return;
            currentDrive = all[at];
            tray = new TrayWatch();   // what the other drive's tray did says nothing about this one
            ClearResults();
            ShowChecking("Checking for a disc...");
            CheckDisc();
        }

        /// Keeps the copy page saying whether there is a disc. Runs off the window's
        /// thread because a drive that is spinning up can take a while to answer.
        void CheckDisc()
        {
            if (busy) return;
            if (checkingDisc)
            {
                if (checkTime.ElapsedMilliseconds > 700 && !disc.Spinning && !justCopied) ShowChecking("Checking for a disc...");
                return;
            }
            checkingDisc = true;
            checkTime.Restart();
            var wanted = currentDrive;
            var before = wasReady;
            new Thread(() =>
            {
                string drive = null, chosen = wanted, text;
                List<string> all = new List<string>(), ready = new List<string>();
                Exception error = null;
                string key = null;
                var past = copiedBefore;
                var partly = partlyCopied;
                string print = null;
                bool trayOpen = false;
                string trayError = null;
                try
                {
                    all = OpticalDrives();
                    ready = all.Where(Directory.Exists).ToList();
                    chosen = DiscChoice.Pick(all, ready, before, wanted);
                    drive = ready.Contains(chosen) ? chosen : null;
                    text = drive != null ? "Disc ready in drive " + drive.Substring(0, 2)
                        : all.Count > 0 ? "No disc inserted"
                        : "No disc drive found on this computer";
                }
                catch (Exception ex) /* expected: reported below */ { error = ex; text = "I can't tell whether there is a disc."; }
                if (drive != null)
                {
                    uint serial, length, flags;
                    key = drive + (GetVolumeInformation(drive, null, 0, out serial, out length, out flags, null, 0) ? serial.ToString("X8") : "");
                    if (key != discKey)
                    {
                        past = null;
                        partly = null;
                        Ui(() => { if (!justCopied) ShowChecking("Reading the disc..."); });
                        try
                        {
                            print = Library.Fingerprint(drive);
                            past = library.Recall(print);
                            partly = library.PartlyCopied(print);
                        }
                        catch (Exception ex) { library.Problems.Add(216, drive, ex); }
                    }
                }
                else
                {
                    past = null;
                    partly = null;
                    if (error == null) trayOpen = TrayOpen(chosen, out trayError);
                }
                Ui(() =>
                {
                    checkingDisc = false;
                    if (busy) return;
                    if (currentDrive != wanted) return;   // she changed drive meanwhile: check again
                    if (wanted != null && chosen != wanted) tray = new TrayWatch();
                    currentDrive = chosen;
                    wasReady = ready;
                    ShowDrives(all, ready);
                    bool waiting = tray.Waiting(trayOpen, drive != null, DateTime.Now);
                    if (trayError != null && !trayCheckFailed)
                    {
                        trayCheckFailed = true;   // say so once, not every two seconds
                        library.Problems.Add(218, trayError);
                    }
                    disc.Spinning = waiting;
                    if (waiting) text = "Checking for a disc...";
                    else if (trayOpen) text = "The disc tray is open";
                    // A disc swapped so quickly that it was never seen missing.
                    if (drive != null && key != discKey && (print == null || print != shownFor)) ClearResults();
                    // She took the disc out: start fresh for the next one.
                    if (drive == null && error == null && hadDisc) ClearResults();
                    if (error == null) hadDisc = drive != null;
                    discKey = key;
                    // Nothing saved yet isn't worth mentioning. A part-done disc beats an older full copy.
                    partlyCopied = partly;
                    if (partly != null && partly.Done.Count > 0) past = null;
                    copiedBefore = past;
                    if (past != null)
                        text = "You already copied this disc on " + past.When.ToString("MMMM d, yyyy")
                            + (past.Folder == "" ? "." : ",\ninto \"" + past.Folder + "\".");
                    bool part = partly != null && partly.Done.Count > 0;
                    if (part)
                        text = "You copied " + Math.Min(partly.Done.Count, partly.Total) + " of " + partly.Total + " from this disc.\nPress Copy this disc to get the rest.";
                    bool finished = justCopied && drive != null;   // not ejected yet, so no warning
                    if (finished) text = Finished;
                    // If checking fails, leave the button usable so she can still try.
                    discReady = drive != null || error != null;
                    discState.Text = text;
                    discState.ForeColor = drive != null && ((past == null && !part) || finished) ? Color.FromArgb(0, 110, 40) : Color.FromArgb(160, 60, 0);
                    copyButton.Enabled = copyItem.Enabled = discReady;
                    ShowProblems();
                    if (error != null && !discCheckFailed)
                    {
                        discCheckFailed = true;   // say so once, not every two seconds
                        Fail(215, null, error);
                    }
                });
            }) { IsBackground = true }.Start();
        }

        void ReviewCopied()
        {
            Review(Reviewable(lastFolder));
            if (!justCopied) return;
            // She has looked at them, so ejecting is the next step.
            Plain(reviewButton);
            ejectButton.FlatStyle = FlatStyle.Flat;
            Highlight(ejectButton, true);
        }

        /// An ordinary button again, not one that looks switched off.
        static void Plain(Button button)
        {
            button.FlatStyle = FlatStyle.System;
            button.BackColor = SystemColors.Control;
            button.ForeColor = SystemColors.ControlText;
            button.UseVisualStyleBackColor = true;
        }

        /// Back to how the buttons start: nothing done yet with this disc.
        void ResetButtons()
        {
            Plain(ejectButton);
            reviewButton.FlatStyle = FlatStyle.Flat;
            Highlight(reviewButton, true);
        }

        /// on draws the eye to the button; off leaves it plain.
        static void Highlight(Button button, bool on)
        {
            button.BackColor = on ? Color.FromArgb(207, 232, 255) : Color.FromArgb(240, 240, 240);
            button.ForeColor = on ? Theme.Heading : SystemColors.GrayText;
            button.FlatAppearance.BorderColor = on ? Color.FromArgb(0, 120, 215) : Color.FromArgb(200, 200, 200);
            button.FlatAppearance.BorderSize = on ? 3 : 1;
            button.FlatAppearance.MouseOverBackColor = on ? Color.FromArgb(178, 218, 255) : Color.FromArgb(229, 229, 229);
            button.FlatAppearance.MouseDownBackColor = on ? Color.FromArgb(150, 204, 255) : Color.FromArgb(214, 214, 214);
        }

        void ClearResults()
        {
            status.Text = "";
            safeLabel.Visible = reviewButton.Visible = duplicatesButton.Visible = false;
            lastFolder = shownFor = null;
            justCopied = false;
            Highlight(copyButton, copyButton.Enabled);
            ResetButtons();
            lastSkipped = new List<Skipped>();
        }

        void ShowChecking(string text)
        {
            if (busy) return;
            disc.Spinning = true;
            discState.Text = text;
            discState.ForeColor = Theme.Heading;
            copyButton.Enabled = copyItem.Enabled = false;
        }

        static bool TrayOpen(string drive, out string error)
        {
            error = null;
            return drive != null && Tray.IsOpen(drive, out error);
        }

        void ShowDuplicates()
        {
            using (var form = new DuplicatesForm(lastSkipped, Open))
            {
                form.ShowDialog(this);
                foreach (var p in form.Problems) library.Problems.Add(p.Number, p.About, p.Cause);
            }
            ShowProblems();
        }

        void CopyDisc()
        {
            var drive = DiscDrive();
            if (drive != null)
            {
                if (copiedBefore != null && MessageBox.Show(this, discState.Text.Replace("\n", " ") + "\n\nCopy it again anyway?", Text,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                Start(drive, true);
                return;
            }
            status.Text = Errors.Messages[211];
            var seen = string.Join(", ", Environment.GetLogicalDrives().Select(d => d + " type " + GetDriveType(d)));
            Fail(211, "Drives seen: " + seen);
        }

        void CopyFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose the folder to copy from", ShowNewFolderButton = false })
                if (dialog.ShowDialog(this) == DialogResult.OK) Start(dialog.SelectedPath, false);
        }

        /// Offers to copy everything saved so far to a newly chosen backup folder.
        void OfferBackup()
        {
            if (busy || library.Backup == null) return;
            var target = library.Backup.Path;
            tabs.SelectedTab = copyPage;
            SetBusy(true);
            stop = false;
            reviewButton.Visible = duplicatesButton.Visible = safeLabel.Visible = false;
            stopButton.Text = "Stop";
            Progress("Checking what needs to be backed up...", -1);
            Background(() =>
            {
                long bytes;
                var names = new List<string>();
                int count = library.BackupPending(out bytes, names);
                var kinds = Library.Count(names);
                bool yes = false;
                var root = count == 0 ? null : library.Locate(library.Backup);
                long free = root == null ? long.MaxValue : Library.FreeSpace(root);
                if (count > 0)
                    Invoke((Action)(() =>
                    {
                        Progress("Waiting for your answer...", 0);
                        var question = "Copy " + kinds + " (" + Megabytes(bytes) + ") to the backup folder now?\n" + target
                            + "\n\nThis may take a while. If you choose No, they will be backed up after the next disc.";
                        if (bytes + library.Reserve > free)
                            question += "\n\nWarning: there is not enough room on that drive for all of them.";
                        yes = MessageBox.Show(this, question, "Back up now?", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
                    }));
                int left = count;
                if (yes)
                {
                    library.Stage = (what, done, total) =>
                    {
                        var text = total == 0 ? what + "..." : what + ": " + done + " of " + total;
                        Ui(() => Progress(text, total == 0 ? 1000 : done * 1000 / total));
                    };
                    left = library.SyncBackup(() => stop);
                }
                Ui(() =>
                {
                    SetBusy(false);
                    stopButton.Text = "Stop copying";
                    status.Text = count == 0 ? "The backup is up to date."
                        : left == 0 ? "Backup finished. " + kinds + " copied."
                        : left + " files still need a backup copy. They will be tried again after the next disc.";
                    ShowProblems();
                });
            }, 303, target);
        }

        void Start(string source, bool fromDisc)
        {
            if (busy) return;
            tabs.SelectedTab = copyPage;
            if (library.Folders.Count == 0)
            {
                MessageBox.Show("First choose where to save your pictures.", Text);
                tabs.SelectedTab = drivePage;
                return;
            }
            stop = false;
            justCopied = false;
            ResetButtons();
            SetBusy(true);
            reviewButton.Visible = duplicatesButton.Visible = safeLabel.Visible = false;
            bar.Value = 0;
            Progress("Looking at the disc...", -1);
            Background(() =>
            {
                var shown = Stopwatch.StartNew();
                var disc = Library.Scan(source, (found, file) =>
                {
                    if (shown.ElapsedMilliseconds < 200) return;
                    shown.Restart();
                    var so_far = Library.Count(found);   // counted here, where the list is being filled
                    Ui(() => Progress("Looking at the disc: " + so_far + " found\n" + file, -1));
                });
                Ui(() =>
                {
                    if (disc.Files.Count == 0)
                    {
                        SetBusy(false);
                        int number = disc.Problems.Count > 0 ? 201 : 212;
                        status.Text = lastResult = Errors.Text(number) + Uncopied(disc);
                        disc.Problems.Add(new Problem(number, source));
                        ShowProblems(disc.Problems);
                        return;
                    }
                    // Finishing a disc that was started before: it already has a name and a folder.
                    var earlier = library.PartlyCopied(disc.Fingerprint);
                    string name;
                    if (earlier != null && earlier.Done.Count > 0) name = earlier.Folder;
                    else
                    {
                        Progress("Waiting for you to name the disc...", 0);
                        var typed = AskName(disc);
                        if (typed == null) { SetBusy(false); status.Text = "Nothing was copied."; return; }
                        name = Library.FolderName(disc.Date, typed, DateTime.Today);
                    }
                    discState.Text = "Copying the disc...";
                    discState.ForeColor = Theme.Heading;
                    Background(() => CopyNow(source, fromDisc, disc, name), 208, source + " -> " + name);
                });
            }, 201, source);
        }

        void CopyNow(string source, bool fromDisc, Disc disc, string name)
        {
            long total = 0, copied = 0;
            var earlier = library.PartlyCopied(disc.Fingerprint);
            foreach (var file in disc.Files.Where(f => !disc.Twins.ContainsKey(f) && !Library.SavedBefore(earlier, disc, f)))
                try { total += new FileInfo(file).Length; }
                catch (Exception) { }   // expected: copying this file reports the real error
            var clock = Stopwatch.StartNew();
            var shown = Stopwatch.StartNew();
            var current = "Getting ready...";
            Action refresh = () =>
            {
                long done = Math.Min(copied, total);
                var detail = Megabytes(done) + " of " + Megabytes(total);
                var seconds_so_far = clock.Elapsed.TotalSeconds;
                if (seconds_so_far > 5 && done > 0)
                {
                    var speed = done / seconds_so_far;
                    var left = (total - done) / speed / 60;
                    detail += "  \u00b7  " + (speed / 1048576).ToString("0.0") + " MB per second  \u00b7  "
                        + (left < 1 ? "less than a minute left" : "about " + Math.Ceiling(left) + " minutes left");
                }
                var text = current + "\n" + detail;
                var value = total == 0 ? 0 : (int)(done * 1000 / total);
                Ui(() => Progress(text, value));
            };
            library.BytesCopied = bytes =>
            {
                copied += bytes;
                if (shown.ElapsedMilliseconds < 200) return;
                shown.Restart();
                refresh();
            };
            library.Stage = (what, done, count) =>
            {
                var text = count == 0 ? what + "..." : what + ": " + done + " of " + count;
                var value = count == 0 ? 1000 : done * 1000 / count;
                Ui(() => Progress(text, value));
            };
            Action<string> say = text => Ui(() => { if (busy) discState.Text = text; });
            library.Stuck = stuck => Ui(() =>
            {
                if (!busy || stop) return;
                skipButton.Visible = stuck;
                discState.Text = stuck ? "This picture is taking a long time. The disc may be scratched." : "Copying the disc...";
            });
            library.StuckNote = NoteStuck;
            library.Releasing = waiting => say(!waiting ? "Copying the disc..."
                : "Waiting for the disc drive. If this takes long, press the eject button on the drive.");
            var result = library.Copy(disc, name, (done, count, file) =>
            {
                if (file == "") return;
                current = "Copying " + (done + 1) + " of " + count + ": " + file;
                refresh();
            }, () => stop, () =>
            {
                bool yes = false;
                Invoke((Action)(() => yes = MessageBox.Show(this, "This disc has pictures or videos that you deleted before.\n\nCopy them again?",
                    "You deleted these", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes));
                return yes;
            });
            var seconds = (int)clock.Elapsed.TotalSeconds;
            var artwork = disc.ViewerImages;
            string keepWhy = null;
            if (fromDisc && !result.Cancelled)
                try { keepWhy = library.WhyNotSafe(disc, result); }
                catch (Exception ex)
                {
                    result.Problems.Add(new Problem(303, "checking the copies", ex));
                    keepWhy = "The copies couldn't be checked.";
                }
            Ui(() =>
            {
                SetBusy(false);
                status.Text = lastResult = Summary(result) + Uncopied(disc) + (artwork > 0 ? "\nLeft out " + artwork + " images that belong to the disc's viewer program." : "");
                lastFolder = result.Folder;
                lastSkipped = result.Skipped;
                shownFor = disc.Fingerprint;
                safeLabel.Visible = fromDisc && !result.Cancelled;
                var except = result.LeftDeleted.Count == 0 ? "" : "\nNot included: " + Library.Count(result.LeftDeleted) + " you deleted earlier.";
                safeLabel.Text = keepWhy == null ? "Safe to put this disc away. Everything is saved and backed up." + except : "Keep this disc out for now. " + keepWhy;
                safeLabel.BackColor = keepWhy == null ? Color.FromArgb(215, 240, 215) : Color.FromArgb(255, 232, 196);
                duplicatesButton.Text = "See duplicates (" + lastSkipped.Count + ")...";
                duplicatesButton.Visible = lastSkipped.Count > 0;
                discKey = null;   // look at the disc again if it is still in the drive
                reviewButton.Visible = result.Folder != null && Reviewable(result.Folder).Count > 0;
                // If something was missed, Copy stays highlighted so she tries again.
                justCopied = fromDisc && result.Complete;
                Highlight(copyButton, copyButton.Enabled && !justCopied);
                if (justCopied)
                {
                    discState.Text = Finished;
                    discState.ForeColor = Color.FromArgb(0, 110, 40);
                    if (reviewButton.Visible) reviewButton.Focus();
                }
                ShowProblems(result.Problems, "Copying " + source + " to " + (result.Folder ?? name) + ": " + result.Copied + " copied, " + result.Duplicates + " already had, " + result.Repeats + " repeats, took " + seconds + " seconds");
            });
        }

        static string Uncopied(Disc disc)
        {
            if (disc.Unsupported.Count == 0) return "";
            return "\n\nWarning: there may be pictures or videos on this disc in a format I don't recognize. They were not copied: "
                + string.Join(", ", disc.Unsupported.Take(5).Select(Path.GetFileName))
                + (disc.Unsupported.Count > 5 ? " and " + (disc.Unsupported.Count - 5) + " more" : "") + ".";
        }

        static string Megabytes(long bytes) { return (bytes / 1048576.0).ToString("0") + " MB"; }

        /// value is out of 1000, or -1 when there is no way to know how long it will take.
        void Progress(string text, int value)
        {
            if (!busy) return;
            bar.Style = value < 0 ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
            if (value >= 0) { bar.Maximum = 1000; bar.Value = Math.Min(value, 1000); }
            status.Text = text;
        }

        /// Returns what she typed, or null if she cancelled.
        string AskName(Disc disc)
        {
            using (var form = new NameDiscForm(disc, Open))
            {
                var answer = form.ShowDialog(this);
                foreach (var p in form.Problems) library.Problems.Add(p.Number, p.About, p.Cause);   // shown after copying
                return answer == DialogResult.OK ? form.NameBox.Text : null;
            }
        }

        string Summary(CopyResult r)
        {
            var text = new StringBuilder(r.Cancelled ? "Stopped. " + r.Copied + " files were copied before stopping."
                : r.Copied == 0 && r.Earlier == 0 && r.Problems.Count == 0 && r.LeftDeleted.Count == 0 ? "You already have everything on this disc."
                : "Done!  New: " + Library.Count(r.New) + ".\nYou already had: " + Library.Count(r.Skipped.Where(x => x.FullyCompared).Select(x => x.Source)) + ".");
            int skipped = r.Problems.Count(p => p.Number == 219);
            if (skipped > 0) text.Append("\nSkipped, not copied: " + skipped + ".");
            if (r.Earlier > 0) text.Append("\nCopied last time: " + r.Earlier + ".");
            if (r.Repeats > 0) text.Append("\nThis disc had some files twice (" + r.Repeats + " in all). I kept one of each.");
            if (r.Folder != null) text.Append("\nSaved in: " + r.Folder);
            if (r.BackupWaiting > 0 && !library.BackupOverlaps) text.Append("\n" + r.BackupWaiting + " files still need a backup copy. Plug in the backup drive before the next disc.");
            if (r.Problems.Any(p => !Errors.Warnings.Contains(p.Number)))
                text.Append("\n\nThere were problems: " + string.Join(", ", r.Problems.Where(p => !Errors.Warnings.Contains(p.Number)).Select(p => Errors.Code(p.Number)).Distinct()));
            return text.ToString();
        }
    }
}
