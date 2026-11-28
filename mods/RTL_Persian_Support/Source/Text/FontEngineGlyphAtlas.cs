using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Rasterizes arbitrary OpenType glyph indices via Unity 2022.3's built-in
    /// TextCore FontEngine (FreeType inside UnityPlayer) into premade white+alpha
    /// RGBA32 Texture2D atlas pages compatible with GUI.DrawTextureWithTexCoords.
    /// </summary>
    internal sealed class FontEngineGlyphAtlas
    {
        public struct CachedGlyph
        {
            public bool HasPixels;
            public Texture2D AtlasTexture;
            public Rect UvRect;
            public float Width;
            public float Height;
            public float BearingX;
            public float BearingY;
            public float AdvanceX;
        }

        private readonly struct GlyphCacheKey : IEquatable<GlyphCacheKey>
        {
            public readonly string FontKey;
            public readonly int PointSize;
            public readonly uint GlyphId;

            public GlyphCacheKey(string fontKey, int pointSize, uint glyphId)
            {
                FontKey = fontKey;
                PointSize = pointSize;
                GlyphId = glyphId;
            }

            public bool Equals(GlyphCacheKey other)
            {
                return PointSize == other.PointSize
                    && GlyphId == other.GlyphId
                    && string.Equals(FontKey, other.FontKey, StringComparison.Ordinal);
            }

            public override bool Equals(object obj) => obj is GlyphCacheKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = FontKey != null ? FontKey.GetHashCode() : 0;
                    h = (h * 397) ^ PointSize;
                    h = (h * 397) ^ (int)GlyphId;
                    return h;
                }
            }
        }

        private sealed class RegisteredFont
        {
            public string Key;
            public byte[] Bytes;
            public IntPtr NativeHandle;
        }

        private sealed class AtlasPage
        {
            public Texture2D Texture;
            public int CursorX;
            public int CursorY;
            public int ShelfHeight;
            public bool Dirty;
        }

        private delegate FontEngineError RenderGlyphsToBufferDelegate(
            List<Glyph> glyphs,
            int padding,
            GlyphRenderMode renderMode,
            byte[] texBuffer,
            int texWidth,
            int texHeight
        );

        private const int AtlasSize = 1024;
        private const int GlyphPadding = 1;

        private static readonly RenderGlyphsToBufferDelegate RenderGlyphsToBuffer = BuildRenderDelegate();

        private readonly Dictionary<string, RegisteredFont> _fonts = new Dictionary<string, RegisteredFont>(StringComparer.Ordinal);
        private readonly Dictionary<GlyphCacheKey, CachedGlyph> _glyphs = new Dictionary<GlyphCacheKey, CachedGlyph>();
        private readonly List<AtlasPage> _pages = new List<AtlasPage>();
        private readonly List<Glyph> _singleGlyphList = new List<Glyph>(1);

        private bool _fontEngineReady;
        private string _activeFaceFontKey;
        private int _activeFacePointSize;
        private byte[] _alphaScratch = new byte[128 * 128];
        private Color32[] _rgbaScratch = new Color32[128 * 128];

        private static RenderGlyphsToBufferDelegate BuildRenderDelegate()
        {
            var mi = AccessTools.Method(
                typeof(FontEngine),
                "RenderGlyphsToTexture",
                new[] { typeof(List<Glyph>), typeof(int), typeof(GlyphRenderMode), typeof(byte[]), typeof(int), typeof(int) }
            );
            if (mi == null)
                return null;
            return (RenderGlyphsToBufferDelegate)Delegate.CreateDelegate(typeof(RenderGlyphsToBufferDelegate), mi);
        }

        public static bool IsSupported => RenderGlyphsToBuffer != null && NativeShaperInterop.IsAvailable;

        public IntPtr RegisterFont(string fontKey, byte[] ttfBytes)
        {
            if (string.IsNullOrEmpty(fontKey) || ttfBytes == null || ttfBytes.Length == 0 || !IsSupported)
                return IntPtr.Zero;

            if (_fonts.TryGetValue(fontKey, out var existing))
                return existing.NativeHandle;

            IntPtr native = NativeShaperInterop.CreateFont(ttfBytes);
            if (native == IntPtr.Zero)
                return IntPtr.Zero;

            _fonts[fontKey] = new RegisteredFont
            {
                Key = fontKey,
                Bytes = ttfBytes,
                NativeHandle = native
            };
            return native;
        }

        public bool TryGetNativeFont(string fontKey, out IntPtr nativeHandle)
        {
            if (!string.IsNullOrEmpty(fontKey) && _fonts.TryGetValue(fontKey, out var reg))
            {
                nativeHandle = reg.NativeHandle;
                return nativeHandle != IntPtr.Zero;
            }
            nativeHandle = IntPtr.Zero;
            return false;
        }

        public bool TryGetOrRasterizeGlyph(string fontKey, int pointSize, uint glyphId, out CachedGlyph result)
        {
            var key = new GlyphCacheKey(fontKey, pointSize, glyphId);
            if (_glyphs.TryGetValue(key, out result))
            {
                if (!result.HasPixels || result.AtlasTexture != null)
                    return true;
                _glyphs.Remove(key);
            }

            if (!IsSupported || !_fonts.TryGetValue(fontKey, out var reg))
            {
                result = default;
                return false;
            }

            EnsureFontFaceLoaded(reg, pointSize);

            if (!FontEngine.TryGetGlyphWithIndexValue(glyphId, GlyphLoadFlags.LOAD_DEFAULT, out Glyph glyph))
            {
                result = default;
                return false;
            }

            GlyphMetrics m = glyph.metrics;
            int gw = Mathf.CeilToInt(m.width);
            int gh = Mathf.CeilToInt(m.height);

            if (gw <= 0 || gh <= 0)
            {
                result = new CachedGlyph
                {
                    HasPixels = false,
                    AdvanceX = m.horizontalAdvance
                };
                _glyphs[key] = result;
                return true;
            }

            int slotW = gw + GlyphPadding * 2;
            int slotH = gh + GlyphPadding * 2;
            if (slotW > AtlasSize || slotH > AtlasSize)
            {
                result = default;
                return false;
            }

            int neededPixels = slotW * slotH;
            if (_alphaScratch.Length < neededPixels)
            {
                _alphaScratch = new byte[neededPixels];
                _rgbaScratch = new Color32[neededPixels];
            }
            Array.Clear(_alphaScratch, 0, neededPixels);

            glyph.glyphRect = new GlyphRect(GlyphPadding, GlyphPadding, gw, gh);
            _singleGlyphList.Clear();
            _singleGlyphList.Add(glyph);

            FontEngineError err = RenderGlyphsToBuffer(
                _singleGlyphList,
                GlyphPadding,
                GlyphRenderMode.SMOOTH_HINTED,
                _alphaScratch,
                slotW,
                slotH
            );
            _singleGlyphList.Clear();

            if (err != FontEngineError.Success)
            {
                result = default;
                return false;
            }

            AtlasPage page = AllocateSlot(slotW, slotH, out int slotX, out int slotY);
            if (page == null)
            {
                result = default;
                return false;
            }

            for (int i = 0; i < neededPixels; i++)
            {
                _rgbaScratch[i] = new Color32(255, 255, 255, _alphaScratch[i]);
            }

            if (_rgbaScratch.Length == neededPixels)
            {
                page.Texture.SetPixels32(slotX, slotY, slotW, slotH, _rgbaScratch);
            }
            else
            {
                var exactPixels = new Color32[neededPixels];
                Array.Copy(_rgbaScratch, exactPixels, neededPixels);
                page.Texture.SetPixels32(slotX, slotY, slotW, slotH, exactPixels);
            }
            page.Dirty = true;

            result = new CachedGlyph
            {
                HasPixels = true,
                AtlasTexture = page.Texture,
                UvRect = new Rect(
                    (slotX + GlyphPadding) / (float)AtlasSize,
                    (slotY + GlyphPadding) / (float)AtlasSize,
                    gw / (float)AtlasSize,
                    gh / (float)AtlasSize
                ),
                Width = gw,
                Height = gh,
                BearingX = m.horizontalBearingX,
                BearingY = m.horizontalBearingY,
                AdvanceX = m.horizontalAdvance
            };
            _glyphs[key] = result;
            return true;
        }

        public void FlushDirtyPages()
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                AtlasPage page = _pages[i];
                if (page.Dirty && page.Texture != null)
                {
                    page.Texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                    page.Dirty = false;
                }
            }
        }

        public void ClearAtlas()
        {
            _glyphs.Clear();
            for (int i = 0; i < _pages.Count; i++)
            {
                if (_pages[i].Texture != null)
                    UnityEngine.Object.Destroy(_pages[i].Texture);
            }
            _pages.Clear();
            _activeFaceFontKey = null;
            _activeFacePointSize = 0;
        }

        private void EnsureFontFaceLoaded(RegisteredFont reg, int pointSize)
        {
            if (!_fontEngineReady)
            {
                FontEngine.InitializeFontEngine();
                _fontEngineReady = true;
            }

            if (!string.Equals(_activeFaceFontKey, reg.Key, StringComparison.Ordinal) || _activeFacePointSize != pointSize)
            {
                FontEngine.LoadFontFace(reg.Bytes, pointSize);
                _activeFaceFontKey = reg.Key;
                _activeFacePointSize = pointSize;
            }
        }

        private AtlasPage AllocateSlot(int width, int height, out int x, out int y)
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                if (TryAllocOnPage(_pages[i], width, height, out x, out y))
                    return _pages[i];
            }

            AtlasPage page = CreatePage();
            if (TryAllocOnPage(page, width, height, out x, out y))
                return page;

            x = 0;
            y = 0;
            return null;
        }

        private static bool TryAllocOnPage(AtlasPage page, int w, int h, out int x, out int y)
        {
            if (page.Texture == null)
            {
                x = 0;
                y = 0;
                return false;
            }

            if (page.CursorX + w <= AtlasSize && page.CursorY + h <= AtlasSize)
            {
                x = page.CursorX;
                y = page.CursorY;
                page.CursorX += w;
                if (h > page.ShelfHeight) page.ShelfHeight = h;
                return true;
            }

            int nextY = page.CursorY + page.ShelfHeight;
            if (nextY + h <= AtlasSize && w <= AtlasSize)
            {
                page.CursorX = w;
                page.CursorY = nextY;
                page.ShelfHeight = h;
                x = 0;
                y = nextY;
                return true;
            }

            x = 0;
            y = 0;
            return false;
        }

        private AtlasPage CreatePage()
        {
            var tex = new Texture2D(AtlasSize, AtlasSize, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };
            var clear = new Color32[AtlasSize * AtlasSize];
            var transparentWhite = new Color32(255, 255, 255, 0);
            for (int i = 0; i < clear.Length; i++)
                clear[i] = transparentWhite;
            tex.SetPixels32(clear);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);

            var page = new AtlasPage { Texture = tex };
            _pages.Add(page);
            return page;
        }
    }
}
