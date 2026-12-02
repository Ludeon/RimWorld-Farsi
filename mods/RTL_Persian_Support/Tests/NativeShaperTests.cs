using System;
using System.IO;
using RTL_Persian.TextRendering;
using Xunit;

namespace RTL_Persian.Tests
{
    public class NativeShaperTests
    {
        private static string FindModRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = Path.Combine(dir, "mods", "RTL_Persian_Support", "Vazirmatn.ttf");
                if (File.Exists(candidate))
                    return Path.Combine(dir, "mods", "RTL_Persian_Support");

                string direct = Path.Combine(dir, "Vazirmatn.ttf");
                if (File.Exists(direct))
                    return dir;

                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        [Fact]
        public void NativeShaperInterop_BuildsExpectedRelativePath()
        {
            string rel = NativeShaperInterop.GetRelativeNativePath();
            Assert.Contains("Native", rel, StringComparison.Ordinal);
        }

        [Fact]
        public void NativeShaperInterop_WhenBinaryPresent_ShapesLamAlefZwnjAndMixedBidi()
        {
            string modRoot = FindModRoot();
            if (string.IsNullOrEmpty(modRoot))
                return;

            string nativePath = Path.Combine(modRoot, NativeShaperInterop.GetRelativeNativePath());
            if (!File.Exists(nativePath))
            {
                // Native binary not yet built/downloaded on this host; fallback path stays valid.
                return;
            }

            Assert.True(NativeShaperInterop.TryLoad(modRoot), NativeShaperInterop.LastLoadError);

            byte[] ttf = File.ReadAllBytes(Path.Combine(modRoot, "Vazirmatn.ttf"));
            IntPtr font = NativeShaperInterop.CreateFont(ttf);
            Assert.NotEqual(IntPtr.Zero, font);

            try
            {
                Assert.True(NativeShaperInterop.GetFontMetrics(font, 16f, out float asc, out float desc, out _));
                Assert.True(asc > 0f);
                Assert.True(desc <= 0f);

                RtlGlyphOut[] buf = null;
                const string text = "می‌خواهم لا 123 (IED)";
                Assert.True(NativeShaperInterop.ShapeLine(font, text, 0, text.Length, -1, 16f, ref buf, out int count, out float advX, out bool baseRtl));
                Assert.True(baseRtl);
                Assert.True(count > 0);
                Assert.True(advX > 0f);

                // Lam+Alef must compact into a ligature (fewer glyphs than 2 standalone letters)
                const string lamAlef = "لا";
                Assert.True(NativeShaperInterop.ShapeLine(font, lamAlef, 0, lamAlef.Length, 1, 16f, ref buf, out int laCount, out float laAdv, out _));
                Assert.Equal(1, laCount);
                Assert.True(laAdv > 0f);
            }
            finally
            {
                NativeShaperInterop.DestroyFont(font);
            }
        }

        [Fact]
        public void NativeShaperInterop_VazirmatnCoversPersianAndLatin_ReportsZeroGlyphForMissingUiSymbol()
        {
            string modRoot = FindModRoot();
            if (string.IsNullOrEmpty(modRoot))
                return;

            string nativePath = Path.Combine(modRoot, NativeShaperInterop.GetRelativeNativePath());
            if (!File.Exists(nativePath))
                return;

            Assert.True(NativeShaperInterop.TryLoad(modRoot), NativeShaperInterop.LastLoadError);

            IntPtr vazir = NativeShaperInterop.CreateFont(File.ReadAllBytes(Path.Combine(modRoot, "Vazirmatn.ttf")));
            Assert.NotEqual(IntPtr.Zero, vazir);

            try
            {
                RtlGlyphOut[] buf = null;
                const string latinSample = "RimWorld 1.7 (فارسی)";
                Assert.True(NativeShaperInterop.ShapeLine(vazir, latinSample, 0, latinSample.Length, 1, 14f, ref buf, out int vzCount, out float vzAdv, out _));
                Assert.True(vzAdv > 0f);
                Assert.DoesNotContain(buf[..vzCount], g => g.GlyphId == 0);

                // Exotic symbol outside Vazirmatn reports GlyphId == 0 so NativeFreeTypeAtlas falls back cleanly to Pretendard/Arial.
                const string blockSymbol = "\u2588";
                Assert.True(NativeShaperInterop.ShapeLine(vazir, blockSymbol, 0, blockSymbol.Length, 0, 14f, ref buf, out int symCount, out _, out _));
                Assert.True(symCount > 0);
                Assert.Contains(buf[..symCount], g => g.GlyphId == 0);
            }
            finally
            {
                NativeShaperInterop.DestroyFont(vazir);
            }
        }
    }
}
