using System;
using System.Collections.Generic;
using HarmonyLib;
using RTL_Persian.TextRendering;
using UnityEngine;
using Verse;

namespace RTL_Persian.Patches
{
    /// <summary>
    /// Thread-local scratch GUIContent holder so Unity's shared GUIContent.Temp singleton
    /// and caller GUIContent instances (plus OnTextChanged events) are never mutated in place.
    /// </summary>
    internal static class ImGuiScratchContent
    {
        [ThreadStatic]
        private static GUIContent _scratch;

        public static GUIContent Prepare(GUIContent source, string shapedText)
        {
            if (_scratch == null)
                _scratch = new GUIContent();

            _scratch.text = shapedText;
            _scratch.image = source.image;
            _scratch.tooltip = source.tooltip;
            return _scratch;
        }

        public static void ReleaseImageRef()
        {
            if (_scratch != null)
            {
                _scratch.image = null;
                _scratch.tooltip = null;
            }
        }
    }

    public static class ImGuiHookHelper
    {
        public struct DrawScope
        {
            public bool AlignmentOverridden;
            public bool FontOverridden;
            public GUIStyle Style;
            public TextAnchor OriginalAlignment;
            public Font OriginalFont;
            public int OriginalFontSize;
            public bool ScratchUsed;
            internal CustomDrawPayload CustomPayload;
        }

        public struct MeasureScope
        {
            public bool ScratchUsed;
            public bool FontOverridden;
            public GUIStyle Style;
            public Font OriginalFont;
            public int OriginalFontSize;
        }

        public static void PrepareDraw(
            GUIStyle style,
            Rect rect,
            bool isHover,
            bool isActive,
            bool on,
            bool hasKeyboardFocus,
            ref GUIContent content,
            out DrawScope scope)
        {
            scope = default;
            if (ImGuiTextGuard.IsInsideHook || style == null || content == null)
                return;

            string origText = content.text;
            if (string.IsNullOrEmpty(origText) || !RTL_Support.IsPersianActive())
                return;

            ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
            IRtlTextBackend backend = RtlBackends.Active;

            TextAnchor effectiveAlignment = style.alignment;
            if ((settings == null || settings.enableRTLAlignment)
                && !RTL_Support.suppressAnchorPatch
                && backend.IsRtlParagraph(origText, style.richText))
            {
                TextAnchor flipped = FlipLeftAlignment(style.alignment, RTL_Support.suppressMiddleLeftFlip);
                if (flipped != style.alignment)
                {
                    scope.AlignmentOverridden = true;
                    scope.Style = style;
                    scope.OriginalAlignment = style.alignment;
                    style.alignment = flipped;
                    effectiveAlignment = flipped;
                }
            }

            if ((settings == null || settings.enablePersianFont) && ShouldUseCompactEnglishStyle(style, origText, out Font origEngFont, out int compactSize))
            {
                scope.FontOverridden = true;
                scope.Style = style;
                scope.OriginalFont = style.font;
                scope.OriginalFontSize = style.fontSize;
                style.font = origEngFont;
                style.fontSize = compactSize;
            }

            if (settings != null && !settings.enablePersianFixer)
                return;

            if (backend is ICustomImGuiRenderer custom &&
                custom.TryPrepareCustomDraw(
                    style,
                    rect,
                    origText,
                    effectiveAlignment,
                    isHover,
                    isActive,
                    on,
                    hasKeyboardFocus,
                    out CustomDrawPayload payload))
            {
                scope.CustomPayload = payload;
                content = ImGuiScratchContent.Prepare(content, string.Empty);
                scope.ScratchUsed = true;
                return;
            }

            string shaped = backend.ShapeForStyle(origText, rect.width, style, rect.height);
            if (!ReferenceEquals(shaped, origText))
            {
                content = ImGuiScratchContent.Prepare(content, shaped);
                scope.ScratchUsed = true;
            }
        }

        public static void PostDraw(ref DrawScope scope)
        {
            if (scope.CustomPayload.ShouldRender
                && Event.current != null
                && Event.current.type == EventType.Repaint
                && RtlBackends.Active is ICustomImGuiRenderer custom)
            {
                custom.RenderCustomDraw(in scope.CustomPayload);
            }
        }

