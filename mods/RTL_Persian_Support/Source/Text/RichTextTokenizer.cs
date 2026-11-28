using System;
using System.Collections.Generic;
using System.Text;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Single-pass stack-based Unity IMGUI RichText tokenizer and re-emitter.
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
