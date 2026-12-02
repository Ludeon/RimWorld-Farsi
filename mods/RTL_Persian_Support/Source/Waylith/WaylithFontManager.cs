using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using RTL_Persian.TextRendering;
using TMPro;
using UnityEngine;
using UnityStubs.Gui;
using Verse;

namespace RTL_Persian.Waylith
{
    internal sealed class VazirmatnShaper : IRtlGlyphShaper
    {
        // Uniform optical scale so Vazirmatn x-height matches Latin UI proportions
        // without changing glyph cluster boundaries between Persian and Latin runs.
        public const float OpticalScale = 0.88f;

        private readonly WaylithFontManager _manager;
        private RtlGlyphOut[] _nativeBuffer = new RtlGlyphOut[256];

        public VazirmatnShaper(WaylithFontManager manager)
        {
            _manager = manager ?? throw new ArgumentNullException(nameof(manager));
        }

        public void GetFontMetrics(float pixelSize, out float ascender, out float descender, out float lineHeight)
        {
            float effPx = Math.Max(4f, pixelSize * OpticalScale);
            if (_manager.NativeShaperFont != IntPtr.Zero
                && NativeShaperInterop.GetFontMetrics(_manager.NativeShaperFont, effPx, out float hbAsc, out float hbDesc, out float hbGap))
            {
                ascender = hbAsc;
                descender = hbDesc;
                lineHeight = Math.Max(pixelSize * 1.15f, (hbAsc - hbDesc) + Math.Max(0f, hbGap));
                return;
            }

            if (_manager.Atlas.IsAvailable)
            {
                _manager.Atlas.GetFontMetrics(effPx, out ascender, out descender, out float atlasLh);
                lineHeight = Math.Max(pixelSize * 1.15f, atlasLh);
                return;
            }

            ascender = effPx * 0.85f;
            descender = -effPx * 0.25f;
            lineHeight = pixelSize * 1.25f;
        }

        public void MeasureClusterAdvances(
            string text,
            int start,
            int length,
            float pixelSize,
            int baseDirOverride,
            float[] advancesOut,
            out bool baseIsRtl)
        {
            Array.Clear(advancesOut, 0, length);
            baseIsRtl = baseDirOverride == 1;

            if (string.IsNullOrEmpty(text) || length <= 0)
                return;

            float effPx = Math.Max(4f, pixelSize * OpticalScale);

            if (_manager.NativeShaperFont != IntPtr.Zero)
            {
                lock (_manager.NativeShapeLock)
                {
                    if (NativeShaperInterop.ShapeLine(
                        _manager.NativeShaperFont,
                        text,
                        start,
                        length,
                        baseDirOverride,
                        effPx,
                        ref _nativeBuffer,
                        out int glyphCount,
                        out _,
                        out baseIsRtl))
                    {
                        for (int i = 0; i < glyphCount; i++)
                        {
                            RtlGlyphOut g = _nativeBuffer[i];
                            int cluster = (int)g.Cluster;
                            if (cluster < 0 || cluster >= length)
                                continue;

                            float adv = g.GlyphId != 0
                                ? g.XAdvance
                                : _manager.Atlas.MeasureFallbackCharAdvance(text[start + cluster], effPx);

                            advancesOut[cluster] += adv;
                        }
                        return;
                    }
                }
            }

            // Managed Presentation Forms fallback when native rtl_shaper library is absent
            string slice = text.Substring(start, length);
            string shaped = PersianShaper.Shape(slice, out int[] shapedToPlain);
            baseIsRtl = baseDirOverride >= 0
                ? baseDirOverride == 1
                : Uax9Bidi.IsRtlParagraph(slice, skipRichTags: false);

            for (int k = 0; k < shaped.Length; k++)
            {
                int plainIdx = shapedToPlain != null && k < shapedToPlain.Length ? shapedToPlain[k] : k;
                if (plainIdx < 0 || plainIdx >= length)
                    continue;

                advancesOut[plainIdx] += _manager.Atlas.MeasureFallbackCharAdvance(shaped[k], effPx);
            }
        }

