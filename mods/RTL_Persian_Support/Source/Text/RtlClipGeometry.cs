using System;
using System.Collections.Generic;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Tracks Waylith GUI group and scroll-view clipping bounds in current local drawing coordinates
    /// and clamps right-aligned RTL label rectangles so opening words stay inside visible panes.
    /// </summary>
    public sealed class RtlClipGeometry
    {
        public const float DefaultClipGap = 2f;
        public const float DefaultMaxOverflow = 400f;
        public const float DefaultMinWidth = 8f;
        public const float DefaultMaxVerticalShift = 36f;

        private struct Frame
        {
            public float GuiLeft;
            public float GuiRight;
            public float OffsetX;
            public float GuiTop;
            public float GuiBottom;
            public float OffsetY;
        }

        private readonly List<Frame> _frames = new List<Frame>(8);

        public int Depth => _frames.Count;

        public void Clear() => _frames.Clear();

        public void PushGroup(float x, float width)
        {
            PushViewport(x, 0f, width, float.PositiveInfinity, x, 0f);
        }

        public void PushGroup(float x, float y, float width, float height)
        {
            PushViewport(x, y, width, height, x, y);
        }

        public void PushScrollView(float clipX, float clipWidth, float contentOffsetX)
        {
            PushViewport(clipX, 0f, clipWidth, float.PositiveInfinity, contentOffsetX, 0f);
        }

        public void PushScrollView(float clipX, float clipY, float clipWidth, float clipHeight, float contentOffsetX, float contentOffsetY)
        {
            PushViewport(clipX, clipY, clipWidth, clipHeight, contentOffsetX, contentOffsetY);
        }

        public void PushViewport(float clipX, float clipWidth, float contentShiftX)
        {
            PushViewport(clipX, 0f, clipWidth, float.PositiveInfinity, contentShiftX, 0f);
        }

        public void PushViewport(float clipX, float clipY, float clipWidth, float clipHeight, float contentShiftX, float contentShiftY)
        {
            float parentGuiLeft = float.NegativeInfinity;
            float parentGuiRight = float.PositiveInfinity;
            float parentOffsetX = 0f;
            float parentGuiTop = float.NegativeInfinity;
            float parentGuiBottom = float.PositiveInfinity;
            float parentOffsetY = 0f;

            if (_frames.Count > 0)
            {
                Frame parent = _frames[_frames.Count - 1];
                parentGuiLeft = parent.GuiLeft;
                parentGuiRight = parent.GuiRight;
                parentOffsetX = parent.OffsetX;
                parentGuiTop = parent.GuiTop;
                parentGuiBottom = parent.GuiBottom;
                parentOffsetY = parent.OffsetY;
            }

            float clipGuiLeft = parentOffsetX + clipX;
            float clipGuiRight = parentOffsetX + clipX + Math.Max(0f, clipWidth);
            float clipGuiTop = parentOffsetY + clipY;
            float clipGuiBottom = float.IsPositiveInfinity(clipHeight)
                ? float.PositiveInfinity
                : parentOffsetY + clipY + Math.Max(0f, clipHeight);

            _frames.Add(new Frame
            {
                GuiLeft = Math.Max(parentGuiLeft, clipGuiLeft),
                GuiRight = Math.Min(parentGuiRight, clipGuiRight),
                OffsetX = parentOffsetX + contentShiftX,
                GuiTop = Math.Max(parentGuiTop, clipGuiTop),
                GuiBottom = Math.Min(parentGuiBottom, clipGuiBottom),
                OffsetY = parentOffsetY + contentShiftY
            });
        }

        public void Pop()
        {
            if (_frames.Count > 0)
                _frames.RemoveAt(_frames.Count - 1);
        }

        public bool TryGetLocalVisibleRight(out float visibleRight)
        {
            if (_frames.Count == 0)
            {
                visibleRight = float.PositiveInfinity;
                return false;
            }

            Frame top = _frames[_frames.Count - 1];
            visibleRight = top.GuiRight - top.OffsetX;
            return !float.IsInfinity(visibleRight) && !float.IsNaN(visibleRight);
        }

        public bool TryGetLocalVisibleVertical(out float visibleTop, out float visibleBottom)
        {
            if (_frames.Count == 0)
            {
                visibleTop = float.NegativeInfinity;
                visibleBottom = float.PositiveInfinity;
                return false;
            }

            Frame top = _frames[_frames.Count - 1];
            visibleTop = top.GuiTop - top.OffsetY;
            visibleBottom = top.GuiBottom - top.OffsetY;
            return !float.IsInfinity(visibleTop)
                && !float.IsInfinity(visibleBottom)
                && !float.IsNaN(visibleTop)
                && !float.IsNaN(visibleBottom);
        }

        /// <summary>
        /// Pulls <paramref name="rectY"/> slightly into [<paramref name="visibleTop"/>, <paramref name="visibleBottom"/>]
        /// when a label's center is still visible and its overflow is at most <paramref name="maxShift"/> pixels.
        /// Rows scrolled out of sight or taller than the viewport are left untouched.
        /// </summary>
        public static float ClampVerticallyIntoView(
            float rectY,
            float rectHeight,
            float visibleTop,
            float visibleBottom,
            float maxShift = DefaultMaxVerticalShift)
        {
            if (float.IsInfinity(visibleTop) || float.IsInfinity(visibleBottom) || float.IsNaN(visibleTop) || float.IsNaN(visibleBottom))
                return rectY;

            float visibleHeight = visibleBottom - visibleTop;
            if (visibleHeight <= 0f || rectHeight <= 0f || rectHeight > visibleHeight)
                return rectY;

            float centre = rectY + rectHeight * 0.5f;
            if (centre <= visibleTop || centre >= visibleBottom)
                return rectY;

            float shift = 0f;
            float yMax = rectY + rectHeight;
            if (rectY < visibleTop)
                shift = visibleTop - rectY;
            else if (yMax > visibleBottom)
                shift = visibleBottom - yMax;

            if (Math.Abs(shift) < 0.001f || Math.Abs(shift) > maxShift)
                return rectY;

            return rectY + shift;
        }

        /// <summary>
        /// Pulls <paramref name="rectWidth"/> inward when its right edge (<paramref name="rectX"/> + width)
        /// extends moderately past <paramref name="visibleRight"/> so right-aligned RTL text is not clipped.
        /// </summary>
        public static float ClampRightAlignedWidth(
            float rectX,
            float rectWidth,
            float visibleRight,
            float clipGap = DefaultClipGap,
            float maxOverflow = DefaultMaxOverflow,
            float minWidth = DefaultMinWidth)
        {
            if (float.IsInfinity(visibleRight) || float.IsNaN(visibleRight) || rectWidth <= 0f)
                return rectWidth;

            float xMax = rectX + rectWidth;
            float overflow = xMax - visibleRight;
            if (overflow <= 0.5f || overflow > maxOverflow)
                return rectWidth;

            float clampedXMax = visibleRight - clipGap;
            float clampedWidth = clampedXMax - rectX;
            if (clampedWidth < minWidth)
                return rectWidth;

            return clampedWidth;
        }
    }
}
