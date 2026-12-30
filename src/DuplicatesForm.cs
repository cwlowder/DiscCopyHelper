// "See duplicates": each file that was skipped, beside the copy that was kept.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    class DuplicatesForm : Form
    {
        static readonly Size Box = new Size(640, 480);

        public readonly List<Problem> Problems = new List<Problem>();

        readonly ListView list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
        readonly PictureBox skipped = Picture(), kept = Picture();
        readonly Label skippedText = Caption(), keptText = Caption();
        readonly Label verdict = new Label { Dock = DockStyle.Bottom, Height = 52, TextAlign = ContentAlignment.MiddleCenter };
        volatile int request;

        static PictureBox Picture() { return new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(32, 32, 32), Cursor = Cursors.Hand }; }
        static Label Caption() { return new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false }; }

        public DuplicatesForm(List<Skipped> items, Action<string> open)
        {
            Theme.Prepare(this);
            Text = "Duplicates that were not copied";
            ClientSize = new Size(1000, 680);
            MinimumSize = new Size(760, 540);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ShowInTaskbar = false;

            list.Columns.Add("Skipped file (on the disc)", 330);
            list.Columns.Add("How it matched", 270);
            list.Columns.Add("Copy that was kept", 370);
            list.Items.AddRange(items.Select(i => new ListViewItem(new[] {
                Short(i.Source),
                i.FullyCompared ? "Identical" : "Matched without a full read",
                i.Kept == null ? "On a drive that is not plugged in" : Short(i.Kept) }) { Tag = i }).ToArray());

            var pair = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            pair.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            pair.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            pair.Controls.Add(skippedText, 0, 0);
            pair.Controls.Add(keptText, 1, 0);
            pair.Controls.Add(skipped, 0, 1);
            pair.Controls.Add(kept, 1, 1);

            var top = new Panel { Dock = DockStyle.Top, Height = 220, Padding = new Padding(10, 10, 10, 4) };
            top.Controls.Add(list);
            var close = Theme.Button("Close");
            close.DialogResult = DialogResult.Cancel;
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 56, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
            bottom.Controls.Add(close);

            Controls.Add(pair);
            Controls.Add(top);
            Controls.Add(verdict);
            Controls.Add(bottom);
            CancelButton = close;

            list.SelectedIndexChanged += (s, e) => { if (list.SelectedItems.Count > 0) Display((Skipped)list.SelectedItems[0].Tag); };
            skipped.Click += (s, e) => { if (skipped.Tag != null) open((string)skipped.Tag); };
            kept.Click += (s, e) => { if (kept.Tag != null) open((string)kept.Tag); };
            Theme.Finish(this);
            Shown += (s, e) => { if (list.Items.Count > 0) list.Items[0].Selected = true; };
            FormClosed += (s, e) => request++;
        }

        /// The last folder and the file name are enough to tell copies apart.
        static string Short(string path)
        {
            return Path.Combine(Path.GetFileName(Path.GetDirectoryName(path)) ?? "", Path.GetFileName(path));
        }

        void Display(Skipped item)
        {
            int mine = ++request;
            // The same path on another disc must not be mistaken for the file that was skipped.
            var file = new FileInfo(item.Source);
            bool onDisc = file.Exists && file.Length == item.Size && file.LastWriteTimeUtc == item.Written;
            bool haveKept = item.Kept != null && File.Exists(item.Kept);
            bool binned = haveKept && item.Kept.Contains(Path.DirectorySeparatorChar + Library.DeletedFolder + Path.DirectorySeparatorChar);

            skippedText.Text = "Skipped: " + Path.GetFileName(item.Source) + (onDisc ? "" : "\n(put the disc back in to see it)");
            keptText.Text = binned ? "You deleted this one earlier (see the Deleted tab)"
                : haveKept ? "Kept: " + Path.GetFileName(item.Kept) : "The kept copy can't be shown.\nIt was removed, or its drive is not plugged in.";
            var same = item.FullyCompared ? "These were identical, byte for byte, when the disc was copied."
                : "Same name, size, date and beginning. The rest was not read when copying.";
            bool check = !item.FullyCompared && onDisc && haveKept;
            verdict.Text = check ? "Checking them in full now..." : same;
            verdict.BackColor = SystemColors.Control;
            Set(skipped, null, onDisc ? item.Source : null);
            Set(kept, null, haveKept ? item.Kept : null);

            var loader = new Thread(() =>
            {
                Preview(mine, skipped, onDisc ? item.Source : null);
                Preview(mine, kept, haveKept ? item.Kept : null);
                if (!check || mine != request) return;
                try
                {
                    bool match = Library.SameContents(item.Source, item.Kept);
                    Send(mine, () =>
                    {
                        verdict.Text = match ? "Checked just now: identical, byte for byte."
                            : "These are NOT the same. To save this one too, use \"Copy from a folder\" and choose its folder on the disc.";
                        verdict.BackColor = match ? Color.FromArgb(220, 242, 220) : Color.FromArgb(253, 222, 222);
                    });
                }
                catch (Exception ex) { Send(mine, () => { Problems.Add(new Problem(503, item.Source, ex)); verdict.Text = "The disc copy couldn't be read to check it."; }); }
            }) { IsBackground = true };
            loader.SetApartmentState(ApartmentState.STA);
            loader.Start();
        }

        void Preview(int mine, PictureBox box, string path)
        {
            if (path == null || mine != request) return;
            try
            {
                var image = Thumbnail.Badge(Thumbnail.Get(path, Box), path);
                Send(mine, () => Set(box, image, path));
            }
            catch (Exception ex) { Send(mine, () => Problems.Add(new Problem(503, path, ex))); }
        }

        void Send(int mine, Action action)
        {
            if (IsDisposed || mine != request) return;
            try { BeginInvoke((Action)(() => { if (mine == request) action(); })); }
            catch (InvalidOperationException) { }   // expected: the window was just closed
        }

        static void Set(PictureBox box, Image image, string path)
        {
            var old = box.Image;
            box.Image = image;
            box.Tag = path;
            if (old != null) old.Dispose();
        }
    }
}
