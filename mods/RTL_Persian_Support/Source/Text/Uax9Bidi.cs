using System;
using System.Collections.Generic;
using System.Text;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Thread-safe UAX #9 Bidirectional reordering engine for IMGUI visual rendering.
    /// Produces both visually ordered strings and exact visual-to-logical index maps,
    /// and resolves UAX #9 P2/P3 base paragraph directionality.
    /// </summary>
    public static class Uax9Bidi
    {
        private enum BidiType : byte
        {
            L,
            R,
            EN,
            ES,
            ET,
            CS,
            NSM,
            WS,
            ON
        }

        private struct Cluster
        {
            public int Start;
            public int Length;
            public BidiType Type;
            public byte Level;
            public bool SkipEmit;
            public char BaseChar => Source[Start];
            public string Source;
        }

        private static bool IsDirectionalControl(char c)
        {
            return (c >= '\u200B' && c <= '\u200F')
                || (c >= '\u202A' && c <= '\u202E')
                || (c >= '\u2066' && c <= '\u2069')
                || c == '\uFEFF';
        }

        private static bool IsNonSpacingMark(char c)
        {
            return (c >= '\u064B' && c <= '\u065F')
                || c == '\u0670'
                || (c >= '\u0610' && c <= '\u061A')
                || (c >= '\u06D6' && c <= '\u06ED')
                || (c >= '\uFC5E' && c <= '\uFC63')
                || (c >= '\uFE70' && c <= '\uFE7F' && IsTashkeelForm(c));
        }

        private static bool IsTashkeelForm(char c)
        {
            return c == '\uFE70' || c == '\uFE72' || c == '\uFE74' || c == '\uFE76'
                || c == '\uFE78' || c == '\uFE7A' || c == '\uFE7C' || c == '\uFE7E';
        }

        private static bool IsDigitChar(char c)
        {
            return (c >= '0' && c <= '9')
                || (c >= '\u0660' && c <= '\u0669')
                || (c >= '\u06F0' && c <= '\u06F9');
        }

        private static bool IsRtlStrongChar(char c)
        {
            if (c == '\u200F' || c == '\u061C') return true;
            if (c >= '\uFB50' && c <= '\uFEFC') return !IsTashkeelForm(c);
            if (c >= '\u0600' && c <= '\u06FF')
            {
                if (IsDigitChar(c) || IsNonSpacingMark(c) || c == '\u060C' || c == '\u061B'
                    || c == '\u061F' || c == '\u066A' || c == '\u066B' || c == '\u066C')
                    return false;
                return true;
            }
            if (c >= '\u0750' && c <= '\u077F') return true;
            if (c >= '\u0590' && c <= '\u05FF') return true;
            return false;
        }

        private static BidiType ClassifyChar(char c)
        {
            if (c == '\u200E') return BidiType.L;   // LRM
            if (c == '\u200F' || c == '\u061C') return BidiType.R; // RLM / ALM
            if (IsNonSpacingMark(c)) return BidiType.NSM;
            if (IsDigitChar(c)) return BidiType.EN;
            if (IsRtlStrongChar(c)) return BidiType.R;
            if (char.IsWhiteSpace(c)) return BidiType.WS;
            if (c == '+' || c == '-') return BidiType.ES;
            if (c == '%' || c == '\u066A' || c == '°' || c == '$' || c == '#') return BidiType.ET;
            if (c == '.' || c == ',' || c == ':' || c == '/' || c == '\u060C') return BidiType.CS;
            if (char.IsLetter(c)) return BidiType.L;
            return BidiType.ON;
        }

        /// <summary>
        /// UAX #9 P2/P3 paragraph direction detection. Ignores RichText tags when requested
        /// so &lt;color=#FF0000&gt;سلام&lt;/color&gt; is accurately classified as RTL.
        /// </summary>
        public static bool IsRtlParagraph(string text, bool skipRichTags = true)
        {
            if (string.IsNullOrEmpty(text)) return false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (skipRichTags && c == '<')
                {
                    if (RichTextTokenizer.TryReadRichTag(text, i, out _, out _, out int nextIdx))
                    {
                        i = nextIdx - 1;
                        continue;
                    }
                }

                if (IsNonSpacingMark(c) || IsDirectionalControl(c) && c != '\u200E' && c != '\u200F')
                    continue;

                BidiType t = ClassifyChar(c);
                if (t == BidiType.R) return true;
                if (t == BidiType.L) return false;
            }
            return false;
        }

        private static bool IsOpenBracket(char c, out char expectedClose)
        {
            switch (c)
            {
                case '(': expectedClose = ')'; return true;
                case '[': expectedClose = ']'; return true;
                case '{': expectedClose = '}'; return true;
                case '«': expectedClose = '»'; return true;
                case '\u2039': expectedClose = '\u203A'; return true;
                default: expectedClose = '\0'; return false;
            }
        }

        private static bool IsCloseBracket(char c)
        {
            return c == ')' || c == ']' || c == '}' || c == '»' || c == '\u203A';
        }

        private static char MirrorChar(char c)
        {
            switch (c)
            {
                case '(': return ')';
                case ')': return '(';
                case '[': return ']';
                case ']': return '[';
                case '{': return '}';
                case '}': return '{';
                case '<': return '>';
                case '>': return '<';
                case '«': return '»';
                case '»': return '«';
                case '\u2039': return '\u203A';
                case '\u203A': return '\u2039';
                default: return c;
            }
        }

        public static string ReorderLogicalToVisual(string shapedLogical)
        {
            return ReorderLogicalToVisual(shapedLogical, out _);
        }

        public static string ReorderLogicalToVisual(string shapedLogical, out int[] visualToLogical)
        {
            if (string.IsNullOrEmpty(shapedLogical))
            {
                visualToLogical = Array.Empty<int>();
                return shapedLogical;
            }

            var clusters = new List<Cluster>(shapedLogical.Length);
            bool hasRtl = false;
            bool hasControl = false;

            for (int i = 0; i < shapedLogical.Length;)
            {
                int start = i;
                char ch = shapedLogical[i];
                bool skipEmit = IsDirectionalControl(ch);
                if (skipEmit) hasControl = true;

                BidiType baseType = ClassifyChar(ch);
                if (baseType == BidiType.R) hasRtl = true;
                i++;

                while (i < shapedLogical.Length && ClassifyChar(shapedLogical[i]) == BidiType.NSM)
                {
                    i++;
                }

                if (baseType == BidiType.NSM)
                {
                    baseType = clusters.Count > 0 ? clusters[clusters.Count - 1].Type : BidiType.ON;
                }

                clusters.Add(new Cluster
                {
                    Source = shapedLogical,
                    Start = start,
                    Length = i - start,
                    Type = baseType,
                    Level = 0,
                    SkipEmit = skipEmit
                });
            }

            if (!hasRtl)
            {
                if (!hasControl)
                {
                    visualToLogical = new int[shapedLogical.Length];
                    for (int k = 0; k < shapedLogical.Length; k++) visualToLogical[k] = k;
                    return shapedLogical;
                }

                var ltrSb = new StringBuilder(shapedLogical.Length);
                var ltrMap = new List<int>(shapedLogical.Length);
                for (int k = 0; k < clusters.Count; k++)
                {
                    if (clusters[k].SkipEmit) continue;
                    for (int j = 0; j < clusters[k].Length; j++)
                    {
                        ltrSb.Append(shapedLogical[clusters[k].Start + j]);
                        ltrMap.Add(clusters[k].Start + j);
                    }
                }
                visualToLogical = ltrMap.ToArray();
                return ltrSb.ToString();
            }

            int n = clusters.Count;
            if (n <= 1)
            {
                if (n == 1 && clusters[0].SkipEmit)
                {
                    visualToLogical = Array.Empty<int>();
                    return string.Empty;
                }
                visualToLogical = new int[shapedLogical.Length];
                for (int k = 0; k < shapedLogical.Length; k++) visualToLogical[k] = k;
                return shapedLogical;
            }

            var types = new BidiType[n];
            for (int i = 0; i < n; i++) types[i] = clusters[i].Type;

            const BidiType embedStrong = BidiType.R;

            // Unary signs (+/-) attached before numbers (e.g., -5C, +15%)
            for (int i = 0; i < n; i++)
            {
                if (types[i] == BidiType.ES && i + 1 < n && types[i + 1] == BidiType.EN)
                {
                    if (i == 0 || (types[i - 1] != BidiType.EN && types[i - 1] != BidiType.L && types[i - 1] != BidiType.R))
                        types[i] = BidiType.EN;
                }
            }

            // W4: single ES or CS (except Arabic comma) between two EN
            for (int i = 1; i < n - 1; i++)
            {
                if ((types[i] == BidiType.ES || (types[i] == BidiType.CS && clusters[i].BaseChar != '\u060C'))
                    && types[i - 1] == BidiType.EN && types[i + 1] == BidiType.EN)
                {
                    types[i] = BidiType.EN;
                }
            }

            // W5: ET adjacent to EN -> EN
            for (int i = 0; i < n; i++)
            {
                if (types[i] == BidiType.EN)
                {
                    for (int j = i - 1; j >= 0 && types[j] == BidiType.ET; j--) types[j] = BidiType.EN;
                    for (int j = i + 1; j < n && types[j] == BidiType.ET; j++) types[j] = BidiType.EN;
                }
            }

            // W6: remaining separators/terminators -> ON
            for (int i = 0; i < n; i++)
            {
                if (types[i] == BidiType.ES || types[i] == BidiType.ET || types[i] == BidiType.CS)
                    types[i] = BidiType.ON;
            }

            // W7: EN after L -> L
            BidiType lastStrong = embedStrong;
            for (int i = 0; i < n; i++)
            {
                if (types[i] == BidiType.L || types[i] == BidiType.R)
                    lastStrong = types[i];
                else if (types[i] == BidiType.EN && lastStrong == BidiType.L)
                    types[i] = BidiType.L;
            }

            // N0: paired brackets
            var stack = new List<(int idx, char expectedClose)>(16);
            var pairs = new List<(int openIdx, int closeIdx)>();
            for (int i = 0; i < n; i++)
            {
                if (clusters[i].Length != 1) continue;
                char ch = clusters[i].BaseChar;
                if (IsOpenBracket(ch, out char expClose))
                {
                    if (stack.Count < 63) stack.Add((i, expClose));
                }
                else if (IsCloseBracket(ch))
                {
                    for (int s = stack.Count - 1; s >= 0; s--)
                    {
                        if (stack[s].expectedClose == ch)
                        {
                            pairs.Add((stack[s].idx, i));
                            stack.RemoveRange(s, stack.Count - s);
                            break;
                        }
                    }
                }
            }
            pairs.Sort((a, b) => a.openIdx.CompareTo(b.openIdx));

            foreach (var p in pairs)
            {
                bool hasR = false;
                bool hasL = false;
                for (int k = p.openIdx + 1; k < p.closeIdx; k++)
                {
                    if (types[k] == BidiType.R || types[k] == BidiType.EN) hasR = true;
                    else if (types[k] == BidiType.L) hasL = true;
                }

                if (hasR)
                {
                    types[p.openIdx] = BidiType.R;
                    types[p.closeIdx] = BidiType.R;
                }
                else if (hasL)
                {
                    BidiType contextStrong = embedStrong;
                    for (int k = p.openIdx - 1; k >= 0; k--)
                    {
                        if (types[k] == BidiType.R || types[k] == BidiType.EN)
                        {
                            contextStrong = BidiType.R;
                            break;
                        }
                        if (types[k] == BidiType.L)
                        {
                            contextStrong = BidiType.L;
                            break;
                        }
                    }
                    types[p.openIdx] = contextStrong;
                    types[p.closeIdx] = contextStrong;
                }
            }

            // N1 & N2: neutrals
            BidiType StrongForNeutral(BidiType bt) =>
                bt == BidiType.L ? BidiType.L : (bt == BidiType.R || bt == BidiType.EN ? BidiType.R : BidiType.ON);

            for (int i = 0; i < n;)
            {
                if (types[i] != BidiType.WS && types[i] != BidiType.ON)
                {
                    i++;
                    continue;
                }
                int runStart = i;
                while (i < n && (types[i] == BidiType.WS || types[i] == BidiType.ON)) i++;
                int runEnd = i;

                BidiType leftS = runStart > 0 ? StrongForNeutral(types[runStart - 1]) : embedStrong;
                if (leftS == BidiType.ON) leftS = embedStrong;
                BidiType rightS = runEnd < n ? StrongForNeutral(types[runEnd]) : embedStrong;
                if (rightS == BidiType.ON) rightS = embedStrong;

                BidiType resolved = (leftS == rightS) ? leftS : embedStrong;
                for (int k = runStart; k < runEnd; k++) types[k] = resolved;
            }

            // I1/I2: levels
            byte maxLevel = 1;
            var clusterArr = clusters.ToArray();
            for (int i = 0; i < n; i++)
            {
                byte lvl = types[i] == BidiType.R ? (byte)1 : (byte)2;
                clusterArr[i].Level = lvl;
                if (lvl > maxLevel) maxLevel = lvl;
            }

            // L2: reverse maximal contiguous runs
            for (byte lvl = maxLevel; lvl >= 1; lvl--)
            {
                int i = 0;
                while (i < n)
                {
                    if (clusterArr[i].Level >= lvl)
                    {
                        int start = i;
                        while (i < n && clusterArr[i].Level >= lvl) i++;
                        Array.Reverse(clusterArr, start, i - start);
                    }
                    else
                    {
                        i++;
                    }
                }
            }

            // L4 + Emit with exact index mapping
            var sb = new StringBuilder(shapedLogical.Length);
            var v2l = new List<int>(shapedLogical.Length);
            for (int i = 0; i < n; i++)
            {
                var c = clusterArr[i];
                if (c.SkipEmit) continue;

                if (c.Length == 1 && (c.Level & 1) == 1)
                {
                    sb.Append(MirrorChar(c.BaseChar));
                    v2l.Add(c.Start);
                }
                else
                {
                    for (int j = 0; j < c.Length; j++)
                    {
                        sb.Append(shapedLogical[c.Start + j]);
                        v2l.Add(c.Start + j);
                    }
                }
            }

            visualToLogical = v2l.ToArray();
            return sb.ToString();
        }
    }
}
