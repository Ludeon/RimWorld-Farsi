using System.Text.RegularExpressions;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Shared Persian normalization helpers. Length-preserving normalization can run
    /// on both editable and display paths; spacing regexes must only run on non-editable display text
    /// so UTF-16 caret/selection cluster indices remain exact.
    /// </summary>
    public static class PersianTextNormalizer
    {
        private static readonly Regex GluedTimeUnitRegex = new Regex(
            @"(\d)(ساعت|روز|دقیقه|ثانیه|سال|ماه|هفته)(?![\u0600-\u06FF\uFB50-\uFEFC])",
            RegexOptions.Compiled
        );

        public static string NormalizePersianLetters(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            if (text.IndexOf('\u064A') < 0 && text.IndexOf('\u0643') < 0)
                return text;

            return text.Replace('\u064A', '\u06CC').Replace('\u0643', '\u06A9');
        }

        public static string NormalizeDisplayText(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            string normalized = NormalizePersianLetters(text);
            if (GluedTimeUnitRegex.IsMatch(normalized))
            {
                normalized = GluedTimeUnitRegex.Replace(normalized, "$1 $2");
            }
            return normalized;
        }
    }
}
