using System;
using System.Collections.Generic;

namespace RTL_Persian.TextRendering
{
    public struct RtlShapedRunGlyph
    {
        public uint GlyphId;
        public char Codepoint;
        public int Cluster;
        public float XOffset;
        public float YOffset;
        public float XAdvance;
        public bool IsRtl;
    }

    public interface IRtlGlyphShaper
    {
        void GetFontMetrics(float pixelSize, out float ascender, out float descender, out float lineHeight);

        /// <summary>
        /// Computes logical per-UTF-16-code-unit horizontal advances for <paramref name="text"/>[start..start+length)
        /// and resolves paragraph directionality (baseDirOverride: -1 auto, 0 LTR, 1 RTL).
        /// Non-base units inside ligatures or combining-mark clusters receive 0 advance.
        /// </summary>
        void MeasureClusterAdvances(
            string text,
            int start,
            int length,
            float pixelSize,
            int baseDirOverride,
            float[] advancesOut,
            out bool baseIsRtl);

        /// <summary>
        /// Shapes and BiDi-reorders a single visual line slice into visual left-to-right glyph order.
        /// Returned <see cref="RtlShapedRunGlyph.Cluster"/> values are UTF-16 offsets relative to <paramref name="start"/>.
        /// </summary>
        bool ShapeVisualLine(
            string text,
            int start,
            int length,
            float pixelSize,
            int baseDirOverride,
            List<RtlShapedRunGlyph> outGlyphs,
            out float totalAdvance,
            out bool baseIsRtl);
    }

    public readonly struct RtlLayoutGlyph
    {
        public readonly uint GlyphId;
        public readonly char Codepoint;
        public readonly float FontSize;
        public readonly float X;
        public readonly float BaselineY;
        public readonly float XOffset;
        public readonly float YOffset;
        public readonly float XAdvance;
        public readonly int LogicalIndex;
        public readonly bool IsRtl;
        public readonly ResolvedTextStyle Style;

        public RtlLayoutGlyph(
            uint glyphId,
            char codepoint,
            float fontSize,
            float x,
            float baselineY,
            float xOffset,
            float yOffset,
            float xAdvance,
            int logicalIndex,
            bool isRtl,
            ResolvedTextStyle style)
        {
            GlyphId = glyphId;
            Codepoint = codepoint;
            FontSize = fontSize;
            X = x;
            BaselineY = baselineY;
            XOffset = xOffset;
            YOffset = yOffset;
            XAdvance = xAdvance;
            LogicalIndex = logicalIndex;
            IsRtl = isRtl;
            Style = style;
        }
    }

    public readonly struct RtlClusterSpan
    {
        public readonly int LogicalStart;
        public readonly int LogicalEnd;
        public readonly float VisualXStart;
        public readonly float VisualXEnd;
        public readonly bool IsRtl;

        public RtlClusterSpan(int logicalStart, int logicalEnd, float visualXStart, float visualXEnd, bool isRtl)
        {
            LogicalStart = logicalStart;
            LogicalEnd = logicalEnd;
            VisualXStart = visualXStart;
            VisualXEnd = visualXEnd;
            IsRtl = isRtl;
        }
    }

    public sealed class RtlLayoutLine
    {
        public int LogicalStart { get; internal set; }
        public int ContentLogicalEnd { get; internal set; }
        public int NextLogicalStart { get; internal set; }
        public float TopY { get; internal set; }
        public float Height { get; internal set; }
        public float Ascender { get; internal set; }
        public float Width { get; internal set; }
        public bool BaseIsRtl { get; internal set; }
        public List<RtlLayoutGlyph> Glyphs { get; } = new List<RtlLayoutGlyph>();
        public List<RtlClusterSpan> Clusters { get; } = new List<RtlClusterSpan>();
    }

    public readonly struct RtlSelectionRect
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Width;
        public readonly float Height;

