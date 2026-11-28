using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Managed Unity IMGUI backend for Milestone 1:
    /// thread-safe normalization, Presentation Forms shaping, UAX #9 BiDi reordering,
    /// stack-based RichText tag preservation, width-aware wrapping, and dual-edition
    /// pass-through (zero invisible \u200B sentinel characters).
    /// </summary>
    internal sealed class ManagedImGuiBackend : IRtlTextBackend
    {
        private readonly struct StyleWrapCacheKey : IEquatable<StyleWrapCacheKey>
        {
            public readonly string Text;
            public readonly int StyleKey;
            public readonly int WidthKey;
            public readonly bool SingleLineClip;

            public StyleWrapCacheKey(string text, int styleKey, int widthKey, bool singleLineClip)
            {
                Text = text;
                StyleKey = styleKey;
                WidthKey = widthKey;
                SingleLineClip = singleLineClip;
            }

            public bool Equals(StyleWrapCacheKey other)
            {
                return StyleKey == other.StyleKey
                    && WidthKey == other.WidthKey
                    && SingleLineClip == other.SingleLineClip
                    && string.Equals(Text, other.Text, StringComparison.Ordinal);
            }

            public override bool Equals(object obj) => obj is StyleWrapCacheKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = Text != null ? Text.GetHashCode() : 0;
                    hash = (hash * 397) ^ StyleKey;
                    hash = (hash * 397) ^ WidthKey;
                    hash = (hash * 397) ^ (SingleLineClip ? 1 : 0);
                    return hash;
                }
            }
        }

        private const int MaxSingleCacheSize = 8000;
        private const int MaxWrapCacheSize = 4000;

        private static readonly Regex GluedTimeUnitRegex = new Regex(
            @"(\d)(ساعت|روز|دقیقه|ثانیه|سال)(?![\u0600-\u06FF\uFB50-\uFEFC])",
            RegexOptions.Compiled
        );

        private readonly Dictionary<string, string> _singleCache = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Queue<string> _singleCacheOrder = new Queue<string>();

        private readonly Dictionary<StyleWrapCacheKey, string> _wrapCache = new Dictionary<StyleWrapCacheKey, string>();
        private readonly Queue<StyleWrapCacheKey> _wrapCacheOrder = new Queue<StyleWrapCacheKey>();

        private readonly Dictionary<string, bool> _rtlDirCache = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly Queue<string> _rtlDirOrder = new Queue<string>();

        [ThreadStatic]
        private static GUIContent _measureContent;

        public string Name => "ManagedImGuiBackend";

        public void ClearCaches()
        {
            lock (_singleCache)
            {
                _singleCache.Clear();
                _singleCacheOrder.Clear();
            }
            lock (_wrapCache)
            {
                _wrapCache.Clear();
                _wrapCacheOrder.Clear();
            }
            lock (_rtlDirCache)
            {
                _rtlDirCache.Clear();
                _rtlDirOrder.Clear();
            }
        }

        public bool IsRtlParagraph(string text, bool parseRichText = true)
        {
            if (string.IsNullOrEmpty(text))
                return false;

            if (!ContainsAnyRtlScript(text))
                return false;

            if (parseRichText)
            {
                lock (_rtlDirCache)
                {
                    if (_rtlDirCache.TryGetValue(text, out bool cached))
                        return cached;
                }
            }

            bool isRtl = Uax9Bidi.IsRtlParagraph(text, parseRichText);

            if (parseRichText)
            {
                lock (_rtlDirCache)
                {
                    if (!_rtlDirCache.ContainsKey(text))
                    {
                        if (_rtlDirCache.Count >= MaxSingleCacheSize)
                        {
                            int evict = MaxSingleCacheSize / 10;
                            while (evict-- > 0 && _rtlDirOrder.Count > 0)
                                _rtlDirCache.Remove(_rtlDirOrder.Dequeue());
                        }
                        _rtlDirCache[text] = isRtl;
                        _rtlDirOrder.Enqueue(text);
                    }
                }
            }

            return isRtl;
        }

        public string ShapeSingleLine(string text, bool parseRichText = true)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            if (!NeedsShaping(text, out bool isPreShapedOnly))
                return text;

            if (isPreShapedOnly)
                return text;

            if (parseRichText)
            {
                lock (_singleCache)
                {
                    if (_singleCache.TryGetValue(text, out string cached))
                        return cached;
                }
            }

            string normalized = PreprocessText(text);
            string result = ShapeMultiLineNormalized(normalized, parseRichText);

            if (parseRichText)
            {
                lock (_singleCache)
                {
                    if (!_singleCache.ContainsKey(text))
                    {
                        if (_singleCache.Count >= MaxSingleCacheSize)
                        {
                            int evict = MaxSingleCacheSize / 10;
                            while (evict-- > 0 && _singleCacheOrder.Count > 0)
                                _singleCache.Remove(_singleCacheOrder.Dequeue());
                        }
                        _singleCache[text] = result;
                        _singleCacheOrder.Enqueue(text);
                    }
                }
            }

            return result;
        }

        public string ShapeForStyle(string text, float width, GUIStyle style, float height = -1f)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            if (!NeedsShaping(text, out bool isPreShapedOnly) || isPreShapedOnly)
                return text;

            bool parseRichText = style == null || style.richText;
            if (style == null || !style.wordWrap || width <= 4f || float.IsInfinity(width) || float.IsNaN(width))
                return ShapeSingleLine(text, parseRichText);

            float lineHeight = style.lineHeight;
            bool singleLineClip = height >= 0f && lineHeight > 0f && height < lineHeight * 1.45f;
            if (singleLineClip)
                return ShapeSingleLine(text, parseRichText);

            int fontId = style.font != null ? style.font.GetInstanceID() : 0;
            int styleKey = unchecked((fontId * 397) ^ (style.fontSize << 4) ^ ((int)style.fontStyle << 1) ^ (parseRichText ? 1 : 0));
            int widthKey = Mathf.RoundToInt(width * 2f);
            var key = new StyleWrapCacheKey(text, styleKey, widthKey, singleLineClip);

            lock (_wrapCache)
            {
                if (_wrapCache.TryGetValue(key, out string cached))
                    return cached;
            }

            float oneLineMaxHeight = Math.Max(lineHeight * 1.45f, MeasureHeightWithStyle("A", style, 10000f) * 1.45f);
            bool Fits(string visualCandidate)
            {
                if (MeasureWidthWithStyle(visualCandidate, style) <= width - 0.5f)
                    return true;
                return MeasureHeightWithStyle(visualCandidate, style, width) <= oneLineMaxHeight;
            }

            string wrapped = WrapAndShape(text, parseRichText, Fits);

            lock (_wrapCache)
            {
                if (!_wrapCache.ContainsKey(key))
                {
                    if (_wrapCache.Count >= MaxWrapCacheSize)
                    {
                        int evict = MaxWrapCacheSize / 10;
                        while (evict-- > 0 && _wrapCacheOrder.Count > 0)
                            _wrapCache.Remove(_wrapCacheOrder.Dequeue());
                    }
                    _wrapCache[key] = wrapped;
                    _wrapCacheOrder.Enqueue(key);
                }
            }

            return wrapped;
        }

        /// <summary>
        /// Deterministic wrapping overload for unit tests (without invoking Unity internal calls).
        /// </summary>
        public string ShapeForWidthCustomMeasure(
            string text,
            float width,
            bool parseRichText,
            Func<string, float> measureSingleLineWidth)
        {
            if (string.IsNullOrEmpty(text))
                return text;
            if (!NeedsShaping(text, out bool isPreShapedOnly) || isPreShapedOnly)
                return text;
            if (width <= 4f || measureSingleLineWidth == null)
                return ShapeSingleLine(text, parseRichText);

            return WrapAndShape(text, parseRichText, candidate => measureSingleLineWidth(candidate) <= width - 0.5f);
        }

        public string TruncateWithEllipsis(string text, float maxWidth, GUIStyle style, string ellipsis = "...")
        {
            if (string.IsNullOrEmpty(text) || style == null || maxWidth <= 4f)
                return text;

            bool parseRichText = style.richText;
            string shapedFull = ShapeSingleLine(text, parseRichText);
            if (MeasureWidthWithStyle(shapedFull, style) <= maxWidth)
                return text;

            string plain = parseRichText ? RichTextTokenizer.StripRichTags(text) : text;
            int lo = 0;
            int hi = plain.Length;
            string best = RichTextTokenizer.TruncateLogicalBalanced(text, 0, ellipsis);

            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                string logicalCandidate = RichTextTokenizer.TruncateLogicalBalanced(text, mid, ellipsis);
                string shapedCandidate = ShapeSingleLine(logicalCandidate, parseRichText);

                if (MeasureWidthWithStyle(shapedCandidate, style) <= maxWidth)
                {
                    best = logicalCandidate;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            return best;
        }

        private string WrapAndShape(string rawText, bool parseRichText, Func<string, bool> fitsOnOneLine)
        {
            string normalized = PreprocessText(rawText);
            string[] paragraphs = normalized.Split('\n');
            var outputLines = new List<string>(paragraphs.Length);

            for (int p = 0; p < paragraphs.Length; p++)
            {
                string para = paragraphs[p];
                if (para.Length == 0)
                {
                    outputLines.Add(string.Empty);
                    continue;
                }

                string singleLine = ShapeSingleParagraph(para, parseRichText);
                if (fitsOnOneLine(singleLine))
                {
                    outputLines.Add(singleLine);
                    continue;
                }

                WrapParagraphLogical(para, parseRichText, fitsOnOneLine, outputLines);
            }

            return string.Join("\n", outputLines);
        }

        private static void WrapParagraphLogical(
            string para,
            bool parseRichText,
            Func<string, bool> fitsOnOneLine,
            List<string> outputLines)
        {
            RichTextTokenizer.Parse(para, parseRichText, out string plain, out RichTextTokenizer.TagEntry[][] stacks);
            if (plain.Length == 0)
            {
                outputLines.Add(RichTextTokenizer.ShapeAndEmitSingleLine(plain, stacks));
                return;
            }

            // Build logical word ranges (excluding separator spaces)
            var words = new List<(int start, int length)>();
            int idx = 0;
            while (idx < plain.Length)
            {
                while (idx < plain.Length && plain[idx] == ' ') idx++;
                if (idx >= plain.Length) break;
                int start = idx;
                while (idx < plain.Length && plain[idx] != ' ') idx++;
                words.Add((start, idx - start));
            }

            if (words.Count == 0)
            {
                outputLines.Add(string.Empty);
                return;
            }

            int wStart = 0;
            while (wStart < words.Count)
            {
                int lo = wStart + 1;
                int hi = words.Count;
                int bestEnd = wStart + 1;
                string bestVisual = null;

                while (lo <= hi)
                {
                    int mid = lo + ((hi - lo) >> 1);
                    int plainStart = words[wStart].start;
                    int plainEnd = words[mid - 1].start + words[mid - 1].length;
                    string slice = plain.Substring(plainStart, plainEnd - plainStart);
                    string visual = RichTextTokenizer.ShapeAndEmitSingleLine(slice, stacks, plainStart);

                    if (fitsOnOneLine(visual))
                    {
                        bestEnd = mid;
                        bestVisual = visual;
                        lo = mid + 1;
                    }
                    else
                    {
                        hi = mid - 1;
                    }
                }

                if (bestVisual != null)
                {
                    outputLines.Add(bestVisual);
                    wStart = bestEnd;
                    continue;
                }

                // Single unspaced token exceeds width: break along safe character cluster boundaries
                int charStart = words[wStart].start;
                int charLimit = charStart + words[wStart].length;
                while (charStart < charLimit)
                {
                    int clo = charStart + 1;
                    int chi = charLimit;
                    int bestCharEnd = Math.Min(charLimit, charStart + 1);
                    while (bestCharEnd < charLimit && PersianShaper.IsTransparentMark(plain[bestCharEnd]))
                        bestCharEnd++;
                    string bestChunk = RichTextTokenizer.ShapeAndEmitSingleLine(
                        plain.Substring(charStart, bestCharEnd - charStart), stacks, charStart);

                    while (clo <= chi)
                    {
                        int cmid = clo + ((chi - clo) >> 1);
                        while (cmid < charLimit && PersianShaper.IsTransparentMark(plain[cmid]))
                            cmid++;

                        string chunkSlice = plain.Substring(charStart, cmid - charStart);
                        string chunkVisual = RichTextTokenizer.ShapeAndEmitSingleLine(chunkSlice, stacks, charStart);
                        if (fitsOnOneLine(chunkVisual))
                        {
                            bestCharEnd = cmid;
                            bestChunk = chunkVisual;
                            clo = cmid + 1;
                        }
                        else
                        {
                            chi = cmid - 1;
                        }
                    }

                    outputLines.Add(bestChunk);
                    charStart = bestCharEnd;
                }
                wStart++;
            }
        }

        private static string PreprocessText(string text)
        {
            string s = text.Replace("\r\n", "\n").Replace('\r', '\n');
            s = PersianShaper.NormalizePersianCharacters(s);
            if (s.IndexOf('\u200B') >= 0)
                s = s.Replace("\u200B", "");
            s = GluedTimeUnitRegex.Replace(s, "$1 $2");
            return s;
        }

        private static string ShapeMultiLineNormalized(string normalized, bool parseRichText)
        {
            if (normalized.IndexOf('\n') < 0)
                return ShapeSingleParagraph(normalized, parseRichText);

            string[] lines = normalized.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = ShapeSingleParagraph(lines[i], parseRichText);
            }
            return string.Join("\n", lines);
        }

        private static string ShapeSingleParagraph(string line, bool parseRichText)
        {
            if (string.IsNullOrEmpty(line))
                return line;

            if (!NeedsShaping(line, out bool isPreShapedOnly) || isPreShapedOnly)
                return line;

            RichTextTokenizer.Parse(line, parseRichText, out string plain, out RichTextTokenizer.TagEntry[][] stacks);
            // When hybrid (both pre-shaped Presentation Forms and raw logical chars), avoid double-reversing
            // pre-shaped substrings if present alongside unshaped runs; otherwise run full shaping + BiDi.
            if (ContainsPresentationForms(plain) && ContainsLogicalArabicOrPersian(plain))
                return ShapeHybridSingleLine(plain, stacks);

            return RichTextTokenizer.ShapeAndEmitSingleLine(plain, stacks, 0, skipShaping: false);
        }

        private static string ShapeHybridSingleLine(string plain, RichTextTokenizer.TagEntry[][] stacks)
        {
            var sb = new StringBuilder(plain.Length + 16);
            int i = 0;
            while (i < plain.Length)
            {
                bool pres = IsPresentationFormChar(plain[i]);
                int start = i;
                while (i < plain.Length)
                {
                    bool nextPres = IsPresentationFormChar(plain[i]);
                    if (char.IsWhiteSpace(plain[i]) || nextPres == pres)
                    {
                        i++;
                        continue;
                    }
                    break;
                }
                string seg = plain.Substring(start, i - start);
                sb.Append(pres ? seg : RichTextTokenizer.ShapeAndEmitSingleLine(seg, stacks, start, skipShaping: false));
            }
            return sb.ToString();
        }

        private static bool IsPresentationFormChar(char c) => c >= '\uFB50' && c <= '\uFEFC';

        private static float MeasureWidthWithStyle(string visualText, GUIStyle style)
        {
            if (_measureContent == null) _measureContent = new GUIContent();
            _measureContent.text = visualText;

            ImGuiTextGuard.EnterMeasure();
            try
            {
                return style.CalcSize(_measureContent).x;
            }
            finally
            {
                ImGuiTextGuard.ExitMeasure();
            }
        }

        private static float MeasureHeightWithStyle(string visualText, GUIStyle style, float width)
        {
            if (_measureContent == null) _measureContent = new GUIContent();
            _measureContent.text = visualText;

            ImGuiTextGuard.EnterMeasure();
            try
            {
                return style.CalcHeight(_measureContent, width);
            }
            finally
            {
                ImGuiTextGuard.ExitMeasure();
            }
        }

        private static bool NeedsShaping(string text, out bool isPreShapedOnly)
        {
            bool hasLogical = ContainsLogicalArabicOrPersian(text);
            bool hasPres = ContainsPresentationForms(text);
            isPreShapedOnly = hasPres && !hasLogical;
            return hasLogical || hasPres;
        }

        private static bool ContainsAnyRtlScript(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c >= '\u0600' && c <= '\u06FF')
                    || (c >= '\u0750' && c <= '\u077F')
                    || (c >= '\uFB50' && c <= '\uFEFC')
                    || (c >= '\u0590' && c <= '\u05FF')
                    || c == '\u200F')
                    return true;
            }
            return false;
        }

        private static bool ContainsPresentationForms(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c >= '\uFB50' && c <= '\uFEFC')
                    return true;
            }
            return false;
        }

        private static bool ContainsLogicalArabicOrPersian(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c >= '\u0600' && c <= '\u06FF') || (c >= '\u0750' && c <= '\u077F'))
                    return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Thread-local re-entrancy counter shared with Harmony IMGUI patches so
    /// measurement calls inside line-wrapping or truncation do not double-process strings.
    /// </summary>
    internal static class ImGuiTextGuard
    {
        [ThreadStatic]
        private static int _depth;

        public static bool IsInsideHook => _depth > 0;

        public static void EnterMeasure() => _depth++;
        public static void ExitMeasure() { if (_depth > 0) _depth--; }
    }
}
