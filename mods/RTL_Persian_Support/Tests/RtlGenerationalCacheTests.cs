using RTL_Persian.TextRendering;
using Xunit;

namespace RTL_Persian.Tests
{
    public class RtlGenerationalCacheTests
    {
        [Fact]
        public void HotAndColdPromotion_RetainsAccessedEntriesAcrossGenerationSwap()
        {
            // MaxEntries 32 -> generationSize = 16
            var cache = new RtlGenerationalCache<int, string>(32);

            for (int i = 0; i < 16; i++)
                cache.Set(i, $"v{i}");

            // Filling 16 more moves 0..15 into cold and 16..31 into hot
            for (int i = 16; i < 32; i++)
                cache.Set(i, $"v{i}");

            // Accessing key 0 in cold promotes it to hot (swapping 16..31 to cold and dropping unpromoted 1..15)
            Assert.True(cache.TryGetValue(0, out string promotedVal));
            Assert.Equal("v0", promotedVal);

            // Key 0 survived swap and 1..15 were evicted
            Assert.False(cache.TryGetValue(1, out _));
            Assert.True(cache.TryGetValue(0, out _));
            Assert.True(cache.TryGetValue(31, out _));

            cache.Clear();
            Assert.Equal(0, cache.Count);
        }
    }
}
