using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Native OpenType + UAX #9 rendering backend for Unity IMGUI backed by HarfBuzz,
    /// SheenBidi, and Unity's TextCore FontEngine glyph-ID atlas. Draws via
    /// GUI.DrawTextureWithTexCoords inside GUIStyle.Internal_Draw* so GUIClip scrollviews,
    /// GUI.matrix UI scaling, RichText colors, bold styling, and backgrounds remain exact.
    /// Automatically delegates non-custom-font or fallback paths to ManagedImGuiBackend.
    /// </summary>
    internal sealed class HarfBuzzFontEngineBackend : IRtlTextBackend, ICustomImGuiRenderer
    {
        private sealed class PreparedGlyph
        {
            public uint GlyphId;
            public float XOffset;
            public float YOffset;
            public float XAdvance;
            public Color? ColorOverride;
            public bool IsBold;
        }

        private sealed class PreparedLine
        {
            public List<PreparedGlyph> Glyphs;
            public float AdvanceX;
        }

        private sealed class PreparedBlock
        {
            public string FontKey;
            public int PointSize;
            public float Ascender;
            public float LineStep;
            public float MaxLineWidth;
            public float TotalHeight;
            public bool IsBaseRtl;
            public List<PreparedLine> Lines;
        }

        private readonly struct BlockCacheKey : IEquatable<BlockCacheKey>
        {
            public readonly string Text;
            public readonly string FontKey;
            public readonly int PointSize;
            public readonly int StyleFlags; // bold/wordWrap/richText
            public readonly int WidthKey;   // * 2

            public BlockCacheKey(string text, string fontKey, int pointSize, int styleFlags, int widthKey)
            {
                Text = text;
                FontKey = fontKey;
                PointSize = pointSize;
                StyleFlags = styleFlags;
                WidthKey = widthKey;
            }

            public bool Equals(BlockCacheKey other)
            {
                return PointSize == other.PointSize
                    && StyleFlags == other.StyleFlags
                    && WidthKey == other.WidthKey
                    && string.Equals(FontKey, other.FontKey, StringComparison.Ordinal)
                    && string.Equals(Text, other.Text, StringComparison.Ordinal);
            }

            public override bool Equals(object obj) => obj is BlockCacheKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Text != null ? Text.GetHashCode() : 0;
                    h = (h * 397) ^ (FontKey != null ? FontKey.GetHashCode() : 0);
                    h = (h * 397) ^ PointSize;
                    h = (h * 397) ^ StyleFlags;
                    h = (h * 397) ^ WidthKey;
                    return h;
                }
            }
        }

        private const int MaxBlockCache = 4000;

        private readonly IRtlTextBackend _fallback;
        private readonly FontEngineGlyphAtlas _atlas = new FontEngineGlyphAtlas();
        private readonly Dictionary<BlockCacheKey, PreparedBlock> _blockCache = new Dictionary<BlockCacheKey, PreparedBlock>();
        private readonly Queue<BlockCacheKey> _blockOrder = new Queue<BlockCacheKey>();
        private readonly Dictionary<string, bool> _preShapedSkipCache = new Dictionary<string, bool>(StringComparer.Ordinal);
        private RtlGlyphOut[] _shapeScratch;

        public HarfBuzzFontEngineBackend(IRtlTextBackend fallback)
        {
            _fallback = fallback ?? new ManagedImGuiBackend();
        }

        public string Name => "HarfBuzz+SheenBidi+FontEngine";

        public IntPtr RegisterFont(string fontKey, byte[] ttfBytes)
        {
            return _atlas.RegisterFont(fontKey, ttfBytes);
        }

        public bool IsNativeReadyForStyle(GUIStyle style)
        {
            if (!FontEngineGlyphAtlas.IsSupported || style == null)
                return false;
            return ResolveFontKey(style, out _);
        }

        public bool IsRtlParagraph(string text, bool parseRichText = true) =>
            _fallback.IsRtlParagraph(text, parseRichText);

        public string ShapeSingleLine(string text, bool parseRichText = true) =>
            _fallback.ShapeSingleLine(text, parseRichText);

        public string ShapeForStyle(string text, float width, GUIStyle style, float height = -1f) =>
            _fallback.ShapeForStyle(text, width, style, height);

        public string TruncateWithEllipsis(string text, float maxWidth, GUIStyle style, string ellipsis = "...")
        {
            if (string.IsNullOrEmpty(text) || style == null || maxWidth <= 4f || !IsNativeReadyForStyle(style))
                return _fallback.TruncateWithEllipsis(text, maxWidth, style, ellipsis);

            if (!ShouldUseNativePipeline(text))
                return text;

            float textCap = Math.Max(1f, maxWidth - style.padding.horizontal);
            if (!TryGetBlock(text, style, float.PositiveInfinity, out PreparedBlock fullBlock))
                return _fallback.TruncateWithEllipsis(text, maxWidth, style, ellipsis);

            if (fullBlock.MaxLineWidth <= textCap)
                return text;

            bool parseRichText = style.richText;
            string plain = parseRichText ? RichTextTokenizer.StripRichTags(text) : text;
            int lo = 0;
            int hi = plain.Length;
            string best = RichTextTokenizer.TruncateLogicalBalanced(text, 0, ellipsis);

            while (lo <= hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                string candidate = RichTextTokenizer.TruncateLogicalBalanced(text, mid, ellipsis);
                if (TryGetBlock(candidate, style, float.PositiveInfinity, out PreparedBlock candBlock) && candBlock.MaxLineWidth <= textCap)
                {
                    best = candidate;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }
            return best;
        }

        public void ClearCaches()
        {
            _fallback.ClearCaches();
            lock (_blockCache)
            {
                _blockCache.Clear();
                _blockOrder.Clear();
                _preShapedSkipCache.Clear();
            }
        }

        public bool TryPrepareCustomDraw(
            GUIStyle style,
            Rect screenRect,
            string logicalText,
            TextAnchor effectiveAlignment,
            bool isHover,
            bool isActive,
            bool on,
            bool hasKeyboardFocus,
            out CustomDrawPayload payload)
        {
            payload = default;
            if (string.IsNullOrEmpty(logicalText) || !IsNativeReadyForStyle(style))
                return false;

            if (!ShouldUseNativePipeline(logicalText))
                return false;

            float constraintWidth = style.wordWrap && screenRect.width > 4f
                ? Math.Max(1f, screenRect.width - style.padding.horizontal)
                : float.PositiveInfinity;

            // Single-line compact boxes shouldn't introduce extra lines
            float lineHeightGuess = style.lineHeight > 0f ? style.lineHeight : Math.Max(12f, style.fontSize * 1.25f);
            if (screenRect.height > 0f && screenRect.height < lineHeightGuess * 1.45f)
                constraintWidth = float.PositiveInfinity;

            if (!TryGetBlock(logicalText, style, constraintWidth, out PreparedBlock block))
                return false;

            payload = new CustomDrawPayload
            {
                ShouldRender = true,
                ScreenRect = screenRect,
                Style = style,
                EffectiveAlignment = effectiveAlignment,
                BaseTint = ResolveStateTextColor(style, isHover, isActive, on, hasKeyboardFocus),
                PreparedLayout = block
            };
            return true;
        }

        public void RenderCustomDraw(in CustomDrawPayload payload)
        {
            if (!payload.ShouldRender || !(payload.PreparedLayout is PreparedBlock block) || payload.Style == null)
                return;

            // Pre-rasterize all missing glyphs in block before emitting DrawTexture quads
            for (int l = 0; l < block.Lines.Count; l++)
            {
                var line = block.Lines[l];
                for (int g = 0; g < line.Glyphs.Count; g++)
                {
                    _atlas.TryGetOrRasterizeGlyph(block.FontKey, block.PointSize, line.Glyphs[g].GlyphId, out _);
                }
            }
            _atlas.FlushDirtyPages();

            GUIStyle style = payload.Style;
            Rect screenRect = payload.ScreenRect;
            RectOffset pad = style.padding;
            Vector2 offset = style.contentOffset;

            float contentX = screenRect.x + pad.left + offset.x;
            float contentY = screenRect.y + pad.top + offset.y;
            float contentW = Math.Max(1f, screenRect.width - pad.horizontal);
            float contentH = Math.Max(1f, screenRect.height - pad.vertical);
            bool clip = style.clipping == TextClipping.Clip;

            float startY = ResolveVerticalStart(contentY, contentH, block.TotalHeight, payload.EffectiveAlignment);
            Color savedGuiColor = GUI.color;

            try
            {
                Color effectiveBaseColor = savedGuiColor * payload.BaseTint;
                for (int l = 0; l < block.Lines.Count; l++)
                {
                    PreparedLine line = block.Lines[l];
                    float baselineY = startY + l * block.LineStep + block.Ascender;
                    float penX = ResolveHorizontalStart(contentX, contentW, line.AdvanceX, payload.EffectiveAlignment);

                    for (int g = 0; g < line.Glyphs.Count; g++)
                    {
                        PreparedGlyph pg = line.Glyphs[g];
                        if (_atlas.TryGetOrRasterizeGlyph(block.FontKey, block.PointSize, pg.GlyphId, out var glyph) && glyph.HasPixels)
                        {
                            float qx = penX + glyph.BearingX + pg.XOffset;
                            float qy = baselineY - (glyph.BearingY + pg.YOffset);
                            var quad = new Rect(qx, qy, glyph.Width, glyph.Height);

                            Color tint = pg.ColorOverride.HasValue
                                ? new Color(
                                    pg.ColorOverride.Value.r,
                                    pg.ColorOverride.Value.g,
                                    pg.ColorOverride.Value.b,
                                    pg.ColorOverride.Value.a * effectiveBaseColor.a)
                                : effectiveBaseColor;

                            GUI.color = tint;
                            DrawClippedQuad(quad, glyph.UvRect, glyph.AtlasTexture, screenRect, clip);
                            if (pg.IsBold)
                            {
                                var boldQuad = new Rect(quad.x + 0.65f, quad.y, quad.width, quad.height);
                                DrawClippedQuad(boldQuad, glyph.UvRect, glyph.AtlasTexture, screenRect, clip);
                            }
                        }
                        penX += pg.XAdvance;
                    }
                }
            }
            finally
            {
                GUI.color = savedGuiColor;
            }
        }

        public bool TryCalcSize(GUIStyle style, string logicalText, float constraintWidth, out Vector2 size)
        {
            size = default;
            if (string.IsNullOrEmpty(logicalText) || !IsNativeReadyForStyle(style) || !ShouldUseNativePipeline(logicalText))
                return false;

            float innerConstraint = style.wordWrap && constraintWidth > 4f && !float.IsInfinity(constraintWidth)
                ? Math.Max(1f, constraintWidth - style.padding.horizontal)
                : float.PositiveInfinity;

            if (!TryGetBlock(logicalText, style, innerConstraint, out PreparedBlock block))
                return false;

            size = new Vector2(
                Mathf.Ceil(block.MaxLineWidth + style.padding.horizontal),
                Mathf.Ceil(block.TotalHeight + style.padding.vertical)
            );
            return true;
        }

        public bool TryCalcHeight(GUIStyle style, string logicalText, float width, out float height)
        {
            height = 0f;
            if (string.IsNullOrEmpty(logicalText) || !IsNativeReadyForStyle(style) || !ShouldUseNativePipeline(logicalText))
                return false;

            float innerConstraint = style.wordWrap && width > 4f && !float.IsInfinity(width)
                ? Math.Max(1f, width - style.padding.horizontal)
                : float.PositiveInfinity;

            if (!TryGetBlock(logicalText, style, innerConstraint, out PreparedBlock block))
                return false;

            height = Mathf.Ceil(block.TotalHeight + style.padding.vertical);
            return true;
        }

        public bool TryCalcMinMaxWidth(GUIStyle style, string logicalText, out Vector2 minMax)
        {
            minMax = default;
            if (!TryCalcSize(style, logicalText, float.PositiveInfinity, out Vector2 sz))
                return false;
            minMax = new Vector2(Math.Min(sz.x, 32f), sz.x);
            return true;
        }

        private bool TryGetBlock(string logicalText, GUIStyle style, float innerWidthConstraint, out PreparedBlock block)
        {
            block = null;
            if (!ResolveFontKey(style, out string fontKey) || !_atlas.TryGetNativeFont(fontKey, out IntPtr nativeFont))
                return false;

            int pointSize = style.fontSize > 0 ? style.fontSize : 14;
            bool parseRichText = style.richText;
            bool isBoldStyle = style.fontStyle == FontStyle.Bold || style.fontStyle == FontStyle.BoldAndItalic;
            int flags = (parseRichText ? 1 : 0) | (isBoldStyle ? 2 : 0) | (style.wordWrap ? 4 : 0);
            int widthKey = float.IsInfinity(innerWidthConstraint) ? -1 : Mathf.RoundToInt(innerWidthConstraint * 2f);

            var key = new BlockCacheKey(logicalText, fontKey, pointSize, flags, widthKey);
            lock (_blockCache)
            {
                if (_blockCache.TryGetValue(key, out block))
                    return true;
            }

            if (!NativeShaperInterop.GetFontMetrics(nativeFont, pointSize, out float asc, out float desc, out float gap))
                return false;

            float metricLineH = asc - desc + Math.Max(0f, gap);
            float lineStep = style.lineHeight > 0f ? Math.Max(style.lineHeight, metricLineH) : metricLineH;

            string normalized = NormalizeForHarfBuzz(logicalText);
            string[] paragraphs = normalized.Split('\n');
            var lines = new List<PreparedLine>(paragraphs.Length);
            bool anyRtl = false;
            float maxLineWidth = 0f;

            for (int p = 0; p < paragraphs.Length; p++)
            {
                string para = paragraphs[p];
                if (para.Length == 0)
                {
                    lines.Add(new PreparedLine { Glyphs = new List<PreparedGlyph>(0), AdvanceX = 0f });
                    continue;
                }

                RichTextTokenizer.Parse(para, parseRichText, out string plain, out RichTextTokenizer.TagEntry[][] stacks);
                if (plain.Length == 0)
                {
                    lines.Add(new PreparedLine { Glyphs = new List<PreparedGlyph>(0), AdvanceX = 0f });
                    continue;
                }

                if (float.IsInfinity(innerWidthConstraint) || innerWidthConstraint <= 4f)
                {
                    PreparedLine single = ShapePlainLine(nativeFont, plain, 0, plain.Length, -1, pointSize, stacks, isBoldStyle, out bool rtl);
                    if (single == null) return false;
                    if (rtl) anyRtl = true;
                    if (single.AdvanceX > maxLineWidth) maxLineWidth = single.AdvanceX;
                    lines.Add(single);
                    continue;
                }

                PreparedLine fullTry = ShapePlainLine(nativeFont, plain, 0, plain.Length, -1, pointSize, stacks, isBoldStyle, out bool paraRtl);
                if (fullTry == null) return false;
                if (paraRtl) anyRtl = true;

                if (fullTry.AdvanceX <= innerWidthConstraint)
                {
                    if (fullTry.AdvanceX > maxLineWidth) maxLineWidth = fullTry.AdvanceX;
                    lines.Add(fullTry);
                    continue;
                }

                // Word-wrap logical words cleanly against native HarfBuzz width
                int baseOverride = paraRtl ? 1 : 0;
                WrapAndShapeParagraph(nativeFont, plain, stacks, innerWidthConstraint, baseOverride, pointSize, isBoldStyle, lines, ref maxLineWidth);
            }

            block = new PreparedBlock
            {
                FontKey = fontKey,
                PointSize = pointSize,
                Ascender = asc,
                LineStep = lineStep,
                MaxLineWidth = maxLineWidth,
                TotalHeight = lines.Count * lineStep,
                IsBaseRtl = anyRtl,
                Lines = lines
            };

            lock (_blockCache)
            {
                if (!_blockCache.ContainsKey(key))
                {
                    if (_blockCache.Count >= MaxBlockCache)
                    {
                        int evict = MaxBlockCache / 10;
                        while (evict-- > 0 && _blockOrder.Count > 0)
                            _blockCache.Remove(_blockOrder.Dequeue());
                    }
                    _blockCache[key] = block;
                    _blockOrder.Enqueue(key);
                }
            }

            return true;
        }

        private void WrapAndShapeParagraph(
            IntPtr nativeFont,
            string plain,
            RichTextTokenizer.TagEntry[][] stacks,
            float maxWidth,
            int baseOverride,
            int pointSize,
            bool isBoldStyle,
            List<PreparedLine> outLines,
            ref float maxLineWidth)
        {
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
                outLines.Add(new PreparedLine { Glyphs = new List<PreparedGlyph>(0), AdvanceX = 0f });
                return;
            }

            int wStart = 0;
            while (wStart < words.Count)
            {
                int lo = wStart + 1;
                int hi = words.Count;
                int bestEnd = wStart + 1;
                PreparedLine bestLine = null;

                while (lo <= hi)
                {
                    int mid = lo + ((hi - lo) >> 1);
                    int pStart = words[wStart].start;
                    int pEnd = words[mid - 1].start + words[mid - 1].length;
                    PreparedLine cand = ShapePlainLine(nativeFont, plain, pStart, pEnd - pStart, baseOverride, pointSize, stacks, isBoldStyle, out _);
                    if (cand != null && cand.AdvanceX <= maxWidth)
                    {
                        bestEnd = mid;
                        bestLine = cand;
                        lo = mid + 1;
                    }
                    else
                    {
                        hi = mid - 1;
                    }
                }

                if (bestLine != null)
                {
                    if (bestLine.AdvanceX > maxLineWidth) maxLineWidth = bestLine.AdvanceX;
                    outLines.Add(bestLine);
                    wStart = bestEnd;
                    continue;
                }

                // Single oversized token: split at safe non-combining boundaries
                int cStart = words[wStart].start;
                int cLimit = cStart + words[wStart].length;
                while (cStart < cLimit)
                {
                    int clo = cStart + 1;
                    int chi = cLimit;
                    int bestCharEnd = Math.Min(cLimit, cStart + 1);
                    while (bestCharEnd < cLimit && PersianShaper.IsTransparentMark(plain[bestCharEnd]))
                        bestCharEnd++;
                    PreparedLine bestChunk = ShapePlainLine(nativeFont, plain, cStart, bestCharEnd - cStart, baseOverride, pointSize, stacks, isBoldStyle, out _);

                    while (clo <= chi)
                    {
                        int cmid = clo + ((chi - clo) >> 1);
                        while (cmid < cLimit && PersianShaper.IsTransparentMark(plain[cmid]))
                            cmid++;

                        PreparedLine chunk = ShapePlainLine(nativeFont, plain, cStart, cmid - cStart, baseOverride, pointSize, stacks, isBoldStyle, out _);
                        if (chunk != null && chunk.AdvanceX <= maxWidth)
                        {
                            bestCharEnd = cmid;
                            bestChunk = chunk;
                            clo = cmid + 1;
                        }
                        else
                        {
                            chi = cmid - 1;
                        }
                    }

                    if (bestChunk != null)
                    {
                        if (bestChunk.AdvanceX > maxLineWidth) maxLineWidth = bestChunk.AdvanceX;
                        outLines.Add(bestChunk);
                    }
                    cStart = bestCharEnd;
                }
                wStart++;
            }
        }

        private PreparedLine ShapePlainLine(
            IntPtr nativeFont,
            string plain,
            int startIndex,
            int length,
            int baseOverride,
            float pixelSize,
            RichTextTokenizer.TagEntry[][] stacks,
            bool isBoldStyle,
            out bool baseIsRtl)
        {
            if (!NativeShaperInterop.ShapeLine(
                nativeFont,
                plain,
                startIndex,
                length,
                baseOverride,
                pixelSize,
                ref _shapeScratch,
                out int glyphCount,
                out float totalAdv,
                out baseIsRtl))
            {
                return null;
            }

            var list = new List<PreparedGlyph>(glyphCount);
            for (int i = 0; i < glyphCount; i++)
            {
                RtlGlyphOut go = _shapeScratch[i];
                int globalPlainIdx = startIndex + (int)go.Cluster;
                ResolveStyleAt(stacks, globalPlainIdx, out Color? colorOverride, out bool tagBold);

                list.Add(new PreparedGlyph
                {
                    GlyphId = go.GlyphId,
                    XOffset = go.XOffset,
                    YOffset = go.YOffset,
                    XAdvance = go.XAdvance,
                    ColorOverride = colorOverride,
                    IsBold = isBoldStyle || tagBold
                });
            }

            return new PreparedLine
            {
                Glyphs = list,
                AdvanceX = totalAdv
            };
        }

        private bool ResolveFontKey(GUIStyle style, out string fontKey)
        {
            Font active = style.font != null ? style.font : RTL_Support.PersianFont;
            if (active != null && _atlas.TryGetNativeFont(active.name, out _))
            {
                fontKey = active.name;
                return true;
            }
            if (RTL_Support.PersianFont != null && _atlas.TryGetNativeFont(RTL_Support.PersianFont.name, out _))
            {
                fontKey = RTL_Support.PersianFont.name;
                return true;
            }
            fontKey = null;
            return false;
        }

        private bool ShouldUseNativePipeline(string text)
        {
            // Keep pre-shaped Essential/Full XMLs and pure ASCII/English strings on fast pass-through
            bool hasLogicalRtl = false;
            bool hasPres = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c >= '\u0600' && c <= '\u06FF') || (c >= '\u0750' && c <= '\u077F'))
                {
                    hasLogicalRtl = true;
                    break;
                }
                if (c >= '\uFB50' && c <= '\uFEFC')
                    hasPres = true;
            }
            return hasLogicalRtl && !hasPres;
        }

        private static string NormalizeForHarfBuzz(string text)
        {
            string s = text.Replace("\r\n", "\n").Replace('\r', '\n');
            return PersianShaper.NormalizePersianCharacters(s);
        }

        private static void ResolveStyleAt(
            RichTextTokenizer.TagEntry[][] stacks,
            int index,
            out Color? colorOverride,
            out bool isBold)
        {
            colorOverride = null;
            isBold = false;
            if (stacks == null || index < 0 || index >= stacks.Length)
                return;

            RichTextTokenizer.TagEntry[] entries = stacks[index];
            for (int i = 0; i < entries.Length; i++)
            {
                string name = entries[i].Name;
                if (name == "b")
                {
                    isBold = true;
                }
                else if (name == "color")
                {
                    if (TryParseRichColor(entries[i].OpenTag, out Color parsed))
                        colorOverride = parsed;
                }
            }
        }

        private static bool TryParseRichColor(string openTag, out Color color)
        {
            color = Color.white;
            if (string.IsNullOrEmpty(openTag))
                return false;

            int eq = openTag.IndexOf('=');
            int end = openTag.LastIndexOf('>');
            if (eq < 0 || end <= eq + 1)
                return false;

            string raw = openTag.Substring(eq + 1, end - eq - 1).Trim().Trim('"', '\'');
            if (raw.StartsWith("#", StringComparison.Ordinal))
            {
                return TryParseHexColor(raw, out color);
            }

            switch (raw.ToLowerInvariant())
            {
                case "red": color = Color.red; return true;
                case "green": color = Color.green; return true;
                case "blue": color = Color.blue; return true;
                case "white": color = Color.white; return true;
                case "black": color = Color.black; return true;
                case "yellow": color = Color.yellow; return true;
                case "cyan": color = Color.cyan; return true;
                case "magenta": color = Color.magenta; return true;
                case "gray":
                case "grey": color = Color.gray; return true;
                case "orange": color = new Color(1f, 0.65f, 0f, 1f); return true;
                default: return false;
            }
        }

        private static bool TryParseHexColor(string hex, out Color color)
        {
            color = Color.white;
            string s = hex.Substring(1);
            if (s.Length != 6 && s.Length != 8)
                return false;

            if (!byte.TryParse(s.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r)) return false;
            if (!byte.TryParse(s.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g)) return false;
            if (!byte.TryParse(s.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b)) return false;
            byte a = 255;
            if (s.Length == 8 && !byte.TryParse(s.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a)) return false;

            color = new Color32(r, g, b, a);
            return true;
        }

        private static Color ResolveStateTextColor(GUIStyle style, bool isHover, bool isActive, bool on, bool hasFocus)
        {
            GUIStyleState state;
            if (on)
            {
                state = isActive ? style.onActive : (isHover ? style.onHover : (hasFocus ? style.onFocused : style.onNormal));
                if (state == null || state.textColor.a <= 0f) state = style.onNormal;
            }
            else
            {
                state = isActive ? style.active : (isHover ? style.hover : (hasFocus ? style.focused : style.normal));
            }

            if (state == null || state.textColor.a <= 0f)
                state = style.normal;

            return state != null ? state.textColor : Color.white;
        }

        private static float ResolveVerticalStart(float top, float height, float blockH, TextAnchor alignment)
        {
            switch (alignment)
            {
                case TextAnchor.MiddleLeft:
                case TextAnchor.MiddleCenter:
                case TextAnchor.MiddleRight:
                    return top + (height - blockH) * 0.5f;
                case TextAnchor.LowerLeft:
                case TextAnchor.LowerCenter:
                case TextAnchor.LowerRight:
                    return top + (height - blockH);
                default:
                    return top;
            }
        }

        private static float ResolveHorizontalStart(float left, float width, float lineW, TextAnchor alignment)
        {
            switch (alignment)
            {
                case TextAnchor.UpperCenter:
                case TextAnchor.MiddleCenter:
                case TextAnchor.LowerCenter:
                    return left + (width - lineW) * 0.5f;
                case TextAnchor.UpperRight:
                case TextAnchor.MiddleRight:
                case TextAnchor.LowerRight:
                    return left + (width - lineW);
                default:
                    return left;
            }
        }

        private static void DrawClippedQuad(Rect quad, Rect uv, Texture tex, Rect clipRect, bool clip)
        {
            if (tex == null || quad.width <= 0f || quad.height <= 0f)
                return;

            if (!clip)
            {
                GUI.DrawTextureWithTexCoords(quad, tex, uv, alphaBlend: true);
                return;
            }

            float xMin = Math.Max(quad.xMin, clipRect.xMin);
            float yMin = Math.Max(quad.yMin, clipRect.yMin);
            float xMax = Math.Min(quad.xMax, clipRect.xMax);
            float yMax = Math.Min(quad.yMax, clipRect.yMax);

            if (xMax <= xMin || yMax <= yMin)
                return;

            float u0 = Mathf.Lerp(uv.xMin, uv.xMax, (xMin - quad.xMin) / quad.width);
            float u1 = Mathf.Lerp(uv.xMin, uv.xMax, (xMax - quad.xMin) / quad.width);
            // IMGUI quad Y is top-down while Texture UV Y is bottom-up
            float vTop = Mathf.Lerp(uv.yMax, uv.yMin, (yMin - quad.yMin) / quad.height);
            float vBottom = Mathf.Lerp(uv.yMax, uv.yMin, (yMax - quad.yMin) / quad.height);

            var clippedRect = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            var clippedUv = Rect.MinMaxRect(u0, vBottom, u1, vTop);
            GUI.DrawTextureWithTexCoords(clippedRect, tex, clippedUv, alphaBlend: true);
        }
    }
}
