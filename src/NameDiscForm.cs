// "Name this disc": shows some of what is on the disc so she knows what to call it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    class NameDiscForm : Form
    {
        const int PerPage = 12;
        static readonly Size Thumb = new Size(160, 120);

        public readonly TextBox NameBox = new TextBox { Dock = DockStyle.Fill, MaxLength = 60, Margin = new Padding(3, 4, 3, 4) };
        public readonly List<Problem> Problems = new List<Problem>();

        readonly List<string> paths;
        readonly ImageList thumbs = new ImageList { ImageSize = Thumb, ColorDepth = ColorDepth.Depth32Bit };
        readonly ListView list = new ListView { Dock = DockStyle.Fill, View = View.LargeIcon, MultiSelect = false };
        readonly Label showing = new Label { AutoSize = true, Margin = new Padding(3, 12, 12, 3) };
        volatile int request;
        int page;

        public NameDiscForm(Disc disc, Action<string> open)
        {
            // One of each, without the parts of a DVD movie.
            paths = disc.Files.Where(f => !disc.Twins.ContainsKey(f) && !Library.IsMovieFile(f)).ToList();

            Theme.Prepare(this);
            Text = "Name this disc";
            ClientSize = new Size(760, 640);
            MinimumSize = new Size(640, 520);
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            ShowInTaskbar = false;

            var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(14, 10, 14, 4) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var preview = new Label { AutoSize = true, UseMnemonic = false, ForeColor = SystemColors.GrayText };
            top.Controls.Add(new Label { Text = "What is on this disc?", AutoSize = true, Font = Theme.Font(16), ForeColor = Theme.Heading });
            top.Controls.Add(new Label { Text = (disc.IsMovie ? "This is a movie disc." : Library.Count(disc.Files.Where(f => !disc.Twins.ContainsKey(f))) + ". Here are some of them.") + " Type a short name, for example: Lake trip", AutoSize = true });
            top.Controls.Add(NameBox);
            top.Controls.Add(preview);
            Action update = () => preview.Text = "Folder: " + Library.FolderName(disc.Date, NameBox.Text, DateTime.Today)
                + (disc.Taken != null ? "" : disc.FileDate != null ? "   (date taken from the disc)" : "   (today's date: the disc has none)");
            NameBox.TextChanged += (s, e) => update();
            update();

            var ok = Theme.Button("Copy");
            ok.DialogResult = DialogResult.OK;
            var cancel = Theme.Button("Cancel");
            cancel.DialogResult = DialogResult.Cancel;
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false };
            buttons.Controls.AddRange(new Control[] { ok, cancel });
            var others = Theme.Button("Show other pictures", (s, e) => { page = (page + 1) % Pages; ShowPage(); });
            others.Visible = paths.Count > PerPage;
            var left = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            left.Controls.AddRange(new Control[] { others, showing });
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(10, 6, 10, 6) };
            bottom.Controls.Add(left);
            bottom.Controls.Add(buttons);

            Controls.Add(list);
            if (paths.Count == 0)
            {
                // A DVD movie has no pictures to show; offer to play the biggest part.
                var movie = disc.Files.Where(f => Library.Ext(f) == ".vob").OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
                list.Visible = false;
                var play = Theme.Button("Play the movie to see what it is", (s, e) => open(movie));
                play.Visible = movie != null;
                play.Location = new Point(230, 280);
                Controls.Add(play);
            }
            Controls.Add(top);
            Controls.Add(bottom);
            list.LargeImageList = thumbs;
            list.ItemActivate += (s, e) => { if (list.SelectedItems.Count > 0) open((string)list.SelectedItems[0].Tag); };
            AcceptButton = ok;
            CancelButton = cancel;
            ActiveControl = NameBox;
            Theme.Finish(this);
            Shown += (s, e) => ShowPage();
            FormClosed += (s, e) => request++;   // stop reading the disc for previews
        }

        int Pages { get { return Math.Max(1, (paths.Count + PerPage - 1) / PerPage); } }

        /// Each page is spread across the whole disc, so the first one already gives a good idea.
        List<string> Sample()
        {
            return paths.Where((p, i) => i % Pages == page).Take(PerPage).ToList();
        }

        void ShowPage()
        {
            if (paths.Count == 0) return;
            int mine = ++request;
            var sample = Sample();
            list.Items.Clear();
            thumbs.Images.Clear();
            var handle = thumbs.Handle;   // so images are copied as they are added
            using (var blank = new Bitmap(Thumb.Width, Thumb.Height))
            {
                using (var g = Graphics.FromImage(blank))
                {
                    g.Clear(Color.FromArgb(240, 240, 240));
                    TextRenderer.DrawText(g, "Loading...", Font, new Rectangle(Point.Empty, Thumb), Color.Gray);
                }
                thumbs.Images.Add(blank);
            }
            using (var video = Thumbnail.VideoBlank(Thumb)) thumbs.Images.Add(video);
            list.Items.AddRange(sample.Select(p => new ListViewItem(Path.GetFileName(p), Thumbnail.IsVideo(p) ? 1 : 0) { Tag = p }).ToArray());
            showing.Text = Pages > 1 ? "Group " + (page + 1) + " of " + Pages + ". Double-click to enlarge." : "Double-click to enlarge.";

            var loader = new Thread(() =>
            {
                for (int i = 0; i < sample.Count && mine == request; i++)
                {
                    Bitmap image = null;
                    Problem problem = null;
                    try { image = Thumbnail.Badge(Thumbnail.Get(sample[i], Thumb), sample[i]); }
                    catch (Exception ex) { problem = new Problem(503, sample[i], ex); }
                    int index = i;
                    try
                    {
                        if (IsDisposed || mine != request) return;
                        BeginInvoke((Action)(() =>
                        {
                            if (problem != null) Problems.Add(problem);
                            if (image == null) return;
                            if (mine == request)
                            {
                                thumbs.Images.Add(image);
                                list.Items[index].ImageIndex = thumbs.Images.Count - 1;
                            }
                            image.Dispose();
                        }));
                    }
                    catch (InvalidOperationException) { }   // expected: the window was just closed
                }
            }) { IsBackground = true };
            loader.SetApartmentState(ApartmentState.STA);
            loader.Start();
        }
    }
}