        public bool ShapeVisualLine(
            string text,
            int start,
            int length,
            float pixelSize,
            int baseDirOverride,
            List<RtlShapedRunGlyph> outGlyphs,
            out float totalAdvance,
            out bool baseIsRtl)
        {
            outGlyphs.Clear();
            totalAdvance = 0f;
            baseIsRtl = baseDirOverride == 1;

            if (string.IsNullOrEmpty(text) || length <= 0)
                return true;

            float effPx = Math.Max(4f, pixelSize * OpticalScale);

            if (_manager.NativeShaperFont != IntPtr.Zero)
            {
                lock (_manager.NativeShapeLock)
                {
                    if (NativeShaperInterop.ShapeLine(
                        _manager.NativeShaperFont,
                        text,
                        start,
                        length,
                        baseDirOverride,
                        effPx,
                        ref _nativeBuffer,
                        out int glyphCount,
                        out _,
                        out baseIsRtl))
                    {
                        for (int i = 0; i < glyphCount; i++)
                        {
                            RtlGlyphOut g = _nativeBuffer[i];
                            int cluster = Math.Max(0, Math.Min((int)g.Cluster, length - 1));
                            char logicalCh = text[start + cluster];

                            float xAdv = g.GlyphId != 0
                                ? g.XAdvance
                                : _manager.Atlas.MeasureFallbackCharAdvance(logicalCh, effPx);

                            outGlyphs.Add(new RtlShapedRunGlyph
                            {
                                GlyphId = g.GlyphId,
                                Codepoint = logicalCh,
                                Cluster = cluster,
                                XOffset = g.XOffset,
                                YOffset = g.YOffset,
                                XAdvance = xAdv,
                                IsRtl = g.IsRtl != 0
                            });
                            totalAdvance += xAdv;
                        }
                        return true;
                    }
                }
            }

            // Managed Presentation Forms + UAX #9 BiDi fallback
            string slice = text.Substring(start, length);
            string shaped = PersianShaper.Shape(slice, out int[] shapedToPlain);
            baseIsRtl = baseDirOverride >= 0
                ? baseDirOverride == 1
                : Uax9Bidi.IsRtlParagraph(slice, skipRichTags: false);

            string visual = Uax9Bidi.ReorderLogicalToVisual(shaped, out int[] visualToShaped);
            for (int v = 0; v < visual.Length; v++)
            {
                char ch = visual[v];
                int sIdx = visualToShaped != null && v < visualToShaped.Length ? visualToShaped[v] : v;
                int plainIdx = shapedToPlain != null && sIdx < shapedToPlain.Length
                    ? Math.Max(0, Math.Min(shapedToPlain[sIdx], length - 1))
                    : 0;

                float adv = _manager.Atlas.MeasureFallbackCharAdvance(ch, effPx);
                bool charRtl = baseIsRtl || Uax9Bidi.IsRtlParagraph(ch.ToString(), skipRichTags: false);

                outGlyphs.Add(new RtlShapedRunGlyph
                {
                    GlyphId = 0,
                    Codepoint = ch,
                    Cluster = plainIdx,
                    XOffset = 0f,
                    YOffset = 0f,
                    XAdvance = adv,
                    IsRtl = charRtl
                });
                totalAdvance += adv;
            }

            return true;
        }
    }

    internal sealed class WaylithFontManager : IDisposable
    {
        private static readonly float[] CanonicalImportSizes = { 12f, 14f, 21f };

        private static readonly FieldInfo FontsField = AccessTools.Field(typeof(Text), "fonts");
        private static readonly FieldInfo LineHeightsField = AccessTools.Field(typeof(Text), "lineHeights");
        private static readonly FieldInfo SpaceBetweenLinesField = AccessTools.Field(typeof(Text), "spaceBetweenLines");

        private readonly object _sync = new object();
        private byte[] _vazirmatnBytes;
        private readonly Dictionary<IGuiBackend, int[]> _registeredIndicesByBackend = new Dictionary<IGuiBackend, int[]>();
        private readonly HashSet<int> _allVazirmatnFontIndices = new HashSet<int>();
        private readonly Dictionary<int, float> _importSizeByFontIndex = new Dictionary<int, float>();
        private readonly Font[] _vazirmatnFonts = new Font[3];

