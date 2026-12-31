// Starts the program.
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
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first, restart = false;
            using (new Mutex(true, "DiscCopyHelper", out first))
            {
                if (!first) { MessageBox.Show("Disc Copy Helper is already open."); return; }
                var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiscCopyHelper");
                Directory.CreateDirectory(home);
                try { Reporter.Current = Reporter.FromConfig(home); }   // null: nothing is sent
                catch (Exception ex) { ErrorDialog.Show(home, new[] { new Problem(606, home, ex) }); }
                if (Reporter.Current != null) Reporter.Current.FlushInBackground();   // anything left from last time
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => ErrorDialog.Show(home, new[] { new Problem(100, null, e.Exception) });
                AppDomain.CurrentDomain.UnhandledException += (s, e) => ErrorDialog.Show(home, new[] { new Problem(101, null, e.ExceptionObject as Exception) });
                Library library;
                try { library = new Library(home); }
                catch (Exception ex)
                {
                    ErrorDialog.Show(home, new[] { new Problem(102, home, ex) });
                    return;
                }
                try
                {
                    var window = new MainForm(library, home);
                    Application.Run(window);
                    restart = window.RestartWanted;
                }
                catch (Exception ex) { ErrorDialog.Show(home, new[] { new Problem(101, null, ex) }); }
            }
            // After an update. Only now, so the new copy doesn't think this one is still open.
            if (restart)
                try { Process.Start(Application.ExecutablePath); }
                catch (Exception ex) { MessageBox.Show(Errors.Text(703) + "\n\n" + ex.Message, "Disc Copy Helper"); }
        }
    }
}
