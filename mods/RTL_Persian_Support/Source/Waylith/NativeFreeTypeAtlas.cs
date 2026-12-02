using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using UnityEngine;
using Waylith.Assets;

namespace RTL_Persian.Waylith
{
    internal readonly struct AtlasGlyphInfo
    {
        public readonly int PageIndex;
        public readonly int AtlasX;
        public readonly int AtlasY;
        public readonly int Width;
        public readonly int Height;
        public readonly float U0;
        public readonly float V0;
        public readonly float U1;
        public readonly float V1;
        public readonly int BearingX;
        public readonly int BearingY;
        public readonly float AdvanceX;

        public AtlasGlyphInfo(
            int pageIndex,
            int atlasX,
            int atlasY,
            int width,
            int height,
            int atlasSize,
            int bearingX,
            int bearingY,
            float advanceX)
        {
            PageIndex = pageIndex;
            AtlasX = atlasX;
            AtlasY = atlasY;
            Width = width;
            Height = height;
            float inv = 1.0f / atlasSize;
            U0 = atlasX * inv;
            V0 = atlasY * inv;
            U1 = (atlasX + width) * inv;
            V1 = (atlasY + height) * inv;
            BearingX = bearingX;
            BearingY = bearingY;
            AdvanceX = advanceX;
        }

        public bool HasBitmap => Width > 0 && Height > 0;
    }

    internal sealed class NativeFreeTypeAtlas : IDisposable
    {
        private const int AtlasSize = 1024;
        private const int GlyphPadding = 1;
        private const int FT_LOAD_DEFAULT = 0;
        private const int FT_LOAD_RENDER = 4;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FtInitFreeTypeDelegate(out IntPtr library);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FtDoneFreeTypeDelegate(IntPtr library);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FtNewMemoryFaceWinDelegate(IntPtr library, IntPtr fileBase, int fileSize, int faceIndex, out IntPtr aface);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FtNewMemoryFaceUnixDelegate(IntPtr library, IntPtr fileBase, nint fileSize, nint faceIndex, out IntPtr aface);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FtDoneFaceDelegate(IntPtr face);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FtSetPixelSizesDelegate(IntPtr face, uint pixelWidth, uint pixelHeight);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate uint FtGetCharIndexDelegate(IntPtr face, uint charCode);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FtLoadGlyphDelegate(IntPtr face, uint glyphIndex, int loadFlags);

        private sealed class FaceEntry : IDisposable
        {
            public readonly IntPtr Face;
            public readonly GCHandle PinnedData;
            public uint CurrentPixelSize;

            public FaceEntry(IntPtr face, GCHandle pinnedData)
            {
                Face = face;
                PinnedData = pinnedData;
            }

            public void Dispose()
            {
                if (PinnedData.IsAllocated)
                    PinnedData.Free();
            }
        }

        internal sealed class AtlasPage : IDisposable
        {
            public Texture2D Texture;
            public Color32[] Pixels;
            public int CursorX = GlyphPadding;
            public int CursorY = GlyphPadding;
            public int ShelfHeight;
            public bool Dirty;

            public AtlasPage()
            {
                Texture = new Texture2D(AtlasSize, AtlasSize, TextureFormat.RGBA32, mipChain: false)
                {
                    filterMode = FilterMode.Bilinear
                };
                Pixels = new Color32[AtlasSize * AtlasSize];
            }

            public bool TryAllocate(int width, int height, out int x, out int y)
            {
                if (width + GlyphPadding * 2 > AtlasSize || height + GlyphPadding * 2 > AtlasSize)
                {
                    x = 0;
                    y = 0;
                    return false;
                }

                if (CursorX + width + GlyphPadding > AtlasSize)
                {
                    CursorX = GlyphPadding;
                    CursorY += ShelfHeight + GlyphPadding;
                    ShelfHeight = 0;
                }

                if (CursorY + height + GlyphPadding > AtlasSize)
                {
                    x = 0;
                    y = 0;
                    return false;
                }

                x = CursorX;
                y = CursorY;
                CursorX += width + GlyphPadding;
                if (height > ShelfHeight)
                    ShelfHeight = height;
                return true;
            }

