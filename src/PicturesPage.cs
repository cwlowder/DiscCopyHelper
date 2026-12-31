// "My pictures": browsing, the right-click menu, reviewing and deleting.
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
    partial class MainForm
    {
        static readonly Size ThumbSize = new Size(160, 120);

        ListBox albums;
        ListView files;
        ImageList thumbs;
        LoadingPanel picturesLoading;
        Label nothingYet;
        TextBox search;
        Control searchPanel;
        string requested = "", applied = "";   // the words being looked for, and those the screen shows
        string lastShown;   // to come back to after a search that found nothing
        readonly HashSet<string> reportedUnreadable = new HashSet<string>();
        System.Windows.Forms.Timer searchDelay;   // search when the typing pauses
        string reselect;   // the folder to stay on after its name changed
        Panel previewStrip;
        Label previewText;
        volatile int generation;
        volatile int listing;   // a newer listing cancels the one still running
        List<Library.Moved> lastDeleted = new List<Library.Moved>();
        readonly HashSet<string> reportedMissing = new HashSet<string>();   // warn once per drive

        class Album
        {
            public string Name, Path;
            public override string ToString() { return Name; }
        }

        void BuildViewPage()
        {
            albums = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true, BorderStyle = BorderStyle.None };
            albums.SelectedIndexChanged += (s, e) =>
            {
                if (Chosen != null) lastShown = Chosen.Path;
                ShowAlbum();
            };
            albums.MouseDown += (s, e) =>   // right-click picks the folder under the mouse
            {
                if (e.Button != MouseButtons.Right) return;
                var i = albums.IndexFromPoint(e.Location);
                if (i >= 0) albums.SelectedIndex = i;
            };
            albums.ContextMenu = new ContextMenu(new[] {
                Item("Open folder", () => { if (Chosen != null) Open(Chosen.Path); }),
                Item("Review these pictures...", () => { if (Chosen != null) Review(Found(Chosen.Path)); }),
                Item("Rename folder...", RenameFolder),
                new MenuItem("-"),
                Item("Delete this folder...", () => { if (Chosen != null) Delete(AllFiles(Chosen.Path), "everything in \"" + Chosen.Name + "\"" + (applied == "" ? "" : ", including anything the search is hiding")); }) });

            thumbs = new ImageList { ImageSize = ThumbSize, ColorDepth = ColorDepth.Depth32Bit };
            files = new ListView { Dock = DockStyle.Fill, View = View.LargeIcon, LargeImageList = thumbs, MultiSelect = true, HideSelection = false, BorderStyle = BorderStyle.None };
            files.ItemActivate += (s, e) => { if (files.SelectedItems.Count > 0) Open(Selected()[0]); };
            var open = Item("Open", () => Open(Selected()[0]));
            open.DefaultItem = true;
            var show = Item("Show in folder", ShowInFolder);
            var review = Item("Review from here...", ReviewFromHere);
            var delete = Item("Delete\tDel", DeleteSelected);
            var all = Item("Select all\tCtrl+A", SelectAll);
            var turns = new[] { Item("Rotate left", () => ChangeSelected(PictureEdit.Left)), Item("Rotate right", () => ChangeSelected(PictureEdit.Right)),
                Item("Mirror", () => ChangeSelected(PictureEdit.Mirror)), Item("Put the original back", () => ChangeSelected(null)) };
            files.ContextMenu = new ContextMenu(new[] { open, show, review, new MenuItem("-") }.Concat(turns).Concat(new[] { new MenuItem("-"), delete, all }).ToArray());
            files.ContextMenu.Popup += (s, e) =>
            {
                int count = files.SelectedItems.Count;
                open.Enabled = show.Enabled = review.Enabled = count == 1;
                delete.Enabled = count > 0 && !busy;
                foreach (var turn in turns) turn.Enabled = !busy && Selected().Any(PictureEdit.CanEdit);
                delete.Text = (count > 1 ? "Delete " + count + " items" : "Delete") + "\tDel";
            };

            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, Size = new Size(900, 400), SplitterDistance = 250, BackColor = SystemColors.ControlLight };
            split.Panel1.BackColor = split.Panel2.BackColor = SystemColors.Window;
            split.Panel1.Controls.Add(albums);
            split.Panel1.Controls.Add(searchPanel = BuildSearch());

            previewStrip = new Panel { Dock = DockStyle.Top, Height = 34, Visible = false, BackColor = SystemColors.Info };
            previewText = new Label { AutoSize = true, Location = new Point(40, 7) };
            previewStrip.Controls.Add(new Spinner { Size = new Size(22, 22), Location = new Point(10, 6) });
            previewStrip.Controls.Add(previewText);
            picturesLoading = new LoadingPanel("Loading your pictures...");
            nothingYet = new Label { Text = "No pictures yet. Copy a disc and it will show up here.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = SystemColors.GrayText, Visible = false };
            split.Panel2.Controls.Add(picturesLoading);
            split.Panel2.Controls.Add(nothingYet);
            split.Panel2.Controls.Add(files);
            split.Panel2.Controls.Add(previewStrip);

            var tools = Row(Theme.Button("Review and delete...", (s, e) => { if (Chosen != null) Review(Found(Chosen.Path)); }),
                            Theme.Button("Delete selected", (s, e) => DeleteSelected()),
                            Theme.Button("Open folder", (s, e) => { if (Chosen != null) Open(Chosen.Path); }),
                            new Label { Text = "Right-click a picture or folder for more choices.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(12, 12, 0, 0) });
            tools.Dock = DockStyle.Top;
            tools.Padding = new Padding(8, 4, 8, 4);
            tools.BackColor = SystemColors.Window;

            viewPage.Controls.Add(split);
            viewPage.Controls.Add(tools);
            viewPage.Controls.Add(Theme.Header("My pictures", "One folder for each disc. Double-click a picture or video to open it."));
        }

        Control BuildSearch()
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(6) };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var label = new Label { Text = "Search folders and pictures:", AutoSize = true };
            search = new TextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right };
            var clear = new Button { Text = "Clear", AutoSize = true, Enabled = false, FlatStyle = FlatStyle.System };
            panel.Controls.Add(label, 0, 0);
            panel.SetColumnSpan(label, 2);
            panel.Controls.Add(search, 0, 1);
            panel.Controls.Add(clear, 1, 1);

            searchDelay = new System.Windows.Forms.Timer { Interval = 300 };
            searchDelay.Tick += (s, e) => SearchNow();
            search.TextChanged += (s, e) =>
            {
                clear.Enabled = search.Text != "";
                searchDelay.Stop();
                searchDelay.Start();
            };
            search.KeyDown += (s, e) =>
            {
                if (e.KeyCode != Keys.Enter && e.KeyCode != Keys.Escape) return;
                e.SuppressKeyPress = true;   // no beep
                if (e.KeyCode == Keys.Escape) search.Clear();
                SearchNow();
            };
            clear.Click += (s, e) => { search.Clear(); SearchNow(); search.Focus(); };
            // So Delete, Ctrl+A and Ctrl+Z work on the words being typed, not on pictures.
            // (Enter and Leave come too early: the box doesn't have the focus yet, or still does.)
            search.GotFocus += (s, e) => UpdateMenus();
            search.LostFocus += (s, e) => UpdateMenus();
            return panel;
        }

        void SearchNow()
        {
            searchDelay.Stop();
            if (search.Text.Trim() == requested) return;   // nothing new to look for
            generation++;
            FillAlbums();
        }

        void Find()
        {
            tabs.SelectedTab = viewPage;
            Ui(() => { search.Focus(); search.SelectAll(); UpdateMenus(); });
        }

        /// The pictures in a folder that can be reviewed, limited to what the search finds.
        List<string> Found(string folder)
        {
            return Search.Files(applied, folder, Reviewable(folder));
        }

        Album Chosen { get { return albums.SelectedItem as Album; } }

        List<string> Selected() { return files.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList(); }

        static bool IsShown(string path)
        {
            var ext = Library.Ext(path);
            return Library.Photos.Contains(ext) || Library.Videos.Contains(ext) || ext == ".vob";
        }

        List<string> AllFiles(string folder)
        {
            try { return Directory.GetFiles(folder, "*", SearchOption.AllDirectories).OrderBy(p => p).ToList(); }
            catch (Exception ex) { Fail(502, folder, ex); return new List<string>(); }
        }

        /// Pictures and videos that can be kept or thrown away one at a time (not parts of a DVD movie).
        List<string> Reviewable(string folder)
        {
            if (folder == null || !Directory.Exists(folder)) return new List<string>();
            return AllFiles(folder).Where(p => IsShown(p) && !Library.IsMovieFile(p)).ToList();
        }

        void SelectAll()
        {
            var list = tabs.SelectedTab == deletedPage ? bin : files;
            list.BeginUpdate();
            foreach (ListViewItem item in list.Items) item.Selected = true;
            list.EndUpdate();
            list.Focus();
        }

        void ShowInFolder()
        {
            var path = Selected()[0];
            try { Process.Start("explorer.exe", "/select,\"" + path + "\""); }
            catch (Exception ex) { Fail(504, path, ex); }
        }

        void ReviewFromHere()
        {
            var start = Selected()[0];
            var list = Found(Chosen.Path);
            Review(list, Math.Max(0, list.IndexOf(start)));
        }

        // ---- deleting ------------------------------------------------------

        void Review(List<string> paths, int start = 0)
        {
            if (busy) return;
            if (paths.Count == 0) { MessageBox.Show(this, "There are no pictures to review here.", Text); return; }
            generation++;   // stop making previews while reviewing
            List<string> unwanted;
            using (var form = new ReviewForm(paths, start, Open, ChangePicture))
            {
                form.ShowDialog(this);
                unwanted = form.Unwanted;
                library.Problems.Take().ForEach(p => library.Problems.Add(p.Number, p.About, p.Cause));
                ShowProblems(form.Problems);
            }
            Activate();
            if (unwanted.Count > 0) Remove(unwanted);
            else ShowAlbum();
        }

        void DeleteSelected()
        {
            if (tabs.SelectedTab == deletedPage) DeleteForever();
            else if (tabs.SelectedTab == viewPage && files.SelectedItems.Count > 0) Delete(Selected(), null);
        }

        void Delete(List<string> paths, string what)
        {
            if (busy || paths.Count == 0) return;
            // A DVD movie only plays if it is whole, so it is deleted whole.
            bool movie = paths.Any(Library.IsMovieFile);
            if (movie)
                paths = paths.Where(p => !Library.IsMovieFile(p))
                    .Concat(paths.Where(Library.IsMovieFile).Select(Path.GetDirectoryName).Distinct().SelectMany(AllFiles)).Distinct().ToList();
            var question = "Delete " + (what ?? (paths.Count == 1 ? "\"" + Path.GetFileName(paths[0]) + "\"" : Library.Count(paths))) + "?"
                + (movie ? "\n\nThis is part of a DVD movie, so the whole movie will be deleted." : "")
                + "\n\nDeleted items move to \"Deleted pictures\". You can undo this.";
            if (MessageBox.Show(this, question, "Delete", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                Remove(paths);
        }

        void Remove(List<string> paths)
        {
            generation++;
            files.Items.Clear();
            HoldSearch();
            picturesLoading.Start("Deleting...");
            SetBusy(true);
            stopButton.Visible = false;
            Background(() =>
            {
                var moved = library.Delete(paths);
                Ui(() =>
                {
                    SetBusy(false);
                    if (moved.Count > 0) lastDeleted = moved;
                    UpdateMenus();
                    place.Text = Library.Count(moved.Select(m => m.From)) + " deleted. Press Ctrl+Z (Edit, Undo delete) to bring them back.";
                    reviewButton.Visible = false;
                    Reload();
                });
            }, 505, paths.Count + " files");
        }

        void UndoDelete()
        {
            if (busy || lastDeleted.Count == 0) return;
            var items = lastDeleted;
            lastDeleted = new List<Library.Moved>();
            SetBusy(true);
            stopButton.Visible = false;
            HoldSearch();
            picturesLoading.Start("Putting them back...");
            Background(() =>
            {
                library.Restore(items);
                Ui(() =>
                {
                    SetBusy(false);
                    place.Text = "Put back.";
                    Reload();
                });
            }, 506, items.Count + " files");
        }

        // ---- showing -------------------------------------------------------

        /// No searching while files are on the move. SetBusy(false) allows it again.
        void HoldSearch()
        {
            searchDelay.Stop();
            listing++;
            searchPanel.Enabled = false;
        }

        /// Forget what is on screen and read it again.
        void Reload()
        {
            generation++;
            albums.Tag = "stale";
            picturesLoading.Stop();
            FillAlbums();
        }

        /// Shows what is really on the drives, so folders she renames still appear.
        void FillAlbums()
        {
            int mine = ++listing;
            var typed = search.Text.Trim();
            requested = typed;
            if (typed != applied)
            {
                nothingYet.Visible = false;
                picturesLoading.Start(typed == "" ? "Loading your pictures..." : "Searching...");
            }
            else if (albums.Items.Count == 0 && typed == "") picturesLoading.Start("Loading your pictures...");
            Background(() =>
            {
                var found = new List<Album>();
                var missing = new List<ArchiveFolder>();
                foreach (var folder in library.Folders.ToList())
                {
                    var root = library.Locate(folder);
                    if (root == null) { missing.Add(folder); continue; }
                    try
                    {
                        found.AddRange(Directory.GetDirectories(root).Where(d => Path.GetFileName(d) != Library.DeletedFolder && Path.GetFileName(d) != Library.OriginalsFolder)
                            .Select(d => new Album { Name = Path.GetFileName(d), Path = d }));
                    }
                    catch (Exception ex) { library.Problems.Add(501, root, ex); }
                }
                var unreadable = new List<Problem>();
                if (typed != "")
                    found = found.Where(a =>
                    {
                        if (mine != listing) return false;
                        if (Search.Matches(typed, a.Name)) return true;
                        try
                        {
                            var shown = Directory.EnumerateFiles(a.Path, "*", SearchOption.AllDirectories).TakeWhile(p => mine == listing).Where(IsShown);
                            return Search.Files(typed, a.Path, shown).Count > 0;
                        }
                        catch (Exception ex) { unreadable.Add(new Problem(502, a.Path, ex)); return false; }   // shown below, once
                    }).ToList();
                Ui(() =>
                {
                    if (mine != listing) return;
                    picturesLoading.Stop();
                    foreach (var f in missing)
                        if (reportedMissing.Add(f.Id)) library.Problems.Add(403, f.Path);
                    foreach (var p in unreadable)
                        if (reportedUnreadable.Add(p.About)) library.Problems.Add(p.Number, p.About, p.Cause);
                    var sorted = found.OrderByDescending(a => a.Name).ToList();
                    // A new name may not match the search. Keeping the folder matters more.
                    if (typed != "" && reselect != null && !sorted.Any(a => a.Path == reselect))
                    {
                        search.Clear();
                        SearchNow();
                        return;
                    }
                    nothingYet.Text = typed == "" ? "No pictures yet. Copy a disc and it will show up here." : "Nothing matches \"" + typed + "\".";
                    nothingYet.Visible = sorted.Count == 0;
                    if (nothingYet.Visible) nothingYet.BringToFront();
                    // Leave the screen alone if nothing changed.
                    bool stale = albums.Tag != null || typed != applied;
                    applied = typed;
                    if (stale || !sorted.Select(a => a.Path).SequenceEqual(albums.Items.Cast<Album>().Select(a => a.Path)))
                    {
                        albums.Tag = null;
                        var selected = reselect ?? lastShown;
                        reselect = null;
                        albums.BeginUpdate();
                        albums.Items.Clear();
                        albums.Items.AddRange(sorted.ToArray<object>());
                        albums.EndUpdate();
                        if (sorted.Count == 0) { generation++; files.Items.Clear(); previewStrip.Visible = false; }
                        else albums.SelectedIndex = Math.Max(0, sorted.FindIndex(a => a.Path == selected));
                    }
                    ShowProblems();
                });
            }, 501, "listing picture folders");
        }

        void ShowAlbum()
        {
            var album = Chosen;
            if (album == null) return;
            int mine = ++generation;
            files.Items.Clear();
            thumbs.Images.Clear();
            var ready_ = thumbs.Handle;   // so images are copied as they are added
            using (var blank = new Bitmap(ThumbSize.Width, ThumbSize.Height)) thumbs.Images.Add(blank);
            using (var video = Thumbnail.VideoBlank(ThumbSize)) thumbs.Images.Add(video);
            previewStrip.Visible = false;
            picturesLoading.Start("Opening folder...");

            var typed = applied;

            // Video previews use Windows, which needs an STA thread.
            var loader = new Thread(() =>
            {
                List<string> paths;
                try { paths = Search.Files(typed, album.Path, Directory.GetFiles(album.Path, "*", SearchOption.AllDirectories).Where(IsShown).OrderBy(p => p)); }
                catch (Exception ex) { Ui(() => { picturesLoading.Stop(); Fail(502, album.Path, ex); }); return; }
                Ui(() =>
                {
                    if (mine != generation) return;
                    files.Items.AddRange(paths.Select(p => new ListViewItem(Path.GetFileName(p), Thumbnail.IsVideo(p) ? 1 : 0) { Tag = p }).ToArray());
                    picturesLoading.Stop();
                    previewText.Text = "Loading previews...";
                    previewStrip.Visible = paths.Count > 0;
                });

                var failed = new List<Problem>();
                var ready = new List<KeyValuePair<int, Bitmap>>();
                var clock = Stopwatch.StartNew();
                int done = 0;
                Action show = () =>
                {
                    var batch = ready.ToList();
                    var count = done;
                    ready.Clear();
                    clock.Restart();
                    Ui(() =>
                    {
                        files.BeginUpdate();
                        foreach (var item in batch)
                        {
                            if (mine == generation)
                            {
                                thumbs.Images.Add(item.Value);
                                files.Items[item.Key].ImageIndex = thumbs.Images.Count - 1;
                            }
                            item.Value.Dispose();
                        }
                        files.EndUpdate();
                        if (mine != generation) return;
                        previewText.Text = "Loading previews: " + count + " of " + paths.Count;
                        if (count == paths.Count) previewStrip.Visible = false;
                    });
                };
                for (int i = 0; i < paths.Count && mine == generation; i++)
                {
                    try { ready.Add(new KeyValuePair<int, Bitmap>(i, Thumbnail.Badge(Thumbnail.Get(paths[i], ThumbSize), paths[i]))); }
                    catch (Exception ex) { failed.Add(new Problem(503, paths[i], ex)); }
                    done++;
                    if (clock.ElapsedMilliseconds > 400) show();
                }
                show();
                if (failed.Count > 0 && mine == generation) Ui(() => ShowProblems(failed));
            }) { IsBackground = true };
            loader.SetApartmentState(ApartmentState.STA);
            loader.Start();
        }
    }
}
