using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RTL_Persian.TextRendering
{
    public readonly struct ResolvedTextStyle : IEquatable<ResolvedTextStyle>
    {
        public readonly float FontSize;
        public readonly byte R;
        public readonly byte G;
        public readonly byte B;
        public readonly byte A;
        public readonly bool IsBold;
        public readonly bool IsItalic;
        public readonly bool HasExplicitColor;

        public ResolvedTextStyle(float fontSize, byte r, byte g, byte b, byte a, bool isBold, bool isItalic, bool hasExplicitColor = false)
        {
            FontSize = fontSize;
            R = r;
            G = g;
            B = b;
            A = a;
            IsBold = isBold;
            IsItalic = isItalic;
            HasExplicitColor = hasExplicitColor;
        }

        public bool Equals(ResolvedTextStyle other)
        {
            return FontSize.Equals(other.FontSize)
                && R == other.R
                && G == other.G
                && B == other.B
                && A == other.A
                && IsBold == other.IsBold
                && IsItalic == other.IsItalic
                && HasExplicitColor == other.HasExplicitColor;
        }

        public override bool Equals(object obj) => obj is ResolvedTextStyle other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = FontSize.GetHashCode();
                hash = (hash * 397) ^ ((R << 24) | (G << 16) | (B << 8) | A);
                hash = (hash * 397) ^ (IsBold ? 1 : 0);
                hash = (hash * 397) ^ (IsItalic ? 2 : 0);
                hash = (hash * 397) ^ (HasExplicitColor ? 4 : 0);
                return hash;
            }
        }
    }

    /// <summary>
    /// Single-pass stack-based Unity IMGUI RichText tokenizer, style resolver, and re-emitter.
    /// Eliminates nested-tag regex bugs and PUA sentinel collisions so contextual
    /// shaping and BiDi reordering flow seamlessly across &lt;color&gt;, &lt;b&gt;, &lt;i&gt;,
    /// &lt;size&gt;, and &lt;material&gt; boundaries.
    /// </summary>
    public static class RichTextTokenizer
    {
        public readonly struct TagEntry : IEquatable<TagEntry>
        {
            public readonly string Name;
            public readonly string OpenTag;

            public TagEntry(string name, string openTag)
            {
                Name = name;
                OpenTag = openTag;
            }

            public bool Equals(TagEntry other)
            {
                return string.Equals(Name, other.Name, StringComparison.Ordinal)
                    && string.Equals(OpenTag, other.OpenTag, StringComparison.Ordinal);
            }

            public override bool Equals(object obj) => obj is TagEntry other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return ((Name?.GetHashCode() ?? 0) * 397) ^ (OpenTag?.GetHashCode() ?? 0);
                }
            }
        }

        private static readonly TagEntry[] EmptyTags = Array.Empty<TagEntry>();

        private static bool IsKnownTagName(string rawName)
        {
            return string.Equals(rawName, "color", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rawName, "b", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rawName, "i", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rawName, "size", StringComparison.OrdinalIgnoreCase)
                || string.Equals(rawName, "material", StringComparison.OrdinalIgnoreCase);
        }

        public static bool TryReadRichTag(string text, int startIndex, out bool isClosing, out TagEntry entry, out int nextIndex)
        {
            isClosing = false;
            entry = default;
            nextIndex = startIndex;

            if (string.IsNullOrEmpty(text) || startIndex < 0 || startIndex >= text.Length || text[startIndex] != '<')
                return false;

            int close = text.IndexOf('>', startIndex + 1);
            if (close < 0)
                return false;

            // Avoid matching multiline expressions like "a < b\n c > d"
            for (int k = startIndex + 1; k < close; k++)
            {
                char ch = text[k];
                if (ch == '\n' || ch == '\r' || ch == '<')
                    return false;
            }

            string inner = text.Substring(startIndex + 1, close - startIndex - 1).Trim();
            if (inner.Length == 0)
                return false;

            if (inner[0] == '/')
            {
                string closeName = inner.Substring(1).Trim().ToLowerInvariant();
                if (!IsKnownTagName(closeName))
                    return false;

                isClosing = true;
                entry = new TagEntry(closeName, string.Empty);
                nextIndex = close + 1;
                return true;
            }

            int eq = inner.IndexOf('=');
            string openName = (eq >= 0 ? inner.Substring(0, eq) : inner).Trim().ToLowerInvariant();
            if (!IsKnownTagName(openName))
                return false;

            isClosing = false;
            entry = new TagEntry(openName, text.Substring(startIndex, close - startIndex + 1));
            nextIndex = close + 1;
            return true;
        }

        public static void Parse(string input, bool parseRichText, out string plainText, out TagEntry[][] stackByPlainChar)
        {
            if (string.IsNullOrEmpty(input))
            {
                plainText = input ?? string.Empty;
                stackByPlainChar = Array.Empty<TagEntry[]>();
                return;
            }

            if (!parseRichText || input.IndexOf('<') < 0)
            {
                plainText = input;
                stackByPlainChar = new TagEntry[input.Length][];
                for (int i = 0; i < input.Length; i++)
                    stackByPlainChar[i] = EmptyTags;
                return;
            }

            var sb = new StringBuilder(input.Length);
            var activeStack = new List<TagEntry>(4);
            var perCharStacks = new List<TagEntry[]>(input.Length);
            TagEntry[] currentSnapshot = EmptyTags;

            for (int i = 0; i < input.Length;)
            {
                if (input[i] == '<' && TryReadRichTag(input, i, out bool isClosing, out TagEntry tag, out int nextIdx))
                {
                    if (isClosing)
                    {
                        for (int s = activeStack.Count - 1; s >= 0; s--)
                        {
                            if (activeStack[s].Name == tag.Name)
                            {
                                activeStack.RemoveAt(s);
                                break;
                            }
                        }
                    }
                    else
                    {
                        activeStack.Add(tag);
                    }

                    currentSnapshot = activeStack.Count == 0 ? EmptyTags : activeStack.ToArray();
                    i = nextIdx;
                    continue;
                }

                sb.Append(input[i]);
                perCharStacks.Add(currentSnapshot);
                i++;
            }

            plainText = sb.ToString();
            stackByPlainChar = perCharStacks.ToArray();
        }

        /// <summary>
        /// Parses RichText tags into plain characters plus resolved per-character visual styles
        /// (&lt;color&gt;, &lt;b&gt;, &lt;i&gt;, &lt;size=N&gt;, &lt;material&gt;) in a single pass.
        /// </summary>
        public static void ParseStyled(
            string input,
            bool parseRichText,
            float baseFontSize,
            byte baseR,
            byte baseG,
            byte baseB,
            byte baseA,
            out string plainText,
            out ResolvedTextStyle[] styleByPlainChar)
        {
            var baseStyle = new ResolvedTextStyle(baseFontSize, baseR, baseG, baseB, baseA, false, false);
            if (string.IsNullOrEmpty(input))
            {
                plainText = input ?? string.Empty;
                styleByPlainChar = Array.Empty<ResolvedTextStyle>();
                return;
            }

            if (!parseRichText || input.IndexOf('<') < 0)
            {
                plainText = input;
                styleByPlainChar = new ResolvedTextStyle[input.Length];
                Array.Fill(styleByPlainChar, baseStyle);
                return;
            }

            var sb = new StringBuilder(input.Length);
            var activeStack = new List<TagEntry>(4);
            var perCharStyles = new List<ResolvedTextStyle>(input.Length);
            ResolvedTextStyle currentStyle = baseStyle;

            for (int i = 0; i < input.Length;)
            {
                if (input[i] == '<' && TryReadRichTag(input, i, out bool isClosing, out TagEntry tag, out int nextIdx))
                {
                    if (isClosing)
                    {
                        for (int s = activeStack.Count - 1; s >= 0; s--)
                        {
                            if (activeStack[s].Name == tag.Name)
                            {
                                activeStack.RemoveAt(s);
                                break;
                            }
                        }
                    }
                    else
                    {
                        activeStack.Add(tag);
                    }

                    currentStyle = ResolveStyleStack(activeStack, baseStyle);
                    i = nextIdx;
                    continue;
                }

                sb.Append(input[i]);
                perCharStyles.Add(currentStyle);
                i++;
            }

            plainText = sb.ToString();
            styleByPlainChar = perCharStyles.ToArray();
        }

        private static ResolvedTextStyle ResolveStyleStack(List<TagEntry> stack, ResolvedTextStyle baseStyle)
        {
            if (stack.Count == 0)
                return baseStyle;

            float size = baseStyle.FontSize;
            byte r = baseStyle.R;
            byte g = baseStyle.G;
            byte b = baseStyle.B;
            byte a = baseStyle.A;
            bool bold = baseStyle.IsBold;
            bool italic = baseStyle.IsItalic;
            bool hasColor = baseStyle.HasExplicitColor;

            for (int i = 0; i < stack.Count; i++)
            {
                TagEntry entry = stack[i];
                switch (entry.Name)
                {
                    case "b":
                        bold = true;
                        break;
                    case "i":
                        italic = true;
                        break;
                    case "size":
                        if (TryExtractTagArg(entry.OpenTag, out string sizeArg)
                            && float.TryParse(sizeArg, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedSize)
                            && parsedSize > 0f)
                        {
                            size = parsedSize;
                        }
                        break;
                    case "color":
                        if (TryExtractTagArg(entry.OpenTag, out string colorArg)
                            && TryParseRichColor(colorArg, baseStyle.A, out byte cr, out byte cg, out byte cb, out byte ca))
                        {
                            r = cr;
                            g = cg;
                            b = cb;
                            hasColor = true;
                            // Multiply explicitly specified tag alpha by base alpha cleanly when transparent,
                            // matching Unity IMGUI text tinting semantics.
                            a = ca == 255 ? baseStyle.A : (byte)((ca * baseStyle.A) / 255);
                        }
                        break;
                }
            }

            return new ResolvedTextStyle(size, r, g, b, a, bold, italic, hasColor);
        }

        private static bool TryExtractTagArg(string openTag, out string arg)
        {
            arg = null;
            if (string.IsNullOrEmpty(openTag))
                return false;

            int eq = openTag.IndexOf('=');
            int end = openTag.LastIndexOf('>');
            if (eq < 0 || end <= eq + 1)
                return false;

            arg = openTag.Substring(eq + 1, end - eq - 1).Trim().Trim('"', '\'');
            return arg.Length > 0;
        }

        private static bool TryParseRichColor(string raw, byte defaultAlpha, out byte r, out byte g, out byte b, out byte a)
        {
            r = g = b = 255;
            a = defaultAlpha;
            if (string.IsNullOrEmpty(raw))
                return false;

            if (raw[0] == '#')
            {
                string hex = raw.Substring(1);
                if (hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
                {
                    r = (byte)((rgb >> 16) & 0xFF);
                    g = (byte)((rgb >> 8) & 0xFF);
                    b = (byte)(rgb & 0xFF);
                    a = 255;
                    return true;
                }
                if (hex.Length == 8 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgba))
                {
                    r = (byte)((rgba >> 24) & 0xFF);
                    g = (byte)((rgba >> 16) & 0xFF);
                    b = (byte)((rgba >> 8) & 0xFF);
                    a = (byte)(rgba & 0xFF);
                    return true;
                }
                if (hex.Length == 3 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint srgb))
                {
                    r = (byte)(((srgb >> 8) & 0xF) * 17);
                    g = (byte)(((srgb >> 4) & 0xF) * 17);
                    b = (byte)((srgb & 0xF) * 17);
                    a = 255;
                    return true;
                }
                if (hex.Length == 4 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint srgba))
                {
                    r = (byte)(((srgba >> 12) & 0xF) * 17);
                    g = (byte)(((srgba >> 8) & 0xF) * 17);
                    b = (byte)(((srgba >> 4) & 0xF) * 17);
                    a = (byte)((srgba & 0xF) * 17);
                    return true;
                }
                return false;
            }

            switch (raw.ToLowerInvariant())
            {
                case "aqua":
                case "cyan": r = 0; g = 255; b = 255; a = 255; return true;
                case "black": r = 0; g = 0; b = 0; a = 255; return true;
                case "blue": r = 0; g = 0; b = 255; a = 255; return true;
                case "brown": r = 165; g = 42; b = 42; a = 255; return true;
                case "darkblue": r = 0; g = 0; b = 160; a = 255; return true;
                case "fuchsia":
                case "magenta": r = 255; g = 0; b = 255; a = 255; return true;
                case "green": r = 0; g = 128; b = 0; a = 255; return true;
                case "grey":
                case "gray": r = 128; g = 128; b = 128; a = 255; return true;
                case "lightblue": r = 173; g = 216; b = 230; a = 255; return true;
                case "lime": r = 0; g = 255; b = 0; a = 255; return true;
                case "maroon": r = 128; g = 0; b = 0; a = 255; return true;
                case "navy": r = 0; g = 0; b = 128; a = 255; return true;
                case "olive": r = 128; g = 128; b = 0; a = 255; return true;
                case "orange": r = 255; g = 165; b = 0; a = 255; return true;
                case "purple": r = 128; g = 0; b = 128; a = 255; return true;
                case "red": r = 255; g = 0; b = 0; a = 255; return true;
                case "silver": r = 192; g = 192; b = 192; a = 255; return true;
                case "teal": r = 0; g = 128; b = 128; a = 255; return true;
                case "white": r = 255; g = 255; b = 255; a = 255; return true;
                case "yellow": r = 255; g = 255; b = 0; a = 255; return true;
                default: return false;
            }
        }

        public static string StripRichTags(string input)
        {
            if (string.IsNullOrEmpty(input) || input.IndexOf('<') < 0)
                return input;

            Parse(input, true, out string plain, out _);
            return plain;
        }

        /// <summary>
        /// Shapes and BiDi-reorders a single plain line (with per-char style stacks tracked),
        /// then re-emits minimal balanced RichText open/close tags around each visual run.
        /// </summary>
        public static string ShapeAndEmitSingleLine(
            string plainLine,
            TagEntry[][] stacks,
            int sliceOffset = 0,
            bool skipShaping = false)
        {
            if (string.IsNullOrEmpty(plainLine))
                return plainLine;

            string shaped;
            int[] shapedToSlicePlain;
            if (skipShaping)
            {
                shaped = plainLine;
                shapedToSlicePlain = null;
            }
            else
            {
                shaped = PersianShaper.Shape(plainLine, out shapedToSlicePlain);
            }

            string visual = Uax9Bidi.ReorderLogicalToVisual(shaped, out int[] visualToShaped);

            if (stacks == null || !HasAnyTags(stacks, sliceOffset, plainLine.Length))
                return visual;

            var sb = new StringBuilder(visual.Length + 32);
            var openTags = new List<TagEntry>(4);

            for (int v = 0; v < visual.Length; v++)
            {
                int shapedIdx = v < visualToShaped.Length ? visualToShaped[v] : v;
                int localPlainIdx = shapedToSlicePlain != null && shapedIdx < shapedToSlicePlain.Length
                    ? shapedToSlicePlain[shapedIdx]
                    : shapedIdx;
                int globalPlainIdx = sliceOffset + localPlainIdx;

                TagEntry[] target = globalPlainIdx >= 0 && globalPlainIdx < stacks.Length
                    ? stacks[globalPlainIdx]
                    : EmptyTags;

                // Find longest common prefix between openTags and target
                int common = 0;
                int limit = Math.Min(openTags.Count, target.Length);
                while (common < limit && openTags[common].Equals(target[common]))
                {
                    common++;
                }

                // Close mismatched tail in LIFO order
                for (int c = openTags.Count - 1; c >= common; c--)
                {
                    sb.Append("</").Append(openTags[c].Name).Append('>');
                }
                if (openTags.Count > common)
                {
                    openTags.RemoveRange(common, openTags.Count - common);
                }

                // Open new tags
                for (int o = common; o < target.Length; o++)
                {
                    sb.Append(target[o].OpenTag);
                    openTags.Add(target[o]);
                }

                sb.Append(visual[v]);
            }

            for (int c = openTags.Count - 1; c >= 0; c--)
            {
                sb.Append("</").Append(openTags[c].Name).Append('>');
            }

            return sb.ToString();
        }

        /// <summary>
        /// Truncates logical text cleanly at or before <paramref name="maxPlainChars"/>,
        /// avoiding cutting mid-tag or mid-combining-mark, and restores balanced closing tags.
        /// </summary>
        public static string TruncateLogicalBalanced(string input, int maxPlainChars, string ellipsis = "...")
        {
            if (string.IsNullOrEmpty(input) || maxPlainChars <= 0)
                return string.IsNullOrEmpty(input) ? input : (ellipsis ?? string.Empty);

            var sb = new StringBuilder(Math.Min(input.Length, maxPlainChars + 32));
            var stack = new List<TagEntry>(4);
            int plainCount = 0;
            int lastSafeLength = 0;
            int lastSafeStackCount = 0;
            bool truncated = false;

            for (int i = 0; i < input.Length;)
            {
                if (input[i] == '<' && TryReadRichTag(input, i, out bool isClosing, out TagEntry tag, out int nextIdx))
                {
                    sb.Append(input, i, nextIdx - i);
                    if (isClosing)
                    {
                        for (int s = stack.Count - 1; s >= 0; s--)
                        {
                            if (stack[s].Name == tag.Name)
                            {
                                stack.RemoveAt(s);
                                break;
                            }
                        }
                    }
                    else
                    {
                        stack.Add(tag);
                    }
                    i = nextIdx;
                    if (!PersianShaper.IsTransparentMark(i < input.Length ? input[i] : '\0'))
                    {
                        lastSafeLength = sb.Length;
                        lastSafeStackCount = stack.Count;
                    }
                    continue;
                }

                char c = input[i];
                bool isNsm = PersianShaper.IsTransparentMark(c);
                if (!isNsm && plainCount >= maxPlainChars)
                {
                    truncated = true;
                    break;
                }

                sb.Append(c);
                if (!isNsm)
                {
                    plainCount++;
                    lastSafeLength = sb.Length;
                    lastSafeStackCount = stack.Count;
                }
                i++;
            }

            if (!truncated)
                return input;

            if (lastSafeLength < sb.Length)
            {
                sb.Length = lastSafeLength;
                if (stack.Count > lastSafeStackCount)
                    stack.RemoveRange(lastSafeStackCount, stack.Count - lastSafeStackCount);
            }

            for (int c = stack.Count - 1; c >= 0; c--)
            {
                sb.Append("</").Append(stack[c].Name).Append('>');
            }

            if (!string.IsNullOrEmpty(ellipsis))
                sb.Append(ellipsis);

            return sb.ToString();
        }

        private static bool HasAnyTags(TagEntry[][] stacks, int offset, int length)
        {
            int end = Math.Min(stacks.Length, offset + length);
            for (int i = Math.Max(0, offset); i < end; i++)
            {
                if (stacks[i].Length > 0)
                    return true;
            }
            return false;
        }
    }
}
