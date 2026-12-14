using System;
using System.Collections.Generic;
using RTL_Persian.TextRendering;
using Xunit;

namespace RTL_Persian.Tests
{
    public class RtlDiagnosticsTests
    {
        private sealed class MonospaceShaper : IRtlGlyphShaper
        {
            private const float CharWidth = 10f;

            public void GetFontMetrics(float pixelSize, out float ascender, out float descender, out float lineHeight)
            {
                ascender = 12f;
                descender = -3f;
                lineHeight = 18f;
            }

            public void MeasureClusterAdvances(
                string text,
                int start,
                int length,
                float pixelSize,
                int baseDirOverride,
                float[] advancesOut,
                out bool baseIsRtl)
            {
                baseIsRtl = true;
                for (int i = 0; i < length; i++)
                    advancesOut[i] = CharWidth;
            }

            public bool ShapeVisualLine(
                string text,
                int start,
                int length,
                float pixelSize,
                int baseDirOverride,
                List<RtlShapedRunGlyph> outGlyphs,
                out float totalAdvance,
                out bool baseIsRtl)
            {
                outGlyphs.Clear();
                baseIsRtl = true;
                totalAdvance = length * CharWidth;
                return true;
            }
        }

        [Fact]
        public void TryClaimHiddenLineReport_DeduplicatesAndTargetsOnlySingleLineClippedBoxes()
        {
            var diag = new RtlDiagnostics();

            // Multi-line box (height >= 1.45 * lineHeight): not clipped
            Assert.False(diag.TryClaimHiddenLineReport("متن نمونه", 1, 120f, 36f, 18f, 2));

            // 1-line text in 1-line box: not clipped
            Assert.False(diag.TryClaimHiddenLineReport("متن نمونه", 1, 120f, 22f, 18f, 1));

            // 2-line wrapped text inside 1-line box: reported once, deduplicated afterward
            Assert.True(diag.TryClaimHiddenLineReport("متن بلند نمونه", 1, 120f, 22f, 18f, 2));
            Assert.False(diag.TryClaimHiddenLineReport("متن بلند نمونه", 1, 120f, 22f, 18f, 2));

            // Clearing resets deduplication
            diag.Clear();
            Assert.True(diag.TryClaimHiddenLineReport("متن بلند نمونه", 1, 120f, 22f, 18f, 2));
        }

        [Fact]
        public void WrapMargin_PreservesFittedSingleLineViaFitSlack_AndWrapsOverflowsEarlier()
        {
            var shaper = new MonospaceShaper();

            // "سلام علی" = 8 chars * 10px = 80px. Box is 80px with wrapMargin = 10px:
            // FitSlack (1px) keeps it on 1 line instead of wrapping at 70px.
            RtlLayoutBlock fitted = RtlTextLayoutEngine.BuildLayout(
                shaper, "سلام علی", 14f, 255, 255, 255, 255,
                wrapWidth: 80f, richText: false, baseDirOverride: 1, wrapMargin: 10f);
            Assert.Single(fitted.Lines);

            // Longer phrase: "سلام دنیا بزرگ" = 14 chars * 10px = 140px.
            // With wrapWidth=100, wrapMargin=0 -> fits "سلام دنیا " (100px) on line 1? Check wrapMargin=12 splits earlier.
            RtlLayoutBlock noMargin = RtlTextLayoutEngine.BuildLayout(
                shaper, "سلام علی دنیا", 14f, 255, 255, 255, 255,
                wrapWidth: 85f, richText: false, baseDirOverride: 1, wrapMargin: 0f);
            RtlLayoutBlock withMargin = RtlTextLayoutEngine.BuildLayout(
                shaper, "سلام علی دنیا", 14f, 255, 255, 255, 255,
                wrapWidth: 85f, richText: false, baseDirOverride: 1, wrapMargin: 12f);

            // "سلام علی" (80px) fits in 85px, but exceeds 85 - 12 = 73px -> wraps onto an extra line
            Assert.Equal(2, noMargin.Lines.Count);
            Assert.Equal(3, withMargin.Lines.Count);
        }
    }
}
