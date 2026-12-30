// The tutorial, the list of error codes, and About.
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DiscCopyHelper
{
    class TutorialForm : Form
    {
        // Each step: which tab to show behind it, a title and the words.
        static readonly string[][] Steps =
        {
            new[] { "0", "Welcome", "This program copies the pictures and videos from your CDs and DVDs onto your computer.\n\nIt skips ones you already have, and tells you if you put in a disc you've already copied.\n\nPress Next to see how." },
            new[] { "2", "1. Choose where to save", "You only need to do this once.\n\nOn the \"Where to save\" tab, press \"Use all my drives\".\n\nIf you have a second drive or a USB drive, press \"Choose backup folder\" so you get a spare copy of everything. It offers to back up what you have already copied." },
            new[] { "0", "2. Copy a disc", "Put a disc in the computer and wait a few seconds.\n\nPress \"Copy this disc\", type a short name such as \"Lake trip\", and press Copy.\n\nWhen you have finished looking, press \"Eject disc\" and put in the next one." },
            new[] { "1", "3. See your pictures", "The \"My pictures\" tab shows a folder for each disc, starting with the date.\n\nClick a folder on the left. Double-click a picture or video to open it." },
            new[] { "1", "4. Delete what you don't want", "After copying, press \"Review these pictures\" to look through them and choose Keep or Delete. The grid beside the picture shows them all.\n\nOn \"My pictures\" you can also right-click a picture to delete, rotate or mirror it.\n\nChanged your mind? The Deleted tab has Restore. Pictures there are only gone for good if you choose Delete forever." },
            new[] { "0", "If something goes wrong", "A window will explain the problem and show a code, such as DCH-203. {report}\n\nA scratched disc often works after wiping it gently with a soft cloth.\n\nYou can also use Help, then \"Report a problem or idea\"." },
        };

        int step;

        public TutorialForm(Action<int> showTab)
        {
            Theme.Prepare(this);
            Text = "Tutorial";
            ClientSize = new Size(520, 360);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = MaximizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            var title = new Label { Dock = DockStyle.Top, Height = 44, Font = Theme.Font(16), ForeColor = Theme.Heading };
            var body = new Label { Dock = DockStyle.Fill, UseMnemonic = false };
            var count = new Label { AutoSize = true, Dock = DockStyle.Left, Padding = new Padding(0, 12, 0, 0) };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false };
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 46 };
            Button back = null, next = null;
            Action show = () =>
            {
                showTab(int.Parse(Steps[step][0]));
                title.Text = Steps[step][1];
                body.Text = Steps[step][2].Replace("{report}", Reporter.Current != null
                    ? "A report is sent to the person who helps you."
                    : "Press Copy to send the details to the person who helps you.");
                count.Text = "Page " + (step + 1) + " of " + Steps.Length;
                back.Enabled = step > 0;
                next.Text = step == Steps.Length - 1 ? "Finish" : "Next >";
            };
            back = Theme.Button("< Back", (s, e) => { step--; show(); });
            next = Theme.Button("Next >", (s, e) => { if (step == Steps.Length - 1) Close(); else { step++; show(); } });
            var close = Theme.Button("Close", (s, e) => Close());
            buttons.Controls.AddRange(new Control[] { back, next, close });
            bottom.Controls.Add(count);
            bottom.Controls.Add(buttons);
            Padding = new Padding(18);
            Controls.Add(body);
            Controls.Add(title);
            Controls.Add(bottom);
            AcceptButton = next;
            CancelButton = close;
            Theme.Finish(this);
            Load += (s, e) => show();
        }
    }

    class TextWindow : Form
    {
        public TextWindow(string caption, string text)
        {
            Theme.Prepare(this);
            Text = caption;
            ClientSize = new Size(640, 420);
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            var box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, BackColor = SystemColors.Window, Text = text };
            var close = Theme.Button("Close");
            close.DialogResult = DialogResult.OK;
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
            bottom.Controls.Add(close);
            Controls.Add(box);
            Controls.Add(bottom);
            AcceptButton = CancelButton = close;
            ActiveControl = close;
            Theme.Finish(this);
        }

        public static string ErrorCodes()
        {
            return string.Join("\r\n\r\n", Errors.Messages.Where(p => !Errors.Warnings.Contains(p.Key)).OrderBy(p => p.Key).Select(p => Errors.Code(p.Key) + "   " + p.Value));
        }
    }
}