        private Font[] _originalFonts;
        private Font[] _originalStyleFonts;
        private int[] _baseFontSizes;
        private int[] _baseTextFieldSizes;
        private int[] _baseTextAreaSizes;
        private int[] _baseTextAreaReadOnlySizes;
        private float[] _baseLineHeights;
        private float[] _baseSpaceBetweenLines;

        public NativeFreeTypeAtlas Atlas { get; } = new NativeFreeTypeAtlas();
        public VazirmatnShaper Shaper { get; }
        public IntPtr NativeShaperFont { get; private set; }
        public object NativeShapeLock { get; } = new object();
        public TMP_FontAsset VazirmatnTmpFontAsset { get; private set; }
        public bool HasVazirmatnData => _vazirmatnBytes != null && _vazirmatnBytes.Length > 0;

        public WaylithFontManager()
        {
            Shaper = new VazirmatnShaper(this);
        }

        public bool Initialize(string modRootDir)
        {
            lock (_sync)
            {
                if (HasVazirmatnData)
                    return true;

                string ttfPath = !string.IsNullOrEmpty(modRootDir)
                    ? Path.Combine(modRootDir, "Vazirmatn.ttf")
                    : null;

                if (string.IsNullOrEmpty(ttfPath) || !File.Exists(ttfPath))
                {
                    RTL_Support.LogFile($"Vazirmatn.ttf not found at '{ttfPath}'.");
                    return false;
                }

                _vazirmatnBytes = File.ReadAllBytes(ttfPath);
                if (_vazirmatnBytes.Length == 0)
                    return false;

                if (!Atlas.Initialize(_vazirmatnBytes))
                {
                    RTL_Support.LogFile($"NativeFreeTypeAtlas init failed: {Atlas.LastError}");
                }

                if (NativeShaperInterop.TryLoad(modRootDir))
                {
                    NativeShaperFont = NativeShaperInterop.CreateFont(_vazirmatnBytes);
                    RTL_Support.LogFile($"Native HarfBuzz/SheenBidi shaper active ({NativeShaperInterop.LoadedLibraryPath}).");
                }
                else
                {
                    RTL_Support.LogFile($"Native shaper unavailable ({NativeShaperInterop.LastLoadError}); using Managed+FreeType fallback.");
                }

                return true;
            }
        }

        public void EnsureFontsRegistered(IGuiBackend rawBackend)
        {
            if (rawBackend == null || !HasVazirmatnData)
                return;

            lock (_sync)
            {
                if (!_registeredIndicesByBackend.TryGetValue(rawBackend, out int[] indices))
                {
                    indices = new int[3];
                    for (int i = 0; i < 3; i++)
                    {
                        float importSize = CanonicalImportSizes[i];
                        int idx = rawBackend.RegisterFont("Vazirmatn", _vazirmatnBytes, importSize, 0);
                        indices[i] = idx;
                        if (idx >= 0)
                        {
                            _allVazirmatnFontIndices.Add(idx);
                            _importSizeByFontIndex[idx] = importSize;
                        }
                    }
                    _registeredIndicesByBackend[rawBackend] = indices;
                }

                for (int i = 0; i < 3; i++)
                {
                    if (indices[i] < 0)
                        continue;

                    if (_vazirmatnFonts[i] == null)
                    {
                        _vazirmatnFonts[i] = new Font($"Vazirmatn_{i}") { GameFontIndex = indices[i] };
                    }
                    else if (_vazirmatnFonts[i].GameFontIndex != indices[i])
                    {
                        _vazirmatnFonts[i].GameFontIndex = indices[i];
                    }
                }

                if (VazirmatnTmpFontAsset == null && _vazirmatnFonts[(int)GameFont.Medium] != null)
                {
                    try
                    {
                        VazirmatnTmpFontAsset = TMP_FontAsset.CreateFontAsset(_vazirmatnFonts[(int)GameFont.Medium]);
                    }
                    catch (Exception ex)
                    {
                        RTL_Support.LogFile($"TMP_FontAsset creation failed: {ex.Message}");
                    }
                }
            }
        }

