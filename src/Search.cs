// What the search box on "My pictures" finds.
using System;
using System.Collections.Generic;
using System.Linq;

namespace DiscCopyHelper
{
    public static class Search
    {
        /// True if every word typed is somewhere in the text, in any order and any capitals.
        public static bool Matches(string typed, string text)
        {
            return typed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .All(word => text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }

        /// The files in a folder that are found. A word may match the folder's name, so searching
        /// for a folder finds everything in it.
        public static List<string> Files(string typed, string folder, IEnumerable<string> paths)
        {
            var name = System.IO.Path.GetFileName(folder);
            return paths.Where(p => Matches(typed, name + "/" + p.Substring(folder.Length))).ToList();
        }
    }
}
