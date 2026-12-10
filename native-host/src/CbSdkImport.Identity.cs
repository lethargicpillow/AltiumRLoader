// Copyright (C) 2026 lethargicpillow and AltiumRLoader contributors.
// GPL-3.0-only; additional permission under GPLv3 section 7: see LICENSE-NOTICE.md.
using System;

namespace AltiumRLoaderHost
{
    internal static partial class CbSdkImport
    {
        internal static bool MatchesSamacSymbol(string symbol,string mpn)
        {
            if(string.IsNullOrWhiteSpace(symbol)||string.IsNullOrWhiteSpace(mpn))return false;
            // SamacSys CB library references replace parentheses and forward
            // slashes with underscores. Only normalize the requested MPN;
            // do not accept arbitrary punctuation changes or prefix matches.
            return string.Equals(symbol,mpn,StringComparison.OrdinalIgnoreCase)||
                string.Equals(symbol,mpn.Replace('(','_').Replace(')','_').Replace('/','_'),StringComparison.OrdinalIgnoreCase);
        }
    }
}
