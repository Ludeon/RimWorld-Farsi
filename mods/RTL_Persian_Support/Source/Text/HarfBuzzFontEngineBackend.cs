using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Native OpenType + UAX #9 rendering backend for Unity IMGUI backed by HarfBuzz,
    /// SheenBidi, and Unity's TextCore FontEngine glyph-ID atlas. Draws via
    /// GUI.DrawTextureWithTexCoords inside GUIStyle.Internal_Draw* so GUIClip scrollviews,
    /// GUI.matrix UI scaling, RichText colors, bold styling, and backgrounds remain exact.
    /// Automatically delegates missing glyphs (e.g. Latin in IranianSans) to fallback fonts.
    /// </summary>
    internal sealed class HarfBuzzFontEngineBackend : IRtlTextBackend, ICustomImGuiRenderer
    {
        private sealed class PreparedGlyph
        {
            public string FontKey;
            public int PointSize;
            public uint GlyphId;
            public float XOffset;
            public float YOffset;
            public float XAdvance;
            public Color? ColorOverride;
            public bool IsBold;
            public bool SkipDraw;
        }

        private sealed class PreparedLine
        {
            public List<PreparedGlyph> Glyphs;
            public float AdvanceX;
        }

        private sealed class PreparedBlock
        {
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
        private const float LatinCompactScale = 0.84f;
        private const float PersianCompactScale = 0.88f;

        private static readonly Regex GluedTimeUnitRegex = new Regex(
            @"(\d)(ساعت|روز|دقیقه|ثانیه|سال|ماه|هفته)(?![\u0600-\u06FF\uFB50-\uFEFC])",
            RegexOptions.Compiled
        );

        private readonly IRtlTextBackend _fallback;
        private readonly FontEngineGlyphAtlas _atlas = new FontEngineGlyphAtlas();
        private readonly List<string> _fallbackFontKeys = new List<string>(4);
        private readonly Dictionary<BlockCacheKey, PreparedBlock> _blockCache = new Dictionary<BlockCacheKey, PreparedBlock>();
        private readonly Queue<BlockCacheKey> _blockOrder = new Queue<BlockCacheKey>();
        private RtlGlyphOut[] _shapeScratch;
        private RtlGlyphOut[] _fallbackScratch;

        public HarfBuzzFontEngineBackend(IRtlTextBackend fallback)
        {
            _fallback = fallback ?? new ManagedImGuiBackend();
        }

        public string Name => "HarfBuzz+SheenBidi+FontEngine";

        public IntPtr RegisterFont(string fontKey, byte[] ttfBytes, bool addAsFallback = true)
        {
            IntPtr h = _atlas.RegisterFont(fontKey, ttfBytes);
            if (h != IntPtr.Zero && addAsFallback && !_fallbackFontKeys.Contains(fontKey))
            {
                _fallbackFontKeys.Add(fontKey);
            }
            return h;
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
                    var pg = line.Glyphs[g];
                    _atlas.TryGetOrRasterizeGlyph(pg.FontKey, pg.PointSize > 0 ? pg.PointSize : block.PointSize, pg.GlyphId, out _);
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
                        int ptSize = pg.PointSize > 0 ? pg.PointSize : block.PointSize;
                        if (!pg.SkipDraw && _atlas.TryGetOrRasterizeGlyph(pg.FontKey, ptSize, pg.GlyphId, out var glyph) && glyph.HasPixels)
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

            int persianPointSize = Mathf.Max(8, Mathf.RoundToInt(pointSize * PersianCompactScale));
            if (!NativeShaperInterop.GetFontMetrics(nativeFont, persianPointSize, out float asc, out float desc, out float gap))
                return false;

            float metricLineH = asc - desc + Math.Max(0f, gap);
            float lineStep = style.lineHeight > 0f ? style.lineHeight : metricLineH;
            float baselineAscender = style.lineHeight > 0f
                ? Math.Min(asc, lineStep * 0.78f)
                : asc;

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
                    PreparedLine single = ShapePlainLine(fontKey, nativeFont, plain, 0, plain.Length, -1, pointSize, stacks, isBoldStyle, out bool rtl);
                    if (single == null) return false;
                    if (rtl) anyRtl = true;
                    if (single.AdvanceX > maxLineWidth) maxLineWidth = single.AdvanceX;
                    lines.Add(single);
                    continue;
                }

                PreparedLine fullTry = ShapePlainLine(fontKey, nativeFont, plain, 0, plain.Length, -1, pointSize, stacks, isBoldStyle, out bool paraRtl);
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
                WrapAndShapeParagraph(fontKey, nativeFont, plain, stacks, innerWidthConstraint, baseOverride, pointSize, isBoldStyle, lines, ref maxLineWidth);
            }

            block = new PreparedBlock
            {
                PointSize = pointSize,
                Ascender = baselineAscender,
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
            string fontKey,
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
                while (idx < plain.Length && (plain[idx] == ' ' || plain[idx] == '\u00A0')) idx++;
                if (idx >= plain.Length) break;
                int start = idx;
                while (idx < plain.Length && plain[idx] != ' ' && plain[idx] != '\u00A0') idx++;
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
                    PreparedLine cand = ShapePlainLine(fontKey, nativeFont, plain, pStart, pEnd - pStart, baseOverride, pointSize, stacks, isBoldStyle, out _);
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

                // Avoid chopping short Persian/Arabic words (e.g. "روز", "سال") mid-word when slightly wider than column.
                var singleWord = words[wStart];
                PreparedLine wholeWord = ShapePlainLine(fontKey, nativeFont, plain, singleWord.start, singleWord.length, baseOverride, pointSize, stacks, isBoldStyle, out _);
                if (wholeWord != null && (singleWord.length <= 10 || wholeWord.AdvanceX <= maxWidth * 1.35f))
                {
                    if (wholeWord.AdvanceX > maxLineWidth) maxLineWidth = wholeWord.AdvanceX;
                    outLines.Add(wholeWord);
                    wStart++;
                    continue;
                }

                // Very long unspaced token (URL/path/ID): split at safe non-combining boundaries
                int cStart = singleWord.start;
                int cLimit = cStart + singleWord.length;
                while (cStart < cLimit)
                {
                    int clo = cStart + 1;
                    int chi = cLimit;
                    int bestCharEnd = Math.Min(cLimit, cStart + 1);
                    while (bestCharEnd < cLimit && PersianShaper.IsTransparentMark(plain[bestCharEnd]))
                        bestCharEnd++;
                    PreparedLine bestChunk = ShapePlainLine(fontKey, nativeFont, plain, cStart, bestCharEnd - cStart, baseOverride, pointSize, stacks, isBoldStyle, out _);

                    while (clo <= chi)
                    {
                        int cmid = clo + ((chi - clo) >> 1);
                        while (cmid < cLimit && PersianShaper.IsTransparentMark(plain[cmid]))
                            cmid++;

                        PreparedLine chunk = ShapePlainLine(fontKey, nativeFont, plain, cStart, cmid - cStart, baseOverride, pointSize, stacks, isBoldStyle, out _);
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
            string fontKey,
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
            int mainPointSize = Mathf.Max(8, Mathf.RoundToInt(pixelSize * PersianCompactScale));
            int compactPointSize = Mathf.Max(8, Mathf.RoundToInt(pixelSize * LatinCompactScale));

            if (!NativeShaperInterop.ShapeLine(
                nativeFont,
                plain,
                startIndex,
                length,
                baseOverride,
                mainPointSize,
                ref _shapeScratch,
                out int glyphCount,
                out float totalAdv,
                out baseIsRtl))
            {
                return null;
            }
            var list = new List<PreparedGlyph>(glyphCount);
            float recomputedAdv = 0f;

            for (int i = 0; i < glyphCount; i++)
            {
                RtlGlyphOut go = _shapeScratch[i];
                int globalPlainIdx = startIndex + (int)go.Cluster;
                char logicalCh = (globalPlainIdx >= 0 && globalPlainIdx < plain.Length) ? plain[globalPlainIdx] : '\0';
                bool isInvisibleFormat = IsInvisibleFormatChar(logicalCh);

                // Compact ASCII Latin runs (A-Z/a-z) even when primary font (e.g. Vazirmatn) has them natively,
                // while keeping pure-numeric LTR runs (e.g. 120, 41/60) at full size.
                if (go.IsRtl == 0 && go.GlyphId != 0 && IsAsciiLetter(logicalCh))
                {
                    int endLatin = i + 1;
                    int minLat = (int)go.Cluster;
                    int maxLat = minLat;
                    while (endLatin < glyphCount)
                    {
                        RtlGlyphOut nGo = _shapeScratch[endLatin];
                        if (nGo.IsRtl != 0 || nGo.GlyphId == 0)
                            break;
                        int nGlobal = startIndex + (int)nGo.Cluster;
                        char nCh = (nGlobal >= 0 && nGlobal < plain.Length) ? plain[nGlobal] : '\0';
                        if (!IsAsciiLetter(nCh) && !char.IsDigit(nCh) && nCh != '-' && nCh != '.' && nCh != '_' && nCh != ' ')
                            break;
                        if (nCh == ' ')
                        {
                            bool moreLatin = false;
                            for (int look = endLatin + 1; look < glyphCount; look++)
                            {
                                if (_shapeScratch[look].IsRtl != 0) break;
                                int lg = startIndex + (int)_shapeScratch[look].Cluster;
                                char lch = (lg >= 0 && lg < plain.Length) ? plain[lg] : '\0';
                                if (lch != ' ')
                                {
                                    moreLatin = _shapeScratch[look].GlyphId != 0 && IsAsciiLetter(lch);
                                    break;
                                }
                            }
                            if (!moreLatin) break;
                        }
                        if ((int)nGo.Cluster < minLat) minLat = (int)nGo.Cluster;
                        if ((int)nGo.Cluster > maxLat) maxLat = (int)nGo.Cluster;
                        endLatin++;
                    }

                    int latStart = startIndex + minLat;
                    int latEnd = Math.Min(startIndex + length, startIndex + maxLat + 1);
                    if (NativeShaperInterop.ShapeLine(nativeFont, plain, latStart, latEnd - latStart, 0, compactPointSize, ref _fallbackScratch, out int latCount, out _, out _) && latCount > 0)
                    {
                        for (int k = 0; k < latCount; k++)
                        {
                            RtlGlyphOut lgo = _fallbackScratch[k];
                            int lgIdx = latStart + (int)lgo.Cluster;
                            ResolveStyleAt(stacks, lgIdx, out Color? lCol, out bool lBold);
                            list.Add(new PreparedGlyph
                            {
                                FontKey = fontKey,
                                PointSize = compactPointSize,
                                GlyphId = lgo.GlyphId,
                                XOffset = lgo.XOffset,
                                YOffset = lgo.YOffset,
                                XAdvance = lgo.XAdvance,
                                ColorOverride = lCol,
                                IsBold = isBoldStyle || lBold,
                                SkipDraw = false
                            });
                            recomputedAdv += lgo.XAdvance;
                        }
                        i = endLatin - 1;
                        continue;
                    }
                }

                if (go.GlyphId == 0 && !isInvisibleFormat && !char.IsWhiteSpace(logicalCh) && _fallbackFontKeys.Count > 0)
                {
                    // Collect contiguous missing-glyph cluster span in the same BiDi direction
                    byte dirFlag = go.IsRtl;
                    int endRun = i + 1;
                    int minLocal = (int)go.Cluster;
                    int maxLocal = minLocal;

                    while (endRun < glyphCount)
                    {
                        RtlGlyphOut nextGo = _shapeScratch[endRun];
                        int nextGlobal = startIndex + (int)nextGo.Cluster;
                        char nextCh = (nextGlobal >= 0 && nextGlobal < plain.Length) ? plain[nextGlobal] : '\0';
                        if (nextGo.IsRtl != dirFlag)
                            break;
                        if (nextGo.GlyphId != 0 && !char.IsWhiteSpace(nextCh))
                            break;
                        // Stop before trailing spaces unless bridging two missing glyphs
                        if (char.IsWhiteSpace(nextCh))
                        {
                            bool moreMissing = false;
                            for (int look = endRun + 1; look < glyphCount; look++)
                            {
                                if (_shapeScratch[look].IsRtl != dirFlag) break;
                                int lg = startIndex + (int)_shapeScratch[look].Cluster;
                                char lch = (lg >= 0 && lg < plain.Length) ? plain[lg] : '\0';
                                if (!char.IsWhiteSpace(lch))
                                {
                                    moreMissing = _shapeScratch[look].GlyphId == 0 && !IsInvisibleFormatChar(lch);
                                    break;
                                }
                            }
                            if (!moreMissing) break;
                        }
                        if ((int)nextGo.Cluster < minLocal) minLocal = (int)nextGo.Cluster;
                        if ((int)nextGo.Cluster > maxLocal) maxLocal = (int)nextGo.Cluster;
                        endRun++;
                    }

                    int sliceStart = startIndex + minLocal;
                    int sliceEnd = startIndex + maxLocal + 1;
                    if (sliceEnd > startIndex + length) sliceEnd = startIndex + length;
                    while (sliceEnd < startIndex + length && PersianShaper.IsTransparentMark(plain[sliceEnd]))
                        sliceEnd++;

                    float fbPixelSize = dirFlag == 0 ? compactPointSize : mainPointSize;
                    if (TryShapeWithFallback(fontKey, plain, sliceStart, sliceEnd - sliceStart, dirFlag != 0 ? 1 : 0, fbPixelSize, stacks, isBoldStyle, list, ref recomputedAdv))
                    {
                        i = endRun - 1;
                        continue;
                    }
                }

                ResolveStyleAt(stacks, globalPlainIdx, out Color? colorOverride, out bool tagBold);
                list.Add(new PreparedGlyph
                {
                    FontKey = fontKey,
                    PointSize = mainPointSize,
                    GlyphId = go.GlyphId,
                    XOffset = go.XOffset,
                    YOffset = go.YOffset,
                    XAdvance = go.XAdvance,
                    ColorOverride = colorOverride,
                    IsBold = isBoldStyle || tagBold,
                    SkipDraw = isInvisibleFormat || (go.GlyphId == 0 && char.IsControl(logicalCh))
                });
                recomputedAdv += go.XAdvance;
            }

            return new PreparedLine
            {
                Glyphs = list,
                AdvanceX = recomputedAdv > 0f ? recomputedAdv : totalAdv
            };
        }

        private static bool IsAsciiLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

        private bool TryShapeWithFallback(
            string primaryFontKey,
            string plain,
            int sliceStart,
            int sliceLength,
            int baseOverride,
            float pixelSize,
            RichTextTokenizer.TagEntry[][] stacks,
            bool isBoldStyle,
            List<PreparedGlyph> targetList,
            ref float recomputedAdv)
        {
            if (sliceLength <= 0)
                return false;

            int fbPointSize = Mathf.Max(8, Mathf.RoundToInt(pixelSize));
            for (int f = 0; f < _fallbackFontKeys.Count; f++)
            {
                string fbKey = _fallbackFontKeys[f];
                if (string.Equals(fbKey, primaryFontKey, StringComparison.Ordinal))
                    continue;
                if (!_atlas.TryGetNativeFont(fbKey, out IntPtr fbHandle))
                    continue;

                if (!NativeShaperInterop.ShapeLine(
                    fbHandle,
                    plain,
                    sliceStart,
                    sliceLength,
                    baseOverride,
                    fbPointSize,
                    ref _fallbackScratch,
                    out int fbCount,
                    out _,
                    out _) || fbCount <= 0)
                {
                    continue;
                }

                bool anyResolved = false;
                for (int k = 0; k < fbCount; k++)
                {
                    if (_fallbackScratch[k].GlyphId != 0)
                    {
                        anyResolved = true;
                        break;
                    }
                }
                if (!anyResolved)
                    continue;

                for (int k = 0; k < fbCount; k++)
                {
                    RtlGlyphOut go = _fallbackScratch[k];
                    int globalPlainIdx = sliceStart + (int)go.Cluster;
                    char logicalCh = (globalPlainIdx >= 0 && globalPlainIdx < plain.Length) ? plain[globalPlainIdx] : '\0';
                    ResolveStyleAt(stacks, globalPlainIdx, out Color? colorOverride, out bool tagBold);

                    targetList.Add(new PreparedGlyph
                    {
                        FontKey = fbKey,
                        PointSize = fbPointSize,
                        GlyphId = go.GlyphId,
                        XOffset = go.XOffset,
                        YOffset = go.YOffset,
                        XAdvance = go.XAdvance,
                        ColorOverride = colorOverride,
                        IsBold = isBoldStyle || tagBold,
                        SkipDraw = IsInvisibleFormatChar(logicalCh)
                    });
                    recomputedAdv += go.XAdvance;
                }
                return true;
            }
            return false;
        }

        private static bool IsInvisibleFormatChar(char c)
        {
            return (c >= '\u200B' && c <= '\u200F')
                || (c >= '\u202A' && c <= '\u202E')
                || (c >= '\u2066' && c <= '\u2069')
                || c == '\uFEFF';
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
            string s = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\t', ' ');
            s = PersianShaper.NormalizePersianCharacters(s);
            if (s.IndexOf('\u200B') >= 0)
                s = s.Replace("\u200B", "");
            return GluedTimeUnitRegex.Replace(s, "$1 $2");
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
