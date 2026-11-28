using System;
using UnityEngine;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Abstraction over the active RTL shaping, BiDi reordering, line wrapping,
    /// and truncation backend attached to Unity's IMGUI and RimWorld's text seams.
    /// </summary>
    internal interface IRtlTextBackend
    {
        string Name { get; }

        bool IsRtlParagraph(string text, bool parseRichText = true);

        string ShapeSingleLine(string text, bool parseRichText = true);

        string ShapeForStyle(string text, float width, GUIStyle style, float height = -1f);

        string TruncateWithEllipsis(string text, float maxWidth, GUIStyle style, string ellipsis = "...");

        void ClearCaches();
    }

    internal struct CustomDrawPayload
    {
        public bool ShouldRender { get; set; }
        public Rect ScreenRect { get; set; }
        public GUIStyle Style { get; set; }
        public TextAnchor EffectiveAlignment { get; set; }
        public Color BaseTint { get; set; }
        public object PreparedLayout { get; set; }
    }

    /// <summary>
    /// Optional capability implemented by native OpenType / FontEngine renderers to
    /// take over IMGUI text layout, measurement, and Repaint quad drawing directly.
    /// </summary>
    internal interface ICustomImGuiRenderer
    {
        bool TryPrepareCustomDraw(
            GUIStyle style,
            Rect screenRect,
            string logicalText,
            TextAnchor effectiveAlignment,
            bool isHover,
            bool isActive,
            bool on,
            bool hasKeyboardFocus,
            out CustomDrawPayload payload
        );

        void RenderCustomDraw(in CustomDrawPayload payload);

        bool TryCalcSize(GUIStyle style, string logicalText, float constraintWidth, out Vector2 size);

        bool TryCalcHeight(GUIStyle style, string logicalText, float width, out float height);

        bool TryCalcMinMaxWidth(GUIStyle style, string logicalText, out Vector2 minMax);
    }

    internal static class RtlBackends
    {
        public static IRtlTextBackend ManagedFallback { get; } = new ManagedImGuiBackend();

        public static IRtlTextBackend Active { get; set; } = ManagedFallback;
    }
}
