using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using RTL_Persian.TextRendering;
using UnityEngine;
using UnityStubs.Gui;

namespace RTL_Persian.Waylith
{
    internal sealed class RtlGuiBackend : IGuiBackend
    {
        private readonly struct LayoutCacheKey : IEquatable<LayoutCacheKey>
        {
            public readonly string Text;
            public readonly int SizeKey;
            public readonly int WrapWidthKey;
            public readonly int WrapMarginKey;
            public readonly bool RichText;

            public LayoutCacheKey(string text, float resolvedPx, float wrapWidth, int wrapMargin, bool richText)
            {
                Text = text ?? string.Empty;
                SizeKey = Mathf.RoundToInt(resolvedPx * 100f);
                bool hasWrap = wrapWidth > 0f && !float.IsPositiveInfinity(wrapWidth);
                WrapWidthKey = hasWrap ? Mathf.RoundToInt(wrapWidth * 100f) : -1;
                WrapMarginKey = hasWrap ? wrapMargin : 0;
                RichText = richText;
            }

            public bool Equals(LayoutCacheKey other)
            {
                return SizeKey == other.SizeKey
                    && WrapWidthKey == other.WrapWidthKey
                    && WrapMarginKey == other.WrapMarginKey
                    && RichText == other.RichText
                    && string.Equals(Text, other.Text, StringComparison.Ordinal);
            }

            public override bool Equals(object obj) => obj is LayoutCacheKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Text.GetHashCode();
                    h = (h * 397) ^ SizeKey;
                    h = (h * 397) ^ WrapWidthKey;
                    h = (h * 397) ^ WrapMarginKey;
                    h = (h * 397) ^ (RichText ? 1 : 0);
                    return h;
                }
            }
        }

        private const int MaxLayoutCacheSize = 4096;
        private const float BoldOffsetPx = 0.55f;
        private const float ItalicShearFactor = 0.20f;

        private readonly IGuiBackend _inner;
        private readonly WaylithFontManager _fontManager;
        private readonly object _cacheLock = new object();
        private readonly RtlGenerationalCache<LayoutCacheKey, RtlLayoutBlock> _layoutCache =
            new RtlGenerationalCache<LayoutCacheKey, RtlLayoutBlock>(MaxLayoutCacheSize);
        private readonly RtlClipGeometry _clipGeometry = new RtlClipGeometry();
        private readonly RtlDiagnostics _diagnostics = new RtlDiagnostics();

        // Scratch per-page vertex lists reused across frames to minimize allocations inside DrawText.
        private readonly Dictionary<int, List<GuiVertex>> _pageVertexBuckets = new Dictionary<int, List<GuiVertex>>(2);
        private readonly List<int> _activePageKeys = new List<int>(2);

        internal struct StatRowLayout
        {
            public bool Active;
            public float RowWidth;
            public float ValueWidth;
        }

        internal static int TextFieldDrawDepth;
        internal static int InvertHorizontalAnchorDepth;
        internal static float ButtonTextSubtleWidthTrim;
        internal static float RightReserveTrim;
        internal static float OneShotWidthTrim;
        internal static StatRowLayout ActiveStatRow;

        public IGuiBackend Inner => _inner;
        public float UserFontScale { get; set; } = 1.0f;
        public int WrapMarginPx { get; set; } = 0;

        public RtlGuiBackend(IGuiBackend inner, WaylithFontManager fontManager)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _fontManager = fontManager ?? throw new ArgumentNullException(nameof(fontManager));
        }

        public bool MouseOutsideHitClip => _inner.MouseOutsideHitClip;
        public int GroupCount => _inner.GroupCount;
        public bool InlineControlsObscured => _inner.InlineControlsObscured;

        public void ClearLayoutCache()
        {
            lock (_cacheLock)
            {
                _layoutCache.Clear();
            }
            _diagnostics.Clear();
        }

        private bool ShouldInterceptMetrics(int fontIndex)
            => _fontManager.Atlas.IsAvailable
                && _fontManager.HasVazirmatnData
                && RTL_Support.IsPersianActive()
                && (RTL_Support.GetModSettings()?.enablePersianFont ?? true)
                && (fontIndex < 0 || fontIndex <= 2 || _fontManager.IsVazirmatnFontIndex(fontIndex));

        public Vector2 MeasureText(int fontIndex, float fontSize, FontStyle fontStyle, string text, float wrapWidth, bool richText)
        {
            if (!ShouldIntercept(fontIndex, text))
                return _inner.MeasureText(fontIndex, fontSize, fontStyle, text, wrapWidth, richText);

            float px = ResolveEffectiveFontSize(fontIndex, fontSize);
            RtlLayoutBlock block = GetOrBuildLayout(text, px, wrapWidth, richText);
            return new Vector2(block.Width, block.Height);
        }

        public float LineSpacing(int fontIndex, float fontSize)
        {
            if (ShouldInterceptMetrics(fontIndex))
            {
                float px = ResolveEffectiveFontSize(fontIndex, fontSize);
                _fontManager.Shaper.GetFontMetrics(px, out _, out _, out float lh);
                return lh;
            }

            return _inner.LineSpacing(fontIndex, fontSize);
        }

        public void FontMetrics(int fontIndex, out float importSize, out float ascent, out float lineSpacing)
        {
            if (ShouldInterceptMetrics(fontIndex))
            {
                importSize = _fontManager.GetImportSize(fontIndex) * Math.Max(0.75f, UserFontScale);
                _fontManager.Shaper.GetFontMetrics(importSize, out ascent, out _, out lineSpacing);
                return;
            }

            _inner.FontMetrics(fontIndex, out importSize, out ascent, out lineSpacing);
        }

        public int RegisterFont(string name, byte[] fontData, float importSize, int renderingMode)
            => _inner.RegisterFont(name, fontData, importSize, renderingMode);

        public void UnregisterFont(int fontIndex)
            => _inner.UnregisterFont(fontIndex);

        public int TextIndexAt(int fontIndex, float fontSize, FontStyle fontStyle, string text, float wrapWidth, Vector2 local, bool richText)
        {
            if (!ShouldIntercept(fontIndex, text))
                return _inner.TextIndexAt(fontIndex, fontSize, fontStyle, text, wrapWidth, local, richText);

            float px = ResolveEffectiveFontSize(fontIndex, fontSize);
            RtlLayoutBlock block = GetOrBuildLayout(text, px, wrapWidth, richText);
            return block.HitTest(local.x, local.y);
        }

        public Vector2 TextCursorPos(int fontIndex, float fontSize, FontStyle fontStyle, string text, float wrapWidth, int index, out float lineHeight, bool richText)
        {
            if (!ShouldIntercept(fontIndex, text))
                return _inner.TextCursorPos(fontIndex, fontSize, fontStyle, text, wrapWidth, index, out lineHeight, richText);

            float px = ResolveEffectiveFontSize(fontIndex, fontSize);
            RtlLayoutBlock block = GetOrBuildLayout(text, px, wrapWidth, richText);
            block.GetCursorPos(index, out float cx, out float cy, out lineHeight);
            return new Vector2(cx, cy);
        }

        public void TextSelectionRects(int fontIndex, float fontSize, FontStyle fontStyle, string text, float wrapWidth, int from, int to, List<Rect> rects, bool richText)
        {
            if (!ShouldIntercept(fontIndex, text))
            {
                _inner.TextSelectionRects(fontIndex, fontSize, fontStyle, text, wrapWidth, from, to, rects, richText);
                return;
            }

            if (rects == null)
                return;

            rects.Clear();
            float px = ResolveEffectiveFontSize(fontIndex, fontSize);
            RtlLayoutBlock block = GetOrBuildLayout(text, px, wrapWidth, richText);
            var tmp = new List<RtlSelectionRect>(8);
            block.GetSelectionRects(from, to, tmp);
            for (int i = 0; i < tmp.Count; i++)
            {
                RtlSelectionRect r = tmp[i];
                rects.Add(new Rect(r.X, r.Y, r.Width, r.Height));
            }
        }

        public void DrawText(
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
            float oneShotTrim = OneShotWidthTrim;
            OneShotWidthTrim = 0f;

            bool suppressMirror = false;
            if (InvertHorizontalAnchorDepth > 0 && !ActiveStatRow.Active)
            {
                anchor = InvertHorizontalAnchor(anchor);
                suppressMirror = true;
            }
            else if (ActiveStatRow.Active)
            {
                const float gutter = 8f;
                float labelWidth = ActiveStatRow.RowWidth - ActiveStatRow.ValueWidth;
                if (Math.Abs(rect.width - labelWidth) < 1f && rect.x <= 9f)
                {
                    rect = new Rect(
                        rect.x + ActiveStatRow.ValueWidth + gutter,
                        rect.y,
                        Math.Max(1f, rect.width - gutter),
                        rect.height);
                    anchor = SetHorizontalAnchor(anchor, 2);
                    if (clipRect.width > 0f && clipRect.height > 0f)
                        clipRect = rect;
                    suppressMirror = true;
                }
                else if (Math.Abs(rect.width - ActiveStatRow.ValueWidth) < 1f && rect.x > 9f)
                {
                    rect = new Rect(8f, rect.y, rect.width, rect.height);
                    anchor = SetHorizontalAnchor(anchor, 0);
                    if (clipRect.width > 0f && clipRect.height > 0f)
                        clipRect = rect;
                    suppressMirror = true;
                }
            }

            if (!ShouldIntercept(fontIndex, text))
            {
                _inner.DrawText(rect, text, fontIndex, fontSize, fontStyle, anchor, wordWrap, color, clipRect, richText);
                return;
            }

            DrawTextInternal(rect, text, fontIndex, fontSize, fontStyle, anchor, wordWrap, color, clipRect, richText, oneShotTrim, suppressMirror);
        }

        private void DrawTextInternal(
            Rect rect,
            string text,
            int fontIndex,
            float fontSize,
            FontStyle fontStyle,
            TextAnchor anchor,
            bool wordWrap,
            Color color,
            Rect clipRect,
            bool richText,
            float oneShotTrim,
            bool suppressMirror)
        {

            if (string.IsNullOrEmpty(text))
                return;

            float px = ResolveEffectiveFontSize(fontIndex, fontSize);
            float wrapWidth = wordWrap ? rect.width : -1f;
            RtlLayoutBlock block = GetOrBuildLayout(text, px, wrapWidth, richText);

            if (block.Lines.Count == 0)
                return;

            // RimWorld uses dummy rect widths (999f, 9999f, >=5000f) for single-line cursor/map-anchored
            // labels (e.g. Designator_Build, GenUI.DrawMouseAttachment, MouseoverReadout). Mirroring
            // Left->Right inside an unbounded sentinel rect throws labels 1000+ px away from their anchor.
            bool isUnboundedDummyRect = !wordWrap && (Math.Abs(rect.width - 999f) < 0.01f || rect.width >= 5000f);

            TextAnchor effectiveAnchor = anchor;
            ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
            bool rtlAlignEnabled = settings == null || settings.enableRTLAlignment;
            bool mirroredToRight = false;
            if (!suppressMirror && rtlAlignEnabled && TextFieldDrawDepth == 0 && !RTL_Support.suppressAnchorPatch && !isUnboundedDummyRect && block.AnyRtlParagraph)
            {
                TextAnchor mirrored = MirrorLeftAnchorToRight(anchor);
                mirroredToRight = mirrored != anchor;
                effectiveAnchor = mirrored;
            }

            // Widgets.ButtonTextSubtle and Dialog_InfoCard's title shift rect.x rightward without shrinking
            // rect.width, pushing rect.xMax past the right edge; compensate symmetrically when right-aligned.
            // Widgets.RadioButtonLabeled / CheckboxLabeledSelectable draw a 24px icon inside the right edge.
            Rect layoutRect = rect;
            float widthTrim = ButtonTextSubtleWidthTrim + RightReserveTrim + oneShotTrim;
            if (mirroredToRight)
            {
                float trimmedWidth = widthTrim > 0f
                    ? Math.Max(1f, rect.width - widthTrim)
                    : rect.width;

                float visibleRight = ComputeEffectiveVisibleRight(clipRect);
                float clampedWidth = RtlClipGeometry.ClampRightAlignedWidth(rect.x, trimmedWidth, visibleRight);
                if (Math.Abs(clampedWidth - rect.width) > 0.001f)
                {
                    layoutRect = new Rect(rect.x, rect.y, clampedWidth, rect.height);
                }
            }

            float blockStartY = ComputeVerticalStart(layoutRect, block.Height, effectiveAnchor);
            if (!suppressMirror && rtlAlignEnabled && !isUnboundedDummyRect && block.AnyRtlParagraph
                && TryComputeEffectiveVisibleVertical(clipRect, out float visibleTop, out float visibleBottom))
            {
                blockStartY = RtlClipGeometry.ClampVerticallyIntoView(blockStartY, block.Height, visibleTop, visibleBottom);
            }

            if (wordWrap
                && !isUnboundedDummyRect
                && block.AnyRtlParagraph
                && (Verse.Prefs.DevMode || settings?.enableDebugLogging == true))
            {
                _fontManager.Shaper.GetFontMetrics(px, out _, out _, out float singleLineH);
                if (_diagnostics.TryClaimHiddenLineReport(text, fontIndex, layoutRect.width, layoutRect.height, singleLineH, block.Lines.Count))
                {
                    RtlLayoutBlock singleLine = GetOrBuildLayout(text, px, -1f, richText);
                    string msg = $"[RTL Support] Wrapped label ({block.Lines.Count} lines, fullWidth={singleLine.Width:0.#}px) clipped inside 1-line box ({layoutRect.width:0.#}x{layoutRect.height:0.#}px, line={singleLineH:0.#}px): {text}";
                    Verse.Log.Warning(msg);
                    RTL_Support.LogFile(msg);
                }
            }
            Color32 baseColor = (Color32)color;

            if (baseColor.a == 0)
                return;

            bool globalBold = fontStyle == FontStyle.Bold || fontStyle == FontStyle.BoldAndItalic;
            bool globalItalic = fontStyle == FontStyle.Italic || fontStyle == FontStyle.BoldAndItalic;

            ResetVertexBuckets();

            for (int l = 0; l < block.Lines.Count; l++)
            {
                RtlLayoutLine line = block.Lines[l];
                float lineX = ComputeLineHorizontalStart(layoutRect, line.Width, effectiveAnchor);
                float lineBaselineY = blockStartY + line.TopY + line.Ascender;

                for (int g = 0; g < line.Glyphs.Count; g++)
                {
                    RtlLayoutGlyph glyph = line.Glyphs[g];
                    float rasterPx = Math.Max(4f, glyph.FontSize * VazirmatnShaper.OpticalScale);

                    if (!_fontManager.Atlas.TryGetOrRasterizeGlyph(glyph.GlyphId, glyph.Codepoint, rasterPx, out AtlasGlyphInfo info))
                        continue;
                    if (!info.HasBitmap)
                        continue;

                    Color32 glyphColor = glyph.Style.HasExplicitColor
                        ? new Color32(
                            glyph.Style.R,
                            glyph.Style.G,
                            glyph.Style.B,
                            (byte)((glyph.Style.A * baseColor.a) / 255))
                        : baseColor;

                    if (glyphColor.a == 0)
                        continue;

                    float gx = Mathf.Round(lineX + glyph.X + info.BearingX + glyph.XOffset);
                    float gy = Mathf.Round(lineBaselineY - info.BearingY - glyph.YOffset);
                    float w = info.Width;
                    float h = info.Height;

                    bool italic = globalItalic || glyph.Style.IsItalic;
                    float topSkew = italic ? h * ItalicShearFactor : 0f;

                    List<GuiVertex> bucket = GetOrCreateBucket(info.PageIndex);
                    EmitQuad(bucket, gx, gy, w, h, topSkew, info, glyphColor);

                    if (globalBold || glyph.Style.IsBold)
                    {
                        Color32 boldShadow = new Color32(glyphColor.r, glyphColor.g, glyphColor.b, (byte)(glyphColor.a * 3 / 4));
                        EmitQuad(bucket, gx + BoldOffsetPx, gy, w, h, topSkew, info, boldShadow);
                    }
                }
            }

            if (_activePageKeys.Count == 0)
                return;

            bool hasClip = clipRect.width > 0f && clipRect.height > 0f;
            if (hasClip)
                _inner.PushClipRect(clipRect);

            try
            {
                for (int i = 0; i < _activePageKeys.Count; i++)
                {
                    int pageIdx = _activePageKeys[i];
                    List<GuiVertex> verts = _pageVertexBuckets[pageIdx];
                    if (verts.Count == 0)
                        continue;

                    Texture2D tex = _fontManager.Atlas.GetPageTextureAndFlush(pageIdx);
                    if (tex == null)
                        continue;

                    _inner.DrawPrimitives(7, CollectionsMarshal.AsSpan(verts), tex, screenSpace: false);
                }
            }
            finally
            {
                if (hasClip)
                    _inner.PopClipRect();
            }
        }

        private bool ShouldIntercept(int fontIndex, string text)
        {
            if (!_fontManager.Atlas.IsAvailable || !_fontManager.HasVazirmatnData)
                return false;

            if (ContainsRtlScript(text))
                return true;

            if (RTL_Support.IsPersianActive())
            {
                ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
                bool enableFont = settings == null || settings.enablePersianFont;
                if (enableFont && (fontIndex < 0 || fontIndex <= 2 || _fontManager.IsVazirmatnFontIndex(fontIndex)))
                    return true;
            }

            return false;
        }

        private float ResolveEffectiveFontSize(int fontIndex, float explicitFontSize)
        {
            if (explicitFontSize > 0f)
                return explicitFontSize;

            float scale = Math.Max(0.75f, UserFontScale);
            return _fontManager.GetImportSize(fontIndex) * scale;
        }

        private float ComputeEffectiveVisibleRight(Rect explicitClipRect)
        {
            int innerGroups = _inner.GroupCount;
            if (innerGroups == 0 && _clipGeometry.Depth != 0)
                _clipGeometry.Clear();

            float visibleRight = float.PositiveInfinity;
            if (_clipGeometry.Depth == innerGroups && _clipGeometry.TryGetLocalVisibleRight(out float groupRight))
                visibleRight = groupRight;

            if (explicitClipRect.width > 0f && explicitClipRect.height > 0f)
                visibleRight = Math.Min(visibleRight, explicitClipRect.xMax);

            return visibleRight;
        }

        private bool TryComputeEffectiveVisibleVertical(Rect explicitClipRect, out float visibleTop, out float visibleBottom)
        {
            int innerGroups = _inner.GroupCount;
            if (innerGroups == 0 && _clipGeometry.Depth != 0)
                _clipGeometry.Clear();

            visibleTop = float.NegativeInfinity;
            visibleBottom = float.PositiveInfinity;
            bool hasBounds = false;

            if (_clipGeometry.Depth == innerGroups && _clipGeometry.TryGetLocalVisibleVertical(out float groupTop, out float groupBottom))
            {
                visibleTop = groupTop;
                visibleBottom = groupBottom;
                hasBounds = true;
            }

            if (explicitClipRect.width > 0f && explicitClipRect.height > 0f)
            {
                visibleTop = hasBounds ? Math.Max(visibleTop, explicitClipRect.y) : explicitClipRect.y;
                visibleBottom = hasBounds ? Math.Min(visibleBottom, explicitClipRect.yMax) : explicitClipRect.yMax;
                hasBounds = true;
            }

            return hasBounds;
        }

        private RtlLayoutBlock GetOrBuildLayout(string text, float effectivePx, float wrapWidth, bool richText)
        {
            int margin = Math.Max(0, Math.Min(WrapMarginPx, 12));
            var key = new LayoutCacheKey(text, effectivePx, wrapWidth, margin, richText);
            lock (_cacheLock)
            {
                if (_layoutCache.TryGetValue(key, out RtlLayoutBlock cached))
                    return cached;
            }

            RtlLayoutBlock built = RtlTextLayoutEngine.BuildLayout(
                _fontManager.Shaper,
                text,
                effectivePx,
                255, 255, 255, 255,
                wrapWidth,
                richText,
                wrapMargin: margin);

            lock (_cacheLock)
            {
                _layoutCache.Set(key, built);
            }

            return built;
        }

        private void ResetVertexBuckets()
        {
            for (int i = 0; i < _activePageKeys.Count; i++)
            {
                int k = _activePageKeys[i];
                if (_pageVertexBuckets.TryGetValue(k, out List<GuiVertex> list))
                    list.Clear();
            }
            _activePageKeys.Clear();
        }

        private List<GuiVertex> GetOrCreateBucket(int pageIndex)
        {
            if (!_pageVertexBuckets.TryGetValue(pageIndex, out List<GuiVertex> list))
            {
                list = new List<GuiVertex>(256);
                _pageVertexBuckets[pageIndex] = list;
            }
            if (list.Count == 0 && !_activePageKeys.Contains(pageIndex))
                _activePageKeys.Add(pageIndex);
            return list;
        }

        private static void EmitQuad(
            List<GuiVertex> verts,
            float x,
            float y,
            float w,
            float h,
            float topSkew,
            AtlasGlyphInfo info,
            Color32 color)
        {
            // Double-flip UV contract verified against UnityStubs Texture2D.SetPixels32 + ImGuiGuiBackend.DrawPrimitives(7):
            // Atlas rows are written top-down and UVs are top-down (V0 = top, V1 = bottom).
            verts.Add(new GuiVertex { position = new Vector2(x + topSkew, y), uv = new Vector2(info.U0, info.V0), color = color });
            verts.Add(new GuiVertex { position = new Vector2(x + w + topSkew, y), uv = new Vector2(info.U1, info.V0), color = color });
            verts.Add(new GuiVertex { position = new Vector2(x + w, y + h), uv = new Vector2(info.U1, info.V1), color = color });
            verts.Add(new GuiVertex { position = new Vector2(x, y + h), uv = new Vector2(info.U0, info.V1), color = color });
        }

        private static TextAnchor MirrorLeftAnchorToRight(TextAnchor anchor)
        {
            return anchor switch
            {
                TextAnchor.UpperLeft => TextAnchor.UpperRight,
                TextAnchor.MiddleLeft => TextAnchor.MiddleRight,
                TextAnchor.LowerLeft => TextAnchor.LowerRight,
                _ => anchor
            };
        }

        private static TextAnchor InvertHorizontalAnchor(TextAnchor anchor)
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

        private static TextAnchor SetHorizontalAnchor(TextAnchor anchor, int horizontal)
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

        private static float ComputeVerticalStart(Rect rect, float blockHeight, TextAnchor anchor)
        {
            return anchor switch
            {
                TextAnchor.MiddleLeft or TextAnchor.MiddleCenter or TextAnchor.MiddleRight
                    => rect.y + (rect.height - blockHeight) * 0.5f,
                TextAnchor.LowerLeft or TextAnchor.LowerCenter or TextAnchor.LowerRight
                    => rect.y + (rect.height - blockHeight),
                _ => rect.y
            };
        }

        private static float ComputeLineHorizontalStart(Rect rect, float lineWidth, TextAnchor anchor)
        {
            return anchor switch
            {
                TextAnchor.UpperRight or TextAnchor.MiddleRight or TextAnchor.LowerRight
                    => rect.x + rect.width - lineWidth,
                TextAnchor.UpperCenter or TextAnchor.MiddleCenter or TextAnchor.LowerCenter
                    => rect.x + (rect.width - lineWidth) * 0.5f,
                _ => rect.x
            };
        }

        private static bool ContainsRtlScript(string s)
        {
            if (string.IsNullOrEmpty(s))
                return false;

            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= '\u0600' && c <= '\u06FF')
                    || (c >= '\u0750' && c <= '\u077F')
                    || (c >= '\uFB50' && c <= '\uFEFC')
                    || (c >= '\u0590' && c <= '\u05FF')
                    || c == '\u200F'
                    || c == '\u061C')
                {
                    return true;
                }
            }
            return false;
        }

        public void DrawTexture(Rect rect, Texture image, ScaleMode scaleMode, Color color)
            => _inner.DrawTexture(rect, image, scaleMode, color);

        public void DrawTextureWithTexCoords(Rect rect, Texture image, Rect texCoords, Color color)
            => _inner.DrawTextureWithTexCoords(rect, image, texCoords, color);

        public void DrawTextureWithMaterial(Rect rect, Texture image, Rect texCoords, Color color, UnityEngine.Material material, global::Waylith.Rendering.Material passMaterial)
            => _inner.DrawTextureWithMaterial(rect, image, texCoords, color, material, passMaterial);

        public void FillRect(Rect rect, Color color)
            => _inner.FillRect(rect, color);

        public void FillRectRounded(Rect rect, Color color, float rounding)
            => _inner.FillRectRounded(rect, color, rounding);

        public void DrawTextureQuad(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, Texture image, Color color)
            => _inner.DrawTextureQuad(p0, p1, p2, p3, image, color);

        public void DrawPrimitives(int mode, ReadOnlySpan<GuiVertex> vertices, Texture texture, bool screenSpace)
            => _inner.DrawPrimitives(mode, vertices, texture, screenSpace);

        public void SetMatrix(Matrix4x4 matrix)
            => _inner.SetMatrix(matrix);

        public void PushGroup(Rect rect)
        {
            _clipGeometry.PushGroup(rect.x, rect.y, rect.width, rect.height);
            _inner.PushGroup(rect);
        }

        public void PushScrollView(Rect clipRect, Vector2 contentOffset)
        {
            _clipGeometry.PushScrollView(clipRect.x, clipRect.y, clipRect.width, clipRect.height, contentOffset.x, contentOffset.y);
            _inner.PushScrollView(clipRect, contentOffset);
        }

        public void PopGroup()
        {
            _clipGeometry.Pop();
            _inner.PopGroup();
        }

        public void GetGroup(int index, out Rect rect, out Vector2 contentOrigin)
            => _inner.GetGroup(index, out rect, out contentOrigin);

        public void BeginWindowContent(Rect windowRect)
            => _inner.BeginWindowContent(windowRect);

        public void EndWindowContent()
            => _inner.EndWindowContent();

        public void PushClipRect(Rect rect)
            => _inner.PushClipRect(rect);

        public void PopClipRect()
            => _inner.PopClipRect();

        public void ActiveRenderTextureChanged(RenderTexture active)
            => _inner.ActiveRenderTextureChanged(active);

        public void SetTextLanguage(string languageFolderName)
            => _inner.SetTextLanguage(languageFolderName);

        public Vector2 ScreenToGuiPoint(Vector2 screenPoint)
            => _inner.ScreenToGuiPoint(screenPoint);

        public Vector2 GuiToScreenPoint(Vector2 guiPoint)
            => _inner.GuiToScreenPoint(guiPoint);

        public Vector2 GuiToDevicePoint(Vector2 guiPoint)
            => _inner.GuiToDevicePoint(guiPoint);
    }
}
