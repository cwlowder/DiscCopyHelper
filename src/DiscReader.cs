// Reads each disc file on its own thread. A scratched disc can keep Windows retrying for many
// minutes, and this lets the copy give up on that one file and carry on. No user interface here.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;

namespace DiscCopyHelper
{
    public partial class Library
    {
        public TimeSpan StuckAfter = TimeSpan.FromSeconds(20);   // nothing read for this long: offer to skip
        public TimeSpan StopGrace = TimeSpan.FromSeconds(5);     // after "Stop", how long a file may still finish
        public Func<string, Stream> OpenDisc = File.OpenRead;
        public Action<bool> Stuck = stuck => { };       // the disc has stopped (or resumed) answering
        public Action<bool> Releasing = waiting => { }; // waiting for the drive to drop a skipped file
        volatile bool skip;
        DiscJob leftBehind;

        /// Give up on the file being read. Only does something while the disc is not answering.
        public void SkipFile() { skip = true; }

        /// What happened with a file that got stuck, to find out why drives take so long.
        /// "report" is true for the points worth sending. May be called from any thread.
        public Action<string, bool> StuckNote = (history, report) => { };

        // A stuck read is simply left to finish by itself. Don't try to cancel it
        // (CancelSynchronousIo): that call can hang for as long as the drive does.
        class DiscJob
        {
            public Thread Thread;
            public volatile bool Abandoned;
            public bool Done;                        // the thread has finished reading
            public volatile bool WasStuck;
            public volatile int LastData = Environment.TickCount;
            public long Read, Size;
            public string Source;
            public Exception Error;
            public Stopwatch Quiet;                  // since data last arrived, once stuck
            readonly StringBuilder history = new StringBuilder();

            public string Note(string what)
            {
                lock (history)
                {
                    history.AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + Source + "  "
                        + (Quiet == null ? "" : "[" + Quiet.Elapsed.TotalSeconds.ToString("0") + " s without data] ") + what);
                    return history.ToString();
                }
            }

            public string Progress() { return Interlocked.Read(ref Read) + " of " + Size + " bytes read"; }

            public string Outcome()
            {
                if (Error == null || Error is OperationCanceledException) return "the drive delivered the data";
                var cause = Error.InnerException ?? Error;
                return cause.GetType().Name + " 0x" + cause.HResult.ToString("X8") + ": " + cause.Message;
            }
        }

        /// Copies one file and returns the hash of what was read, or null if it was given up on.
        string CopyFromDisc(string source, string target, Func<bool> cancelled)
        {
            var job = new DiscJob { Source = source, Size = SizeOf(source) };
            string hash = null;
            job.Thread = new Thread(() =>
            {
                try
                {
                    hash = CopyHashing(source, target, n =>
                    {
                        if (job.Abandoned) throw new OperationCanceledException();
                        job.LastData = Environment.TickCount;
                        Interlocked.Add(ref job.Read, n);
                        BytesCopied(n);
                    }, OpenDisc);
                }
                catch (Exception ex) { job.Error = ex; }   // passed on below
                finally
                {
                    bool abandoned;
                    lock (job) { job.Done = true; abandoned = job.Abandoned; }
                    if (abandoned && job.WasStuck)   // not merely stopped part way
                    {
                        // Asked only now: while the drive is busy this question can hang too.
                        bool there = Directory.Exists(Path.GetPathRoot(source));
                        StuckNote(job.Note("the drive let go: " + job.Outcome() + "; " + job.Progress()
                            + "; disc " + (there ? "still in the drive" : "no longer in the drive")), true);
                    }
                    if (abandoned)
                        try { File.Delete(target); }
                        catch (Exception) { }   // expected: drive gone; the next copy tidies it up
                }
            }) { IsBackground = true };

            skip = false;
            bool stuck = false;
            Stopwatch stopping = null;
            job.Thread.Start();
            while (!job.Thread.Join(100))
            {
                int silence = unchecked(Environment.TickCount - job.LastData);
                bool quiet = silence > StuckAfter.TotalMilliseconds;
                if (quiet != stuck)
                {
                    skip = false;
                    Stuck(stuck = quiet);
                    if (quiet)
                    {
                        job.WasStuck = true;
                        job.Quiet = Stopwatch.StartNew();
                        StuckNote(job.Note("stuck: nothing for " + silence / 1000 + " s; " + job.Progress()), false);
                    }
                    else StuckNote(job.Note("data is arriving again; " + job.Progress()), false);
                }
                if (stopping == null && cancelled()) stopping = Stopwatch.StartNew();
                bool stopped = stopping != null && stopping.Elapsed >= StopGrace;
                if ((stuck && skip) || stopped)
                {
                    // Written first, so it comes before the drive's answer.
                    var note = job.Note("gave up: " + (stopped ? "Stop" : "Skip") + " was pressed; " + job.Progress());
                    lock (job)
                    {
                        if (job.Done) break;   // it finished just now after all
                        job.Abandoned = true;
                    }
                    leftBehind = job;
                    if (stuck) Stuck(false);
                    if (job.WasStuck) StuckNote(note, true);
                    return null;
                }
            }
            job.Thread.Join();
            if (stuck) Stuck(false);
            if (job.WasStuck) StuckNote(job.Note("finished without being skipped: " + job.Outcome() + "; " + job.Progress()), true);
            if (job.Error != null) ExceptionDispatchInfo.Capture(job.Error).Throw();
            return hash;
        }

        /// A file that was given up on keeps the drive busy until Windows gives up too. Starting
        /// the next one before then would make a good file look stuck.
        void WaitForDrive(Func<bool> cancelled)
        {
            if (leftBehind == null || !leftBehind.Thread.IsAlive) return;
            Releasing(true);
            while (!leftBehind.Thread.Join(100))
                if (cancelled()) break;
            Releasing(false);
        }
    }
}
