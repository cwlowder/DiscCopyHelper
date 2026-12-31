// Every error the program can show, each with its own code. No user interface here.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DiscCopyHelper
{
    public static class Errors
    {
        public static readonly Dictionary<int, string> Messages = new Dictionary<int, string>
        {
            // The program itself
            { 100, "Something unexpected went wrong." },
            { 101, "The program hit a serious problem and has to close." },
            { 102, "The program couldn't read its saved settings or list of pictures, so it can't start." },
            // Copying a disc
            { 201, "I couldn't look through this disc." },
            { 202, "A folder on the disc couldn't be read. Wipe the disc gently and try it again." },
            { 203, "Some files couldn't be read from the disc. Wipe it gently and try it again." },
            { 204, "A copy didn't match the original, so it was thrown away. Try this disc again." },
            { 205, "A file couldn't be saved to your drive." },
            { 206, "There is no room left on the drives you chose. Add another drive under \"Where to save\"." },
            { 207, "This movie is not complete because part of it couldn't be copied. Try the disc again." },
            { 208, "Copying stopped because something unexpected went wrong." },
            { 209, "A leftover temporary file couldn't be removed." },
            { 210, "The disc tray didn't open. You can open it with the button on the computer." },
            { 211, "I don't see a disc. Put one in, wait a few seconds, then press the button again." },
            { 212, "I didn't find any pictures or videos on this disc." },
            { 213, "A picture looks damaged, so its date may be missing. It was still included." },
            { 214, "I couldn't find a disc drive on this computer." },
            { 215, "I couldn't check the disc drive." },
            { 216, "I couldn't check whether this disc was copied before." },
            { 217, "The disc was copied, but I couldn't note that down, so I may not recognize it next time." },
            { 218, "I couldn't tell whether the disc tray is open. Copying still works." },
            { 219, "You skipped some pictures, so they are not copied yet. Wipe the disc and copy it again to try them." },
            // Backup and record keeping
            { 301, "The backup drive isn't plugged in. Plug it in before the next disc." },
            { 302, "The backup drive is full." },
            { 303, "Some files couldn't be copied to the backup drive." },
            { 304, "Some files are waiting for backup, but the drive holding them isn't plugged in." },
            { 305, "A spare copy of the picture list couldn't be saved on one of your drives." },
            // Drives and folders
            { 401, "That folder can't be used for saving pictures." },
            { 402, "One of your picture folders couldn't be checked." },
            { 403, "One of your picture drives isn't plugged in." },
            { 404, "Your picture drive isn't plugged in. Plug it in, then press Copy again." },
            // Seeing pictures
            { 501, "The list of picture folders couldn't be read." },
            { 502, "That folder couldn't be opened here." },
            { 503, "Some previews couldn't be made. The files are still there." },
            { 504, "Windows couldn't open that." },
            { 505, "Some files couldn't be deleted. They are still where they were." },
            { 506, "Some files couldn't be put back. Look in the \"Deleted pictures\" folder." },
            { 507, "The deleted pictures couldn't all be removed." },
            { 508, "That folder couldn't be renamed. Close anything that has its pictures open and try again." },
            { 509, "That picture couldn't be rotated or mirrored." },
            { 510, "The original picture couldn't be put back." },
            // Reports
            { 601, "The report couldn't be saved." },
            { 603, "The details couldn't be copied. Select the text and press Ctrl+C instead." },
            { 604, "The problem log couldn't be written." },
            { 605, "The report couldn't be sent yet. It will be sent automatically later." },
            { 606, "The settings for sending reports couldn't be read, so reports aren't being sent." },
            // Updates
            { 701, "The update didn't work. The program has not been changed." },
            { 702, "I couldn't reach the update service. Check the internet connection and try again later." },
            { 703, "The update is installed. Please open Disc Copy Helper again." },
        };

        /// Everyday situations she can sort out herself. Shown as plain warnings: no code, no report.
        /// Codes are only for real faults that need looking into.
        public static readonly HashSet<int> Warnings = new HashSet<int> { 206, 211, 212, 219, 301, 302, 304, 403, 404, 702, 703 };

        public static string Code(int number) { return "DCH-" + number; }

        /// The message, with its code if it is a real error.
        public static string Text(int number)
        {
            return Warnings.Contains(number) ? Messages[number] : Code(number) + ": " + Messages[number];
        }
    }

    public class Problem
    {
        public readonly int Number;
        public readonly string About;        // usually a file or folder
        public readonly Exception Cause;
        public readonly DateTime When = DateTime.Now;

        public Problem(int number, string about = null, Exception cause = null)
        {
            Number = number;
            About = about;
            Cause = cause;
        }

        public override string ToString()
        {
            return Errors.Code(Number) + "  " + When.ToString("yyyy-MM-dd HH:mm:ss") + "  " + About
                + (Cause == null ? "" : Environment.NewLine + "    " + Cause.ToString().Replace("\n", "\n    "));
        }

        /// One line per kind of problem, for the popup.
        public static string Summary(IList<Problem> problems)
        {
            var text = new StringBuilder();
            foreach (var group in problems.GroupBy(p => p.Number).OrderBy(g => g.Key))
            {
                if (text.Length > 0) text.AppendLine().AppendLine();
                text.Append(Errors.Text(group.Key));
                if (group.Count() > 1) text.Append(" (").Append(group.Count()).Append(" times)");
            }
            return text.ToString();
        }
    }

    /// Collects problems from any thread until the window shows them.
    public class ProblemList
    {
        readonly List<Problem> items = new List<Problem>();

        public void Add(int number, string about = null, Exception cause = null)
        {
            lock (items) items.Add(new Problem(number, about, cause));
        }

        public List<Problem> Take()
        {
            lock (items)
            {
                var taken = items.ToList();
                items.Clear();
                return taken;
            }
        }
    }
}