            public void UploadIfDirty()
            {
                if (!Dirty || Texture == null)
                    return;

                Texture.SetPixels32(Pixels);
                Texture.Apply(false, false);
                Dirty = false;
            }

            public void Dispose()
            {
                if (Texture != null)
                {
                    UnityEngine.Object.Destroy(Texture);
                    Texture = null;
                }
            }
        }

        private readonly struct GlyphCacheKey : IEquatable<GlyphCacheKey>
        {
            public readonly int FaceIndex;
            public readonly uint GlyphIndex;
            public readonly uint Codepoint;
            public readonly int PixelSizeKey;

            public GlyphCacheKey(int faceIndex, uint glyphIndex, uint codepoint, int pixelSizeKey)
            {
                FaceIndex = faceIndex;
                GlyphIndex = glyphIndex;
                Codepoint = codepoint;
                PixelSizeKey = pixelSizeKey;
            }

            public bool Equals(GlyphCacheKey other)
            {
                return FaceIndex == other.FaceIndex
                    && GlyphIndex == other.GlyphIndex
                    && Codepoint == other.Codepoint
                    && PixelSizeKey == other.PixelSizeKey;
            }

            public override bool Equals(object obj) => obj is GlyphCacheKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = FaceIndex * 397 ^ (int)GlyphIndex;
                    h = (h * 397) ^ (int)Codepoint;
                    return (h * 397) ^ PixelSizeKey;
                }
            }
        }

        private readonly struct ResolvedFallback
        {
            public readonly int FaceIndex;
            public readonly uint GlyphIndex;

            public ResolvedFallback(int faceIndex, uint glyphIndex)
            {
                FaceIndex = faceIndex;
                GlyphIndex = glyphIndex;
            }
        }

        private static readonly bool IsWindows = OperatingSystem.IsWindows();
        private static readonly int FaceGlyphOffset = IsWindows ? 0x78 : 0x98;
        private static readonly int SlotAdvanceXOffset = IsWindows ? 0x58 : 0x80;
        private static readonly int SlotBitmapOffset = IsWindows ? 0x68 : 0x98;
        private static readonly int SlotBitmapLeftOffset = IsWindows ? 0x90 : 0xc0;
        private static readonly int SlotBitmapTopOffset = IsWindows ? 0x94 : 0xc4;

        private readonly object _sync = new object();
        private IntPtr _ftLib;
        private IntPtr _ftModuleHandle;
        private FtInitFreeTypeDelegate _ftInit;
        private FtDoneFreeTypeDelegate _ftDone;
        private FtNewMemoryFaceWinDelegate _ftNewMemoryFaceWin;
        private FtNewMemoryFaceUnixDelegate _ftNewMemoryFaceUnix;
        private FtDoneFaceDelegate _ftDoneFace;
        private FtSetPixelSizesDelegate _ftSetPixelSizes;
        private FtGetCharIndexDelegate _ftGetCharIndex;
        private FtLoadGlyphDelegate _ftLoadGlyph;

        private readonly List<FaceEntry> _faces = new List<FaceEntry>();
        private readonly Dictionary<uint, ResolvedFallback> _fallbackLookup = new Dictionary<uint, ResolvedFallback>();
        private readonly Dictionary<GlyphCacheKey, AtlasGlyphInfo> _glyphCache = new Dictionary<GlyphCacheKey, AtlasGlyphInfo>();
        private readonly Dictionary<(int faceIdx, uint glyphIdx, int px), float> _advanceCache = new Dictionary<(int, uint, int), float>();
        private readonly List<AtlasPage> _pages = new List<AtlasPage>();

        private bool _shippedFallbacksLoaded;
        private bool _osFallbacksLoaded;
        private float _normUnitsPerEm = 1000f;
        private float _normAscender = 0.85f;
        private float _normDescender = -0.25f;
        private float _normLineGap = 0.05f;

        public bool IsAvailable { get; private set; }
        public string LastError { get; private set; }

        public bool Initialize(byte[] primaryFontBytes)
        {
            lock (_sync)
            {
                if (primaryFontBytes == null || primaryFontBytes.Length == 0)
                {
                    LastError = "Primary Vazirmatn font bytes are empty.";
                    return false;
                }

                ParseSfntHheaMetrics(primaryFontBytes);

                if (!EnsureFreeTypeLoaded())
                    return false;

                if (_faces.Count > 0)
                    return true;

                int primaryIdx = LoadMemoryFaceLocked(primaryFontBytes);
                if (primaryIdx < 0)
                {
                    LastError = "FT_New_Memory_Face failed for primary Vazirmatn font.";
                    return false;
                }

                IsAvailable = true;
                return true;
            }
        }

        public void GetFontMetrics(float pixelSize, out float ascender, out float descender, out float lineHeight)
        {
            float clamped = Math.Max(1f, pixelSize);
            ascender = clamped * _normAscender;
            descender = clamped * _normDescender;
            lineHeight = clamped * Math.Max(1.10f, _normAscender - _normDescender + _normLineGap);
        }

        public float MeasureFallbackCharAdvance(uint codepoint, float pixelSize)
        {
            lock (_sync)
            {
                if (!IsAvailable)
                    return pixelSize * 0.5f;

                int px = Math.Max(4, (int)Math.Round(pixelSize));
                if (!TryResolveFaceAndGlyphLocked(0, codepoint, out int faceIndex, out uint glyphId))
                    return pixelSize * 0.5f;

                var advKey = (faceIndex, glyphId, px);
                if (_advanceCache.TryGetValue(advKey, out float cachedAdv))
                    return cachedAdv * (pixelSize / px);

                FaceEntry entry = _faces[faceIndex];
                EnsureFacePixelSizeLocked(entry, (uint)px);
                if (_ftLoadGlyph(entry.Face, glyphId, FT_LOAD_DEFAULT) != 0)
                    return pixelSize * 0.5f;

                float adv = ReadAdvanceX(entry.Face);
                _advanceCache[advKey] = adv;
                return adv * (pixelSize / px);
            }
        }

        public bool TryGetOrRasterizeGlyph(
            uint glyphId,
            uint codepoint,
            float pixelSize,
            out AtlasGlyphInfo info)
        {
            lock (_sync)
            {
                info = default;
                if (!IsAvailable || _faces.Count == 0)
                    return false;

                int px = Math.Max(4, (int)Math.Round(pixelSize));
                int faceIndex = 0;
                uint resolvedGlyphId = glyphId;

                if (resolvedGlyphId == 0 && codepoint != 0)
                {
                    if (!TryResolveFaceAndGlyphLocked(0, codepoint, out faceIndex, out resolvedGlyphId))
                        return false;
                }

                if (resolvedGlyphId == 0)
                    return false;

                var key = new GlyphCacheKey(faceIndex, resolvedGlyphId, glyphId == 0 ? codepoint : 0u, px);
                if (_glyphCache.TryGetValue(key, out info))
                    return true;

                FaceEntry faceEntry = _faces[faceIndex];
                EnsureFacePixelSizeLocked(faceEntry, (uint)px);

                if (_ftLoadGlyph(faceEntry.Face, resolvedGlyphId, FT_LOAD_RENDER) != 0)
                    return false;

                info = RasterizeCurrentGlyphSlotLocked(faceIndex, resolvedGlyphId);
                _glyphCache[key] = info;
                _advanceCache[(faceIndex, resolvedGlyphId, px)] = info.AdvanceX;
                return true;
            }
        }

        public Texture2D GetPageTextureAndFlush(int pageIndex)
        {
            lock (_sync)
            {
                if (pageIndex < 0 || pageIndex >= _pages.Count)
                    return null;

                AtlasPage page = _pages[pageIndex];
                page.UploadIfDirty();
                return page.Texture;
            }
        }

        public void ClearAtlasCache()
        {
            lock (_sync)
            {
                _glyphCache.Clear();
                _advanceCache.Clear();
                for (int i = 0; i < _pages.Count; i++)
                    _pages[i].Dispose();
                _pages.Clear();
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                ClearAtlasCache();

                if (_ftLib != IntPtr.Zero)
                {
                    for (int i = 0; i < _faces.Count; i++)
                    {
                        if (_faces[i].Face != IntPtr.Zero)
                            _ftDoneFace?.Invoke(_faces[i].Face);
                        _faces[i].Dispose();
                    }
                    _faces.Clear();
                    _ftDone?.Invoke(_ftLib);
                    _ftLib = IntPtr.Zero;
                }

                IsAvailable = false;
            }
        }

        private bool TryResolveFaceAndGlyphLocked(uint primaryGlyphId, uint codepoint, out int faceIndex, out uint glyphId)
        {
            if (primaryGlyphId != 0)
            {
                faceIndex = 0;
                glyphId = primaryGlyphId;
                return true;
            }

            if (codepoint == 0)
            {
                faceIndex = 0;
                glyphId = 0;
                return false;
            }

            if (_fallbackLookup.TryGetValue(codepoint, out ResolvedFallback cached))
            {
                faceIndex = cached.FaceIndex;
                glyphId = cached.GlyphIndex;
                return glyphId != 0;
            }

            uint g0 = _ftGetCharIndex(_faces[0].Face, codepoint);
            if (g0 != 0)
            {
                _fallbackLookup[codepoint] = new ResolvedFallback(0, g0);
                faceIndex = 0;
                glyphId = g0;
                return true;
            }

            EnsureShippedFallbacksLoadedLocked();
            for (int f = 1; f < _faces.Count; f++)
            {
                uint gf = _ftGetCharIndex(_faces[f].Face, codepoint);
                if (gf != 0)
                {
                    _fallbackLookup[codepoint] = new ResolvedFallback(f, gf);
                    faceIndex = f;
                    glyphId = gf;
                    return true;
                }
            }

            int beforeOsCount = _faces.Count;
            EnsureOsFallbacksLoadedLocked();
            for (int f = beforeOsCount; f < _faces.Count; f++)
            {
                uint gf = _ftGetCharIndex(_faces[f].Face, codepoint);
                if (gf != 0)
                {
                    _fallbackLookup[codepoint] = new ResolvedFallback(f, gf);
                    faceIndex = f;
                    glyphId = gf;
                    return true;
                }
            }

            _fallbackLookup[codepoint] = new ResolvedFallback(0, 0);
            faceIndex = 0;
            glyphId = 0;
            return false;
        }

        private void EnsureShippedFallbacksLoadedLocked()
        {
            if (_shippedFallbacksLoaded)
                return;
            _shippedFallbacksLoaded = true;

            TryLoadShippedFontLocked("Resources/Fonts/Pretendard-Regular.otf");
            TryLoadShippedFontLocked("Resources/Fonts/Arial_medium.ttf");
        }

        private void TryLoadShippedFontLocked(string relativeAssetPath)
        {
            try
            {
                string root = ContentPack.ContentRoot;
                if (!string.IsNullOrEmpty(root))
                {
                    string full = Path.Combine(root, relativeAssetPath);
                    if (ContentPack.TryGetStoredFile(full, out ReadOnlySpan<byte> stored) && stored.Length > 0)
                    {
                        LoadMemoryFaceLocked(stored.ToArray());
                        return;
                    }
                    if (ContentPack.TryReadFile(full, out byte[] read) && read != null && read.Length > 0)
                    {
                        LoadMemoryFaceLocked(read);
                        return;
                    }
                }
            }
            catch
            {
                // Fall back to direct Assets.zip inspection below.
            }

            try
            {
                string zipPath = Path.Combine(AppContext.BaseDirectory, "Assets.zip");
                if (!File.Exists(zipPath))
                    return;

                using (ZipArchive archive = ZipFile.OpenRead(zipPath))
                {
                    ZipArchiveEntry entry = archive.GetEntry(relativeAssetPath)
                        ?? archive.GetEntry(relativeAssetPath.Replace('/', '\\'));
                    if (entry == null)
                        return;

                    using (Stream s = entry.Open())
                    using (var ms = new MemoryStream((int)Math.Min(entry.Length, 16 * 1024 * 1024)))
                    {
                        s.CopyTo(ms);
                        LoadMemoryFaceLocked(ms.ToArray());
                    }
                }
            }
            catch
            {
                // Shipped fallback fonts are optional; OS fonts will still be probed if needed.
            }
        }

        private void EnsureOsFallbacksLoadedLocked()
        {
            if (_osFallbacksLoaded)
                return;
            _osFallbacksLoaded = true;

            try
            {
                string[] osPaths = Font.GetPathsToOSFonts();
                if (osPaths == null || osPaths.Length == 0)
                    return;

                // Prioritize symbol and broad Unicode UI fonts first to keep memory tiny.
                string[] priorityKeywords =
                {
                    "segoeui", "seguisym", "arial", "noto", "dejavu", "liberation", "tahoma", "symbol"
                };

                var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int k = 0; k < priorityKeywords.Length; k++)
                {
                    string kw = priorityKeywords[k];
                    for (int i = 0; i < osPaths.Length; i++)
                    {
                        string path = osPaths[i];
                        if (string.IsNullOrEmpty(path) || added.Contains(path))
                            continue;
                        if (path.IndexOf(kw, StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        if (!File.Exists(path))
                            continue;

                        added.Add(path);
                        try
                        {
                            byte[] bytes = File.ReadAllBytes(path);
                            if (bytes.Length > 0)
                                LoadMemoryFaceLocked(bytes);
                        }
                        catch
                        {
                        }

                        if (_faces.Count >= 10)
                            return;
                    }
                }
            }
            catch
            {
            }
        }

        private int LoadMemoryFaceLocked(byte[] fontBytes)
        {
            GCHandle handle = GCHandle.Alloc(fontBytes, GCHandleType.Pinned);
            IntPtr ptr = handle.AddrOfPinnedObject();
            int rc = IsWindows
                ? _ftNewMemoryFaceWin(_ftLib, ptr, fontBytes.Length, 0, out IntPtr face)
                : _ftNewMemoryFaceUnix(_ftLib, ptr, fontBytes.Length, 0, out face);

            if (rc != 0 || face == IntPtr.Zero)
            {
                handle.Free();
                return -1;
            }

            _faces.Add(new FaceEntry(face, handle));
            return _faces.Count - 1;
        }

        private void EnsureFacePixelSizeLocked(FaceEntry entry, uint pixelSize)
        {
            if (entry.CurrentPixelSize == pixelSize)
                return;

            _ftSetPixelSizes(entry.Face, 0, pixelSize);
            entry.CurrentPixelSize = pixelSize;
        }

        private AtlasGlyphInfo RasterizeCurrentGlyphSlotLocked(int faceIndex, uint glyphIndex)
        {
            IntPtr face = _faces[faceIndex].Face;
            IntPtr slot = Marshal.ReadIntPtr(face, FaceGlyphOffset);
            float advanceX = ReadAdvanceXFromSlot(slot);

            IntPtr bitmapPtr = slot + SlotBitmapOffset;
            uint rows = unchecked((uint)Marshal.ReadInt32(bitmapPtr, 0x00));
            uint width = unchecked((uint)Marshal.ReadInt32(bitmapPtr, 0x04));
            int pitch = Marshal.ReadInt32(bitmapPtr, 0x08);
            IntPtr buffer = Marshal.ReadIntPtr(bitmapPtr, 0x10);
            byte pixelMode = Marshal.ReadByte(bitmapPtr, 0x1a);

            int bearingX = Marshal.ReadInt32(slot, SlotBitmapLeftOffset);
            int bearingY = Marshal.ReadInt32(slot, SlotBitmapTopOffset);

            int w = checked((int)width);
            int h = checked((int)rows);
            if (w <= 0 || h <= 0 || buffer == IntPtr.Zero)
            {
                return new AtlasGlyphInfo(0, 0, 0, 0, 0, AtlasSize, bearingX, bearingY, advanceX);
            }

            int pageIndex = AllocateInPagesLocked(w, h, out int ax, out int ay);
            if (pageIndex < 0)
            {
                return new AtlasGlyphInfo(0, 0, 0, 0, 0, AtlasSize, bearingX, bearingY, advanceX);
            }

            AtlasPage page = _pages[pageIndex];
            BlitFreeTypeBitmap(page, ax, ay, w, h, pitch, pixelMode, buffer);
            page.Dirty = true;

            return new AtlasGlyphInfo(pageIndex, ax, ay, w, h, AtlasSize, bearingX, bearingY, advanceX);
        }

        private float ReadAdvanceX(IntPtr face)
        {
            IntPtr slot = Marshal.ReadIntPtr(face, FaceGlyphOffset);
            return ReadAdvanceXFromSlot(slot);
        }

        private static float ReadAdvanceXFromSlot(IntPtr slot)
        {
            if (slot == IntPtr.Zero)
                return 0f;

            long advFixed = IsWindows
                ? Marshal.ReadInt32(slot, SlotAdvanceXOffset)
                : Marshal.ReadInt64(slot, SlotAdvanceXOffset);

            return advFixed / 64f;
        }

        private int AllocateInPagesLocked(int width, int height, out int ax, out int ay)
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                if (_pages[i].TryAllocate(width, height, out ax, out ay))
                    return i;
            }

            var page = new AtlasPage();
            _pages.Add(page);
            if (page.TryAllocate(width, height, out ax, out ay))
                return _pages.Count - 1;

            ax = 0;
            ay = 0;
            return -1;
        }

        private static unsafe void BlitFreeTypeBitmap(
            AtlasPage page,
            int atlasX,
            int atlasY,
            int width,
            int height,
            int pitch,
            byte pixelMode,
            IntPtr buffer)
        {
            byte* srcBase = (byte*)buffer.ToPointer();
            int absPitch = Math.Abs(pitch);

            for (int y = 0; y < height; y++)
            {
                int srcRow = pitch >= 0 ? y : (height - 1 - y);
                byte* rowPtr = srcBase + srcRow * absPitch;
                int dstRowOffset = (atlasY + y) * AtlasSize + atlasX;

                if (pixelMode == 2) // FT_PIXEL_MODE_GRAY
                {
                    for (int x = 0; x < width; x++)
                    {
                        byte alpha = rowPtr[x];
                        page.Pixels[dstRowOffset + x] = new Color32(255, 255, 255, alpha);
                    }
                }
                else if (pixelMode == 1) // FT_PIXEL_MODE_MONO
                {
                    for (int x = 0; x < width; x++)
                    {
                        byte b = rowPtr[x >> 3];
                        byte alpha = (b & (0x80 >> (x & 7))) != 0 ? (byte)255 : (byte)0;
                        page.Pixels[dstRowOffset + x] = new Color32(255, 255, 255, alpha);
                    }
                }
            }
        }

        private bool EnsureFreeTypeLoaded()
        {
            if (_ftLib != IntPtr.Zero)
                return true;

            string baseDir = AppContext.BaseDirectory;
            string[] candidates = IsWindows
                ? new[]
                {
                    "freetype",
                    "freetype.dll",
                    Path.Combine(baseDir, "freetype.dll")
                }
                : OperatingSystem.IsMacOS()
                    ? new[]
                    {
                        "freetype",
                        "libfreetype.6.dylib",
                        "libfreetype.dylib",
                        Path.Combine(baseDir, "libfreetype.dylib")
                    }
                    : new[]
                    {
                        "freetype",
                        "libfreetype.so.6",
                        "libfreetype.so",
                        Path.Combine(baseDir, "libfreetype.so.6"),
                        Path.Combine(baseDir, "libfreetype.so")
                    };

            for (int i = 0; i < candidates.Length; i++)
            {
                if (NativeLibrary.TryLoad(candidates[i], out IntPtr handle))
                {
                    _ftModuleHandle = handle;
                    break;
                }
            }

            if (_ftModuleHandle == IntPtr.Zero)
            {
                LastError = "Could not load FreeType dynamic library.";
                return false;
            }

            _ftInit = GetExport<FtInitFreeTypeDelegate>("FT_Init_FreeType");
            _ftDone = GetExport<FtDoneFreeTypeDelegate>("FT_Done_FreeType");
            _ftDoneFace = GetExport<FtDoneFaceDelegate>("FT_Done_Face");
            _ftSetPixelSizes = GetExport<FtSetPixelSizesDelegate>("FT_Set_Pixel_Sizes");
            _ftGetCharIndex = GetExport<FtGetCharIndexDelegate>("FT_Get_Char_Index");
            _ftLoadGlyph = GetExport<FtLoadGlyphDelegate>("FT_Load_Glyph");

            if (IsWindows)
                _ftNewMemoryFaceWin = GetExport<FtNewMemoryFaceWinDelegate>("FT_New_Memory_Face");
            else
                _ftNewMemoryFaceUnix = GetExport<FtNewMemoryFaceUnixDelegate>("FT_New_Memory_Face");

            bool newFaceOk = IsWindows ? _ftNewMemoryFaceWin != null : _ftNewMemoryFaceUnix != null;
            if (_ftInit == null || _ftDone == null || !newFaceOk || _ftDoneFace == null || _ftSetPixelSizes == null || _ftGetCharIndex == null || _ftLoadGlyph == null)
            {
                LastError = "One or more FreeType exports could not be resolved.";
                return false;
            }

            if (_ftInit(out _ftLib) != 0 || _ftLib == IntPtr.Zero)
            {
                LastError = "FT_Init_FreeType failed.";
                _ftLib = IntPtr.Zero;
                return false;
            }

            return true;
        }

        private T GetExport<T>(string name) where T : class
        {
            if (_ftModuleHandle == IntPtr.Zero || !NativeLibrary.TryGetExport(_ftModuleHandle, name, out IntPtr addr))
                return null;
            return Marshal.GetDelegateForFunctionPointer<T>(addr);
        }

        private void ParseSfntHheaMetrics(byte[] sfnt)
        {
            try
            {
                if (sfnt.Length < 12)
                    return;

                ushort numTables = BinaryPrimitives.ReadUInt16BigEndian(sfnt.AsSpan(4, 2));
                int headOffset = -1;
                int hheaOffset = -1;

                for (int i = 0; i < numTables; i++)
                {
                    int rec = 12 + i * 16;
                    if (rec + 16 > sfnt.Length)
                        break;

                    uint tag = BinaryPrimitives.ReadUInt32BigEndian(sfnt.AsSpan(rec, 4));
                    int offset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(sfnt.AsSpan(rec + 8, 4)));
                    if (tag == 0x68656164u) // 'head'
                        headOffset = offset;
                    else if (tag == 0x68686561u) // 'hhea'
                        hheaOffset = offset;
                }

                if (headOffset >= 0 && headOffset + 20 <= sfnt.Length)
                {
                    ushort upem = BinaryPrimitives.ReadUInt16BigEndian(sfnt.AsSpan(headOffset + 18, 2));
                    if (upem > 0)
                        _normUnitsPerEm = upem;
                }

                if (hheaOffset >= 0 && hheaOffset + 10 <= sfnt.Length)
                {
                    short asc = BinaryPrimitives.ReadInt16BigEndian(sfnt.AsSpan(hheaOffset + 4, 2));
                    short desc = BinaryPrimitives.ReadInt16BigEndian(sfnt.AsSpan(hheaOffset + 6, 2));
                    short gap = BinaryPrimitives.ReadInt16BigEndian(sfnt.AsSpan(hheaOffset + 8, 2));

                    _normAscender = asc / _normUnitsPerEm;
                    _normDescender = desc / _normUnitsPerEm;
                    _normLineGap = Math.Max(0f, gap / _normUnitsPerEm);
                }
            }
            catch
            {
                // Keep safe defaults for Vazirmatn.
            }
        }
    }
}
