using RTL_Persian.TextRendering;
using Xunit;

namespace RTL_Persian.Tests
{
    public class RtlClipGeometryTests
    {
        [Fact]
        public void GroupAndScrollViewNesting_ComputesExactLocalVisibleRight()
        {
            var clip = new RtlClipGeometry();
            Assert.False(clip.TryGetLocalVisibleRight(out _));

            // Window group at x=100, width=300 => local visible [0, 300]
            clip.PushGroup(100f, 300f);
            Assert.True(clip.TryGetLocalVisibleRight(out float r1));
            Assert.Equal(300f, r1);

            // Nested group pushed at x=80 with width=250 overflows parent right (80+250=330 > 300)
            clip.PushGroup(80f, 250f);
            Assert.True(clip.TryGetLocalVisibleRight(out float r2));
            Assert.Equal(220f, r2); // 300 - 80

            clip.Pop();
            Assert.True(clip.TryGetLocalVisibleRight(out float back));
            Assert.Equal(300f, back);

            // ScrollView inside outer group [0, 300]:
            // GUI.BeginScrollViewImpl(position=(20,10,184,200), scroll=(60,0), view=(0,0,500,500))
            // passes clipX=20, clipWidth=184, contentOffsetX = 20 - 60 - 0 = -40
            clip.PushScrollView(20f, 184f, 20f - 60f);
            Assert.True(clip.TryGetLocalVisibleRight(out float scrollRight));
            Assert.Equal(244f, scrollRight); // scrollPos.x(60) + viewportWidth(184)

            clip.Pop();
            clip.Pop();
            Assert.Equal(0, clip.Depth);
        }

        [Fact]
        public void ClampRightAlignedWidth_EnforcesThresholdsAndGap()
        {
            // Normal fit: unchanged
            Assert.Equal(180f, RtlClipGeometry.ClampRightAlignedWidth(10f, 180f, 200f));

            // Moderate overflow (210 > 200): pulled back to visibleRight - clipGap(2) - rectX(10) = 188
            Assert.Equal(188f, RtlClipGeometry.ClampRightAlignedWidth(10f, 200f, 200f));

            // Extreme sentinel overflow (> 400f): untouched
            Assert.Equal(999f, RtlClipGeometry.ClampRightAlignedWidth(10f, 999f, 200f));

            // Narrow remnant (< 8f): untouched
            Assert.Equal(20f, RtlClipGeometry.ClampRightAlignedWidth(195f, 20f, 200f));
        }

        [Fact]
        public void VerticalClamping_PullsClippedEdgeBackInsideViewport()
        {
            var clip = new RtlClipGeometry();
            clip.PushGroup(10f, 50f, 300f, 200f); // local vertical [0, 200]
            Assert.True(clip.TryGetLocalVisibleVertical(out float vTop, out float vBottom));
            Assert.Equal(0f, vTop);
            Assert.Equal(200f, vBottom);

            // Wrapped block centered at top edge sticks 7px above vTop -> shifted cleanly to 0
            Assert.Equal(0f, RtlClipGeometry.ClampVerticallyIntoView(-7f, 38f, vTop, vBottom));

            // Block near bottom sticks 10px past vBottom -> shifted up by 10px
            Assert.Equal(160f, RtlClipGeometry.ClampVerticallyIntoView(170f, 40f, vTop, vBottom));

            // Scrolled-out block (center <= 0) or huge shift (> 36px) -> untouched
            Assert.Equal(-25f, RtlClipGeometry.ClampVerticallyIntoView(-25f, 30f, vTop, vBottom));
            Assert.Equal(-40f, RtlClipGeometry.ClampVerticallyIntoView(-40f, 90f, vTop, vBottom));
        }
    }
}