        public static void FinishDraw(ref DrawScope scope)
        {
            if (scope.Style != null)
            {
                if (scope.AlignmentOverridden)
                    scope.Style.alignment = scope.OriginalAlignment;
                if (scope.FontOverridden)
                {
                    scope.Style.font = scope.OriginalFont;
                    scope.Style.fontSize = scope.OriginalFontSize;
                }
            }
            if (scope.ScratchUsed)
            {
                ImGuiScratchContent.ReleaseImageRef();
            }
        }

        public static bool TryOverrideCalcSize(GUIStyle style, GUIContent content, float constraintWidth, out Vector2 size)
        {
            size = default;
            if (ImGuiTextGuard.IsInsideHook || style == null || content == null || string.IsNullOrEmpty(content.text))
                return false;
            if (!RTL_Support.IsPersianActive())
                return false;
            ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
            if (settings != null && !settings.enablePersianFixer)
                return false;

            return RtlBackends.Active is ICustomImGuiRenderer custom
                && custom.TryCalcSize(style, content.text, constraintWidth, out size);
        }

        public static bool TryOverrideCalcHeight(GUIStyle style, GUIContent content, float width, out float height)
        {
            height = 0f;
            if (ImGuiTextGuard.IsInsideHook || style == null || content == null || string.IsNullOrEmpty(content.text))
                return false;
            if (!RTL_Support.IsPersianActive())
                return false;
            ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
            if (settings != null && !settings.enablePersianFixer)
                return false;

            return RtlBackends.Active is ICustomImGuiRenderer custom
                && custom.TryCalcHeight(style, content.text, width, out height);
        }

        public static bool TryOverrideCalcMinMaxWidth(GUIStyle style, GUIContent content, out Vector2 minMax)
        {
            minMax = default;
            if (ImGuiTextGuard.IsInsideHook || style == null || content == null || string.IsNullOrEmpty(content.text))
                return false;
            if (!RTL_Support.IsPersianActive())
                return false;
            ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
            if (settings != null && !settings.enablePersianFixer)
                return false;

            return RtlBackends.Active is ICustomImGuiRenderer custom
                && custom.TryCalcMinMaxWidth(style, content.text, out minMax);
        }

        public static MeasureScope PrepareMeasure(GUIStyle style, float width, ref GUIContent content)
        {
            var scope = default(MeasureScope);
            if (ImGuiTextGuard.IsInsideHook || style == null || content == null)
                return scope;

            string origText = content.text;
            if (string.IsNullOrEmpty(origText) || !RTL_Support.IsPersianActive())
                return scope;

            ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
            if ((settings == null || settings.enablePersianFont) && ShouldUseCompactEnglishStyle(style, origText, out Font origEngFont, out int compactSize))
            {
                scope.FontOverridden = true;
                scope.Style = style;
                scope.OriginalFont = style.font;
                scope.OriginalFontSize = style.fontSize;
                style.font = origEngFont;
                style.fontSize = compactSize;
            }

            if (settings != null && !settings.enablePersianFixer)
                return scope;

            IRtlTextBackend backend = RtlBackends.Active;
            string shaped = width > 0f && !float.IsInfinity(width)
                ? backend.ShapeForStyle(origText, width, style)
                : backend.ShapeSingleLine(origText, style.richText);

            if (!ReferenceEquals(shaped, origText))
            {
                content = ImGuiScratchContent.Prepare(content, shaped);
                scope.ScratchUsed = true;
            }
            return scope;
        }

        public static void FinishMeasure(ref MeasureScope scope)
        {
            if (scope.FontOverridden && scope.Style != null)
            {
                scope.Style.font = scope.OriginalFont;
                scope.Style.fontSize = scope.OriginalFontSize;
            }
            if (scope.ScratchUsed)
            {
                ImGuiScratchContent.ReleaseImageRef();
            }
        }

