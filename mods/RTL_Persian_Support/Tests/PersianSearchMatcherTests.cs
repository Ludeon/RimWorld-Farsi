using RTL_Persian.TextRendering;
using Xunit;

namespace RTL_Persian.Tests
{
    public class PersianSearchMatcherTests
    {
        [Theory]
        [InlineData("میخواهم", "من می‌خواهم بسازم", true)]
        [InlineData("می‌خواهم", "من میخواهم بسازم", true)]
        [InlineData("دستساز", "بمب دست‌ساز (IED)", true)]
        [InlineData("كيك", "کیک", true)]
        [InlineData("كتاب", "کتابخانه", true)]
        [InlineData("اهن", "آهن خام", true)]
        [InlineData("استعمارگران", "استعمارگر", false)]
        [InlineData("مقاوم چوب", "دیوار چوبی مقاوم", true)]
        [InlineData("12", "۱۲ استعمارگر", true)]
        [InlineData("۱۲", "12 Colonists", true)]
        [InlineData("٠٥", "دما 05 درجه", true)]
        public void Matches_NormalizesZwnjArabicLettersAlefAndDigits(string query, string candidate, bool expected)
        {
            Assert.Equal(expected, PersianSearchMatcher.Matches(query, candidate));
        }

        [Fact]
        public void FoldForSearch_StripsDiacriticsAndUnshapesPresentationForms()
        {
            const string withDiacritics = "سَلامِ گُـرگ\u200Cها";
            Assert.Equal("سلام گرگها", PersianSearchMatcher.FoldForSearch(withDiacritics));

            // Pre-shaped "سلام" (س initial, ل medial + ا = لا final/isolated, م isolated)
            const string preShaped = "\uFEB3\uFEFB\uFEE1";
            Assert.Equal("سلام", PersianSearchMatcher.FoldForSearch(preShaped));

            // Teh marbuta / heh-yeh -> heh & kaf -> Persian keh
            Assert.Equal("خانه", PersianSearchMatcher.FoldForSearch("خانۀ"));
            Assert.Equal("مکتبه", PersianSearchMatcher.FoldForSearch("مكتبة"));
        }

        [Fact]
        public void ContainsSearchableScript_DetectsPersianArabicAndDigits()
        {
            Assert.True(PersianSearchMatcher.ContainsSearchableScript("کیک"));
            Assert.True(PersianSearchMatcher.ContainsSearchableScript("12 عدد ۱۲"));
            Assert.True(PersianSearchMatcher.ContainsSearchableScript("۱۲"));
            Assert.False(PersianSearchMatcher.ContainsSearchableScript("Steel Wall 12"));
            Assert.False(PersianSearchMatcher.ContainsSearchableScript(""));
        }
    }
}
