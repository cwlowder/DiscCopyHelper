// Review a batch: the picture being looked at, beside a grid of all of them.
// Nothing is deleted until the end.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    class ReviewForm : Form
    {
        static readonly Size Thumb = new Size(128, 96);

        public List<string> Unwanted = new List<string>();
        public readonly List<Problem> Problems = new List<Problem>();

        readonly List<string> paths;
        readonly HashSet<string> marked = new HashSet<string>();
        readonly PictureBox picture = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(32, 32, 32) };
        readonly Label caption = new Label { Dock = DockStyle.Top, Height = 34, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false };
        readonly Label verdict = new Label { Dock = DockStyle.Bottom, Height = 34, TextAlign = ContentAlignment.MiddleCenter };
        readonly LoadingPanel loading = new LoadingPanel("Loading...");
        readonly ListView grid = new ListView { Dock = DockStyle.Fill, View = View.LargeIcon, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None };
        readonly ImageList thumbs = new ImageList { ImageSize = Thumb, ColorDepth = ColorDepth.Depth32Bit };
        readonly SplitContainer split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2, Size = new Size(1100, 640), BackColor = SystemColors.ControlLight };
        readonly int[] plain, crossed;   // grid image for each picture, without and with the cross
        readonly Button back, keep, delete, play, finish;
        readonly FlowLayoutPanel turns;
        int index, request;
        volatile bool closed;
        bool selecting;

        public ReviewForm(List<string> paths, int start, Action<string> open, Func<string, RotateFlipType?, bool> change)
        {
            this.paths = paths;
            index = start;
            plain = new int[paths.Count];
            crossed = new int[paths.Count];
            Theme.Prepare(this);
            Text = "Review pictures";
            ClientSize = new Size(1100, 700);
            MinimumSize = new Size(900, 560);
            StartPosition = FormStartPosition.CenterParent;
            WindowState = FormWindowState.Maximized;
            ShowInTaskbar = false;
            MinimizeBox = false;

            back = Theme.Button("< Back", (s, e) => Step(-1));
            keep = Theme.Button("Keep  (K)", (s, e) => Decide(false));
            delete = Theme.Button("Delete  (D)", (s, e) => { if (marked.Contains(paths[index])) Undelete(); else Decide(true); });
            play = Theme.Button("Play video", (s, e) => open(paths[index]));
            finish = Theme.Button("Finish", (s, e) => Close());
            keep.MinimumSize = delete.MinimumSize = new Size(160, 46);
            var row = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.None, WrapContents = false };
            row.Controls.AddRange(new Control[] { back, keep, delete, play });
            Action<RotateFlipType?> turn = how =>
            {
                if (!change(paths[index], how)) return;
                Display();
                Refresh(index);
            };
            var original = Theme.Button("Put original back", (s, e) => turn(null));
            original.MinimumSize = new Size(0, 44);   // as tall as the picture buttons
            turns = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.None, WrapContents = false };
            turns.Controls.AddRange(new Control[] {
                IconButton(Icons.RotateLeft(), "Rotate left", () => turn(PictureEdit.Left)), IconButton(Icons.RotateRight(), "Rotate right", () => turn(PictureEdit.Right)),
                IconButton(Icons.Mirror(), "Mirror", () => turn(PictureEdit.Mirror)), original });
            var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 118, ColumnCount = 1 };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.Controls.Add(turns);
            bottom.Controls.Add(row);

            split.Panel1.BackColor = SystemColors.Control;
            split.Panel1.Controls.Add(loading);
            split.Panel1.Controls.Add(picture);
            split.Panel1.Controls.Add(caption);
            split.Panel1.Controls.Add(verdict);
            split.Panel1.Controls.Add(bottom);

            var heading = new Label { Dock = DockStyle.Top, Height = 34, TextAlign = ContentAlignment.MiddleCenter, Text = Library.Count(paths) + ". Click one to see it." };
            var last = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 66, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8, 10, 8, 0) };
            last.Controls.Add(finish);
            split.Panel2.BackColor = SystemColors.Window;
            split.Panel2.Controls.Add(grid);
            split.Panel2.Controls.Add(heading);
            split.Panel2.Controls.Add(last);
            Controls.Add(split);

            var ready = thumbs.Handle;   // so images are copied as they are added
            using (var blank = new Bitmap(Thumb.Width, Thumb.Height))
            {
                using (var g = Graphics.FromImage(blank)) g.Clear(Color.FromArgb(238, 238, 238));
                thumbs.Images.Add(blank);
                using (var cross = Cross(blank)) thumbs.Images.Add(cross);
            }
            using (var video = Thumbnail.VideoBlank(Thumb))
            {
                thumbs.Images.Add(video);
                using (var cross = Cross(video)) thumbs.Images.Add(cross);
            }
            for (int i = 0; i < paths.Count; i++)
            {
                plain[i] = Thumbnail.IsVideo(paths[i]) ? 2 : 0;
                crossed[i] = plain[i] + 1;
            }
            grid.LargeImageList = thumbs;
            grid.Items.AddRange(paths.Select((p, i) => new ListViewItem((i + 1).ToString(), plain[i])).ToArray());
            grid.SelectedIndexChanged += (s, e) =>
            {
                if (selecting || grid.SelectedIndices.Count != 1 || grid.SelectedIndices[0] == index) return;
                index = grid.SelectedIndices[0];
                Display();
            };

            // Videos get a big play button, and clicking anywhere on them plays them.
            picture.Paint += (s, e) =>
            {
                if (marked.Contains(paths[index])) DrawCross(e.Graphics, ImageArea(), 16);
                if (Thumbnail.IsVideo(paths[index])) Thumbnail.DrawPlay(e.Graphics, picture.ClientRectangle, 110);
            };
            picture.Resize += (s, e) => picture.Invalidate();
            picture.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left && Thumbnail.IsVideo(paths[index])) open(paths[index]); };

            Theme.Finish(this);
            // The system style can't show pictures.
            foreach (Button b in turns.Controls) if (b.Image != null) b.FlatStyle = FlatStyle.Standard;
            Shown += (s, e) =>
            {
                // Room for about three columns of small pictures.
                split.SplitterDistance = Math.Max(split.Width / 2, split.Width - split.Width * 2 / 5);
                Display();
                LoadGrid();
                ActiveControl = keep;   // so Enter never rotates by accident
            };
            FormClosing += Confirm;
            FormClosed += (s, e) => closed = true;
        }

        readonly ToolTip tips = new ToolTip();

        /// A button showing a picture, with its name when the mouse rests on it.
        Button IconButton(Image icon, string name, Action click)
        {
            var button = new Button { Image = icon, Size = new Size(64, 44), UseVisualStyleBackColor = true, AccessibleName = name };
            button.Click += (s, e) => click();
            tips.SetToolTip(button, name);
            return button;
        }

        /// Fades an area and draws a red cross over it.
        static void DrawCross(Graphics g, Rectangle area, int thickness)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var fade = new SolidBrush(Color.FromArgb(120, 255, 255, 255))) g.FillRectangle(fade, area);
            using (var pen = new Pen(Color.FromArgb(210, 30, 30), thickness))
            {
                int edge = thickness + 2;
                g.DrawLine(pen, area.Left + edge, area.Top + edge, area.Right - edge, area.Bottom - edge);
                g.DrawLine(pen, area.Right - edge, area.Top + edge, area.Left + edge, area.Bottom - edge);
            }
        }

        /// A small copy with the cross, so marked pictures stand out in the grid.
        static Bitmap Cross(Image source)
        {
            var result = new Bitmap(source);
            using (var g = Graphics.FromImage(result)) DrawCross(g, new Rectangle(Point.Empty, result.Size), 8);
            return result;
        }

        /// Where the big picture actually sits inside its box.
        Rectangle ImageArea()
        {
            var box = picture.ClientRectangle;
            if (picture.Image == null) return box;
            float scale = Math.Min((float)box.Width / picture.Image.Width, (float)box.Height / picture.Image.Height);
            int width = (int)(picture.Image.Width * scale), height = (int)(picture.Image.Height * scale);
            return new Rectangle((box.Width - width) / 2, (box.Height - height) / 2, width, height);
        }

        void ShowInGrid(int i)
        {
            bool gone = marked.Contains(paths[i]);
            grid.Items[i].ImageIndex = gone ? crossed[i] : plain[i];
            grid.Items[i].Text = gone ? "DELETE" : (i + 1).ToString();
        }

        void LoadGrid()
        {
            var loader = new Thread(() =>
            {
                for (int i = 0; i < paths.Count && !closed; i++)
                {
                    Bitmap image = null;
                    Problem problem = null;
                    try { image = Thumbnail.Badge(Thumbnail.Get(paths[i], Thumb), paths[i]); }
                    catch (Exception ex) { problem = new Problem(503, paths[i], ex); }
                    int at = i;
                    try
                    {
                        if (closed) return;
                        BeginInvoke((Action)(() =>
                        {
                            if (problem != null) Problems.Add(problem);
                            if (image == null) return;
                            thumbs.Images.Add(image);
                            plain[at] = thumbs.Images.Count - 1;
                            using (var cross = Cross(image)) thumbs.Images.Add(cross);
                            crossed[at] = thumbs.Images.Count - 1;
                            image.Dispose();
                            ShowInGrid(at);
                        }));
                    }
                    catch (InvalidOperationException) { }   // expected: the window was just closed
                }
            }) { IsBackground = true };
            loader.SetApartmentState(ApartmentState.STA);
            loader.Start();
        }

        /// Redraw one picture's small preview after it was changed.
        void Refresh(int i)
        {
            try
            {
                using (var image = Thumbnail.Get(paths[i], Thumb))
                {
                    thumbs.Images.Add(image);
                    plain[i] = thumbs.Images.Count - 1;
                    using (var cross = Cross(image)) thumbs.Images.Add(cross);
                    crossed[i] = thumbs.Images.Count - 1;
                }
                ShowInGrid(i);
            }
            catch (Exception ex) { Problems.Add(new Problem(503, paths[i], ex)); }
        }

        void Step(int by)
        {
            index = Math.Max(0, Math.Min(paths.Count - 1, index + by));
            Display();
        }

        void Decide(bool throwAway)
        {
            if (throwAway) marked.Add(paths[index]);
            else marked.Remove(paths[index]);
            ShowInGrid(index);
            if (index < paths.Count - 1) { Step(1); return; }
            // Stay on the last one, so she can change her mind. Only Finish ends the review.
            Mark();
            verdict.Text += ". That was the last one. Press Finish when you're done.";
        }

        /// Take the mark off and stay on this picture.
        void Undelete()
        {
            marked.Remove(paths[index]);
            ShowInGrid(index);
            Mark();
        }

        void Mark()
        {
            bool gone = marked.Contains(paths[index]);
            delete.Text = gone ? "Undelete  (U)" : "Delete  (D)";
            verdict.Text = gone ? "Marked to delete" : "Keeping";
            verdict.BackColor = gone ? Color.FromArgb(253, 222, 222) : SystemColors.Control;
            picture.Invalidate();
            finish.Text = marked.Count == 0 ? "Finish" : "Finish (" + marked.Count + " to delete)";
        }

        void Display()
        {
            var path = paths[index];
            int mine = ++request;
            caption.Text = (index + 1) + " of " + paths.Count + "     " + Path.GetFileName(path);
            back.Enabled = index > 0;
            play.Visible = Thumbnail.IsVideo(path);
            turns.Visible = PictureEdit.CanEdit(path);
            picture.Cursor = play.Visible ? Cursors.Hand : Cursors.Default;
            picture.Invalidate();
            Mark();
            selecting = true;
            grid.Items[index].Selected = true;
            grid.Items[index].Focused = true;
            grid.EnsureVisible(index);
            selecting = false;
            loading.Start();
            var box = new Size(1280, 960);
            var loader = new Thread(() =>
            {
                Bitmap image = null;
                Problem problem = null;
                try { image = Thumbnail.Get(path, box); }
                catch (Exception ex) { problem = new Problem(503, path, ex); }
                if (closed) { if (image != null) image.Dispose(); return; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (problem != null) Problems.Add(problem);
                        if (mine != request) { if (image != null) image.Dispose(); return; }
                        var old = picture.Image;
                        picture.Image = image;
                        if (old != null) old.Dispose();
                        loading.Stop();
                        if (Thumbnail.IsVideo(path)) caption.Text += "     (click to play)";
                        else if (image == null) caption.Text += "     (no preview)";
                    }));
                }
                catch (InvalidOperationException) { }   // expected: the window was just closed
            }) { IsBackground = true };
            loader.SetApartmentState(ApartmentState.STA);
            loader.Start();
        }

        protected override bool ProcessCmdKey(ref Message message, Keys key)
        {
            if (key == Keys.Left) { Step(-1); return true; }
            if (key == Keys.Right) { Step(1); return true; }
            if (key == Keys.K) { Decide(false); return true; }
            if (key == Keys.U) { Undelete(); return true; }
            if (key == Keys.D || key == Keys.Delete) { Decide(true); return true; }
            if (key == Keys.Escape) { Close(); return true; }
            return base.ProcessCmdKey(ref message, key);
        }

        void Confirm(object sender, FormClosingEventArgs e)
        {
            if (marked.Count == 0) return;
            var answer = MessageBox.Show(this, "Delete the " + marked.Count + " you marked?\n\nYes: delete them (you can undo this)\nNo: keep everything\nCancel: go back",
                "Finish reviewing", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
            if (answer == DialogResult.Cancel) e.Cancel = true;
            else if (answer == DialogResult.Yes) Unwanted = paths.Where(marked.Contains).ToList();
        }
    }
}
