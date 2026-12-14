using System;
using System.Collections.Generic;
using System.Text;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Thread-safe, stateless contextual shaper for Persian and Arabic scripts.
    /// Handles Unicode Presentation Forms selection, ZWNJ/ZWJ joining boundaries,
    /// all four Lam-Alef ligature variants, and combining diacritics without mapping
    /// to unsupported Presentation Forms-B diacritic blocks.
    /// </summary>
    public static class PersianShaper
    {
        private readonly struct GlyphForms
        {
            public readonly char Isolated;
            public readonly char Final;
            public readonly char Initial;
            public readonly char Medial;
            public readonly bool JoinsAfter;

            public GlyphForms(char isolated, char final)
            {
                Isolated = isolated;
                Final = final;
                Initial = '\0';
                Medial = '\0';
                JoinsAfter = false;
            }

            public GlyphForms(char isolated, char final, char initial, char medial)
            {
                Isolated = isolated;
                Final = final;
                Initial = initial;
                Medial = medial;
                JoinsAfter = true;
            }
        }

        private static readonly Dictionary<char, GlyphForms> LetterForms = new Dictionary<char, GlyphForms>
        {
            // Hamza (non-joining)
            ['\u0621'] = new GlyphForms('\uFE80', '\uFE80'),

            // Alef variants (right-joining only)
            ['\u0622'] = new GlyphForms('\uFE81', '\uFE82'), // آ
            ['\u0623'] = new GlyphForms('\uFE83', '\uFE84'), // أ
            ['\u0624'] = new GlyphForms('\uFE85', '\uFE86'), // ؤ
            ['\u0625'] = new GlyphForms('\uFE87', '\uFE88'), // إ
            ['\u0627'] = new GlyphForms('\uFE8D', '\uFE8E'), // ا
            ['\u0629'] = new GlyphForms('\uFE93', '\uFE94'), // ة
            ['\u0649'] = new GlyphForms('\uFEEF', '\uFEF0'), // ى
            ['\u062F'] = new GlyphForms('\uFEA9', '\uFEAA'), // د
            ['\u0630'] = new GlyphForms('\uFEAB', '\uFEAC'), // ذ
            ['\u0631'] = new GlyphForms('\uFEAD', '\uFEAE'), // ر
            ['\u0632'] = new GlyphForms('\uFEAF', '\uFEB0'), // ز
            ['\u0648'] = new GlyphForms('\uFEED', '\uFEEE'), // و
            ['\u0698'] = new GlyphForms('\uFB8A', '\uFB8B'), // ژ
            ['\u06C0'] = new GlyphForms('\u06C0', '\uFBA5'), // ۀ (0xFBA4 missing in Vazirmatn.ttf)

            // Dual-joining Arabic & Persian letters
            ['\u0626'] = new GlyphForms('\uFE89', '\uFE8A', '\uFE8B', '\uFE8C'), // ئ
            ['\u0628'] = new GlyphForms('\uFE8F', '\uFE90', '\uFE91', '\uFE92'), // ب
            ['\u062A'] = new GlyphForms('\uFE95', '\uFE96', '\uFE97', '\uFE98'), // ت
            ['\u062B'] = new GlyphForms('\uFE99', '\uFE9A', '\uFE9B', '\uFE9C'), // ث
            ['\u062C'] = new GlyphForms('\uFE9D', '\uFE9E', '\uFE9F', '\uFEA0'), // ج
            ['\u062D'] = new GlyphForms('\uFEA1', '\uFEA2', '\uFEA3', '\uFEA4'), // ح
            ['\u062E'] = new GlyphForms('\uFEA5', '\uFEA6', '\uFEA7', '\uFEA8'), // خ
            ['\u0633'] = new GlyphForms('\uFEB1', '\uFEB2', '\uFEB3', '\uFEB4'), // س
            ['\u0634'] = new GlyphForms('\uFEB5', '\uFEB6', '\uFEB7', '\uFEB8'), // ش
            ['\u0635'] = new GlyphForms('\uFEB9', '\uFEBA', '\uFEBB', '\uFEBC'), // ص
            ['\u0636'] = new GlyphForms('\uFEBD', '\uFEBE', '\uFEBF', '\uFEC0'), // ض
            ['\u0637'] = new GlyphForms('\uFEC1', '\uFEC2', '\uFEC3', '\uFEC4'), // ط
            ['\u0638'] = new GlyphForms('\uFEC5', '\uFEC6', '\uFEC7', '\uFEC8'), // ظ
            ['\u0639'] = new GlyphForms('\uFEC9', '\uFECA', '\uFECB', '\uFECC'), // ع
            ['\u063A'] = new GlyphForms('\uFECD', '\uFECE', '\uFECF', '\uFED0'), // غ
            ['\u0640'] = new GlyphForms('\u0640', '\u0640', '\u0640', '\u0640'), // ـ Tatweel
            ['\u0641'] = new GlyphForms('\uFED1', '\uFED2', '\uFED3', '\uFED4'), // ف
            ['\u0642'] = new GlyphForms('\uFED5', '\uFED6', '\uFED7', '\uFED8'), // ق
            ['\u0643'] = new GlyphForms('\uFED9', '\uFEDA', '\uFEDB', '\uFEDC'), // ك
            ['\u0644'] = new GlyphForms('\uFEDD', '\uFEDE', '\uFEDF', '\uFEE0'), // ل
            ['\u0645'] = new GlyphForms('\uFEE1', '\uFEE2', '\uFEE3', '\uFEE4'), // م
            ['\u0646'] = new GlyphForms('\uFEE5', '\uFEE6', '\uFEE7', '\uFEE8'), // ن
            ['\u0647'] = new GlyphForms('\uFEE9', '\uFEEA', '\uFEEB', '\uFEEC'), // ه
            ['\u064A'] = new GlyphForms('\uFEF1', '\uFEF2', '\uFEF3', '\uFEF4'), // ي
            ['\u067E'] = new GlyphForms('\uFB56', '\uFB57', '\uFB58', '\uFB59'), // پ
            ['\u0686'] = new GlyphForms('\uFB7A', '\uFB7B', '\uFB7C', '\uFB7D'), // چ
            ['\u06A9'] = new GlyphForms('\uFB8E', '\uFB8F', '\uFB90', '\uFB91'), // ک
            ['\u06AF'] = new GlyphForms('\uFB92', '\uFB93', '\uFB94', '\uFB95'), // گ
            ['\u06CC'] = new GlyphForms('\uFBFC', '\uFBFD', '\uFBFE', '\uFBFF'), // ی
        };

        private static readonly Dictionary<char, string> PresentationFormToBase = BuildPresentationFormToBase();

        private static Dictionary<char, string> BuildPresentationFormToBase()
        {
            var map = new Dictionary<char, string>(160);
            foreach (KeyValuePair<char, GlyphForms> kvp in LetterForms)
            {
                string baseStr = kvp.Key.ToString();
                GlyphForms f = kvp.Value;
                if (f.Isolated != '\0') map[f.Isolated] = baseStr;
                if (f.Final != '\0') map[f.Final] = baseStr;
                if (f.Initial != '\0') map[f.Initial] = baseStr;
                if (f.Medial != '\0') map[f.Medial] = baseStr;
            }

            map['\uFEF5'] = "\u0644\u0622"; // لآ isolated
            map['\uFEF6'] = "\u0644\u0622"; // لآ final
            map['\uFEF7'] = "\u0644\u0623"; // لأ isolated
            map['\uFEF8'] = "\u0644\u0623"; // لأ final
            map['\uFEF9'] = "\u0644\u0625"; // لإ isolated
            map['\uFEFA'] = "\u0644\u0625"; // لإ final
            map['\uFEFB'] = "\u0644\u0627"; // لا isolated
            map['\uFEFC'] = "\u0644\u0627"; // لا final
            return map;
        }

        public static bool TryUnshapeForm(char form, out string expandedBase)
        {
            return PresentationFormToBase.TryGetValue(form, out expandedBase);
        }

        public static string NormalizePersianCharacters(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            if (text.IndexOf('ي') < 0 && text.IndexOf('ك') < 0 && text.IndexOf('ى') < 0)
                return text;

            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                switch (c)
                {
                    case '\u064A': // ي
                    case '\u0649': // ى
                        sb.Append('\u06CC'); // ی
                        break;
                    case '\u0643': // ك
                        sb.Append('\u06A9'); // ک
                        break;
                    default:
                        sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        public static bool IsTransparentMark(char c)
        {
            return (c >= '\u064B' && c <= '\u065F')
                || c == '\u0670'
                || (c >= '\u0610' && c <= '\u061A')
                || (c >= '\u06D6' && c <= '\u06ED');
        }

        private static bool IsNonDisplayJoinControl(char c)
        {
            return c == '\u200B' || c == '\u200C' || c == '\u200D' || c == '\uFEFF';
        }

        private static bool CanJoinBefore(char c)
        {
            if (c == '\u200D') return true;  // ZWJ forces joining
            if (c == '\u0621') return false; // Hamza never joins
            return LetterForms.ContainsKey(c);
        }

        private static bool CanJoinAfter(char c)
        {
            if (c == '\u200D') return true;  // ZWJ forces joining
            return LetterForms.TryGetValue(c, out var forms) && forms.JoinsAfter;
        }

        private static int FindPrevBaseIndex(string text, int index)
        {
            for (int i = index - 1; i >= 0; i--)
            {
                if (!IsTransparentMark(text[i]))
                    return i;
            }
            return -1;
        }

        private static int FindNextBaseIndex(string text, int index)
        {
            for (int i = index + 1; i < text.Length; i++)
            {
                if (!IsTransparentMark(text[i]))
                    return i;
            }
            return -1;
        }

        private static bool TryGetLamAlefLigature(char alefChar, bool joinsWithPrevious, out char ligature)
        {
            switch (alefChar)
            {
                case '\u0622': // آ -> لآ
                    ligature = joinsWithPrevious ? '\uFEF6' : '\uFEF5';
                    return true;
                case '\u0623': // أ -> لأ
                    ligature = joinsWithPrevious ? '\uFEF8' : '\uFEF7';
                    return true;
                case '\u0625': // إ -> لإ
                    ligature = joinsWithPrevious ? '\uFEFA' : '\uFEF9';
                    return true;
                case '\u0627': // ا -> لا
                    ligature = joinsWithPrevious ? '\uFEFC' : '\uFEFB';
                    return true;
                default:
                    ligature = '\0';
                    return false;
            }
        }

        public static string Shape(string logical)
        {
            return Shape(logical, out _, includeTashkeel: true);
        }

        /// <summary>
        /// Shapes contextual Persian/Arabic characters into Unicode Presentation Forms
        /// while preserving logical order, keeping diacritics attached cleanly to their base
        /// letter, stripping ZWNJ/ZWJ/ZWS controls after joining decisions, and outputting
        /// an exact shaped-index -> logical-index map.
        /// </summary>
        public static string Shape(string logical, out int[] shapedToLogical, bool includeTashkeel = true)
        {
            if (string.IsNullOrEmpty(logical))
            {
                shapedToLogical = Array.Empty<int>();
                return logical;
            }

            int len = logical.Length;
            var sb = new StringBuilder(len);
            var map = new List<int>(len);

            for (int i = 0; i < len; i++)
            {
                char ch = logical[i];

                if (IsNonDisplayJoinControl(ch))
                    continue;

                if (IsTransparentMark(ch))
                {
                    if (includeTashkeel)
                    {
                        sb.Append(ch);
                        map.Add(i);
                    }
                    continue;
                }

                // Lam + optional transparent marks + Alef variants -> Lam-Alef ligature
                if (ch == '\u0644')
                {
                    int nextBase = FindNextBaseIndex(logical, i);
                    if (nextBase > i)
                    {
                        int prevBase = FindPrevBaseIndex(logical, i);
                        bool connectsPrev = prevBase >= 0 && CanJoinAfter(logical[prevBase]);
                        if (TryGetLamAlefLigature(logical[nextBase], connectsPrev, out char lamAlef))
                        {
                            sb.Append(lamAlef);
                            map.Add(i);
                            if (includeTashkeel)
                            {
                                for (int m = i + 1; m < nextBase; m++)
                                {
                                    if (IsTransparentMark(logical[m]))
                                    {
                                        sb.Append(logical[m]);
                                        map.Add(m);
                                    }
                                }
                            }
                            i = nextBase;
                            continue;
                        }
                    }
                }

                if (!LetterForms.TryGetValue(ch, out GlyphForms forms))
                {
                    sb.Append(ch);
                    map.Add(i);
                    continue;
                }

                // Hamza or non-joiners stay isolated
                if (ch == '\u0621')
                {
                    sb.Append(forms.Isolated);
                    map.Add(i);
                    continue;
                }

                int prevIdx = FindPrevBaseIndex(logical, i);
                int nextIdx = FindNextBaseIndex(logical, i);

                bool joinPrev = prevIdx >= 0 && CanJoinAfter(logical[prevIdx]);
                bool joinNext = forms.JoinsAfter && nextIdx >= 0 && CanJoinBefore(logical[nextIdx]);

                char shapedChar;
                if (joinPrev && joinNext)
                    shapedChar = forms.Medial;
                else if (joinPrev)
                    shapedChar = forms.Final;
                else if (joinNext)
                    shapedChar = forms.Initial;
                else
                    shapedChar = forms.Isolated;

                sb.Append(shapedChar);
                map.Add(i);
            }

            shapedToLogical = map.ToArray();
            return sb.ToString();
        }
    }
}
