// Reads each disc file on its own thread. A scratched disc can keep Windows retrying for many
// minutes, and this lets the copy give up on that one file and carry on. No user interface here.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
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

        // A stuck read is simply left to finish by itself. Don't try to cancel it
        // (CancelSynchronousIo): that call can hang for as long as the drive does.
        class DiscJob
        {
            public Thread Thread;
            public volatile bool Abandoned;
            public volatile int LastData = Environment.TickCount;
        }

        /// Copies one file and returns the hash of what was read, or null if it was given up on.
        string CopyFromDisc(string source, string target, Func<bool> cancelled)
        {
            var job = new DiscJob();
            string hash = null;
            Exception error = null;
            job.Thread = new Thread(() =>
            {
                try
                {
                    hash = CopyHashing(source, target, n =>
                    {
                        if (job.Abandoned) throw new OperationCanceledException();
                        job.LastData = Environment.TickCount;
                        BytesCopied(n);
                    }, OpenDisc);
                }
                catch (Exception ex) { error = ex; }   // passed on below
                finally
                {
                    if (job.Abandoned)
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
                bool quiet = unchecked(Environment.TickCount - job.LastData) > StuckAfter.TotalMilliseconds;
                if (quiet != stuck) { skip = false; Stuck(stuck = quiet); }
                if (stopping == null && cancelled()) stopping = Stopwatch.StartNew();
                if ((stuck && skip) || (stopping != null && stopping.Elapsed >= StopGrace))
                {
                    job.Abandoned = true;
                    leftBehind = job;
                    if (stuck) Stuck(false);
                    return null;
                }
            }
            if (stuck) Stuck(false);
            if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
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