        public RtlSelectionRect(float x, float y, float width, float height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }
    }

    public sealed class RtlLayoutBlock
    {
        public string PlainText { get; }
        public float Width { get; internal set; }
        public float Height { get; internal set; }
        public float DefaultLineHeight { get; internal set; }
        public bool AnyRtlParagraph { get; internal set; }
        public bool PrimaryParagraphIsRtl { get; internal set; }
        public List<RtlLayoutLine> Lines { get; } = new List<RtlLayoutLine>();

        public RtlLayoutBlock(string plainText)
        {
            PlainText = plainText ?? string.Empty;
        }

        public int HitTest(float localX, float localY, float alignOffsetPerLineWidth = -1f)
        {
            if (Lines.Count == 0 || PlainText.Length == 0)
                return 0;

            RtlLayoutLine line = FindLineAtY(localY);
            float lineOffsetX = alignOffsetPerLineWidth >= 0f
                ? GetLineAlignOffset(line, alignOffsetPerLineWidth)
                : 0f;
            float rx = localX - lineOffsetX;

            if (line.Clusters.Count == 0)
                return line.LogicalStart;

            if (rx <= 0f)
                return line.BaseIsRtl ? line.ContentLogicalEnd : line.LogicalStart;

            if (rx >= line.Width)
                return line.BaseIsRtl ? line.LogicalStart : line.ContentLogicalEnd;

            for (int i = 0; i < line.Clusters.Count; i++)
            {
                RtlClusterSpan span = line.Clusters[i];
                if (rx >= span.VisualXStart && rx <= span.VisualXEnd)
                {
                    float width = span.VisualXEnd - span.VisualXStart;
                    if (width <= 0.0001f)
                        return span.LogicalStart;

                    float mid = (span.VisualXStart + span.VisualXEnd) * 0.5f;
                    if (span.IsRtl)
                        return rx >= mid ? span.LogicalStart : span.LogicalEnd;

                    return rx <= mid ? span.LogicalStart : span.LogicalEnd;
                }
            }

            // Fallback to closest cluster center when rounding leaves tiny gaps
            int bestIdx = line.LogicalStart;
            float bestDist = float.MaxValue;
            for (int i = 0; i < line.Clusters.Count; i++)
            {
                RtlClusterSpan span = line.Clusters[i];
                float dStart = Math.Abs(rx - span.VisualXStart);
                float dEnd = Math.Abs(rx - span.VisualXEnd);
                if (dStart < bestDist)
                {
                    bestDist = dStart;
                    bestIdx = span.IsRtl ? span.LogicalEnd : span.LogicalStart;
                }
                if (dEnd < bestDist)
                {
                    bestDist = dEnd;
                    bestIdx = span.IsRtl ? span.LogicalStart : span.LogicalEnd;
                }
            }

            return bestIdx;
        }

        public void GetCursorPos(int logicalIndex, out float x, out float y, out float lineHeight, float alignOffsetPerLineWidth = -1f)
        {
            if (Lines.Count == 0)
            {
                x = 0f;
                y = 0f;
                lineHeight = DefaultLineHeight;
                return;
            }

            int clamped = Math.Max(0, Math.Min(logicalIndex, PlainText.Length));
            RtlLayoutLine line = FindLineForLogicalIndex(clamped);
            lineHeight = line.Height;
            y = line.TopY;

            float lineOffsetX = alignOffsetPerLineWidth >= 0f
                ? GetLineAlignOffset(line, alignOffsetPerLineWidth)
                : 0f;

            if (line.Clusters.Count == 0)
            {
                x = lineOffsetX + (line.BaseIsRtl ? line.Width : 0f);
                return;
            }

            if (clamped <= line.LogicalStart)
            {
                x = lineOffsetX + (line.BaseIsRtl ? line.Width : 0f);
                return;
            }

            if (clamped >= line.ContentLogicalEnd)
            {
                x = lineOffsetX + (line.BaseIsRtl ? 0f : line.Width);
                return;
            }

            for (int i = 0; i < line.Clusters.Count; i++)
            {
                RtlClusterSpan span = line.Clusters[i];
                if (clamped == span.LogicalStart)
                {
                    x = lineOffsetX + (span.IsRtl ? span.VisualXEnd : span.VisualXStart);
                    return;
                }

                if (clamped > span.LogicalStart && clamped < span.LogicalEnd)
                {
                    int len = Math.Max(1, span.LogicalEnd - span.LogicalStart);
                    float t = (float)(clamped - span.LogicalStart) / len;
                    float pos = span.IsRtl
                        ? span.VisualXEnd + (span.VisualXStart - span.VisualXEnd) * t
                        : span.VisualXStart + (span.VisualXEnd - span.VisualXStart) * t;
                    x = lineOffsetX + pos;
                    return;
                }
            }

            // Boundary matching end of a cluster equals next cluster start; if not found, check exact LogicalEnd match
            for (int i = 0; i < line.Clusters.Count; i++)
            {
                RtlClusterSpan span = line.Clusters[i];
                if (clamped == span.LogicalEnd)
                {
                    x = lineOffsetX + (span.IsRtl ? span.VisualXStart : span.VisualXEnd);
                    return;
                }
            }

            x = lineOffsetX + (line.BaseIsRtl ? 0f : line.Width);
        }

        public void GetSelectionRects(int from, int to, List<RtlSelectionRect> outRects, float alignOffsetPerLineWidth = -1f)
        {
            if (outRects == null || Lines.Count == 0)
                return;

            int selStart = Math.Max(0, Math.Min(from, to));
            int selEnd = Math.Min(PlainText.Length, Math.Max(from, to));
            if (selStart >= selEnd)
                return;

            for (int l = 0; l < Lines.Count; l++)
            {
                RtlLayoutLine line = Lines[l];
                int lineRangeStart = line.LogicalStart;
                int lineRangeEnd = line.ContentLogicalEnd;
                if (selEnd <= lineRangeStart || selStart > lineRangeEnd)
                    continue;

                int a = Math.Max(selStart, lineRangeStart);
                int b = Math.Min(selEnd, lineRangeEnd);
                if (a >= b)
                    continue;

                float lineOffsetX = alignOffsetPerLineWidth >= 0f
                    ? GetLineAlignOffset(line, alignOffsetPerLineWidth)
                    : 0f;

                // Collect disjoint visual intervals for clusters overlapping [a, b)
                var intervals = new List<(float x0, float x1)>(8);
                for (int c = 0; c < line.Clusters.Count; c++)
                {
                    RtlClusterSpan span = line.Clusters[c];
                    if (span.LogicalEnd <= a || span.LogicalStart >= b)
                        continue;

                    int ca = Math.Max(a, span.LogicalStart);
                    int cb = Math.Min(b, span.LogicalEnd);
                    int spanLen = Math.Max(1, span.LogicalEnd - span.LogicalStart);

                    float t0 = (float)(ca - span.LogicalStart) / spanLen;
                    float t1 = (float)(cb - span.LogicalStart) / spanLen;

                    float vx0 = span.IsRtl
                        ? span.VisualXEnd + (span.VisualXStart - span.VisualXEnd) * t1
                        : span.VisualXStart + (span.VisualXEnd - span.VisualXStart) * t0;
                    float vx1 = span.IsRtl
                        ? span.VisualXEnd + (span.VisualXStart - span.VisualXEnd) * t0
                        : span.VisualXStart + (span.VisualXEnd - span.VisualXStart) * t1;

                    float lo = Math.Min(vx0, vx1);
                    float hi = Math.Max(vx0, vx1);
                    if (hi - lo > 0.01f)
                        intervals.Add((lineOffsetX + lo, lineOffsetX + hi));
                }

                if (intervals.Count == 0)
                    continue;

                // Merge adjacent/overlapping visual intervals on the same line
                intervals.Sort((lhs, rhs) => lhs.x0.CompareTo(rhs.x0));
                float curStart = intervals[0].x0;
                float curEnd = intervals[0].x1;
                for (int i = 1; i < intervals.Count; i++)
                {
                    if (intervals[i].x0 <= curEnd + 0.5f)
                    {
                        if (intervals[i].x1 > curEnd)
                            curEnd = intervals[i].x1;
                    }
                    else
                    {
                        outRects.Add(new RtlSelectionRect(curStart, line.TopY, curEnd - curStart, line.Height));
                        curStart = intervals[i].x0;
                        curEnd = intervals[i].x1;
                    }
                }
                outRects.Add(new RtlSelectionRect(curStart, line.TopY, curEnd - curStart, line.Height));
            }
        }

        private static float GetLineAlignOffset(RtlLayoutLine line, float containerWidth)
        {
            if (!line.BaseIsRtl)
                return 0f;
            float offset = containerWidth - line.Width;
            return offset > 0f ? offset : 0f;
        }

        private RtlLayoutLine FindLineAtY(float localY)
        {
            if (localY <= 0f)
                return Lines[0];

            for (int i = 0; i < Lines.Count; i++)
            {
                RtlLayoutLine line = Lines[i];
                if (localY < line.TopY + line.Height)
                    return line;
            }

            return Lines[Lines.Count - 1];
        }

        private RtlLayoutLine FindLineForLogicalIndex(int logicalIndex)
        {
            for (int i = 0; i < Lines.Count; i++)
            {
                RtlLayoutLine line = Lines[i];
                bool isLast = i == Lines.Count - 1;
                if (isLast || logicalIndex < line.NextLogicalStart)
                    return line;
            }

            return Lines[Lines.Count - 1];
        }
    }

    public static class RtlTextLayoutEngine
    {
        private const float WrapEpsilon = 0.75f;
        private const float FitSlackPx = 1.0f;

        public static RtlLayoutBlock BuildLayout(
            IRtlGlyphShaper shaper,
            string rawText,
            float baseFontSize,
            byte baseR,
            byte baseG,
            byte baseB,
            byte baseA,
            float wrapWidth,
            bool richText,
            int baseDirOverride = -1,
            float wrapMargin = 0f)
        {
            if (shaper == null)
                throw new ArgumentNullException(nameof(shaper));

            RichTextTokenizer.ParseStyled(
                rawText,
                richText,
                baseFontSize,
                baseR,
                baseG,
                baseB,
                baseA,
                out string plainText,
                out ResolvedTextStyle[] styles);

            shaper.GetFontMetrics(baseFontSize, out float baseAscender, out float baseDescender, out float baseLineHeight);
            if (baseLineHeight <= 0f)
                baseLineHeight = Math.Max(1f, baseFontSize * 1.15f);
            if (baseAscender <= 0f)
                baseAscender = baseFontSize * 0.85f;

            var block = new RtlLayoutBlock(plainText)
            {
                DefaultLineHeight = baseLineHeight
            };

            if (string.IsNullOrEmpty(plainText))
            {
                bool emptyRtl = baseDirOverride == 1;
                block.AnyRtlParagraph = emptyRtl;
                block.PrimaryParagraphIsRtl = emptyRtl;
                block.Lines.Add(new RtlLayoutLine
                {
                    LogicalStart = 0,
                    ContentLogicalEnd = 0,
                    NextLogicalStart = 0,
                    TopY = 0f,
                    Height = baseLineHeight,
                    Ascender = baseAscender,
                    Width = 0f,
                    BaseIsRtl = emptyRtl
                });
                block.Width = 0f;
                block.Height = baseLineHeight;
                return block;
            }

            bool doWrap = wrapWidth > 0f && !float.IsPositiveInfinity(wrapWidth) && !float.IsNaN(wrapWidth);
            float yCursor = 0f;
            float maxWidth = 0f;
            bool firstParaRecorded = false;

            var tempGlyphs = new List<RtlShapedRunGlyph>(128);
            float[] scratchAdvances = Array.Empty<float>();

            int pos = 0;
            while (pos <= plainText.Length)
            {
                int paraStart = pos;
                int paraEnd = pos;
                while (paraEnd < plainText.Length && plainText[paraEnd] != '\n' && plainText[paraEnd] != '\r')
                    paraEnd++;

                int afterBreak = paraEnd;
                bool hasNewline = false;
                if (afterBreak < plainText.Length)
                {
                    hasNewline = true;
                    if (plainText[afterBreak] == '\r' && afterBreak + 1 < plainText.Length && plainText[afterBreak + 1] == '\n')
                        afterBreak += 2;
                    else
                        afterBreak += 1;
                }

                int paraLen = paraEnd - paraStart;
                bool paraIsRtl = ResolveParagraphIsRtl(plainText, paraStart, paraLen, baseDirOverride);
                if (!firstParaRecorded)
                {
                    block.PrimaryParagraphIsRtl = paraIsRtl;
                    firstParaRecorded = true;
                }
                if (paraIsRtl)
                    block.AnyRtlParagraph = true;

                if (paraLen == 0)
                {
                    block.Lines.Add(new RtlLayoutLine
                    {
                        LogicalStart = paraStart,
                        ContentLogicalEnd = paraStart,
                        NextLogicalStart = afterBreak,
                        TopY = yCursor,
                        Height = baseLineHeight,
                        Ascender = baseAscender,
                        Width = 0f,
                        BaseIsRtl = paraIsRtl
                    });
                    yCursor += baseLineHeight;
                    if (!hasNewline)
                        break;
                    pos = afterBreak;
                    continue;
                }

                if (!doWrap)
                {
                    RtlLayoutLine line = BuildSingleVisualLine(
                        shaper,
                        plainText,
                        styles,
                        paraStart,
                        paraEnd,
                        afterBreak,
                        paraIsRtl,
                        baseFontSize,
                        baseAscender,
                        baseLineHeight,
                        yCursor,
                        tempGlyphs);

                    block.Lines.Add(line);
                    if (line.Width > maxWidth) maxWidth = line.Width;
                    yCursor += line.Height;
                }
                else
                {
                    if (scratchAdvances.Length < paraLen)
                        scratchAdvances = new float[Math.Max(paraLen, 128)];

                    MeasureParagraphAdvancesWithStyles(
                        shaper,
                        plainText,
                        styles,
                        paraStart,
                        paraLen,
                        baseFontSize,
                        paraIsRtl ? 1 : 0,
                        scratchAdvances);

                    float paraTotalAdvance = 0f;
                    for (int a = 0; a < paraLen; a++)
                        paraTotalAdvance += scratchAdvances[a];

                    if (paraTotalAdvance <= wrapWidth + FitSlackPx)
                    {
                        RtlLayoutLine singleLine = BuildSingleVisualLine(
                            shaper,
                            plainText,
                            styles,
                            paraStart,
                            paraEnd,
                            afterBreak,
                            paraIsRtl,
                            baseFontSize,
                            baseAscender,
                            baseLineHeight,
                            yCursor,
                            tempGlyphs);

                        block.Lines.Add(singleLine);
                        if (singleLine.Width > maxWidth) maxWidth = singleLine.Width;
                        yCursor += singleLine.Height;
                    }
                    else
                    {
                        float effectiveWrapWidth = wrapMargin > 0f && wrapWidth > 24f
                            ? Math.Max(8f, wrapWidth - wrapMargin)
                            : wrapWidth;

                        int lineStart = paraStart;
                        while (lineStart < paraEnd)
                        {
                            FindNextWrappedSlice(
                                plainText,
                                paraStart,
                                paraEnd,
                                lineStart,
                                effectiveWrapWidth,
                                scratchAdvances,
                                out int contentEnd,
                                out int nextStart);

                            bool isLastWrappedLineOfPara = nextStart >= paraEnd;
                            int lineNextLogical = isLastWrappedLineOfPara ? afterBreak : nextStart;

                            RtlLayoutLine line = BuildSingleVisualLine(
                                shaper,
                                plainText,
                                styles,
                                lineStart,
                                contentEnd,
                                lineNextLogical,
                                paraIsRtl,
                                baseFontSize,
                                baseAscender,
                                baseLineHeight,
                                yCursor,
                                tempGlyphs);

                            block.Lines.Add(line);
                            if (line.Width > maxWidth) maxWidth = line.Width;
                            yCursor += line.Height;
                            lineStart = nextStart;
                        }
                    }
                }

                if (!hasNewline)
                    break;
                pos = afterBreak;
            }

            block.Width = maxWidth;
            block.Height = yCursor > 0f ? yCursor : baseLineHeight;
            return block;
        }

        private static bool ResolveParagraphIsRtl(string plainText, int start, int length, int baseDirOverride)
        {
            if (baseDirOverride == 1)
                return true;
            if (baseDirOverride == 0)
                return false;
            if (length <= 0)
                return false;

            return Uax9Bidi.IsRtlParagraph(plainText.Substring(start, length), skipRichTags: false);
        }

        private static void MeasureParagraphAdvancesWithStyles(
            IRtlGlyphShaper shaper,
            string plainText,
            ResolvedTextStyle[] styles,
            int paraStart,
            int paraLen,
            float baseFontSize,
            int paraDirOverride,
            float[] advancesOut)
        {
            Array.Clear(advancesOut, 0, paraLen);

            int segStart = 0;
            float segSize = styles.Length > paraStart ? styles[paraStart].FontSize : baseFontSize;

            for (int i = 1; i <= paraLen; i++)
            {
                bool boundary = i == paraLen || Math.Abs(styles[paraStart + i].FontSize - segSize) > 0.05f;
                if (!boundary)
                    continue;

                int segLen = i - segStart;
                var segAdvances = new float[segLen];
                shaper.MeasureClusterAdvances(plainText, paraStart + segStart, segLen, segSize, paraDirOverride, segAdvances, out _);
                Array.Copy(segAdvances, 0, advancesOut, segStart, segLen);

                if (i < paraLen)
                {
                    segStart = i;
                    segSize = styles[paraStart + i].FontSize;
                }
            }
        }

        private static void FindNextWrappedSlice(
            string plainText,
            int paraStart,
            int paraEnd,
            int lineStart,
            float wrapWidth,
            float[] paraAdvances,
            out int contentEnd,
            out int nextStart)
        {
            float accumWidth = 0f;
            int lastBreakContentEnd = -1;
            int lastBreakNextStart = -1;
            int lastClusterFitEnd = lineStart;

            for (int i = lineStart; i < paraEnd; i++)
            {
                char ch = plainText[i];
                float adv = paraAdvances[i - paraStart];

                bool isWhitespace = ch == ' ' || ch == '\t';
                float nextWidth = accumWidth + adv;

                if (nextWidth > wrapWidth + WrapEpsilon && i > lineStart && !isWhitespace)
                {
                    if (lastBreakContentEnd > lineStart)
                    {
                        contentEnd = lastBreakContentEnd;
                        nextStart = lastBreakNextStart;
                        return;
                    }

                    int breakPos = Math.Max(lineStart + 1, lastClusterFitEnd);
                    // Do not break cleanly mid-surrogate or before combining mark
                    while (breakPos < paraEnd && (char.IsLowSurrogate(plainText[breakPos]) || PersianShaper.IsTransparentMark(plainText[breakPos])))
                        breakPos++;

                    contentEnd = breakPos;
                    nextStart = breakPos;
                    return;
                }

                accumWidth = nextWidth;
                lastClusterFitEnd = i + 1;

                if (isWhitespace)
                {
                    // Walk contiguous spaces at break opportunity cleanly
                    int wsEnd = i;
                    while (wsEnd > lineStart && (plainText[wsEnd - 1] == ' ' || plainText[wsEnd - 1] == '\t'))
                        wsEnd--;

                    int afterWs = i + 1;
                    while (afterWs < paraEnd && (plainText[afterWs] == ' ' || plainText[afterWs] == '\t'))
                    {
                        accumWidth += paraAdvances[afterWs - paraStart];
                        afterWs++;
                    }

                    lastBreakContentEnd = wsEnd > lineStart ? wsEnd : i;
                    lastBreakNextStart = afterWs;
                    i = afterWs - 1;
                }
                else if (ch == '-' && accumWidth <= wrapWidth + WrapEpsilon && i + 1 < paraEnd)
                {
                    lastBreakContentEnd = i + 1;
                    lastBreakNextStart = i + 1;
                }
            }

            contentEnd = paraEnd;
            nextStart = paraEnd;
        }

        private static RtlLayoutLine BuildSingleVisualLine(
            IRtlGlyphShaper shaper,
            string plainText,
            ResolvedTextStyle[] styles,
            int lineStart,
            int contentEnd,
            int nextLogicalStart,
            bool paraIsRtl,
            float baseFontSize,
            float baseAscender,
            float baseLineHeight,
            float topY,
            List<RtlShapedRunGlyph> tempGlyphs)
        {
            var line = new RtlLayoutLine
            {
                LogicalStart = lineStart,
                ContentLogicalEnd = contentEnd,
                NextLogicalStart = nextLogicalStart,
                TopY = topY,
                Ascender = baseAscender,
                Height = baseLineHeight,
                BaseIsRtl = paraIsRtl
            };

            int len = contentEnd - lineStart;
            if (len <= 0)
            {
                line.Width = 0f;
                return line;
            }

            // Compute line height & max ascender across any inline <size> changes
            float maxAscender = baseAscender;
            float maxLineHeight = baseLineHeight;
            bool hasMixedSizes = false;
            float firstSize = styles[lineStart].FontSize;
            for (int i = lineStart; i < contentEnd; i++)
            {
                float s = styles[i].FontSize;
                if (Math.Abs(s - firstSize) > 0.05f)
                {
                    hasMixedSizes = true;
                    shaper.GetFontMetrics(s, out float asc, out _, out float lh);
                    if (asc > maxAscender) maxAscender = asc;
                    if (lh > maxLineHeight) maxLineHeight = lh;
                }
            }

            if (Math.Abs(firstSize - baseFontSize) > 0.05f)
            {
                shaper.GetFontMetrics(firstSize, out float asc, out _, out float lh);
                if (asc > maxAscender) maxAscender = asc;
                if (lh > maxLineHeight) maxLineHeight = lh;
            }

            line.Ascender = maxAscender;
            line.Height = maxLineHeight;

            if (!hasMixedSizes)
            {
                tempGlyphs.Clear();
                shaper.ShapeVisualLine(plainText, lineStart, len, firstSize, paraIsRtl ? 1 : 0, tempGlyphs, out float adv, out _);
                EmitSegmentGlyphs(line, plainText, styles, lineStart, len, firstSize, maxAscender, 0f, tempGlyphs, adv);
                line.Width = adv;
                return line;
            }

            // Mixed inline <size=N>: partition by FontSize without breaking <color>/<b>/<i> shaping,
            // then arrange segments visually in paragraph base direction.
            var segments = new List<(int start, int length, float size, List<RtlShapedRunGlyph> glyphs, float width)>(4);
            int segStart = lineStart;
            float curSize = firstSize;
            for (int i = lineStart + 1; i <= contentEnd; i++)
            {
                if (i == contentEnd || Math.Abs(styles[i].FontSize - curSize) > 0.05f)
                {
                    var segGlyphs = new List<RtlShapedRunGlyph>(i - segStart + 4);
                    shaper.ShapeVisualLine(plainText, segStart, i - segStart, curSize, paraIsRtl ? 1 : 0, segGlyphs, out float segAdv, out _);
                    segments.Add((segStart, i - segStart, curSize, segGlyphs, segAdv));

                    if (i < contentEnd)
                    {
                        segStart = i;
                        curSize = styles[i].FontSize;
                    }
                }
            }

            float cursorX = 0f;
            if (paraIsRtl)
            {
                for (int s = segments.Count - 1; s >= 0; s--)
                {
                    var seg = segments[s];
                    EmitSegmentGlyphs(line, plainText, styles, seg.start, seg.length, seg.size, maxAscender, cursorX, seg.glyphs, seg.width);
                    cursorX += seg.width;
                }
            }
            else
            {
                for (int s = 0; s < segments.Count; s++)
                {
                    var seg = segments[s];
                    EmitSegmentGlyphs(line, plainText, styles, seg.start, seg.length, seg.size, maxAscender, cursorX, seg.glyphs, seg.width);
                    cursorX += seg.width;
                }
            }

            line.Width = cursorX;
            return line;
        }

        private static void EmitSegmentGlyphs(
            RtlLayoutLine line,
            string plainText,
            ResolvedTextStyle[] styles,
            int segStart,
            int segLength,
            float fontSize,
            float baselineY,
            float startX,
            List<RtlShapedRunGlyph> shaped,
            float segmentAdvance)
        {
            if (shaped.Count == 0)
                return;

            // Collect sorted unique cluster offsets inside this segment so each cluster has an exact [LogicalStart..LogicalEnd)
            var uniqueClusters = new List<int>(shaped.Count);
            for (int i = 0; i < shaped.Count; i++)
            {
                int absIdx = segStart + ClampOffset(shaped[i].Cluster, 0, Math.Max(0, segLength - 1));
                if (!uniqueClusters.Contains(absIdx))
                    uniqueClusters.Add(absIdx);
            }
            uniqueClusters.Sort();

            float cursorX = startX;
            int g = 0;
            while (g < shaped.Count)
            {
                int localCluster = ClampOffset(shaped[g].Cluster, 0, Math.Max(0, segLength - 1));
                int absLogical = segStart + localCluster;
                bool isRtl = shaped[g].IsRtl;

                float clusterStartX = cursorX;
                float clusterAdvance = 0f;

                while (g < shaped.Count && ClampOffset(shaped[g].Cluster, 0, Math.Max(0, segLength - 1)) == localCluster)
                {
                    RtlShapedRunGlyph sg = shaped[g];
                    ResolvedTextStyle st = absLogical < styles.Length ? styles[absLogical] : default;

                    line.Glyphs.Add(new RtlLayoutGlyph(
                        sg.GlyphId,
                        sg.Codepoint,
                        fontSize,
                        cursorX,
                        baselineY,
                        sg.XOffset,
                        sg.YOffset,
                        sg.XAdvance,
                        absLogical,
                        sg.IsRtl,
                        st));

                    cursorX += sg.XAdvance;
                    clusterAdvance += sg.XAdvance;
                    g++;
                }

                int nextClusterEnd = FindNextClusterBoundary(uniqueClusters, absLogical, segStart + segLength);
                line.Clusters.Add(new RtlClusterSpan(absLogical, nextClusterEnd, clusterStartX, clusterStartX + clusterAdvance, isRtl));
            }
        }

        private static int FindNextClusterBoundary(List<int> sortedStarts, int current, int segmentEnd)
        {
            int idx = sortedStarts.BinarySearch(current);
            if (idx >= 0 && idx + 1 < sortedStarts.Count)
                return sortedStarts[idx + 1];
            return segmentEnd;
        }

        private static int ClampOffset(int val, int min, int max)
        {
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }
    }
}
