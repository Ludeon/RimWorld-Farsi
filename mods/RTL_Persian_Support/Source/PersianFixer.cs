using RTL_Persian.TextRendering;
using UnityEngine;

namespace RTL_Persian
{
    /// <summary>
    /// Public facade over the active <see cref="IRtlTextBackend"/>.
    /// Preserves API compatibility while eliminating legacy \u200B sentinels and global regex state.
    /// </summary>
    public static class PersianFixer
    {
        public static void ClearCache()
        {
            RtlBackends.Active?.ClearCaches();
        }

        public static string Fix(string text)
        {
            return RtlBackends.Active.ShapeSingleLine(text, parseRichText: true);
        }

        public static string FixNoMarker(string text)
        {
            return RtlBackends.Active.ShapeSingleLine(text, parseRichText: true);
        }

        public static string FixForWidth(string text, float width, GUIStyle style, float height = -1f)
        {
            float fontSize = style != null && style.fontSize > 0 ? style.fontSize : 14f;
            return RtlBackends.Active.ShapeForWidth(text, width, fontSize, parseRichText: true);
        }
    }
}
