using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ArabicSupport;
using RTL_Persian.TextRendering;
using Xunit;

namespace RTL_Persian.Tests
{
    public class ModCoreTests
    {
        [Fact]
        public void PersianFixer_PureLatinText_RemainsUnchanged()
        {
            const string input = "RimWorld 1.6 (English)";
            Assert.Same(input, PersianFixer.Fix(input));
            Assert.Same(input, PersianFixer.FixNoMarker(input));
        }

        [Fact]
        public void PersianFixer_ShapesWithoutZeroWidthSpaceSentinel_AndIsIdempotent()
        {
            string fixedOnce = PersianFixer.Fix("سلام دنیا");
            Assert.DoesNotContain("\u200B", fixedOnce, StringComparison.Ordinal);
            Assert.Equal(fixedOnce, PersianFixer.Fix(fixedOnce));

            string noMarker = PersianFixer.FixNoMarker("سلام دنیا");
            Assert.Equal(fixedOnce, noMarker);
        }

        [Fact]
        public void PersianFixer_PreShapedEssentialText_PassesThroughUnchanged()
        {
            const string preShaped = "\uFEB3\uFEFC\uFEE1"; // pre-shaped visual forms only
            Assert.Equal(preShaped, PersianFixer.Fix(preShaped));
        }

        [Theory]
        [InlineData("لا", '\uFEFB', '\uFEFC')]
        [InlineData("لآ", '\uFEF5', '\uFEF6')]
        [InlineData("لأ", '\uFEF7', '\uFEF8')]
        [InlineData("لإ", '\uFEF9', '\uFEFA')]
        public void PersianShaper_LamAlefLigatures_UseExactIsolatedAndFinalCodepoints(
            string isolatedPair,
            char expectedIsolated,
            char expectedFinal)
        {
            string shapedIso = PersianShaper.Shape(isolatedPair);
            Assert.Single(shapedIso);
            Assert.Equal(expectedIsolated, shapedIso[0]);

            string joinedPair = "ب" + isolatedPair; // بـ joins after
            string shapedJoined = PersianShaper.Shape(joinedPair);
            Assert.Equal(2, shapedJoined.Length);
            Assert.Equal('\uFE91', shapedJoined[0]); // ب initial
            Assert.Equal(expectedFinal, shapedJoined[1]);
        }

        [Fact]
        public void PersianShaper_ZwnjAndDiacritics_PreservedCleanlyWithoutUnsupportedForms()
        {
            string withZwnj = PersianShaper.Shape("می‌خواهم");
            string withoutZwnj = PersianShaper.Shape("میخواهم");
            Assert.DoesNotContain("\u200C", withZwnj, StringComparison.Ordinal);
            Assert.NotEqual(withoutZwnj, withZwnj);

            string tashkeel = PersianShaper.Shape("مُحَمَّد");
            Assert.Contains('\u064F', tashkeel); // base damma kept, not 0xFE70..0xFE7F
            Assert.Contains('\u0651', tashkeel); // shadda kept, not missing 0xFC60..0xFC62
        }

        [Fact]
        public void PersianShaper_FinalHehWithYeh_AvoidsMissingVazirmatnIsolatedGlyph()
        {
            string standalone = PersianShaper.Shape("ۀ");
            Assert.Equal("\u06C0", standalone);

            string attached = PersianShaper.Shape("خانۀ");
            Assert.Contains('\uFBA5', attached);
        }

        [Theory]
        [InlineData("بمب دست‌ساز (IED)")]
        [InlineData("پیشرفت (91%)")]
        [InlineData("علف (91% رشد کرده)")]
        [InlineData("دما: -5C")]
        public void PersianFixer_PairedBracketsNumbersAndPercentages_PreservesBracketSemantics(string input)
        {
            string output = PersianFixer.FixNoMarker(input);
            Assert.False(string.IsNullOrEmpty(output));
            int openParens = output.Split('(').Length - 1;
            int closeParens = output.Split(')').Length - 1;
            Assert.Equal(openParens, closeParens);
            if (input.Contains("IED", StringComparison.Ordinal))
                Assert.Contains("IED", output, StringComparison.Ordinal);
            if (input.Contains("91%", StringComparison.Ordinal))
                Assert.Contains("91%", output, StringComparison.Ordinal);
            if (input.Contains("-5C", StringComparison.Ordinal))
                Assert.Contains("-5C", output, StringComparison.Ordinal);
        }

        [Fact]
        public void RichTextTokenizer_HandlesNestedTagsAcrossWordBoundaryShaping()
        {
            const string input = "<color=#FF0000><b>هشدار</b>: می<color=#00FF00>‌خوا</color>هم</color>";
            string output = PersianFixer.FixNoMarker(input);

            Assert.DoesNotContain("\u200C", output, StringComparison.Ordinal);
            Assert.Contains("<color=#FF0000>", output, StringComparison.Ordinal);
            Assert.Contains("<color=#00FF00>", output, StringComparison.Ordinal);
            Assert.Contains("<b>", output, StringComparison.Ordinal);
            Assert.Contains("</b>", output, StringComparison.Ordinal);

            // Balanced close tag count must match open tags cleanly
            Assert.Equal(
                output.Split(new[] { "<color=" }, StringSplitOptions.None).Length,
                output.Split(new[] { "</color>" }, StringSplitOptions.None).Length
            );
        }

