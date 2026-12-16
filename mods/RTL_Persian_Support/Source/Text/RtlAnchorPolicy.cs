using UnityEngine;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Pure horizontal text-anchor resolution rules for RTL layout mirroring and
    /// same-rect left/right label pairs (e.g. HealthCardUtility.DrawLeftRow).
    /// </summary>
    internal static class RtlAnchorPolicy
    {
        public static TextAnchor ResolveInitialDrawAnchor(
            TextAnchor anchor,
            bool invertActive,
            bool statRowActive,
            out bool suppressMirror)
        {
            if (invertActive && !statRowActive)
            {
                suppressMirror = true;
                return InvertHorizontalAnchor(anchor);
            }

            suppressMirror = false;
            return anchor;
        }

        public static TextAnchor MirrorLeftAnchorToRight(TextAnchor anchor)
        {
            return anchor switch
            {
                TextAnchor.UpperLeft => TextAnchor.UpperRight,
                TextAnchor.MiddleLeft => TextAnchor.MiddleRight,
                TextAnchor.LowerLeft => TextAnchor.LowerRight,
                _ => anchor
            };
        }

        public static TextAnchor InvertHorizontalAnchor(TextAnchor anchor)
        {
            return anchor switch
            {
                TextAnchor.UpperLeft => TextAnchor.UpperRight,
                TextAnchor.MiddleLeft => TextAnchor.MiddleRight,
                TextAnchor.LowerLeft => TextAnchor.LowerRight,
                TextAnchor.UpperRight => TextAnchor.UpperLeft,
                TextAnchor.MiddleRight => TextAnchor.MiddleLeft,
                TextAnchor.LowerRight => TextAnchor.LowerLeft,
                _ => anchor
            };
        }

        public static TextAnchor SetHorizontalAnchor(TextAnchor anchor, int horizontal)
        {
            // horizontal: 0 = Left, 2 = Right; preserves vertical row (Upper/Middle/Lower).
            return anchor switch
            {
                TextAnchor.MiddleLeft or TextAnchor.MiddleCenter or TextAnchor.MiddleRight
                    => horizontal == 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight,
                TextAnchor.LowerLeft or TextAnchor.LowerCenter or TextAnchor.LowerRight
                    => horizontal == 0 ? TextAnchor.LowerLeft : TextAnchor.LowerRight,
                _ => horizontal == 0 ? TextAnchor.UpperLeft : TextAnchor.UpperRight
            };
        }
    }
}