        public bool IsVazirmatnFontIndex(int fontIndex)
        {
            lock (_sync)
            {
                return _allVazirmatnFontIndices.Contains(fontIndex);
            }
        }

        public float GetImportSize(int fontIndex)
        {
            lock (_sync)
            {
                if (_importSizeByFontIndex.TryGetValue(fontIndex, out float sz))
                    return sz;
            }

            return fontIndex switch
            {
                0 => 12f,
                2 => 21f,
                _ => 14f
            };
        }

        public Font GetVazirmatnGameFont(GameFont gf)
        {
            int idx = Math.Max(0, Math.Min((int)gf, _vazirmatnFonts.Length - 1));
            return _vazirmatnFonts[idx];
        }

        public void ApplyFontsToRimWorld(IGuiBackend activeBackend, bool isPersianActive, bool enableFont, float userScale)
        {
            if (GUI.skin == null || Text.fontStyles == null || Text.fontStyles.Length == 0)
                return;

            CacheOriginalsOnce();
            EnsureFontsRegistered(activeBackend);

            float clampedScale = Math.Max(0.75f, Math.Min(userScale, 1.50f));

            if (isPersianActive && enableFont && _vazirmatnFonts[0] != null)
            {
                if (FontsField?.GetValue(null) is Font[] fontsArr)
                {
                    for (int i = 0; i < Math.Min(fontsArr.Length, _vazirmatnFonts.Length); i++)
                    {
                        if (_vazirmatnFonts[i] != null)
                            fontsArr[i] = _vazirmatnFonts[i];
                    }
                }

                ApplyStyleGroup(Text.fontStyles, _baseFontSizes, _vazirmatnFonts, clampedScale);
                ApplyStyleGroup(Text.textFieldStyles, _baseTextFieldSizes, _vazirmatnFonts, clampedScale);
                ApplyStyleGroup(Text.textAreaStyles, _baseTextAreaSizes, _vazirmatnFonts, clampedScale);
                ApplyStyleGroup(Text.textAreaReadOnlyStyles, _baseTextAreaReadOnlySizes, _vazirmatnFonts, clampedScale);

                GUI.skin.font = _vazirmatnFonts[(int)GameFont.Small];
                GUI.skin.label.font = _vazirmatnFonts[(int)GameFont.Small];
                GUI.skin.button.font = _vazirmatnFonts[(int)GameFont.Small];
                GUI.skin.textField.font = _vazirmatnFonts[(int)GameFont.Small];
                GUI.skin.textArea.font = _vazirmatnFonts[(int)GameFont.Small];

                UpdateLineMetrics(clampedScale);
            }
            else
            {
                RestoreOriginals();
            }

            Widgets.ClearLabelCache();
        }

        public void Dispose()
        {
            lock (_sync)
            {
                Atlas.Dispose();
                if (NativeShaperFont != IntPtr.Zero)
                {
                    NativeShaperInterop.DestroyFont(NativeShaperFont);
                    NativeShaperFont = IntPtr.Zero;
                }
            }
        }

        private void CacheOriginalsOnce()
        {
            if (_originalFonts == null && FontsField?.GetValue(null) is Font[] fa)
                _originalFonts = (Font[])fa.Clone();

            if (_originalStyleFonts == null && Text.fontStyles != null)
            {
                _originalStyleFonts = new Font[Text.fontStyles.Length];
                for (int i = 0; i < Text.fontStyles.Length; i++)
                    _originalStyleFonts[i] = Text.fontStyles[i]?.font;
            }

            _baseFontSizes ??= CaptureStyleSizes(Text.fontStyles);
            _baseTextFieldSizes ??= CaptureStyleSizes(Text.textFieldStyles);
            _baseTextAreaSizes ??= CaptureStyleSizes(Text.textAreaStyles);
            _baseTextAreaReadOnlySizes ??= CaptureStyleSizes(Text.textAreaReadOnlyStyles);

            if (_baseLineHeights == null && LineHeightsField?.GetValue(null) is float[] lh)
                _baseLineHeights = (float[])lh.Clone();

            if (_baseSpaceBetweenLines == null && SpaceBetweenLinesField?.GetValue(null) is float[] sb)
                _baseSpaceBetweenLines = (float[])sb.Clone();
        }

