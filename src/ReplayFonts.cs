using System;
using System.Collections.Generic;

namespace RaidReplay
{
    internal static class ReplayFonts
    {
        // Unity can create a non-null Font for a missing family. In Unity 6 the
        // first name can then fail every repaint, even with more names supplied.
        static readonly string[] preferred =
            { "Bahnschrift", "Arial", "Liberation Sans", "DejaVu Sans", "Noto Sans", "Segoe UI", "Tahoma" };

        internal static IEnumerable<string> Candidates(string[] installed)
        {
            if (installed == null) yield break;
            foreach (string family in preferred)
                foreach (string name in installed)
                    if (string.Equals(name, family, StringComparison.OrdinalIgnoreCase))
                    {
                        yield return name;
                        break;
                    }
        }
    }
}
