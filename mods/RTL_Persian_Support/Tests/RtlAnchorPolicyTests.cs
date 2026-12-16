using RTL_Persian.TextRendering;
using UnityEngine;
using Xunit;

namespace RTL_Persian.Tests
{
    public class RtlAnchorPolicyTests
    {
        [Fact]
        public void ResolveInitialDrawAnchor_InvertsSameRectPairAndSuppressesSecondMirror()
        {
            TextAnchor leftResult = RtlAnchorPolicy.ResolveInitialDrawAnchor(
                TextAnchor.MiddleLeft,
                invertActive: true,
                statRowActive: false,
                out bool suppressLeft);

            TextAnchor rightResult = RtlAnchorPolicy.ResolveInitialDrawAnchor(
                TextAnchor.MiddleRight,
                invertActive: true,
                statRowActive: false,
                out bool suppressRight);

            Assert.Equal(TextAnchor.MiddleRight, leftResult);
            Assert.True(suppressLeft);
            Assert.Equal(TextAnchor.MiddleLeft, rightResult);
            Assert.True(suppressRight);
        }

        [Fact]
        public void ResolveInitialDrawAnchor_DoesNotInvertWhenInactiveOrInsideStatRow()
        {
            TextAnchor inactive = RtlAnchorPolicy.ResolveInitialDrawAnchor(
                TextAnchor.MiddleRight,
                invertActive: false,
                statRowActive: false,
                out bool suppressInactive);

            TextAnchor inStatRow = RtlAnchorPolicy.ResolveInitialDrawAnchor(
                TextAnchor.MiddleRight,
                invertActive: true,
                statRowActive: true,
                out bool suppressStatRow);

            Assert.Equal(TextAnchor.MiddleRight, inactive);
            Assert.False(suppressInactive);
            Assert.Equal(TextAnchor.MiddleRight, inStatRow);
            Assert.False(suppressStatRow);
        }

        [Fact]
        public void MirrorLeftAnchorToRight_LeavesCenterAndRightAnchorsUntouched()
        {
            Assert.Equal(TextAnchor.UpperRight, RtlAnchorPolicy.MirrorLeftAnchorToRight(TextAnchor.UpperLeft));
            Assert.Equal(TextAnchor.MiddleCenter, RtlAnchorPolicy.MirrorLeftAnchorToRight(TextAnchor.MiddleCenter));
            Assert.Equal(TextAnchor.MiddleRight, RtlAnchorPolicy.MirrorLeftAnchorToRight(TextAnchor.MiddleRight));
        }
    }
}