        [Fact]
        public void ManagedBackend_WrapsLongParagraphWithBalancedNestedRichTags()
        {
            var backend = new ManagedImGuiBackend();
            const string input = "<color=#FFD700>این یک متن بسیار طولانی فارسی برای آزمایش شکست خطوط است</color>";
            string wrapped = backend.ShapeForWidthCustomMeasure(
                input,
                width: 24f,
                parseRichText: true,
                measureSingleLineWidth: s => RichTextTokenizer.StripRichTags(s).Length
            );

            string[] lines = wrapped.Split('\n');
            Assert.True(lines.Length >= 2, $"Expected multiple wrapped lines, got {lines.Length}");
            foreach (string line in lines)
            {
                Assert.Contains("<color=#FFD700>", line, StringComparison.Ordinal);
                Assert.Contains("</color>", line, StringComparison.Ordinal);
                Assert.True(RichTextTokenizer.StripRichTags(line).Length <= 24);
            }
        }

        [Fact]
        public void RichTextTokenizer_TruncateLogicalBalanced_PreservesClosingTags()
        {
            const string input = "<color=#FF0000><b>سلام دنیای بزرگ</b></color>";
            string truncated = RichTextTokenizer.TruncateLogicalBalanced(input, 4, "...");
            Assert.EndsWith("</color>...", truncated, StringComparison.Ordinal);
            Assert.Contains("</b>", truncated, StringComparison.Ordinal);
            Assert.Contains("سلام", truncated, StringComparison.Ordinal);
        }

        [Fact]
        public void Uax9Bidi_IsRtlParagraph_DetectsParagraphDirectionIgnoringTags()
        {
            Assert.True(Uax9Bidi.IsRtlParagraph("<color=#FFF>سلام</color>"));
            Assert.False(Uax9Bidi.IsRtlParagraph("<color=#FFF>RimWorld 1.6</color>"));
            Assert.False(Uax9Bidi.IsRtlParagraph("x5"));
            Assert.False(Uax9Bidi.IsRtlParagraph("0/60"));
        }

        [Fact]
        public void PersianFixer_MultiLine_PreservesTopToBottomOrder()
        {
            string output = PersianFixer.FixNoMarker("اول\nدوم");
            string[] lines = output.Split('\n');
            Assert.Equal(2, lines.Length);
            Assert.Equal(PersianFixer.FixNoMarker("اول"), lines[0]);
            Assert.Equal(PersianFixer.FixNoMarker("دوم"), lines[1]);
        }

        [Fact]
        public void PersianFixer_GluedTimeUnitGetsSpacedCleanly()
        {
            string output = PersianFixer.FixNoMarker("12ساعت");
            Assert.Contains("12", output, StringComparison.Ordinal);
            Assert.Contains(" ", output, StringComparison.Ordinal);
        }

        [Fact]
        public void ArabicFixer_ConsecutiveSpacesAndTashkeelAndThreads_AreSafe()
        {
            Assert.NotNull(ArabicFixer.Fix("hello   world", false));
            string muhammad = ArabicFixer.Fix("مُحَمَّد 1234", true, true, false);
            Assert.Contains("1234", muhammad, StringComparison.Ordinal);

            string expected = ArabicFixer.Fix("بلا لآ لأ لإ می‌خواهم 123");
            Parallel.For(0, 64, _ =>
            {
                Assert.Equal(expected, ArabicFixer.Fix("بلا لآ لأ لإ می‌خواهم 123"));
            });
        }

        [Fact]
        public void PersianFixer_NullOrEmpty_ReturnsGracefully()
        {
            Assert.Null(PersianFixer.Fix(null));
            Assert.Equal(string.Empty, PersianFixer.Fix(string.Empty));
        }

        [Fact]
        public void ProgressiveLookup_MatchesStemAndPreservesQualityOrModifierTail()
        {
            var table = new Dictionary<string, string>
            {
                { "گرز فولادی", "گرزِ فولادی" },
                { "تفنگ", "تفنگِ" },
            };

            string Lookup(string k) => table.TryGetValue(k, out string v) ? v : null;

            Assert.Equal(
                "گرزِ فولادی (عالی)",
                PersianWordLookupHelper.ResolveWithProgressiveTail("گرز فولادی (عالی)", Lookup)
            );
            Assert.Equal(
                "تفنگِ پلاسمایی سبک",
                PersianWordLookupHelper.ResolveWithProgressiveTail("تفنگ پلاسمایی سبک", Lookup)
            );
            Assert.Equal(
                "کلاه‌خودِ (افسانه‌ای)",
                PersianWordLookupHelper.ResolveWithProgressiveTail(
                    "کلاه‌خود (افسانه‌ای)",
                    Lookup,
                    stem => stem + "\u0650"
                )
            );
        }
    }
}
