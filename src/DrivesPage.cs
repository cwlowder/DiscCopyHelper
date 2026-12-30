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
        ListView savedFolders;
        Label backupLabel;
        LoadingPanel drivesLoading;
        int driveCheck;

        void BuildDrivePage()
        {
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(14), AutoScroll = true, BackColor = SystemColors.Window };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            savedFolders = new ListView { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Height = 170, Dock = DockStyle.Fill, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            savedFolders.Columns.Add("Folder", 480);
            savedFolders.Columns.Add("Free space", 130);
            savedFolders.Columns.Add("Status", 170);
            backupLabel = new Label { AutoSize = true, Margin = new Padding(6), UseMnemonic = false };

            var folders = Group("Picture folders (the first is used until it is full, then the next)");
            folders.Controls.Add(Stack(savedFolders, Row(Theme.Button("Use all my drives", (s, e) => UseAll()),
                Theme.Button("Add a folder...", (s, e) => AddFolder()), Theme.Button("Remove selected", (s, e) => RemoveFolder()))));
            var backup = Group("Backup (a second copy of everything, ideally on another drive)");
            backup.Controls.Add(Stack(backupLabel, Row(Theme.Button("Choose backup folder...", (s, e) => ChooseBackup()),
                Theme.Button("No backup", (s, e) => Save(Paths(), null)))));
            layout.Controls.Add(folders);
            layout.Controls.Add(backup);
            layout.Controls.Add(new Label { AutoSize = true });

            drivesLoading = new LoadingPanel("Checking your drives...");
            drivePage.Controls.Add(drivesLoading);
            drivePage.Controls.Add(layout);
            drivePage.Controls.Add(Theme.Header("Where to save", "Choose where your pictures are kept."));
        }

        static GroupBox Group(string title)
        {
            return new GroupBox { Text = title, Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(10), Margin = new Padding(6, 6, 6, 14) };
        }

        static TableLayoutPanel Stack(params Control[] controls)
        {
            var stack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, AutoSize = true };
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            stack.Controls.AddRange(controls);
            return stack;
        }

        List<string> Paths() { return library.Folders.Select(f => f.Path).ToList(); }
        string BackupPath() { return library.Backup == null ? null : library.Backup.Path; }
        static string DriveOf(string path) { return (Path.GetPathRoot(path) ?? "").ToUpperInvariant(); }

        /// Asking a drive for its free space can be slow, so it is done in the background.
        void FillDrives()
        {
            int mine = ++driveCheck;
            var saved = library.Folders.ToList();
            backupLabel.Text = "Backup copy: " + (BackupPath() ?? "none (it's a good idea to pick one)");
            if (savedFolders.Items.Count == 0 && saved.Count > 0) drivesLoading.Start();
            Background(() =>
            {
                var rows = new List<string[]>();
                foreach (var f in saved)
                {
                    var root = library.Locate(f);
                    var space = "";
                    var state = root == null ? "Not plugged in" : "Ready";
                    try { if (root != null) space = Library.FreeSpace(root) / (1L << 30) + " GB"; }
                    catch (Exception ex) { library.Problems.Add(402, root, ex); state = "Can't be checked"; }
                    rows.Add(new[] { f.Path, space, state });
                }
                Ui(() =>
                {
                    if (mine != driveCheck) return;
                    var selected = savedFolders.SelectedIndices.Count > 0 ? savedFolders.SelectedIndices[0] : -1;
                    savedFolders.BeginUpdate();
                    savedFolders.Items.Clear();
                    foreach (var row in rows) savedFolders.Items.Add(new ListViewItem(row));
                    if (selected >= 0 && selected < savedFolders.Items.Count) savedFolders.Items[selected].Selected = true;
                    savedFolders.EndUpdate();
                    drivesLoading.Stop();
                    var first = rows.FirstOrDefault(r => r[2] == "Ready");
                    place.Text = first == null ? "No picture folder chosen" : "Saving to " + first[0] + "  (" + first[1] + " free)";
                    ShowProblems();
                });
            }, 402, "checking drives");
        }

        bool BackupClashes(List<string> folders, string backup)
        {
            if (backup == null || !folders.Any(f => Library.Overlaps(f, backup))) return false;
            MessageBox.Show(this, "The backup can't be the same folder as your pictures, or inside it: that would not be a second copy.\n\nPlease choose a different folder.",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return true;
        }

        void Save(List<string> folders, string backup)
        {
            if (BackupClashes(folders, backup)) return;
            if (backup != null && folders.Any(f => DriveOf(f) == DriveOf(backup)))
                MessageBox.Show("The backup is on the same drive as your pictures, so it would not protect them if that drive broke.", Text);
            try { library.SetFolders(folders, backup); }
            catch (Exception ex) { Fail(401, string.Join("; ", folders) + " backup: " + backup, ex); }
            FillDrives();
        }

        void UseAll()
        {
            var system = DriveOf(Environment.SystemDirectory);
            var folders = Paths();
            foreach (var d in DriveInfo.GetDrives()
                         .Where(d => (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable) && d.IsReady)
                         .OrderByDescending(d => d.AvailableFreeSpace))
            {
                if (BackupPath() != null && DriveOf(BackupPath()) == DriveOf(d.Name)) continue;
                // The top of the Windows drive isn't a good place, so use Pictures there.
                var path = DriveOf(d.Name) == system
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Family Pictures")
                    : Path.Combine(d.Name, "Family Pictures");
                if (!folders.Contains(path, StringComparer.OrdinalIgnoreCase)) folders.Add(path);
            }
            Save(folders, BackupPath());
        }

        string Choose(string description)
        {
            using (var dialog = new FolderBrowserDialog { Description = description })
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
        }

        void AddFolder()
        {
            var path = Choose("Choose a drive or folder for your pictures");
            if (path == null) return;
            if (path.Length <= 3) path = Path.Combine(path, "Family Pictures");
            var folders = Paths();
            if (!folders.Contains(path, StringComparer.OrdinalIgnoreCase)) folders.Add(path);
            Save(folders, BackupPath());
        }

        void RemoveFolder()
        {
            var i = savedFolders.SelectedIndices.Count > 0 ? savedFolders.SelectedIndices[0] : -1;
            if (i < 0 || MessageBox.Show("Stop using this folder? Your files stay on the drive, but they will no longer show up here.", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            var folders = Paths();
            folders.RemoveAt(i);
            Save(folders, BackupPath());
        }

        void ChooseBackup()
        {
            var path = Choose("Choose a folder on a second drive");
            if (path == null) return;
            if (path.Length <= 3) path = Path.Combine(path, "Family Pictures Backup");
            // Don't keep saving pictures on the backup drive if there is another choice.
            var others = Paths().Where(p => DriveOf(p) != DriveOf(path)).ToList();
            Save(others.Count > 0 ? others : Paths(), path);
            // Only if it was really saved.
            if (library.Backup != null && string.Equals(library.Backup.Path.TrimEnd('\\'), path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                OfferBackup();
        }
    }
}