        private static bool ShouldUseCompactEnglishStyle(GUIStyle style, string text, out Font origFont, out int compactSize)
        {
            origFont = null;
            compactSize = style.fontSize;
            if (RTL_Support.PersianFont == null || style.font != RTL_Support.PersianFont || ContainsRtlOrPresentation(text))
                return false;

            Font fallback = RTL_Support.GetOriginalFontForSize(style.fontSize);
            if (fallback == null)
                return false;

            origFont = fallback;
            compactSize = style.fontSize >= 12 ? style.fontSize - 1 : style.fontSize;
            return true;
        }

        internal static bool ContainsRtlOrPresentation(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if ((c >= '\u0600' && c <= '\u06FF')
                    || (c >= '\u0750' && c <= '\u077F')
                    || (c >= '\uFB50' && c <= '\uFEFC')
                    || (c >= '\u0590' && c <= '\u05FF'))
                    return true;
            }
            return false;
        }

        private static TextAnchor FlipLeftAlignment(TextAnchor anchor, bool suppressMiddleLeftFlip)
        {
            switch (anchor)
            {
                case TextAnchor.UpperLeft:
                    return TextAnchor.UpperRight;
                case TextAnchor.MiddleLeft:
                    return suppressMiddleLeftFlip ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
                case TextAnchor.LowerLeft:
                    return TextAnchor.LowerRight;
                default:
                    return anchor;
            }
        }
    }

    [HarmonyPatch(typeof(GUIStyle), "Internal_Draw", new Type[] { typeof(Rect), typeof(GUIContent), typeof(bool), typeof(bool), typeof(bool), typeof(bool) })]
    public static class Patch_GUIStyle_Internal_Draw
    {
        [HarmonyPrefix]
        public static void Prefix(
            GUIStyle __instance,
            Rect screenRect,
            ref GUIContent content,
            bool isHover,
            bool isActive,
            bool on,
            bool hasKeyboardFocus,
            out ImGuiHookHelper.DrawScope __state)
        {
            ImGuiHookHelper.PrepareDraw(__instance, screenRect, isHover, isActive, on, hasKeyboardFocus, ref content, out __state);
        }

        [HarmonyPostfix]
        public static void Postfix(ref ImGuiHookHelper.DrawScope __state)
        {
            ImGuiHookHelper.PostDraw(ref __state);
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, ref ImGuiHookHelper.DrawScope __state)
        {
            ImGuiHookHelper.FinishDraw(ref __state);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(GUIStyle), "Internal_Draw2", new Type[] { typeof(Rect), typeof(GUIContent), typeof(int), typeof(bool) })]
    public static class Patch_GUIStyle_Internal_Draw2
    {
        [HarmonyPrefix]
        public static void Prefix(
            GUIStyle __instance,
            Rect position,
            ref GUIContent content,
            int controlID,
            bool on,
            out ImGuiHookHelper.DrawScope __state)
        {
            bool hover = Event.current != null && position.Contains(Event.current.mousePosition);
            bool active = GUIUtility.hotControl == controlID && controlID != 0;
            bool focus = GUIUtility.keyboardControl == controlID && controlID != 0;
            ImGuiHookHelper.PrepareDraw(__instance, position, hover, active, on, focus, ref content, out __state);
        }

        [HarmonyPostfix]
        public static void Postfix(ref ImGuiHookHelper.DrawScope __state)
        {
            ImGuiHookHelper.PostDraw(ref __state);
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, ref ImGuiHookHelper.DrawScope __state)
        {
            ImGuiHookHelper.FinishDraw(ref __state);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(GUIStyle), "Internal_CalcSize", new Type[] { typeof(GUIContent) })]
    public static class Patch_GUIStyle_Internal_CalcSize
    {
        [HarmonyPrefix]
        public static bool Prefix(GUIStyle __instance, ref GUIContent content, ref Vector2 __result, out ImGuiHookHelper.MeasureScope __state)
        {
            if (ImGuiHookHelper.TryOverrideCalcSize(__instance, content, float.PositiveInfinity, out Vector2 sz))
            {
                __result = sz;
                __state = default;
                return false;
            }
            __state = ImGuiHookHelper.PrepareMeasure(__instance, -1f, ref content);
            return true;
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, ref ImGuiHookHelper.MeasureScope __state)
        {
            ImGuiHookHelper.FinishMeasure(ref __state);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(GUIStyle), "Internal_CalcSizeWithConstraints", new Type[] { typeof(GUIContent), typeof(Vector2) })]
    public static class Patch_GUIStyle_Internal_CalcSizeWithConstraints
    {
        [HarmonyPrefix]
        public static bool Prefix(GUIStyle __instance, ref GUIContent content, Vector2 maxSize, ref Vector2 __result, out ImGuiHookHelper.MeasureScope __state)
        {
            if (ImGuiHookHelper.TryOverrideCalcSize(__instance, content, maxSize.x, out Vector2 sz))
            {
                __result = sz;
                __state = default;
                return false;
            }
            __state = ImGuiHookHelper.PrepareMeasure(__instance, maxSize.x, ref content);
            return true;
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, ref ImGuiHookHelper.MeasureScope __state)
        {
            ImGuiHookHelper.FinishMeasure(ref __state);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(GUIStyle), "CalcHeight", new Type[] { typeof(GUIContent), typeof(float) })]
    public static class Patch_GUIStyle_CalcHeight
    {
        [HarmonyPrefix]
        public static bool Prefix(GUIStyle __instance, ref GUIContent content, float width, ref float __result, out ImGuiHookHelper.MeasureScope __state)
        {
            if (ImGuiHookHelper.TryOverrideCalcHeight(__instance, content, width, out float h))
            {
                __result = h;
                __state = default;
                return false;
            }
            __state = ImGuiHookHelper.PrepareMeasure(__instance, width, ref content);
            return true;
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, ref ImGuiHookHelper.MeasureScope __state)
        {
            ImGuiHookHelper.FinishMeasure(ref __state);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(GUIStyle), "Internal_CalcMinMaxWidth", new Type[] { typeof(GUIContent) })]
    public static class Patch_GUIStyle_Internal_CalcMinMaxWidth
    {
        [HarmonyPrefix]
        public static bool Prefix(GUIStyle __instance, ref GUIContent content, ref Vector2 __result, out ImGuiHookHelper.MeasureScope __state)
        {
            if (ImGuiHookHelper.TryOverrideCalcMinMaxWidth(__instance, content, out Vector2 mm))
            {
                __result = mm;
                __state = default;
                return false;
            }
            __state = ImGuiHookHelper.PrepareMeasure(__instance, -1f, ref content);
            return true;
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, ref ImGuiHookHelper.MeasureScope __state)
        {
            ImGuiHookHelper.FinishMeasure(ref __state);
            return __exception;
        }
    }

    [HarmonyPatch(typeof(Text), "ClampTextWithEllipsis", new Type[] { typeof(Rect), typeof(string) })]
    public static class Patch_Text_ClampTextWithEllipsis
    {
        [HarmonyPrefix]
        public static bool Prefix(Rect rect, string text, ref string __result)
        {
            if (string.IsNullOrEmpty(text) || !ImGuiHookHelper.ContainsRtlOrPresentation(text) || !RTL_Support.IsPersianActive())
                return true;

            ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
            if (settings != null && !settings.enablePersianFixer)
                return true;

            __result = RtlBackends.Active.TruncateWithEllipsis(text, rect.width, Text.CurFontStyle);
            return false;
        }
    }

    [HarmonyPatch(typeof(GenText), "Truncate", new Type[] { typeof(string), typeof(float), typeof(Dictionary<string, string>) })]
    public static class Patch_GenText_Truncate
    {
        [HarmonyPrefix]
        public static bool Prefix(string str, float width, Dictionary<string, string> cache, ref string __result)
        {
            if (string.IsNullOrEmpty(str) || !ImGuiHookHelper.ContainsRtlOrPresentation(str) || !RTL_Support.IsPersianActive())
                return true;

            ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
            if (settings != null && !settings.enablePersianFixer)
                return true;

            if (cache != null && cache.TryGetValue(str, out string cached))
            {
                __result = cached;
                return false;
            }

            string truncated = RtlBackends.Active.TruncateWithEllipsis(str, width, Text.CurFontStyle);
            if (cache != null && !cache.ContainsKey(str))
            {
                cache.Add(str, truncated);
            }
            __result = truncated;
            return false;
        }
    }
}
