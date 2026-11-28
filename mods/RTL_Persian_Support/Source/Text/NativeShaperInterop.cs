using System;
using System.IO;
using System.Runtime.InteropServices;

namespace RTL_Persian.TextRendering
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct RtlGlyphOut
    {
        public uint GlyphId;
        public uint Cluster;
        public float XOffset;
        public float YOffset;
        public float XAdvance;
        public float YAdvance;
        public byte IsRtl;
        public byte Reserved0;
        public byte Reserved1;
        public byte Reserved2;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RtlShapeResult
    {
        public int GlyphCount;
        public float TotalAdvanceX;
        public int BaseIsRtl;
    }

    /// <summary>
    /// Cross-platform runtime loader for the native HarfBuzz + SheenBidi shaper library.
    /// Keeps native binaries inside Native/&lt;rid&gt;/ (outside Assemblies/) so RimWorld's
    /// ModAssemblyHandler never attempts to load them as managed .NET assemblies.
    /// </summary>
    internal static class NativeShaperInterop
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int ApiVersionDelegate();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr FontCreateDelegate(byte[] ttfBytes, int length);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void FontDestroyDelegate(IntPtr font);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int FontGetMetricsDelegate(
            IntPtr font,
            float pixelSize,
            out float ascender,
            out float descender,
            out float lineGap
        );

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private unsafe delegate int ShapeLineDelegate(
            IntPtr font,
            char* utf16Text,
            int length,
            int baseDirOverride,
            float pixelSize,
            RtlGlyphOut* outGlyphs,
            int maxGlyphs,
            out RtlShapeResult result
        );

        private static readonly object LoadLock = new object();
        private static bool _loadAttempted;
        private static IntPtr _moduleHandle;
        private static ApiVersionDelegate _apiVersion;
        private static FontCreateDelegate _fontCreate;
        private static FontDestroyDelegate _fontDestroy;
        private static FontGetMetricsDelegate _fontGetMetrics;
        private static ShapeLineDelegate _shapeLine;

        public static bool IsAvailable { get; private set; }
        public static string LoadedLibraryPath { get; private set; }
        public static string LastLoadError { get; private set; }

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibraryW(string lpFileName);

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

        private const int RTLD_NOW = 2;

        [DllImport("libdl.so.2", EntryPoint = "dlopen")]
        private static extern IntPtr dlopen_so2(string fileName, int flags);

        [DllImport("libdl.so.2", EntryPoint = "dlsym")]
        private static extern IntPtr dlsym_so2(IntPtr handle, string symbol);

        [DllImport("libdl.so", EntryPoint = "dlopen")]
        private static extern IntPtr dlopen_so(string fileName, int flags);

        [DllImport("libdl.so", EntryPoint = "dlsym")]
        private static extern IntPtr dlsym_so(IntPtr handle, string symbol);

        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlopen")]
        private static extern IntPtr dlopen_mac(string fileName, int flags);

        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "dlsym")]
        private static extern IntPtr dlsym_mac(IntPtr handle, string symbol);

        public static bool TryLoad(string modRootDir)
        {
            lock (LoadLock)
            {
                if (_loadAttempted)
                    return IsAvailable;
                _loadAttempted = true;

                if (string.IsNullOrEmpty(modRootDir))
                {
                    LastLoadError = "Mod root directory is null or empty.";
                    return false;
                }

                string relPath = GetRelativeNativePath();
                string fullPath = Path.Combine(modRootDir, relPath);
                if (!File.Exists(fullPath))
                {
                    LastLoadError = $"Native shaper binary not present at '{fullPath}'.";
                    return false;
                }

                try
                {
                    bool isWindows = IsWindowsPlatform();
                    bool isMac = !isWindows && IsMacPlatform();

                    IntPtr handle = LoadNativeModule(fullPath, isWindows, isMac);
                    if (handle == IntPtr.Zero)
                    {
                        LastLoadError = $"Failed to open native library '{fullPath}'.";
                        return false;
                    }

                    _apiVersion = BindSymbol<ApiVersionDelegate>(handle, "rtl_shaper_api_version", isWindows, isMac);
                    _fontCreate = BindSymbol<FontCreateDelegate>(handle, "rtl_font_create", isWindows, isMac);
                    _fontDestroy = BindSymbol<FontDestroyDelegate>(handle, "rtl_font_destroy", isWindows, isMac);
                    _fontGetMetrics = BindSymbol<FontGetMetricsDelegate>(handle, "rtl_font_get_metrics", isWindows, isMac);
                    _shapeLine = BindSymbol<ShapeLineDelegate>(handle, "rtl_shape_line", isWindows, isMac);

                    if (_apiVersion == null || _fontCreate == null || _fontDestroy == null || _fontGetMetrics == null || _shapeLine == null)
                    {
                        LastLoadError = $"One or more native exports missing in '{fullPath}'.";
                        return false;
                    }

                    int ver = _apiVersion();
                    if (ver != 1)
                    {
                        LastLoadError = $"Unsupported native shaper ABI version: {ver}.";
                        return false;
                    }

                    _moduleHandle = handle;
                    LoadedLibraryPath = fullPath;
                    IsAvailable = true;
                    return true;
                }
                catch (Exception ex)
                {
                    LastLoadError = ex.Message;
                    return false;
                }
            }
        }

        public static string GetRelativeNativePath()
        {
            if (IsWindowsPlatform())
                return Path.Combine("Native", "win-x64", "rtl_shaper.dll");
            if (IsMacPlatform())
                return Path.Combine("Native", "osx-universal", "librtl_shaper.dylib");
            return Path.Combine("Native", "linux-x64", "librtl_shaper.so");
        }

        public static IntPtr CreateFont(byte[] ttfBytes)
        {
            if (!IsAvailable || ttfBytes == null || ttfBytes.Length == 0)
                return IntPtr.Zero;
            return _fontCreate(ttfBytes, ttfBytes.Length);
        }

        public static void DestroyFont(IntPtr font)
        {
            if (IsAvailable && font != IntPtr.Zero)
                _fontDestroy(font);
        }

        public static bool GetFontMetrics(IntPtr font, float pixelSize, out float ascender, out float descender, out float lineGap)
        {
            ascender = 0f;
            descender = 0f;
            lineGap = 0f;
            if (!IsAvailable || font == IntPtr.Zero || pixelSize <= 0f)
                return false;
            return _fontGetMetrics(font, pixelSize, out ascender, out descender, out lineGap) != 0;
        }

        public static unsafe bool ShapeLine(
            IntPtr font,
            string text,
            int startIndex,
            int length,
            int baseDirOverride,
            float pixelSize,
            ref RtlGlyphOut[] buffer,
            out int glyphCount,
            out float totalAdvanceX,
            out bool baseIsRtl)
        {
            glyphCount = 0;
            totalAdvanceX = 0f;
            baseIsRtl = false;

            if (!IsAvailable || font == IntPtr.Zero || text == null || length < 0 || pixelSize <= 0f)
                return false;
            if (length == 0)
                return true;

            int minCap = Math.Max(64, length * 2);
            if (buffer == null || buffer.Length < minCap)
                buffer = new RtlGlyphOut[minCap];

            fixed (char* pText = text)
            fixed (RtlGlyphOut* pOut = buffer)
            {
                int ok = _shapeLine(font, pText + startIndex, length, baseDirOverride, pixelSize, pOut, buffer.Length, out RtlShapeResult res);
                if (ok == 0)
                    return false;

                if (res.GlyphCount > buffer.Length)
                {
                    buffer = new RtlGlyphOut[res.GlyphCount];
                    fixed (RtlGlyphOut* pRetry = buffer)
                    {
                        ok = _shapeLine(font, pText + startIndex, length, baseDirOverride, pixelSize, pRetry, buffer.Length, out res);
                        if (ok == 0)
                            return false;
                    }
                }

                glyphCount = res.GlyphCount;
                totalAdvanceX = res.TotalAdvanceX;
                baseIsRtl = res.BaseIsRtl != 0;
                return true;
            }
        }

        private static bool IsWindowsPlatform()
        {
            PlatformID pid = Environment.OSVersion.Platform;
            return pid == PlatformID.Win32NT || pid == PlatformID.Win32Windows || pid == PlatformID.Win32S;
        }

        private static bool IsMacPlatform()
        {
            return RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
        }

        private static IntPtr LoadNativeModule(string fullPath, bool isWindows, bool isMac)
        {
            if (isWindows)
                return LoadLibraryW(fullPath);
            if (isMac)
                return dlopen_mac(fullPath, RTLD_NOW);

            try
            {
                return dlopen_so2(fullPath, RTLD_NOW);
            }
            catch (DllNotFoundException)
            {
                return dlopen_so(fullPath, RTLD_NOW);
            }
        }

        private static T BindSymbol<T>(IntPtr module, string name, bool isWindows, bool isMac) where T : class
        {
            IntPtr ptr;
            if (isWindows)
                ptr = GetProcAddress(module, name);
            else if (isMac)
                ptr = dlsym_mac(module, name);
            else
            {
                try { ptr = dlsym_so2(module, name); }
                catch (DllNotFoundException) { ptr = dlsym_so(module, name); }
            }

            if (ptr == IntPtr.Zero)
                return null;

            return Marshal.GetDelegateForFunctionPointer(ptr, typeof(T)) as T;
        }
    }
}
