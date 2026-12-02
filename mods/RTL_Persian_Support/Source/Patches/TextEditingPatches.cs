using System;
using HarmonyLib;
using RTL_Persian.TextRendering;
using RTL_Persian.Waylith;
using UnityEngine;
using UnityStubs.Gui;

namespace RTL_Persian.Patches
{
    /// <summary>
    /// Guards editable TextField/TextArea rendering so horizontal alignment matches
    /// <see cref="RtlGuiBackend.TextCursorPos"/> and <see cref="RtlGuiBackend.TextSelectionRects"/>,
    /// mirrors left alignment on RTL inputs, treats ZWNJ as intra-word, and aligns arrow keys visually.
    /// </summary>
    [HarmonyPatch(typeof(GUI), "DrawTextFieldChrome")]
    internal static class Patch_GUI_DrawTextFieldChrome
    {
        [HarmonyPrefix]
        public static void Prefix()
        {
            RtlGuiBackend.TextFieldDrawDepth++;
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception)
        {
            if (RtlGuiBackend.TextFieldDrawDepth > 0)
                RtlGuiBackend.TextFieldDrawDepth--;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(GUI), "DrawTextAreaContent")]
    internal static class Patch_GUI_DrawTextAreaContent
    {
        [HarmonyPrefix]
        public static void Prefix()
        {
            RtlGuiBackend.TextFieldDrawDepth++;
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception)
        {
            if (RtlGuiBackend.TextFieldDrawDepth > 0)
                RtlGuiBackend.TextFieldDrawDepth--;
            return __exception;
        }
    }

    [HarmonyPatch(typeof(GUI), "AlignOffsetX")]
    internal static class Patch_GUI_AlignOffsetX
    {
        [HarmonyPostfix]
        public static void Postfix(float width, string text, int fontIndex, TextAnchor alignment, IGuiBackend be, ref float __result)
        {
            if (!RTL_Support.IsPersianActive() || be == null || string.IsNullOrEmpty(text))
                return;

            ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
            if (settings != null && !settings.enableRTLAlignment)
                return;

            if (alignment != TextAnchor.UpperLeft && alignment != TextAnchor.MiddleLeft && alignment != TextAnchor.LowerLeft)
                return;

            if (!Uax9Bidi.IsRtlParagraph(text, skipRichTags: false))
                return;

            float textWidth = be.MeasureText(fontIndex, 0f, FontStyle.Normal, text, -1f, richText: false).x;
            float mirrored = width - textWidth;
            __result = mirrored > 0f ? mirrored : 0f;
        }
    }

    [HarmonyPatch(typeof(GUI), "ApplyTextKey")]
    internal static class Patch_GUI_ApplyTextKey
    {
        public struct KeySwapState
        {
            public Event Ev;
            public KeyCode OriginalKey;
            public bool Swapped;
        }

        [HarmonyPrefix]
        public static void Prefix(string text, Event e, out KeySwapState __state)
        {
            __state = default;
            if (e == null || string.IsNullOrEmpty(text) || !RTL_Support.IsPersianActive())
                return;

            KeyCode key = e.keyCode;
            if (key != KeyCode.LeftArrow && key != KeyCode.RightArrow)
                return;

            if (!Uax9Bidi.IsRtlParagraph(text, skipRichTags: false))
                return;

            __state = new KeySwapState
            {
                Ev = e,
                OriginalKey = key,
                Swapped = true
            };
            e.keyCode = key == KeyCode.LeftArrow ? KeyCode.RightArrow : KeyCode.LeftArrow;
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, KeySwapState __state)
        {
            if (__state.Swapped && __state.Ev != null)
                __state.Ev.keyCode = __state.OriginalKey;
            return __exception;
        }
    }

    internal static class PersianWordBoundaryHelper
    {
        public static bool IsWordChar(char c)
        {
            if (c == '\u200C' || c == '_') // ZWNJ (Nim-Faseleh) & underscore stay inside compound Persian words
                return true;
            if (char.IsLetterOrDigit(c))
                return true;
            return PersianShaper.IsTransparentMark(c);
        }
    }

    [HarmonyPatch(typeof(GUI), "WordStart")]
    internal static class Patch_GUI_WordStart
    {
        [HarmonyPrefix]
        public static bool Prefix(string text, int index, ref int __result)
        {
            if (string.IsNullOrEmpty(text))
            {
                __result = 0;
                return false;
            }

            if (index <= 0)
            {
                __result = 0;
                return false;
            }

            int pos = Math.Min(index - 1, text.Length - 1);
            if (!PersianWordBoundaryHelper.IsWordChar(text[pos]))
            {
                // Skip backward over contiguous whitespace/punctuation just like standard word jump
                while (pos > 0 && !PersianWordBoundaryHelper.IsWordChar(text[pos - 1]) && text[pos - 1] != '\n')
                    pos--;
                __result = pos;
                return false;
            }

            while (pos > 0 && PersianWordBoundaryHelper.IsWordChar(text[pos - 1]))
                pos--;

            __result = pos;
            return false;
        }
    }

    [HarmonyPatch(typeof(GUI), "WordEnd")]
    internal static class Patch_GUI_WordEnd
    {
        [HarmonyPrefix]
        public static bool Prefix(string text, int index, ref int __result)
        {
            if (string.IsNullOrEmpty(text))
            {
                __result = 0;
                return false;
            }

            int pos = Math.Max(0, Math.Min(index, text.Length));
            if (pos >= text.Length)
            {
                __result = text.Length;
                return false;
            }

            if (!PersianWordBoundaryHelper.IsWordChar(text[pos]))
            {
                while (pos < text.Length && !PersianWordBoundaryHelper.IsWordChar(text[pos]) && text[pos] != '\n')
                    pos++;
                __result = pos;
                return false;
            }

            while (pos < text.Length && PersianWordBoundaryHelper.IsWordChar(text[pos]))
                pos++;

            __result = pos;
            return false;
        }
    }
}
