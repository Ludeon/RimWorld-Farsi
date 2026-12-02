using System;
using System.Collections.Generic;
using RTL_Persian.TextRendering;
using Xunit;

namespace RTL_Persian.Tests
{
    public class RtlTextLayoutTests
    {
        private sealed class FixedWidthTestShaper : IRtlGlyphShaper
        {
            private readonly float _charAdvanceFactor;

            public FixedWidthTestShaper(float charAdvanceFactor = 0.6f)
            {
                _charAdvanceFactor = charAdvanceFactor;
            }

            public void GetFontMetrics(float pixelSize, out float ascender, out float descender, out float lineHeight)
            {
                ascender = pixelSize * 0.8f;
                descender = -pixelSize * 0.2f;
                lineHeight = pixelSize * 1.25f;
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
                baseIsRtl = baseDirOverride >= 0
                    ? baseDirOverride == 1
                    : Uax9Bidi.IsRtlParagraph(text.Substring(start, length), skipRichTags: false);

                for (int i = 0; i < length; i++)
                {
                    char c = text[start + i];
                    advancesOut[i] = PersianShaper.IsTransparentMark(c) ? 0f : pixelSize * _charAdvanceFactor;
                }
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
                totalAdvance = 0f;

                string slice = text.Substring(start, length);
                baseIsRtl = baseDirOverride >= 0
                    ? baseDirOverride == 1
                    : Uax9Bidi.IsRtlParagraph(slice, skipRichTags: false);

                string shaped = PersianShaper.Shape(slice, out int[] shapedToPlain);
                string visual = Uax9Bidi.ReorderLogicalToVisual(shaped, out int[] visualToShaped);

                float adv = pixelSize * _charAdvanceFactor;
                for (int v = 0; v < visual.Length; v++)
                {
                    int sIdx = visualToShaped != null && v < visualToShaped.Length ? visualToShaped[v] : v;
                    int plainIdx = shapedToPlain != null && sIdx < shapedToPlain.Length
                        ? Math.Max(0, Math.Min(shapedToPlain[sIdx], length - 1))
                        : v;

                    float gAdv = PersianShaper.IsTransparentMark(visual[v]) ? 0f : adv;
                    bool isRtl = baseIsRtl;
                    if (visual[v] >= 'A' && visual[v] <= 'Z' || (visual[v] >= 'a' && visual[v] <= 'z') || (visual[v] >= '0' && visual[v] <= '9'))
                        isRtl = false;

                    outGlyphs.Add(new RtlShapedRunGlyph
                    {
                        GlyphId = 0,
                        Codepoint = visual[v],
                        Cluster = plainIdx,
                        XOffset = 0f,
                        YOffset = 0f,
                        XAdvance = gAdv,
                        IsRtl = isRtl
                    });
                    totalAdvance += gAdv;
                }

                return true;
            }
        }

        [Fact]
        public void RichTextTokenizer_ParseStyled_ResolvesNestedColorSizeBoldItalicCorrectly()
        {
            const string input = "<color=#FF0000><b>سلام</b> <size=20><i>دنیا</i></size></color>";
            RichTextTokenizer.ParseStyled(input, true, 14f, 255, 255, 255, 200, out string plain, out ResolvedTextStyle[] styles);

            Assert.Equal("سلام دنیا", plain);
            Assert.Equal(plain.Length, styles.Length);

            // 'س' inside <b> and <color=#FF0000>
            Assert.True(styles[0].HasExplicitColor);
            Assert.Equal(255, styles[0].R);
            Assert.Equal(0, styles[0].G);
            Assert.Equal(200, styles[0].A);
            Assert.True(styles[0].IsBold);
            Assert.False(styles[0].IsItalic);
            Assert.Equal(14f, styles[0].FontSize);

            // ' ' outside <b>, still inside <color>
            Assert.False(styles[4].IsBold);
            Assert.Equal(255, styles[4].R);

            // 'د' inside <size=20> and <i>
            Assert.Equal(20f, styles[5].FontSize);
            Assert.True(styles[5].IsItalic);
            Assert.False(styles[5].IsBold);
            Assert.Equal(255, styles[5].R);
        }

        [Fact]
        public void RtlTextLayoutEngine_WordWrapRetainsAllLogicalIndicesAndRightToLeftDirection()
        {
            var shaper = new FixedWidthTestShaper(0.5f); // 10f size -> 5f per char
            const string text = "سلام دنیا خوبی";
            RtlLayoutBlock block = RtlTextLayoutEngine.BuildLayout(shaper, text, 10f, 255, 255, 255, 255, wrapWidth: 48f, richText: false);

            Assert.True(block.AnyRtlParagraph);
            Assert.True(block.Lines.Count >= 2);
            Assert.Equal(0, block.Lines[0].LogicalStart);
            Assert.Equal(text.Length, block.Lines[^1].ContentLogicalEnd);

            // Cursor at index 0 of an RTL line sits at the RIGHT visual edge (x == line.Width)
            block.GetCursorPos(0, out float x0, out float y0, out float lh0);
            Assert.Equal(block.Lines[0].Width, x0, precision: 2);
            Assert.Equal(0f, y0, precision: 2);
            Assert.True(lh0 > 0f);

            // Hitting left edge of RTL line 0 picks its ContentLogicalEnd
            int hitLeft = block.HitTest(0.1f, y0 + lh0 * 0.5f);
            Assert.Equal(block.Lines[0].ContentLogicalEnd, hitLeft);

            // Hitting right edge of RTL line 0 picks index 0
            int hitRight = block.HitTest(block.Lines[0].Width - 0.1f, y0 + lh0 * 0.5f);
            Assert.Equal(0, hitRight);
        }

        [Fact]
        public void RtlTextLayoutEngine_BidiSelectionAcrossMixedPersianLatin_EmitsValidRects()
        {
            var shaper = new FixedWidthTestShaper(0.5f);
            const string text = "سلام ABC دنیا";
            RtlLayoutBlock block = RtlTextLayoutEngine.BuildLayout(shaper, text, 10f, 255, 255, 255, 255, wrapWidth: -1f, richText: false);

            Assert.Single(block.Lines);
            var rects = new List<RtlSelectionRect>();

            // Select spanning Persian "سلام" + space + half of "ABC" -> logically [2..7)
            block.GetSelectionRects(2, 7, rects);
            Assert.NotEmpty(rects);
            Assert.All(rects, r =>
            {
                Assert.True(r.Width > 0f);
                Assert.True(r.Height > 0f);
            });
        }
    }
}
