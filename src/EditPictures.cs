// Rotate, mirror, put the original back, and rename a folder.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    partial class MainForm
    {
        /// change is null to put the original back. Returns true if the file changed.
        bool ChangePicture(string path, RotateFlipType? change)
        {
            try
            {
                if (change == null)
                {
                    if (library.PutOriginalBack(path)) { Thumbnail.Forget(path); return true; }
                    MessageBox.Show(this, "\"" + Path.GetFileName(path) + "\" hasn't been rotated or mirrored.", Text);
                    return false;
                }
                library.Edit(path, (from, to) => PictureEdit.Write(from, to, change.Value));
                Thumbnail.Forget(path);
                return true;
            }
            catch (Exception ex) { Fail(change == null ? 510 : 509, path, ex); return false; }
        }

        void ChangeSelected(RotateFlipType? change)
        {
            if (busy) return;
            var items = files.SelectedItems.Cast<ListViewItem>().Where(i => PictureEdit.CanEdit((string)i.Tag)).ToList();
            if (items.Count == 0)
            {
                MessageBox.Show(this, "First click a picture. (Videos can't be rotated.)", Text);
                return;
            }
            Cursor.Current = Cursors.WaitCursor;
            foreach (var item in items)
            {
                var path = (string)item.Tag;
                if (!ChangePicture(path, change)) continue;
                try
                {
                    using (var image = Thumbnail.Get(path, ThumbSize)) thumbs.Images.Add(image);
                    item.ImageIndex = thumbs.Images.Count - 1;
                }
                catch (Exception ex) { Fail(503, path, ex); }
            }
            Cursor.Current = Cursors.Default;
            ShowProblems();
        }

        void RenameFolder()
        {
            var album = Chosen;
            if (busy || album == null) return;
            string typed;
            using (var form = new Form { Text = "Rename folder", ClientSize = new Size(440, 130), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false })
            {
                Theme.Prepare(form);
                var label = new Label { Text = "New name for this folder:", AutoSize = true, Location = new Point(12, 12) };
                var box = new TextBox { Text = Path.GetFileName(album.Path), MaxLength = 60, Location = new Point(12, 40), Width = 416 };
                var ok = Theme.Button("Rename");
                ok.DialogResult = DialogResult.OK;
                var cancel = Theme.Button("Cancel");
                cancel.DialogResult = DialogResult.Cancel;
                var row = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
                row.Controls.AddRange(new Control[] { cancel, ok });
                form.Controls.AddRange(new Control[] { label, box, row });
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                form.ActiveControl = box;
                Theme.Finish(form);
                if (form.ShowDialog(this) != DialogResult.OK) return;
                typed = box.Text;
            }
            generation++;   // stop reading previews from the folder
            listing++;   // and searching it
            try
            {
                var renamed = library.Rename(album.Path, typed);
                place.Text = "Renamed to \"" + Path.GetFileName(renamed) + "\".";
                lastDeleted = new List<Library.Moved>();
                reselect = renamed;
                if (lastFolder == album.Path) { lastFolder = renamed; duplicatesButton.Visible = false; }
            }
            catch (NameTakenException ex) { MessageBox.Show(this, ex.Message, "Rename folder", MessageBoxButtons.OK, MessageBoxIcon.Warning); }   // expected
            catch (Exception ex) { Fail(508, album.Path, ex); }
            UpdateMenus();
            Reload();
            ShowProblems();
        }
    }
}
