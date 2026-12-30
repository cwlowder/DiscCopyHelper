// Reads each disc file on its own thread. A scratched disc can keep Windows retrying for many
// minutes, and this lets the copy give up on that one file and carry on. No user interface here.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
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

        class DiscJob
        {
            public Thread Thread;
            public volatile bool Abandoned;
            public volatile int LastData = Environment.TickCount;
            IntPtr handle;

            [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
            [DllImport("kernel32.dll")] static extern IntPtr OpenThread(uint access, bool inherit, uint id);
            [DllImport("kernel32.dll")] static extern bool CancelSynchronousIo(IntPtr thread);
            [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

            static bool Windows { get { return Environment.OSVersion.Platform == PlatformID.Win32NT; } }

            public void Started()
            {
                if (Windows) lock (this) handle = OpenThread(0x0001, false, GetCurrentThreadId());
            }

            public void Finished()
            {
                lock (this)
                {
                    if (handle != IntPtr.Zero) CloseHandle(handle);
                    handle = IntPtr.Zero;
                }
            }

            /// Leave the thread to end by itself, asking Windows to cut its read short.
            public void Abandon()
            {
                Abandoned = true;
                lock (this) if (handle != IntPtr.Zero) CancelSynchronousIo(handle);   // not every drive obeys
            }
        }

        /// Copies one file and returns the hash of what was read, or null if it was given up on.
        string CopyFromDisc(string source, string target, Func<bool> cancelled)
        {
            var job = new DiscJob();
            string hash = null;
            Exception error = null;
            job.Thread = new Thread(() =>
            {
                job.Started();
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
                    job.Finished();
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
                    job.Abandon();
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
