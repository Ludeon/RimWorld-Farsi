using System;
using System.Collections.Generic;
using System.Text;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Normalizes Persian and Arabic queries/labels for forgiving quick-search matching:
    /// folds ZWNJ/ZWJ/tatweel/diacritics, unifies Arabic/Persian letter variants
    /// (ك/ي/ى/ة/أ/إ/آ -> ک/ی/ه/ا), folds Persian/Arabic digits (۰-۹ / ٠-٩ -> 0-9),
    /// unshapes presentation forms, and matches whitespace-separated tokens in any order.
    /// </summary>
    public static class PersianSearchMatcher
    {
        private const int MaxCacheEntries = 4096;
        private static readonly char[] WhitespaceSeparators = { ' ', '\t', '\r', '\n' };

        private static readonly RtlGenerationalCache<string, string> FoldCache =
            new RtlGenerationalCache<string, string>(MaxCacheEntries, StringComparer.Ordinal);

        private static readonly object CacheLock = new object();
        private static string _lastQuery;
        private static string[] _lastQueryTokens;

        public static bool ContainsSearchableScript(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c >= '\u0600' && c <= '\u06FF')
                    || (c >= '\u0750' && c <= '\u077F')
                    || (c >= '\u08A0' && c <= '\u08FF')
                    || (c >= '\uFB50' && c <= '\uFDFF')
                    || (c >= '\uFE70' && c <= '\uFEFF'))
                {
                    return true;
                }
            }

            return false;
        }

        public static void ClearCache()
        {
            lock (CacheLock)
            {
                FoldCache.Clear();
                _lastQuery = null;
                _lastQueryTokens = null;
            }
        }

        public static bool Matches(string query, string candidate)
        {
            if (string.IsNullOrEmpty(query))
                return true;
            if (string.IsNullOrEmpty(candidate))
                return false;

            string[] tokens = GetQueryTokens(query);
            if (tokens.Length == 0)
                return true;

            string foldedCandidate = FoldForSearchCached(candidate);
            for (int i = 0; i < tokens.Length; i++)
            {
                if (foldedCandidate.IndexOf(tokens[i], StringComparison.OrdinalIgnoreCase) < 0)
                    return false;
            }

            return true;
        }

        public static string FoldForSearch(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (IsIgnoredSearchChar(c))
                    continue;

                if (c >= '\uFB50' && PersianShaper.TryUnshapeForm(c, out string expanded))
                {
                    for (int j = 0; j < expanded.Length; j++)
                        sb.Append(FoldChar(expanded[j]));
                    continue;
                }

                sb.Append(FoldChar(c));
            }

            return sb.ToString();
        }

        private static string FoldForSearchCached(string text)
        {
            lock (CacheLock)
            {
                if (FoldCache.TryGetValue(text, out string cached))
                    return cached;
            }

            string folded = FoldForSearch(text);

            lock (CacheLock)
            {
                FoldCache.Set(text, folded);
            }

            return folded;
        }

        private static string[] GetQueryTokens(string query)
        {
            lock (CacheLock)
            {
                if (ReferenceEquals(query, _lastQuery) || string.Equals(query, _lastQuery, StringComparison.Ordinal))
                    return _lastQueryTokens;
            }

            string folded = FoldForSearch(query);
            string[] tokens = folded.Split(WhitespaceSeparators, StringSplitOptions.RemoveEmptyEntries);

            lock (CacheLock)
            {
                _lastQuery = query;
                _lastQueryTokens = tokens;
            }

            return tokens;
        }

        private static bool IsIgnoredSearchChar(char c)
        {
            return PersianShaper.IsTransparentMark(c)
                || c == '\u0640' // tatweel
                || c == '\u200B' // ZWSP
                || c == '\u200C' // ZWNJ (نیم‌فاصله)
                || c == '\u200D' // ZWJ
                || c == '\u200E' // LRM
                || c == '\u200F' // RLM
                || (c >= '\u202A' && c <= '\u202E')
                || (c >= '\u2066' && c <= '\u2069')
                || c == '\uFEFF';
        }

        private static char FoldChar(char c)
        {
            if (c >= '\u0660' && c <= '\u0669')
                return (char)('0' + (c - '\u0660'));

            if (c >= '\u06F0' && c <= '\u06F9')
                return (char)('0' + (c - '\u06F0'));

            switch (c)
            {
                case '\u0622': // آ
                case '\u0623': // أ
                case '\u0625': // إ
                case '\u0671': // ٱ
                    return '\u0627'; // ا

                case '\u0643': // ك
                    return '\u06A9'; // ک

                case '\u064A': // ي
                case '\u0649': // ى
                case '\u06D2': // ے
                    return '\u06CC'; // ی

                case '\u0629': // ة
                case '\u06C0': // ۀ
                    return '\u0647'; // ه

                default:
                    return c;
            }
        }
    }
}
