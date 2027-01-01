// The window she uses: menus, tabs and the things every page shares.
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
    partial class MainForm : Form
    {
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        static extern int mciSendString(string command, StringBuilder reply, int size, IntPtr callback);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern uint GetDriveType(string root);

        readonly Library library;
        readonly string home;
        readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
        readonly TabPage copyPage = new TabPage("Copy a disc"), viewPage = new TabPage("My pictures"), drivePage = new TabPage("Where to save"), deletedPage = new TabPage("Deleted");
        readonly ToolStripStatusLabel place = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };

        MenuItem updateItem, copyItem, folderItem, ejectItem, deleteItem, undoItem, selectAllItem, emptyItem;
        bool busy;
        string lastResult;
        volatile bool stop;

        public MainForm(Library library, string home)
        {
            this.library = library;
            this.home = home;
            Theme.Prepare(this);
            Text = "Disc Copy Helper";
            ShowIcon = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }   // the icon built into the program
            catch (Exception ex) { library.Problems.Add(100, "loading the icon", ex); }
            ClientSize = new Size(980, 680);
            MinimumSize = new Size(800, 600);
            StartPosition = FormStartPosition.CenterScreen;
            tabs.TabPages.AddRange(new[] { copyPage, viewPage, drivePage, deletedPage });
            var statusBar = new StatusStrip { RenderMode = ToolStripRenderMode.System };
            statusBar.Items.AddRange(new ToolStripItem[] { place, new ToolStripStatusLabel("Version " + Application.ProductVersion) });
            Controls.Add(tabs);
            Controls.Add(statusBar);
            BuildMenu();
            BuildCopyPage();
            BuildViewPage();
            BuildDrivePage();
            BuildDeletedPage();
            Theme.Finish(this);
            Theme.HighlightTabs(tabs);
            // Let the tab draw first, then fill it, so switching feels instant.
            tabs.SelectedIndexChanged += (s, e) => { UpdateMenus(); Ui(Refill); };
            Shown += (s, e) =>
            {
                discTimer.Tick += (t, a) => CheckDisc();
                discTimer.Start();
                CheckDisc();
                updater = new Updater(home);
                Updater.Tidy(Application.ExecutablePath);
                discTimer.Tick += (t, a) => OfferUpdate();
                CheckForUpdates(false);
                FillDrives();
                UpdateMenus();
                ShowProblems();
                var seen = Path.Combine(home, "tutorial-shown.txt");
                if (File.Exists(seen)) return;
                ShowTutorial();
                try { File.WriteAllText(seen, "yes"); }
                catch (Exception ex) { Fail(100, seen, ex); }
            };
            FormClosing += (s, e) =>
            {
                if (busy && MessageBox.Show("Files are still copying. Close anyway?", Text, MessageBoxButtons.YesNo) == DialogResult.No)
                    e.Cancel = true;
            };
        }

        static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
            row.Controls.AddRange(controls);
            return row;
        }

        // ---- menus ---------------------------------------------------------

        static MenuItem Item(string text, Action click, Shortcut shortcut = Shortcut.None)
        {
            return new MenuItem(text, (s, e) => click(), shortcut);
        }

        void BuildMenu()
        {
            copyItem = Item("&Copy this disc", CopyDisc, Shortcut.CtrlD);
            folderItem = Item("Copy from a &folder...", CopyFolder, Shortcut.CtrlO);
            ejectItem = Item("&Eject disc", Eject, Shortcut.CtrlE);
            emptyItem = Item("E&mpty deleted pictures...", EmptyDeleted);
            var file = new MenuItem("&File", new[] { copyItem, folderItem, ejectItem, new MenuItem("-"),
                Item("&Open my picture folder", OpenPictureFolder), Item("Show &deleted pictures", () => tabs.SelectedTab = deletedPage), emptyItem,
                new MenuItem("-"), Item("E&xit", Close) });
            deleteItem = Item("&Delete selected", DeleteSelected, Shortcut.Del);
            undoItem = Item("&Undo delete", UndoDelete, Shortcut.CtrlZ);
            selectAllItem = Item("Select &all", SelectAll, Shortcut.CtrlA);
            var edit = new MenuItem("&Edit", new[] { undoItem, deleteItem, selectAllItem, new MenuItem("-"), Item("&Find a picture or folder", Find, Shortcut.CtrlF) });
            var view = new MenuItem("&View", new[] {
                Item("&Copy a disc", () => tabs.SelectedTab = copyPage, Shortcut.Ctrl1),
                Item("My &pictures", () => tabs.SelectedTab = viewPage, Shortcut.Ctrl2),
                Item("&Where to save", () => tabs.SelectedTab = drivePage, Shortcut.Ctrl3),
                Item("&Deleted", () => tabs.SelectedTab = deletedPage, Shortcut.Ctrl4),
                new MenuItem("-"), Item("&Refresh", Refill, Shortcut.F5) });
            var help = new MenuItem("&Help", new[] {
                Item("&Tutorial", ShowTutorial, Shortcut.F1),
                Item("What do the &error codes mean?", () => ShowText("Error codes", TextWindow.ErrorCodes())),
                new MenuItem("-"),
                Item("&Report a problem or idea...", () => { using (var form = new FeedbackForm(library, home, lastResult)) form.ShowDialog(this); }),
                Item("Open the problem &log", OpenLog),
                new MenuItem("-"),
                updateItem = Item("Check for &updates...", () => CheckForUpdates(true)),
                Item("&About Disc Copy Helper", () => MessageBox.Show(this, "Disc Copy Helper " + Application.ProductVersion + "\nBuilt " + Reporter.Built + "\n\nCopies pictures and videos from CDs and DVDs.", "About")) });
            Menu = new MainMenu(new[] { file, edit, view, help });
        }

        /// Greys out what can't be done right now.
        void UpdateMenus()
        {
            bool onPictures = tabs.SelectedTab == viewPage;
            bool typing = search != null && search.Focused;
            deleteItem.Enabled = selectAllItem.Enabled = (onPictures || tabs.SelectedTab == deletedPage) && !busy && !typing;
            undoItem.Enabled = lastDeleted.Count > 0 && !busy && !typing;
            emptyItem.Enabled = updateItem.Enabled = !busy;
        }

        void ShowTutorial()
        {
            var before = tabs.SelectedIndex;
            using (var form = new TutorialForm(i => tabs.SelectedIndex = i)) form.ShowDialog(this);
            tabs.SelectedIndex = before;
        }

        void ShowText(string caption, string text)
        {
            using (var window = new TextWindow(caption, text)) window.ShowDialog(this);
        }

        void OpenLog()
        {
            var log = Path.Combine(home, "problems.txt");
            if (File.Exists(log)) Open(log);
            else MessageBox.Show(this, "No problems have been recorded.", Text);
        }

        void OpenPictureFolder()
        {
            var root = library.Folders.Select(library.Locate).FirstOrDefault(r => r != null);
            if (root != null) Open(root);
            else MessageBox.Show(this, "First choose where to save your pictures.", Text);
        }

        void Open(string path)
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { Fail(504, path, ex); }
        }

        void Refill()
        {
            if (tabs.SelectedTab == viewPage) FillAlbums();
            if (tabs.SelectedTab == drivePage) FillDrives();
            if (tabs.SelectedTab == deletedPage && !busy) FillDeleted();
        }

        void SetBusy(bool value)
        {
            busy = value;
            folderButton.Enabled = ejectButton.Enabled = driveBox.Enabled = !value;
            folderItem.Enabled = ejectItem.Enabled = !value;
            copyButton.Enabled = copyItem.Enabled = !value && discReady;
            stopButton.Visible = bar.Visible = disc.Spinning = value;
            stopButton.Enabled = true;
            if (!value) searchPanel.Enabled = true;
            stopButton.Text = "Stop copying";
            skipButton.Visible = false;
            drivePage.Enabled = deletedPage.Enabled = !value;
            UpdateMenus();
        }

        void Ui(Action action)
        {
            if (!IsDisposed) BeginInvoke(action);
        }

        void Fail(int number, string about = null, Exception cause = null)
        {
            library.Problems.Add(number, about, cause);
            ShowProblems();
        }

        void ShowProblems(IEnumerable<Problem> more = null, string note = null)
        {
            var all = (more ?? Enumerable.Empty<Problem>()).Concat(library.Problems.Take()).ToList();
            ErrorDialog.Show(home, all, note);
        }

        void Background(Action work, int errorNumber, string about)
        {
            new Thread(() =>
            {
                try { work(); }
                catch (Exception ex)
                {
                    int number = ex is NoSpaceException ? 206 : ex is NoDriveException ? 404 : errorNumber;
                    Ui(() =>
                    {
                        SetBusy(false);
                        drivesLoading.Stop();
                        picturesLoading.Stop(); binLoading.Stop();
                        status.Text = lastResult = Errors.Text(number);
                        Fail(number, about, ex);
                    });
                }
            }) { IsBackground = true }.Start();
        }
    }
}
