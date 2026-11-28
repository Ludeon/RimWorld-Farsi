using RTL_Persian.TextRendering;

namespace ArabicSupport
{
    /// <summary>
    /// Thread-safe compatibility facade delegating to RTL_Persian.TextRendering.
    /// Replaces legacy stateful ArabicFixerTool globals and Lam-Alef bugs while preserving API compatibility.
    /// </summary>
    public static class ArabicFixer
    {
        public static string Fix(string str)
        {
            return Fix(str, showTashkeel: true, combineTashkeel: false, useHinduNumbers: false);
        }

        public static string Fix(string str, bool rtl)
        {
            return Fix(str, showTashkeel: true, combineTashkeel: false, useHinduNumbers: false);
        }

        public static string Fix(string str, bool showTashkeel, bool useHinduNumbers)
        {
            return Fix(str, showTashkeel, combineTashkeel: false, useHinduNumbers: useHinduNumbers);
        }

        public static string Fix(string str, bool showTashkeel, bool combineTashkeel, bool useHinduNumbers)
        {
            if (string.IsNullOrEmpty(str))
                return str;

            string normalized = str.Replace("\r\n", "\n").Replace('\r', '\n');
            if (normalized.IndexOf('\n') < 0)
                return FixSingleLine(normalized, showTashkeel);

            string[] lines = normalized.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = FixSingleLine(lines[i], showTashkeel);
            }
            return string.Join("\n", lines);
        }

        private static string FixSingleLine(string line, bool showTashkeel)
        {
            if (string.IsNullOrEmpty(line))
                return line;

            string shaped = PersianShaper.Shape(line, out _, includeTashkeel: showTashkeel);
            return Uax9Bidi.ReorderLogicalToVisual(shaped);
        }
    }
}
