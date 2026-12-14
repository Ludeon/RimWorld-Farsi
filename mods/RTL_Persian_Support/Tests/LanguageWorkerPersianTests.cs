using System.Collections.Generic;
using Verse;
using Xunit;

namespace RTL_Persian.Tests
{
    public class LanguageWorkerPersianTests
    {
        private readonly LanguageWorker_Persian _worker = new LanguageWorker_Persian();

        [Fact]
        public void Pluralize_KeepsSingularWithExplicitCount_AndAddsZwnjHaWithoutCount()
        {
            Assert.Equal("استعمارگر", _worker.Pluralize("استعمارگر", Gender.None, 5));
            Assert.Equal("استعمارگر", _worker.Pluralize("استعمارگر", Gender.None, 0));
            Assert.Equal("استعمارگر\u200Cها", _worker.Pluralize("استعمارگر", Gender.None, -1));
            Assert.Equal("استعمارگرها", _worker.Pluralize("استعمارگرها", Gender.None, -1));
        }

        [Fact]
        public void Pluralize_RespectsNaturalAnEndingsVsSingularAnNouns()
        {
            // Singular nouns ending in -ان must still pluralize
            Assert.Equal("انسان\u200Cها", _worker.Pluralize("انسان", Gender.None, -1));
            Assert.Equal("آسمان\u200Cها", _worker.Pluralize("آسمان", Gender.None, -1));

            // Words already ending in plural -ان remain unchanged
            Assert.Equal("استعمارگران", _worker.Pluralize("استعمارگران", Gender.None, -1));
        }

        [Fact]
        public void ArticlesAndOrdinals_FollowPersianGrammar()
        {
            Assert.Equal("یک کلنی", _worker.WithIndefiniteArticle("کلنی", Gender.None));
            Assert.Equal("دانیال", _worker.WithIndefiniteArticle("دانیال", Gender.None, name: true));
            Assert.Equal("سنگ", _worker.WithDefiniteArticle("سنگ", Gender.None));

            Assert.Equal("اول", _worker.OrdinalNumber(1));
            Assert.Equal("سوم", _worker.OrdinalNumber(3));
            Assert.Equal("دهم", _worker.OrdinalNumber(10));
            Assert.Equal("15ـم", _worker.OrdinalNumber(15));
        }

        [Fact]
        public void ResolveFunction_EzafehAndPostProcessed_HandleVowelsConsonantsAndArabicVariants()
        {
            Assert.Equal("دانای", _worker.ResolveFunction("ezafeh", new List<string> { "دانا" }, string.Empty));
            Assert.Equal("بامبوی", _worker.ResolveFunction("ezafeh", new List<string> { "بامبو" }, string.Empty));
            Assert.Equal("خانه\u200Cی", _worker.ResolveFunction("ezafeh", new List<string> { "خانه" }, string.Empty));
            Assert.Equal("دیوار\u0650", _worker.ResolveFunction("ezafeh", new List<string> { "دیوار" }, string.Empty));

            Assert.Equal("کیک و چای و موسیقی", _worker.PostProcessed("كيك و چاي و موسيقى"));
        }
    }
}
