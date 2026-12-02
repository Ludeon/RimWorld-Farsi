using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RTL_Persian.Waylith;
using UnityEngine;
using UnityStubs.Gui;

namespace RTL_Persian.Patches
{
    internal static class WaylithGuiHooks
    {
        private static readonly object MapLock = new object();
        private static readonly Dictionary<IGuiBackend, RtlGuiBackend> BackendsByInner = new Dictionary<IGuiBackend, RtlGuiBackend>();
        private static readonly Type ImGuiHostType = AccessTools.TypeByName("RimWorldWaylith.Imgui.ImGuiHost");
        private static readonly Type ImGuiBackendType = AccessTools.TypeByName("RimWorldWaylith.Imgui.ImGuiGuiBackend");
        private static readonly FieldInfo HostsField = ImGuiHostType != null ? AccessTools.Field(ImGuiHostType, "hosts") : null;
        private static readonly FieldInfo HostGuiBackendField = ImGuiHostType != null ? AccessTools.Field(ImGuiHostType, "guiBackend") : null;

        [ThreadStatic]
        private static int _bypassDepth;

        public static bool IsImGuiBackendAvailable => ImGuiBackendType != null;
        public static MethodBase GetImGuiBackendMethod(string name)
            => ImGuiBackendType != null ? AccessTools.Method(ImGuiBackendType, name) : null;

        public static RtlGuiBackend GetOrWrapBackend(IGuiBackend raw)
        {
            if (raw == null)
                return null;

            if (raw is RtlGuiBackend already)
            {
                RTL_Support.ActiveGuiBackend = already;
                return already;
            }

            lock (MapLock)
            {
                if (BackendsByInner.TryGetValue(raw, out RtlGuiBackend existing))
                {
                    RTL_Support.ActiveGuiBackend = existing;
                    return existing;
                }

                WaylithFontManager mgr = RTL_Support.FontManager;
                if (mgr == null)
                    return null;

                _bypassDepth++;
                try
                {
                    mgr.EnsureFontsRegistered(raw);
                    ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
                    var wrapped = new RtlGuiBackend(raw, mgr)
                    {
                        UserFontScale = settings?.fontScale ?? 1.0f
                    };
                    BackendsByInner[raw] = wrapped;
                    RTL_Support.ActiveGuiBackend = wrapped;
                    RTL_Support.dirty = true;
                    return wrapped;
                }
                finally
                {
                    _bypassDepth--;
                }
            }
        }

        public static bool ShouldBypass => _bypassDepth > 0;

        public static void InstallImmediate()
        {
            try
            {
                int foundHosts = 0;
                if (HostsField != null && HostGuiBackendField != null && HostsField.GetValue(null) is IEnumerable hosts)
                {
                    foreach (object host in hosts)
                    {
                        if (host == null)
                            continue;
                        if (HostGuiBackendField.GetValue(host) is IGuiBackend raw)
                        {
                            GetOrWrapBackend(raw);
                            foundHosts++;
                        }
                    }
                }

                if (GuiBackend.Current != null)
                {
                    GetOrWrapBackend(GuiBackend.Current);
                }

                RTL_Support.LogFile($"InstallImmediate attached to live ImGuiGuiBackend (hosts={foundHosts}).");
            }
            catch (Exception ex)
            {
                RTL_Support.LogFile($"InstallImmediate failed: {ex}");
                Verse.Log.Error($"[RTL Support] GuiBackend init failed: {ex.Message}");
            }
        }
    }

    [HarmonyPatch]
    internal static class Patch_ImGuiHost_SetGuiBackend
    {
        [HarmonyPrepare]
        public static bool Prepare() => AccessTools.Method("RimWorldWaylith.Imgui.ImGuiHost:SetGuiBackend") != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => AccessTools.Method("RimWorldWaylith.Imgui.ImGuiHost:SetGuiBackend");

        [HarmonyPostfix]
        public static void Postfix(object __0)
        {
            if (__0 is IGuiBackend raw)
                WaylithGuiHooks.GetOrWrapBackend(raw);
        }
    }

    [HarmonyPatch]
    internal static class Patch_ImGuiGuiBackend_DrawText
    {
        [HarmonyPrepare]
        public static bool Prepare() => WaylithGuiHooks.GetImGuiBackendMethod("DrawText") != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => WaylithGuiHooks.GetImGuiBackendMethod("DrawText");

