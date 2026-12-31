// Which disc drive to use, when there is more than one.
using System.Collections.Generic;
using System.Linq;

namespace DiscCopyHelper
{
    public static class DiscChoice
    {
        /// Stays on the chosen drive while it has a disc. While it is empty, moves only if a disc
        /// has just gone into another drive, so an empty drive can be picked and filled.
        /// "ready" is the drives with a disc now, "wasReady" at the last look.
        public static string Pick(IList<string> all, IList<string> ready, IList<string> wasReady, string current)
        {
            if (current == null || !all.Contains(current)) return ready.FirstOrDefault() ?? all.FirstOrDefault();
            if (ready.Contains(current)) return current;
            return ready.Except(wasReady).FirstOrDefault() ?? current;
        }
    }
}
