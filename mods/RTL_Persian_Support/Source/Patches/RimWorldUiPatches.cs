using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RTL_Persian.TextRendering;
using RTL_Persian.Waylith;
using TMPro;
using UnityEngine;
using Verse;

namespace RTL_Persian.Patches
{
    [HarmonyPatch(typeof(LanguageDatabase), nameof(LanguageDatabase.SelectLanguage))]
    public static class Patch_SelectLanguage
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            RTL_Support.LogFile("Language changed.");
            RTL_Support.dirty = true;
            RTL_Support.ActiveGuiBackend?.ClearLayoutCache();
            PersianFixer.ClearCache();
            Widgets.ClearLabelCache();
        }
    }

    [HarmonyPatch(typeof(Text), nameof(Text.StartOfOnGUI))]
    public static class Patch_StartOfOnGUI
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            if (RTL_Support.ActiveGuiBackend == null && UnityStubs.Gui.GuiBackend.Current != null)
            {
                WaylithGuiHooks.GetOrWrapBackend(UnityStubs.Gui.GuiBackend.Current);
            }

            if (RTL_Support.dirty)
            {
                RTL_Support.ApplyChanges();
                RTL_Support.dirty = false;
            }
        }
    }

    [HarmonyPatch(typeof(Widgets), nameof(Widgets.ButtonTextSubtle))]
    public static class Patch_Widgets_ButtonTextSubtle
    {
        [HarmonyPrefix]
        public static void Prefix(out bool __state)
        {
            __state = RTL_Support.suppressAnchorPatch;
            if (RTL_Support.IsPersianActive())
                RTL_Support.suppressAnchorPatch = true;
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, bool __state)
        {
            RTL_Support.suppressAnchorPatch = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(ModSummaryWindow), "DrawContents")]
    public static class Patch_ModSummaryWindow_DrawContents
    {
        [HarmonyPrefix]
        public static void Prefix(out bool __state)
        {
            __state = RTL_Support.suppressAnchorPatch;
            if (RTL_Support.IsPersianActive())
                RTL_Support.suppressAnchorPatch = true;
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, bool __state)
        {
            RTL_Support.suppressAnchorPatch = __state;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(Bill), nameof(Bill.DoInterface))]
    public static class Patch_Bill_DoInterface
    {
        public struct AnchorState
        {
            public bool Active;
            public bool PrevSuppress;
        }

        [HarmonyPrefix]
        public static void Prefix(out AnchorState __state)
        {
            if (RTL_Support.IsPersianActive())
            {
                __state = new AnchorState
                {
                    Active = true,
                    PrevSuppress = RTL_Support.suppressAnchorPatch
                };
                RTL_Support.suppressAnchorPatch = true;
            }
            else
            {
                __state = default;
            }
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, AnchorState __state)
        {
            if (__state.Active)
                RTL_Support.suppressAnchorPatch = __state.PrevSuppress;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(FloatMenuOption), nameof(FloatMenuOption.DoGUI))]
    public static class Patch_FloatMenuOption_DoGUI
    {
        public struct FloatMenuState
        {
            public bool Active;
            public bool PrevSuppressAnchor;
        }

        [HarmonyPrefix]
        public static void Prefix(FloatMenuOption __instance, out FloatMenuState __state)
        {
            if (__instance != null
                && __instance.extraPartOnGUI != null
                && !__instance.extraPartRightJustified
                && RTL_Support.IsPersianActive())
            {
                __state = new FloatMenuState
                {
                    Active = true,
                    PrevSuppressAnchor = RTL_Support.suppressAnchorPatch
                };
                RTL_Support.suppressAnchorPatch = true;
            }
            else
            {
                __state = default;
            }
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, FloatMenuState __state)
        {
            if (__state.Active)
                RTL_Support.suppressAnchorPatch = __state.PrevSuppressAnchor;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(GenText), nameof(GenText.Truncate), new[] { typeof(string), typeof(float), typeof(Dictionary<string, string>) })]
    public static class Patch_GenText_Truncate_String
    {
        [HarmonyPostfix]
        public static void Postfix(string str, ref string __result)
        {
            if (string.IsNullOrEmpty(__result) || string.IsNullOrEmpty(str))
                return;

            // Only sanitize if RichText tags were sliced mid-tag when truncating RTL/Persian labels.
            if (str.IndexOf('<') >= 0 && !string.Equals(__result, str, StringComparison.Ordinal))
            {
                string stripped = RichTextTokenizer.StripRichTags(__result);
                if (stripped.EndsWith("...", StringComparison.Ordinal))
                {
                    int targetPlainLen = Math.Max(1, stripped.Length - 3);
                    __result = RichTextTokenizer.TruncateLogicalBalanced(str, targetPlainLen, "...");
                }
            }
        }
    }

    [HarmonyPatch(typeof(WorldFeatureTextMesh_TextMeshPro), nameof(WorldFeatureTextMesh_TextMeshPro.Init))]
    public static class Patch_WorldFeatureTextMesh_TMP_Init
    {
        private static readonly FieldInfo TextMeshField = AccessTools.Field(typeof(WorldFeatureTextMesh_TextMeshPro), "textMesh");

        [HarmonyPostfix]
        public static void Postfix(WorldFeatureTextMesh_TextMeshPro __instance)
        {
            if (!RTL_Support.IsPersianActive() || TextMeshField == null)
                return;

            WaylithFontManager mgr = RTL_Support.FontManager;
            if (mgr?.VazirmatnTmpFontAsset == null)
                return;

            if (TextMeshField.GetValue(__instance) is TextMeshPro tmp)
            {
                tmp.font = mgr.VazirmatnTmpFontAsset;
                tmp.UpdateFontAsset();
            }
        }
    }

    [HarmonyPatch(typeof(WorldFeatureTextMesh_TextMeshPro), nameof(WorldFeatureTextMesh_TextMeshPro.Text), MethodType.Setter)]
    public static class Patch_WorldFeatureTextMesh_TMP_SetText
    {
        [HarmonyPrefix]
        public static void Prefix(ref string value)
        {
            if (!RTL_Support.IsPersianActive() || string.IsNullOrEmpty(value))
                return;

            ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
            if (settings == null || settings.enablePersianFixer)
            {
                value = PersianFixer.FixNoMarker(value);
            }
        }
    }
}
