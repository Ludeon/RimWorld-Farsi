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
            PersianSearchMatcher.ClearCache();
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

            ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
            if (RTL_Support.dirty)
            {
                if (IsMouseHeld())
                {
                    if (RTL_Support.ActiveGuiBackend != null && settings != null)
                        RTL_Support.ActiveGuiBackend.UserFontScale = settings.fontScale;
                    return;
                }

                RTL_Support.ApplyChanges();
                RTL_Support.dirty = false;
                return;
            }

            RTL_Support.FontManager.CheckForDrift(
                RTL_Support.IsPersianActive(),
                settings?.enablePersianFont ?? true);
        }

        private static bool IsMouseHeld()
        {
            try
            {
                return IsMouseHeldCore();
            }
            catch
            {
                return false;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool IsMouseHeldCore() => Input.GetMouseButton(0);
    }

    [HarmonyPatch(typeof(Widgets), nameof(Widgets.ButtonTextSubtle))]
    public static class Patch_Widgets_ButtonTextSubtle
    {
        [HarmonyPrefix]
        public static void Prefix(Rect rect, float textLeftMargin, out float __state)
        {
            __state = RtlGuiBackend.ButtonTextSubtleWidthTrim;
            if (RTL_Support.IsPersianActive())
            {
                float usedMargin = textLeftMargin < 0f ? rect.width * 0.15f : textLeftMargin;
                float rightPad = textLeftMargin < 0f ? rect.width * 0.15f : Math.Min(textLeftMargin, rect.width * 0.15f);
                RtlGuiBackend.ButtonTextSubtleWidthTrim = Math.Max(0f, usedMargin + rightPad);
            }
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, float __state)
        {
            RtlGuiBackend.ButtonTextSubtleWidthTrim = __state;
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

    /// <summary>
    /// Keeps floating cursor-attached, blueprint-cost, map-pinned, and mouseover readout labels
    /// anchored at their origin instead of right-aligning inside 200f/999f/9999f sentinel rects.
    /// </summary>
    [HarmonyPatch]
    public static class Patch_SuppressFloatingAnchorMirror
    {
        private static readonly List<MethodBase> CachedTargets = CollectTargets();

        private static List<MethodBase> CollectTargets()
        {
            var list = new List<MethodBase>();
            void AddAll(string typeName, string methodName)
            {
                Type t = AccessTools.TypeByName(typeName);
                if (t == null) return;
                foreach (MethodInfo m in AccessTools.GetDeclaredMethods(t))
                {
                    if (string.Equals(m.Name, methodName, StringComparison.Ordinal))
                        list.Add(m);
                }
            }

            AddAll("Verse.GenUI", "DrawMouseAttachment");
            AddAll("Verse.Designator", "DrawMouseAttachments");
            AddAll("RimWorld.Designator_Place", "DrawMouseAttachments");
            AddAll("RimWorld.Designator_Build", "DrawPlaceMouseAttachments");
            AddAll("Verse.GenMapUI", "DrawThingLabel");
            AddAll("Verse.GenMapUI", "DrawText");
            AddAll("Verse.MouseoverReadout", "MouseoverReadoutOnGUI");
            AddAll("Verse.Widgets", "HyperlinkWithIcon");
            return list;
        }

        [HarmonyPrepare]
        public static bool Prepare() => CachedTargets.Count > 0;

        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods() => CachedTargets;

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

    /// <summary>
    /// Dialog_InfoCard.DoWindowContents shifts rect.x += 34f past the left icon without shrinking
    /// rect.width, pushing right-aligned RTL titles under/past the top-right close button.
    /// </summary>
    [HarmonyPatch]
    public static class Patch_Dialog_InfoCard_DoWindowContents
    {
        private static readonly MethodBase Target = ResolveTarget();
        internal static int Depth;

        private static MethodBase ResolveTarget()
        {
            Type t = AccessTools.TypeByName("Verse.Dialog_InfoCard");
            return t == null ? null : AccessTools.Method(t, "DoWindowContents", new[] { typeof(Rect) });
        }

        [HarmonyPrepare]
        public static bool Prepare() => Target != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target;

        [HarmonyPrefix]
        public static void Prefix(out float __state)
        {
            __state = RtlGuiBackend.OneShotWidthTrim;
            RtlGuiBackend.OneShotWidthTrim = 0f;
            Depth++;
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, float __state)
        {
            Depth = Math.Max(0, Depth - 1);
            RtlGuiBackend.OneShotWidthTrim = __state;
            return __exception;
        }
    }

    [HarmonyPatch]
    public static class Patch_Dialog_InfoCard_GetTitle
    {
        private static readonly MethodBase Target = ResolveTarget();

        private static MethodBase ResolveTarget()
        {
            Type t = AccessTools.TypeByName("Verse.Dialog_InfoCard");
            return t == null ? null : AccessTools.Method(t, "GetTitle");
        }

        [HarmonyPrepare]
        public static bool Prepare() => Target != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target;

        [HarmonyPostfix]
        public static void Postfix()
        {
            if (Patch_Dialog_InfoCard_DoWindowContents.Depth > 0
                && RTL_Support.IsPersianActive()
                && (RTL_Support.GetModSettings()?.enableRTLAlignment ?? true))
            {
                // 34f icon shift + 8f breathing room left of the top-right close 'X' button.
                RtlGuiBackend.OneShotWidthTrim = 42f;
            }
        }
    }

    /// <summary>
    /// Swaps StatDrawEntry's two-column layout in Persian UI so Labels sit on the right column
    /// (55%, right-aligned under category headers) and Values sit in a unified left column (45%, left-aligned)
    /// with an 8px gutter preventing label-value collisions.
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_StatDrawEntry_Draw
    {
        private static readonly MethodBase Target = ResolveTarget();

        private static MethodBase ResolveTarget()
        {
            Type t = AccessTools.TypeByName("RimWorld.StatDrawEntry");
            return t == null ? null : AccessTools.DeclaredMethod(t, "Draw");
        }

        [HarmonyPrepare]
        public static bool Prepare() => Target != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target;

        [HarmonyPrefix]
        public static void Prefix(float width, out RtlGuiBackend.StatRowLayout __state)
        {
            __state = RtlGuiBackend.ActiveStatRow;
            if (RTL_Support.IsPersianActive()
                && (RTL_Support.GetModSettings()?.enableRTLAlignment ?? true)
                && width > 20f)
            {
                RtlGuiBackend.ActiveStatRow = new RtlGuiBackend.StatRowLayout
                {
                    Active = true,
                    RowWidth = width,
                    ValueWidth = width * 0.45f
                };
            }
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, RtlGuiBackend.StatRowLayout __state)
        {
            RtlGuiBackend.ActiveStatRow = __state;
            return __exception;
        }
    }

    /// <summary>
    /// Reserves space for the top-right dismiss/resume and optional charity icons in
    /// MainTabWindow_Quests.DoTitle so right-aligned Persian quest titles do not overlap them.
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_MainTabWindow_Quests_DoTitle
    {
        private static readonly MethodBase Target = ResolveTarget();
        private static readonly FieldInfo SelectedField = AccessTools.Field(AccessTools.TypeByName("RimWorld.MainTabWindow_Quests"), "selected");
        private static readonly FieldInfo CharityField = AccessTools.Field(AccessTools.TypeByName("RimWorld.Quest"), "charity");

        private static MethodBase ResolveTarget()
        {
            Type t = AccessTools.TypeByName("RimWorld.MainTabWindow_Quests");
            return t == null ? null : AccessTools.Method(t, "DoTitle");
        }

        [HarmonyPrepare]
        public static bool Prepare() => Target != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target;

        [HarmonyPrefix]
        public static void Prefix(object __instance, ref Rect innerRect)
        {
            if (!RTL_Support.IsPersianActive()
                || !(RTL_Support.GetModSettings()?.enableRTLAlignment ?? true))
            {
                return;
            }

            float reserveRight = 42f; // 32f dismiss button + 4f margin + 6f breathing room
            if (__instance != null && SelectedField != null && CharityField != null)
            {
                object selected = SelectedField.GetValue(__instance);
                if (selected != null && CharityField.GetValue(selected) is bool isCharity && isCharity)
                {
                    reserveRight = 98f; // Dismiss (36f) + gap (26f) + charity icon (32f) + 4f room
                }
            }

            innerRect.width = Math.Max(40f, innerRect.width - reserveRight);
        }
    }

    /// <summary>
    /// InspectPaneUtility.InspectPaneOnGUI appends +300f to labelRect.width right after GetLabel()
    /// to avoid accidental LTR wrapping, which pushes right-aligned RTL titles 300px past the
    /// clipped inspect pane boundary off-screen. Trim the +300f (+4f margin before pane buttons).
    /// </summary>
    [HarmonyPatch]
    public static class Patch_InspectPaneUtility_InspectPaneOnGUI
    {
        private static readonly MethodBase Target = ResolveTarget();
        internal static int Depth;

        private static MethodBase ResolveTarget()
        {
            Type t = AccessTools.TypeByName("RimWorld.InspectPaneUtility");
            return t == null ? null : AccessTools.Method(t, "InspectPaneOnGUI");
        }

        [HarmonyPrepare]
        public static bool Prepare() => Target != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target;

        [HarmonyPrefix]
        public static void Prefix(out float __state)
        {
            __state = RtlGuiBackend.OneShotWidthTrim;
            RtlGuiBackend.OneShotWidthTrim = 0f;
            Depth++;
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, float __state)
        {
            Depth = Math.Max(0, Depth - 1);
            RtlGuiBackend.OneShotWidthTrim = __state;
            return __exception;
        }
    }

    [HarmonyPatch]
    public static class Patch_InspectPane_GetLabel
    {
        private static readonly List<MethodBase> Targets = CollectTargets();

        private static List<MethodBase> CollectTargets()
        {
            var list = new List<MethodBase>(2);
            void AddGetLabel(string typeName)
            {
                Type t = AccessTools.TypeByName(typeName);
                MethodInfo m = t == null ? null : AccessTools.DeclaredMethod(t, "GetLabel");
                if (m != null) list.Add(m);
            }

            AddGetLabel("RimWorld.MainTabWindow_Inspect");
            AddGetLabel("RimWorld.Planet.WorldInspectPane");
            return list;
        }

        [HarmonyPrepare]
        public static bool Prepare() => Targets.Count > 0;

        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods() => Targets;

        [HarmonyPostfix]
        public static void Postfix()
        {
            if (Patch_InspectPaneUtility_InspectPaneOnGUI.Depth > 0
                && RTL_Support.IsPersianActive()
                && (RTL_Support.GetModSettings()?.enableRTLAlignment ?? true))
            {
                RtlGuiBackend.OneShotWidthTrim = 300f;
            }
        }
    }

    /// <summary>
    /// Swaps Left and Right horizontal anchors for UI rows that draw a label (MiddleLeft) and a
    /// colored value/percentage (MiddleRight) into the same Rect (HealthCardUtility.DrawLeftRow and
    /// its caller DrawOverviewTab, which can inline DrawLeftRow under .NET 10 / WaylithCLR Tiered JIT),
    /// preventing RTL mirroring from stacking both strings on top of each other on the right edge.
    /// </summary>
    [HarmonyPatch]
    public static class Patch_InvertSameRectPairAnchors
    {
        private static readonly List<MethodBase> Targets = CollectTargets();

        private static List<MethodBase> CollectTargets()
        {
            var list = new List<MethodBase>(2);
            Type healthCard = AccessTools.TypeByName("RimWorld.HealthCardUtility");
            if (healthCard != null)
            {
                MethodInfo drawOverviewTab = AccessTools.DeclaredMethod(healthCard, "DrawOverviewTab");
                if (drawOverviewTab != null)
                    list.Add(drawOverviewTab);

                MethodInfo drawLeftRow = AccessTools.DeclaredMethod(healthCard, "DrawLeftRow");
                if (drawLeftRow != null)
                    list.Add(drawLeftRow);
            }
            return list;
        }

        [HarmonyPrepare]
        public static bool Prepare() => Targets.Count > 0;

        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods() => Targets;

        [HarmonyPrefix]
        public static void Prefix(out bool __state)
        {
            __state = RtlGuiBackend.InvertHorizontalAnchorActive;
            if (RTL_Support.IsPersianActive()
                && (RTL_Support.GetModSettings()?.enableRTLAlignment ?? true))
            {
                RtlGuiBackend.InvertHorizontalAnchorActive = true;
            }
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, bool __state)
        {
            RtlGuiBackend.InvertHorizontalAnchorActive = __state;
            return __exception;
        }
    }

    /// <summary>
    /// Normalizes Persian/Arabic queries and labels in QuickSearchFilter so searches match across
    /// ZWNJ (نیم‌فاصله) differences, Arabic/Persian keyboard variants (ك/ي/ى/ة/آ/أ/إ), diacritics,
    /// and Persian/Arabic digits (۰-۹ / ٠-٩). Targets MatchImpl(string) behind RimWorld's cachedMatches LRU.
    /// </summary>
    [HarmonyPatch]
    public static class Patch_QuickSearchFilter_MatchImpl
    {
        private const int MaxFailures = 3;

        private static readonly Type QuickSearchType = AccessTools.TypeByName("RimWorld.QuickSearchFilter");
        private static readonly MethodBase Target = ResolveTarget();
        private static readonly MethodInfo TextGetter = QuickSearchType == null ? null : AccessTools.PropertyGetter(QuickSearchType, "Text");
        private static readonly FieldInfo InputTextField = QuickSearchType == null ? null : AccessTools.Field(QuickSearchType, "inputText");

        private static int _failures;
        private static bool _disabled;

        private static MethodBase ResolveTarget()
        {
            if (QuickSearchType == null)
                return null;

            return AccessTools.Method(QuickSearchType, "MatchImpl", new[] { typeof(string) })
                ?? AccessTools.Method(QuickSearchType, "Matches", new[] { typeof(string) });
        }

        [HarmonyPrepare]
        public static bool Prepare() => Target != null && (TextGetter != null || InputTextField != null);

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => Target;

        [HarmonyPrefix]
        public static bool Prefix(object __instance, string __0, ref bool __result)
        {
            if (_disabled || __instance == null || string.IsNullOrEmpty(__0) || !RTL_Support.IsPersianActive())
                return true;

            try
            {
                string query = TextGetter != null
                    ? TextGetter.Invoke(__instance, null) as string
                    : InputTextField.GetValue(__instance) as string;

                if (string.IsNullOrEmpty(query))
                    return true;

                if (!PersianSearchMatcher.ContainsSearchableScript(query)
                    && !PersianSearchMatcher.ContainsSearchableScript(__0))
                {
                    return true;
                }

                __result = PersianSearchMatcher.Matches(query, __0);
                return false;
            }
            catch (Exception ex)
            {
                _failures++;
                if (_failures >= MaxFailures)
                    _disabled = true;
                Log.WarningOnce($"[RTL Support] QuickSearch normalization disabled after error: {ex.Message}", 0x52544C10);
                return true;
            }
        }
    }

    /// <summary>
    /// Reserves 28px on the right edge for Widgets that draw their 24px control icon on top of
    /// the right end of an unshrunk label Rect (RadioButtonLabeled, CheckboxLabeledSelectable).
    /// Note: Widgets.CheckboxLabeled in RimWorld 1.7 already shrinks rect.xMax by 24f itself.
    /// </summary>
    [HarmonyPatch]
    public static class Patch_ReserveRightIconRoom
    {
        private const float IconReservePx = 28f;
        private static readonly List<MethodBase> Targets = CollectTargets();

        private static List<MethodBase> CollectTargets()
        {
            var list = new List<MethodBase>(4);
            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(typeof(Widgets)))
            {
                if (!m.IsStatic || m.IsGenericMethodDefinition)
                    continue;

                if (!string.Equals(m.Name, "RadioButtonLabeled", StringComparison.Ordinal)
                    && !string.Equals(m.Name, "CheckboxLabeledSelectable", StringComparison.Ordinal))
                {
                    continue;
                }

                ParameterInfo[] p = m.GetParameters();
                if (p.Length >= 1 && p[0].ParameterType == typeof(Rect))
                    list.Add(m);
            }
            return list;
        }

        [HarmonyPrepare]
        public static bool Prepare() => Targets.Count > 0;

        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods() => Targets;

        [HarmonyPrefix]
        public static void Prefix(out float __state)
        {
            __state = RtlGuiBackend.RightReserveTrim;
            if (RTL_Support.IsPersianActive()
                && (RTL_Support.GetModSettings()?.enableRTLAlignment ?? true))
            {
                RtlGuiBackend.RightReserveTrim = IconReservePx;
            }
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, float __state)
        {
            RtlGuiBackend.RightReserveTrim = __state;
            return __exception;
        }
    }

    /// <summary>
    /// Keeps left and right endpoint labels of HorizontalSlider / FloatRange / IntRange / QualityRange
    /// pinned to their slider ends instead of right-aligning both onto the same edge.
    /// </summary>
    [HarmonyPatch]
    public static class Patch_SuppressRangeEndLabelMirror
    {
        private static readonly List<MethodBase> Targets = CollectTargets();

        private static List<MethodBase> CollectTargets()
        {
            var list = new List<MethodBase>(8);
            foreach (MethodInfo m in AccessTools.GetDeclaredMethods(typeof(Widgets)))
            {
                if (!m.IsStatic || m.IsGenericMethodDefinition)
                    continue;

                bool isRangeWidget = m.Name.StartsWith("HorizontalSlider", StringComparison.Ordinal)
                    || string.Equals(m.Name, "FloatRange", StringComparison.Ordinal)
                    || string.Equals(m.Name, "FloatRangeWithTypeIn", StringComparison.Ordinal)
                    || string.Equals(m.Name, "IntRange", StringComparison.Ordinal)
                    || string.Equals(m.Name, "QualityRange", StringComparison.Ordinal);

                if (!isRangeWidget)
                    continue;

                ParameterInfo[] p = m.GetParameters();
                if (p.Length >= 1 && p[0].ParameterType == typeof(Rect))
                    list.Add(m);
            }
            return list;
        }

        [HarmonyPrepare]
        public static bool Prepare() => Targets.Count > 0;

        [HarmonyTargetMethods]
        public static IEnumerable<MethodBase> TargetMethods() => Targets;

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
}
