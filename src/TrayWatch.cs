// Decides when a disc is probably spinning up: from the moment the tray closes until
// the disc can be read, or until it has had long enough that there can't be one.
using System;

namespace DiscCopyHelper
{
    public class TrayWatch
    {
        public static readonly TimeSpan SpinUp = TimeSpan.FromSeconds(20);
        bool wasOpen;
        DateTime until = DateTime.MinValue;

        /// Call after each look at the drive. Returns true while still waiting for a disc.
        public bool Waiting(bool trayOpen, bool discReady, DateTime now)
        {
            if (trayOpen || discReady) until = DateTime.MinValue;
            else if (wasOpen) until = now + SpinUp;
            wasOpen = trayOpen;
            return now < until;
        }
    }
}