        private static int[] CaptureStyleSizes(GUIStyle[] styles)
        {
            if (styles == null)
                return null;

            int[] arr = new int[styles.Length];
            for (int i = 0; i < styles.Length; i++)
                arr[i] = styles[i]?.fontSize ?? 0;
            return arr;
        }

        private static void ApplyStyleGroup(GUIStyle[] styles, int[] baseSizes, Font[] vazirFonts, float scale)
        {
            if (styles == null)
                return;

            for (int i = 0; i < styles.Length; i++)
            {
                GUIStyle s = styles[i];
                if (s == null)
                    continue;

                Font f = i < vazirFonts.Length ? vazirFonts[i] : vazirFonts[Math.Min(1, vazirFonts.Length - 1)];
                if (f != null)
                    s.font = f;

                int rawBase = baseSizes != null && i < baseSizes.Length && baseSizes[i] > 0
                    ? baseSizes[i]
                    : (int)CanonicalImportSizes[Math.Min(i, CanonicalImportSizes.Length - 1)];

                s.fontSize = Math.Max(8, Mathf.RoundToInt(rawBase * scale));
            }
        }

        private void UpdateLineMetrics(float scale)
        {
            if (_baseLineHeights != null && LineHeightsField?.GetValue(null) is float[] lhArr)
            {
                for (int i = 0; i < Math.Min(lhArr.Length, _baseLineHeights.Length); i++)
                {
                    float basePx = _baseFontSizes != null && i < _baseFontSizes.Length && _baseFontSizes[i] > 0
                        ? _baseFontSizes[i]
                        : CanonicalImportSizes[Math.Min(i, CanonicalImportSizes.Length - 1)];
                    Shaper.GetFontMetrics(basePx * scale, out _, out _, out float shapedLh);
                    lhArr[i] = Mathf.Max(_baseLineHeights[i] * scale, shapedLh);
                }
            }

            if (_baseSpaceBetweenLines != null && SpaceBetweenLinesField?.GetValue(null) is float[] sbArr)
            {
                for (int i = 0; i < Math.Min(sbArr.Length, _baseSpaceBetweenLines.Length); i++)
                    sbArr[i] = _baseSpaceBetweenLines[i] * scale;
            }
        }

        private void RestoreOriginals()
        {
            if (_originalFonts != null && FontsField?.GetValue(null) is Font[] fa)
            {
                for (int i = 0; i < Math.Min(fa.Length, _originalFonts.Length); i++)
                    fa[i] = _originalFonts[i];
            }

            RestoreStyleGroup(Text.fontStyles, _baseFontSizes);
            RestoreStyleGroup(Text.textFieldStyles, _baseTextFieldSizes);
            RestoreStyleGroup(Text.textAreaStyles, _baseTextAreaSizes);
            RestoreStyleGroup(Text.textAreaReadOnlyStyles, _baseTextAreaReadOnlySizes);

            if (_baseLineHeights != null && LineHeightsField?.GetValue(null) is float[] lh)
                Array.Copy(_baseLineHeights, lh, Math.Min(_baseLineHeights.Length, lh.Length));

            if (_baseSpaceBetweenLines != null && SpaceBetweenLinesField?.GetValue(null) is float[] sb)
                Array.Copy(_baseSpaceBetweenLines, sb, Math.Min(_baseSpaceBetweenLines.Length, sb.Length));
        }

        private void RestoreStyleGroup(GUIStyle[] styles, int[] baseSizes)
        {
            if (styles == null || _originalStyleFonts == null)
                return;

            for (int i = 0; i < styles.Length; i++)
            {
                if (styles[i] == null)
                    continue;
                if (i < _originalStyleFonts.Length && _originalStyleFonts[i] != null)
                    styles[i].font = _originalStyleFonts[i];
                if (baseSizes != null && i < baseSizes.Length)
                    styles[i].fontSize = baseSizes[i];
            }
        }
    }
}