        [HarmonyPrefix]
        public static bool Prefix(
            IGuiBackend __instance,
            Rect rect,
            string text,
            int fontIndex,
            float fontSize,
            FontStyle fontStyle,
            TextAnchor anchor,
            bool wordWrap,
            Color color,
            Rect clipRect,
            bool richText)
        {
            if (WaylithGuiHooks.ShouldBypass)
                return true;

            RtlGuiBackend rtl = WaylithGuiHooks.GetOrWrapBackend(__instance);
            if (rtl == null || !rtl.ShouldInterceptText(fontIndex, text))
                return true;

            rtl.DrawTextIntercepted(rect, text, fontIndex, fontSize, fontStyle, anchor, wordWrap, color, clipRect, richText);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class Patch_ImGuiGuiBackend_MeasureText
    {
        [HarmonyPrepare]
        public static bool Prepare() => WaylithGuiHooks.GetImGuiBackendMethod("MeasureText") != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => WaylithGuiHooks.GetImGuiBackendMethod("MeasureText");

        [HarmonyPrefix]
        public static bool Prefix(
            IGuiBackend __instance,
            int fontIndex,
            float fontSize,
            FontStyle fontStyle,
            string text,
            float wrapWidth,
            bool richText,
            ref Vector2 __result)
        {
            if (WaylithGuiHooks.ShouldBypass)
                return true;

            RtlGuiBackend rtl = WaylithGuiHooks.GetOrWrapBackend(__instance);
            if (rtl == null || !rtl.ShouldInterceptText(fontIndex, text))
                return true;

            __result = rtl.MeasureTextIntercepted(fontIndex, fontSize, text, wrapWidth, richText);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class Patch_ImGuiGuiBackend_LineSpacing
    {
        [HarmonyPrepare]
        public static bool Prepare() => WaylithGuiHooks.GetImGuiBackendMethod("LineSpacing") != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => WaylithGuiHooks.GetImGuiBackendMethod("LineSpacing");

        [HarmonyPrefix]
        public static bool Prefix(IGuiBackend __instance, int fontIndex, float fontSize, ref float __result)
        {
            if (WaylithGuiHooks.ShouldBypass)
                return true;

            RtlGuiBackend rtl = WaylithGuiHooks.GetOrWrapBackend(__instance);
            if (rtl == null || !rtl.ShouldInterceptMetrics(fontIndex))
                return true;

            __result = rtl.LineSpacingIntercepted(fontIndex, fontSize);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class Patch_ImGuiGuiBackend_FontMetrics
    {
        [HarmonyPrepare]
        public static bool Prepare() => WaylithGuiHooks.GetImGuiBackendMethod("FontMetrics") != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => WaylithGuiHooks.GetImGuiBackendMethod("FontMetrics");

        [HarmonyPrefix]
        public static bool Prefix(
            IGuiBackend __instance,
            int fontIndex,
            ref float importSize,
            ref float ascent,
            ref float lineSpacing)
        {
            if (WaylithGuiHooks.ShouldBypass)
                return true;

            RtlGuiBackend rtl = WaylithGuiHooks.GetOrWrapBackend(__instance);
            if (rtl == null || !rtl.ShouldInterceptMetrics(fontIndex))
                return true;

            rtl.FontMetricsIntercepted(fontIndex, out importSize, out ascent, out lineSpacing);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class Patch_ImGuiGuiBackend_TextIndexAt
    {
        [HarmonyPrepare]
        public static bool Prepare() => WaylithGuiHooks.GetImGuiBackendMethod("TextIndexAt") != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => WaylithGuiHooks.GetImGuiBackendMethod("TextIndexAt");

        [HarmonyPrefix]
        public static bool Prefix(
            IGuiBackend __instance,
            int fontIndex,
            float fontSize,
            FontStyle fontStyle,
            string text,
            float wrapWidth,
            Vector2 local,
            bool richText,
            ref int __result)
        {
            if (WaylithGuiHooks.ShouldBypass)
                return true;

            RtlGuiBackend rtl = WaylithGuiHooks.GetOrWrapBackend(__instance);
            if (rtl == null || !rtl.ShouldInterceptText(fontIndex, text))
                return true;

            __result = rtl.TextIndexAtIntercepted(fontIndex, fontSize, text, wrapWidth, local, richText);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class Patch_ImGuiGuiBackend_TextCursorPos
    {
        [HarmonyPrepare]
        public static bool Prepare() => WaylithGuiHooks.GetImGuiBackendMethod("TextCursorPos") != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => WaylithGuiHooks.GetImGuiBackendMethod("TextCursorPos");

        [HarmonyPrefix]
        public static bool Prefix(
            IGuiBackend __instance,
            int fontIndex,
            float fontSize,
            FontStyle fontStyle,
            string text,
            float wrapWidth,
            int index,
            ref float lineHeight,
            bool richText,
            ref Vector2 __result)
        {
            if (WaylithGuiHooks.ShouldBypass)
                return true;

            RtlGuiBackend rtl = WaylithGuiHooks.GetOrWrapBackend(__instance);
            if (rtl == null || !rtl.ShouldInterceptText(fontIndex, text))
                return true;

            __result = rtl.TextCursorPosIntercepted(fontIndex, fontSize, text, wrapWidth, index, out lineHeight, richText);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class Patch_ImGuiGuiBackend_TextSelectionRects
    {
        [HarmonyPrepare]
        public static bool Prepare() => WaylithGuiHooks.GetImGuiBackendMethod("TextSelectionRects") != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => WaylithGuiHooks.GetImGuiBackendMethod("TextSelectionRects");

        [HarmonyPrefix]
        public static bool Prefix(
            IGuiBackend __instance,
            int fontIndex,
            float fontSize,
            FontStyle fontStyle,
            string text,
            float wrapWidth,
            int from,
            int to,
            List<Rect> rects,
            bool richText)
        {
            if (WaylithGuiHooks.ShouldBypass)
                return true;

            RtlGuiBackend rtl = WaylithGuiHooks.GetOrWrapBackend(__instance);
            if (rtl == null || !rtl.ShouldInterceptText(fontIndex, text))
                return true;

            rtl.TextSelectionRectsIntercepted(fontIndex, fontSize, text, wrapWidth, from, to, rects, richText);
            return false;
        }
    }
}
