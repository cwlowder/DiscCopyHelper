// The "Deleted" tab: what she threw away, to put back or to remove for good.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    partial class MainForm
    {
        ListView bin;
        ImageList binThumbs;
        LoadingPanel binLoading;
        Label binEmpty, binCount;
        Button restoreButton, foreverButton, allButton;
        volatile int binRequest;

        void BuildDeletedPage()
        {
            binThumbs = new ImageList { ImageSize = ThumbSize, ColorDepth = ColorDepth.Depth32Bit };
            bin = new ListView { Dock = DockStyle.Fill, View = View.LargeIcon, LargeImageList = binThumbs, MultiSelect = true, HideSelection = false, BorderStyle = BorderStyle.None };
            bin.ItemActivate += (s, e) => { if (bin.SelectedItems.Count > 0) Open((string)bin.SelectedItems[0].Tag); };
            bin.SelectedIndexChanged += (s, e) => UpdateBinButtons();
            var restore = Item("Restore", RestoreSelected);
            var forever = Item("Delete forever\tDel", DeleteForever);
            bin.ContextMenu = new ContextMenu(new[] { restore, forever, new MenuItem("-"), Item("Select all\tCtrl+A", SelectAll) });
            bin.ContextMenu.Popup += (s, e) => restore.Enabled = forever.Enabled = bin.SelectedItems.Count > 0 && !busy;

            restoreButton = Theme.Button("Restore selected", (s, e) => RestoreSelected());
            foreverButton = Theme.Button("Delete selected forever", (s, e) => DeleteForever());
            allButton = Theme.Button("Delete ALL forever", (s, e) => EmptyDeleted());
            binCount = new Label { AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(12, 12, 0, 0) };
            var tools = Row(restoreButton, foreverButton, allButton, binCount);
            tools.Dock = DockStyle.Top;
            tools.Padding = new Padding(8, 4, 8, 4);
            tools.BackColor = SystemColors.Window;

            binLoading = new LoadingPanel("Looking for deleted pictures...");
            binEmpty = new Label { Text = "Nothing has been deleted.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = SystemColors.GrayText, BackColor = SystemColors.Window, Visible = false };
            deletedPage.Controls.Add(binLoading);
            deletedPage.Controls.Add(binEmpty);
            deletedPage.Controls.Add(bin);
            deletedPage.Controls.Add(tools);
            deletedPage.Controls.Add(Theme.Header("Deleted", "Restore puts a picture back. Deleting forever cannot be undone."));
            UpdateBinButtons();
        }

        void UpdateBinButtons()
        {
            restoreButton.Enabled = foreverButton.Enabled = bin.SelectedItems.Count > 0 && !busy;
            allButton.Enabled = bin.Items.Count > 0 && !busy;
        }

        void FillDeleted()
        {
            int mine = ++binRequest;
            bin.Items.Clear();
            binThumbs.Images.Clear();
            var handle = binThumbs.Handle;   // so images are copied as they are added
            using (var blank = new Bitmap(ThumbSize.Width, ThumbSize.Height)) binThumbs.Images.Add(blank);
            using (var video = Thumbnail.VideoBlank(ThumbSize)) binThumbs.Images.Add(video);
            binEmpty.Visible = false;
            binCount.Text = "";
            binLoading.Start("Looking for deleted pictures...");
            UpdateBinButtons();

            var loader = new Thread(() =>
            {
                List<string> paths;
                try
                {
                    paths = library.DeletedFolders().SelectMany(f => Directory.GetFiles(f, "*", SearchOption.AllDirectories))
                        .Where(IsShown).OrderBy(p => p).ToList();
                }
                catch (Exception ex) { Ui(() => { binLoading.Stop(); Fail(502, "deleted pictures", ex); }); return; }
                Ui(() =>
                {
                    if (mine != binRequest) return;
                    bin.Items.AddRange(paths.Select(p => new ListViewItem(Path.GetFileName(p), Thumbnail.IsVideo(p) ? 1 : 0) { Tag = p }).ToArray());
                    binLoading.Stop();
                    binEmpty.Visible = paths.Count == 0;
                    binCount.Text = paths.Count == 0 ? "" : Library.Count(paths) + " deleted. Right-click for more choices.";
                    UpdateBinButtons();
                });

                var failed = new List<Problem>();
                for (int i = 0; i < paths.Count && mine == binRequest; i++)
                {
                    Bitmap image = null;
                    try { image = Thumbnail.Badge(Thumbnail.Get(paths[i], ThumbSize), paths[i]); }
                    catch (Exception ex) { failed.Add(new Problem(503, paths[i], ex)); }
                    if (image == null) continue;
                    int at = i;
                    Ui(() =>
                    {
                        if (mine == binRequest)
                        {
                            binThumbs.Images.Add(image);
                            bin.Items[at].ImageIndex = binThumbs.Images.Count - 1;
                        }
                        image.Dispose();
                    });
                }
                if (failed.Count > 0 && mine == binRequest) Ui(() => ShowProblems(failed));
            }) { IsBackground = true };
            loader.SetApartmentState(ApartmentState.STA);
            loader.Start();
        }

        /// The chosen files, plus the rest of a DVD movie if part of one was chosen.
        List<string> ChosenInBin()
        {
            var chosen = bin.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList();
            return chosen.Where(p => !Library.IsMovieFile(p))
                .Concat(chosen.Where(Library.IsMovieFile).Select(Path.GetDirectoryName).Distinct().SelectMany(AllFiles))
                .Distinct().ToList();
        }

        void RestoreSelected()
        {
            if (busy || bin.SelectedItems.Count == 0) return;
            var paths = ChosenInBin();
            ChangeBin("Putting them back...", 506, () => library.RestoreDeleted(paths), "Put back in My pictures.");
        }

        void DeleteForever()
        {
            if (busy || bin.SelectedItems.Count == 0) return;
            int count = bin.SelectedItems.Count;
            var what = count == 1 ? "\"" + bin.SelectedItems[0].Text + "\"" : "these " + count + " items";
            var paths = ChosenInBin();
            var movie = paths.Any(Library.IsMovieFile) ? "\n\nThis includes a DVD movie, so the whole movie will be removed." : "";
            if (!SureForever("Permanently delete " + what + "?" + movie)) return;
            ChangeBin("Deleting forever...", 507, () => library.DeleteForever(paths), "Deleted forever.");
        }

        void EmptyDeleted()
        {
            if (busy) return;
            if (library.DeletedFolders().Count == 0) { MessageBox.Show(this, "Nothing has been deleted.", Text); return; }
            if (!SureForever("Permanently delete EVERYTHING on the Deleted tab?")) return;
            ChangeBin("Deleting forever...", 507, library.EmptyDeleted, "All deleted pictures are gone for good.");
        }

        bool SureForever(string question)
        {
            return MessageBox.Show(this, question + "\n\nThis cannot be undone. Copies on a backup drive are kept.",
                "Delete forever", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        void ChangeBin(string message, int errorNumber, Action change, string done)
        {
            binRequest++;   // stop reading previews from files about to move
            bin.Items.Clear();
            SetBusy(true);
            stopButton.Visible = false;
            binLoading.Start(message);
            Background(() =>
            {
                change();
                Ui(() =>
                {
                    SetBusy(false);
                    lastDeleted = lastDeleted.Where(m => File.Exists(m.To)).ToList();
                    UpdateMenus();
                    place.Text = done;
                    albums.Tag = "stale";
                    binLoading.Stop();
                    if (tabs.SelectedTab == deletedPage) FillDeleted();
                    else Reload();
                    ShowProblems();
                });
            }, errorNumber, "deleted pictures");
        }
    }
}
