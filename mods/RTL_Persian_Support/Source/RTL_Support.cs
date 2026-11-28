using System;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RTL_Persian.TextRendering;
using UnityEngine;
using Verse;
using RimWorld;

namespace RTL_Persian
{
    [StaticConstructorOnStartup]
    public class RTL_Support
    {
        public static Font PersianFont;
        public static Font OriginalFont;
        private static ModContentPack _contentPack;

        // Cached Font Assets
        private static Font _vazirmatnFont;
        private static Font _iranianSansFont;
        private static Font _osFont;

        // Cached Base Font Assets & Sizes for Scaling
        private static Font[] _originalFonts;
        private static int[] _baseFontSizes;
        private static int[] _baseTextFieldFontSizes;
        private static int[] _baseTextAreaFontSizes;
        private static int[] _baseTextAreaReadOnlyFontSizes;

        // Flags to manage updates and safety
        public static bool dirty = true;
        public static bool suppressAnchorPatch = false;
        public static bool suppressMiddleLeftFlip = false;
        private static Mod_RTL_Persian_Support _cachedMod;
        private static Material _worldFeatureMaterial;
        private static Font _worldFeatureMaterialFont;

        public static ModSettings_RTL_Persian_Support GetModSettings()
        {
            if (_cachedMod == null)
            {
                _cachedMod = LoadedModManager.GetMod<Mod_RTL_Persian_Support>();
            }
            return _cachedMod?.settings;
        }

        public static bool IsPersianActive()
        {
            LoadedLanguage lang = LanguageDatabase.activeLanguage;
            if (lang == null) return false;
            return string.Equals(lang.folderName, "Persian", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lang.folderName, "Persian (فارسی)", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lang.info?.friendlyNameEnglish, "Persian", StringComparison.OrdinalIgnoreCase);
        }

        // Debug Log Path
        private static string _logFilePath;
        private static readonly object _logLock = new object();

        static RTL_Support()
        {
            // 1. Identify the Mod Pack
            _contentPack = LoadedModManager.RunningMods.FirstOrDefault(m => m.PackageId.ToLower() == "danial.rtlpersiansupport");

            if (_contentPack == null)
            {
                Log.Error("RTL_Persian_Support: Could not find own ModContentPack.");
                return;
            }

            // 2. Initialize Debug Logging only when explicitly enabled in mod settings
            ModSettings_RTL_Persian_Support initSettings = GetModSettings();
            if (initSettings != null && initSettings.enableDebugLogging)
            {
                InitDebugLog();
                LogFile("RTL_Persian_Support initialized.");
                LogLoadedMods();
            }

            // 4. Load Fonts
            LoadPersianFont();

            // 5. Apply Harmony Patches
            try
            {
                var harmony = new Harmony("danial.rtlpersiansupport");
                harmony.PatchAll(Assembly.GetExecutingAssembly());
                LogFile("Harmony patches applied successfully.");
            }
            catch (Exception ex)
            {
                LogFile($"CRITICAL ERROR: Harmony patching failed: {ex}");
                Log.Error($"RTL Harmony Error: {ex}");
            }
        }

        public static void LoadPersianFont()
        {
            try
            {
                LogFile("Loading Persian fonts...");

                // Method 1: Try loading Vazirmatn.ttf (modern UI typeface)
                _vazirmatnFont = LoadFontFile("Vazirmatn.ttf");

                // Method 2: Try loading IranianSans.ttf (classic typeface)
                _iranianSansFont = LoadFontFile("IranianSans.ttf");

                // Method 3: Try loading from AssetBundle if available
                if (_vazirmatnFont == null && _iranianSansFont == null)
                {
                    _vazirmatnFont = LoadFontFromAssetBundle("persianfont");
                }

                // Method 4: Fallback to OS installed Persian / Arabic fonts
                _osFont = LoadOSFont();

                // Method 5: Try activating native HarfBuzz + SheenBidi + FontEngine pipeline if native library exists
                InitializeNativeTextBackend();

                // Select active font according to user settings
                UpdateSelectedFont();

                if (PersianFont != null)
                {
                    LogFile($"Active Persian font ready: {PersianFont.name}");
                }
                else
                {
                    Log.Warning("[RTL Support] Could not load any Persian font. UI will use default game font.");
                }
            }
            catch (Exception e)
            {
                Log.Error($"[RTL Support] Error loading font: {e.Message}");
                LogFile($"EXCEPTION while loading font: {e}");
            }
        }

        private static void InitializeNativeTextBackend()
        {
            try
            {
                if (!NativeShaperInterop.TryLoad(_contentPack.RootDir))
                {
                    LogFile($"Native RTL shaper not active ({NativeShaperInterop.LastLoadError}); using ManagedImGuiBackend.");
                    return;
                }

                var nativeBackend = new HarfBuzzFontEngineBackend(RtlBackends.ManagedFallback);
                bool anyRegistered = false;

                string vazirPath = Path.Combine(_contentPack.RootDir, "Vazirmatn.ttf");
                if (File.Exists(vazirPath) && nativeBackend.RegisterFont("Vazirmatn", File.ReadAllBytes(vazirPath)) != IntPtr.Zero)
                    anyRegistered = true;

                string iranianPath = Path.Combine(_contentPack.RootDir, "IranianSans.ttf");
                if (File.Exists(iranianPath) && nativeBackend.RegisterFont("IranianSans", File.ReadAllBytes(iranianPath), addAsFallback: false) != IntPtr.Zero)
                    anyRegistered = true;

                string[] osFallbacks = new string[]
                {
                    @"C:\Windows\Fonts\segoeui.ttf",
                    @"C:\Windows\Fonts\arial.ttf",
                    @"C:\Windows\Fonts\tahoma.ttf",
                    "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
                    "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf"
                };
                for (int i = 0; i < osFallbacks.Length; i++)
                {
                    if (File.Exists(osFallbacks[i]))
                    {
                        nativeBackend.RegisterFont($"OSFallback_{i}", File.ReadAllBytes(osFallbacks[i]));
                        break;
                    }
                }

                if (anyRegistered)
                {
                    RtlBackends.Active = nativeBackend;
                    Log.Message($"[RTL Support] Native OpenType core text backend active ({NativeShaperInterop.LoadedLibraryPath}).");
                    LogFile($"Native RTL backend activated: {NativeShaperInterop.LoadedLibraryPath}");
                }
                else
                {
                    LogFile("Native RTL shaper loaded but no .ttf fonts were registered; keeping ManagedImGuiBackend.");
                }
            }
            catch (Exception ex)
            {
                LogFile($"Failed to initialize native RTL backend: {ex.Message}");
            }
        }

        private static Font LoadFontFile(string filename)
        {
            try
            {
                string fontPath = Path.Combine(_contentPack.RootDir, filename);
                if (!File.Exists(fontPath))
                {
                    LogFile($"Font file {filename} not found at {fontPath}");
                    return null;
                }

                MethodInfo createFontFromPath = typeof(Font).GetMethod("Internal_CreateFontFromPath", BindingFlags.NonPublic | BindingFlags.Static);
                if (createFontFromPath != null)
                {
                    Font font = new Font();
                    createFontFromPath.Invoke(null, new object[] { font, fontPath });
                    if (font.material == null)
                    {
                        LogFile($"Font {filename} initialized with null material; ignoring.");
                        return null;
                    }
                    font.name = Path.GetFileNameWithoutExtension(filename);
                    LogFile($"Successfully loaded font from TTF at {fontPath}");
                    return font;
                }
                else
                {
                    LogFile("Internal_CreateFontFromPath method not found on UnityEngine.Font.");
                }
            }
            catch (Exception ex)
            {
                LogFile($"Internal_CreateFontFromPath failed for {filename}: {ex.Message}");
            }
            return null;
        }

        private static Font LoadFontFromAssetBundle(string bundleName)
        {
            AssetBundle bundle = null;
            try
            {
                string bundlePath = Path.Combine(_contentPack.RootDir, "Resources", bundleName);
                if (File.Exists(bundlePath))
                {
                    bundle = AssetBundle.LoadFromFile(bundlePath);
                    if (bundle != null)
                    {
                        Font font = bundle.LoadAllAssets<Font>().FirstOrDefault();
                        LogFile($"Font loaded from AssetBundle {bundleName}");
                        return font;
                    }
                }
            }
            catch (Exception ex)
            {
                LogFile($"AssetBundle {bundleName} load failed: {ex.Message}");
            }
            finally
            {
                bundle?.Unload(false);
            }
            return null;
        }

        private static Font LoadOSFont()
        {
            try
            {
                string[] fontCandidates = new string[] { "Vazirmatn", "Iranian Sans", "Tahoma", "Arial", "DejaVu Sans", "Segoe UI" };
                Font font = Font.CreateDynamicFontFromOSFont(fontCandidates, 16);
                if (font != null)
                {
                    font.name = "OS_Dynamic_Persian";
                    LogFile("Persian font dynamically created from OS fonts fallback.");
                    return font;
                }
            }
            catch (Exception ex)
            {
                LogFile($"OS font fallback failed: {ex.Message}");
            }
            return null;
        }

        public static void UpdateSelectedFont()
        {
            ModSettings_RTL_Persian_Support settings = GetModSettings();
            PersianFontChoice choice = settings?.selectedFont ?? PersianFontChoice.Vazirmatn;

            switch (choice)
            {
                case PersianFontChoice.IranianSans:
                    PersianFont = _iranianSansFont ?? _vazirmatnFont ?? _osFont;
                    break;
                case PersianFontChoice.SystemDefault:
                    PersianFont = _osFont ?? _vazirmatnFont ?? _iranianSansFont;
                    break;
                case PersianFontChoice.Vazirmatn:
                default:
                    PersianFont = _vazirmatnFont ?? _iranianSansFont ?? _osFont;
                    break;
            }
        }

        private static void CacheBaseFontSizes()
        {
            if (_baseFontSizes == null && Text.fontStyles != null)
            {
                _baseFontSizes = new int[Text.fontStyles.Length];
                for (int i = 0; i < Text.fontStyles.Length; i++)
                {
                    _baseFontSizes[i] = Text.fontStyles[i]?.fontSize ?? 0;
                }
            }
            if (_baseTextFieldFontSizes == null && Text.textFieldStyles != null)
            {
                _baseTextFieldFontSizes = new int[Text.textFieldStyles.Length];
                for (int i = 0; i < Text.textFieldStyles.Length; i++)
                {
                    _baseTextFieldFontSizes[i] = Text.textFieldStyles[i]?.fontSize ?? 0;
                }
            }
            if (_baseTextAreaFontSizes == null && Text.textAreaStyles != null)
            {
                _baseTextAreaFontSizes = new int[Text.textAreaStyles.Length];
                for (int i = 0; i < Text.textAreaStyles.Length; i++)
                {
                    _baseTextAreaFontSizes[i] = Text.textAreaStyles[i]?.fontSize ?? 0;
                }
            }
            if (_baseTextAreaReadOnlyFontSizes == null && Text.textAreaReadOnlyStyles != null)
            {
                _baseTextAreaReadOnlyFontSizes = new int[Text.textAreaReadOnlyStyles.Length];
                for (int i = 0; i < Text.textAreaReadOnlyStyles.Length; i++)
                {
                    _baseTextAreaReadOnlyFontSizes[i] = Text.textAreaReadOnlyStyles[i]?.fontSize ?? 0;
                }
            }
        }

        private static void ApplyStyleFontsAndSizes(GUIStyle[] styles, int[] baseSizes, Font font, float scale, int tinyDelta = 0)
        {
            if (styles == null) return;
            for (int i = 0; i < styles.Length; i++)
            {
                if (styles[i] == null) continue;
                if (font != null)
                {
                    styles[i].font = font;
                }
                if (baseSizes != null && i < baseSizes.Length && baseSizes[i] > 0)
                {
                    // Trim 1px on GameFont.Tiny (index 0) so wider Persian glyphs fit inside compact 75x75px gizmo buttons.
                    int adjusted = Mathf.RoundToInt(baseSizes[i] * scale) + (i == 0 ? tinyDelta : 0);
                    styles[i].fontSize = Mathf.Max(8, adjusted);
                }
            }
        }

        public static void ApplyChanges()
        {
            if (GUI.skin == null) return;

            CacheBaseFontSizes();

            bool isPersian = IsPersianActive();
            LogFile($"Applying GUI changes. IsPersian: {isPersian}");

            if (isPersian)
            {
                EnsurePersianLanguageWorker();
            }

            ModSettings_RTL_Persian_Support settings = GetModSettings();
            bool enableFont = settings == null || settings.enablePersianFont;
            float fontScale = settings?.fontScale ?? 1.0f;

            if (isPersian)
            {
                if (enableFont)
                {
                    UpdateSelectedFont();
                    if (PersianFont != null)
                    {
                        if (_originalFonts == null && Text.fontStyles != null && Text.fontStyles.Length > 0)
                        {
                            _originalFonts = new Font[Text.fontStyles.Length];
                            for (int i = 0; i < Text.fontStyles.Length; i++)
                            {
                                _originalFonts[i] = Text.fontStyles[i]?.font;
                            }
                        }
                        if (OriginalFont == null && Text.fontStyles != null && Text.fontStyles.Length > 0 && Text.fontStyles[0] != null)
                        {
                            OriginalFont = Text.fontStyles[0].font;
                        }
                        SetGameFont(PersianFont, fontScale, -1);
                    }
                }
            }
            else
            {
                GUI.skin.label.alignment = TextAnchor.UpperLeft;
                GUI.skin.button.alignment = TextAnchor.MiddleCenter;
                GUI.skin.textField.alignment = TextAnchor.UpperLeft;
                GUI.skin.textArea.alignment = TextAnchor.UpperLeft;

                if (OriginalFont != null)
                {
                    SetGameFont(OriginalFont, 1.0f);
                }
            }

            Widgets.ClearLabelCache();
        }

        public static Font GetOriginalFontForSize(int fontSize)
        {
            if (_originalFonts != null && _originalFonts.Length > 0)
            {
                if (fontSize <= 12 && _originalFonts[0] != null) return _originalFonts[0];
                if (fontSize <= 15 && _originalFonts.Length > 1 && _originalFonts[1] != null) return _originalFonts[1];
                if (_originalFonts.Length > 2 && _originalFonts[2] != null) return _originalFonts[2];
                for (int i = 0; i < _originalFonts.Length; i++)
                {
                    if (_originalFonts[i] != null) return _originalFonts[i];
                }
            }
            return OriginalFont;
        }

        private static readonly FieldInfo _fontsField = typeof(Text).GetField("fonts", BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly FieldInfo _workerIntField = AccessTools.Field(typeof(LoadedLanguage), "workerInt");

        public static void EnsurePersianLanguageWorker()
        {
            try
            {
                LoadedLanguage lang = LanguageDatabase.activeLanguage;
                if (lang == null || _workerIntField == null) return;
                object current = _workerIntField.GetValue(lang);
                if (!(current is LanguageWorker_Persian))
                {
                    _workerIntField.SetValue(lang, new LanguageWorker_Persian());
                    LogFile("Injected LanguageWorker_Persian at runtime.");
                }
            }
            catch (Exception ex)
            {
                LogFile($"Failed to inject LanguageWorker_Persian: {ex.Message}");
            }
        }

        private static void SetGameFont(Font font, float scale = 1.0f, int tinyDelta = 0)
        {
            if (font == null) return;

            if (_fontsField != null)
            {
                Font[] fontsArr = (Font[])_fontsField.GetValue(null);
                if (fontsArr != null)
                {
                    for (int i = 0; i < fontsArr.Length; i++)
                    {
                        fontsArr[i] = font;
                    }
                }
            }

            ApplyStyleFontsAndSizes(Text.fontStyles, _baseFontSizes, font, scale, tinyDelta);
            ApplyStyleFontsAndSizes(Text.textFieldStyles, _baseTextFieldFontSizes, font, scale, tinyDelta);
            ApplyStyleFontsAndSizes(Text.textAreaStyles, _baseTextAreaFontSizes, font, scale, tinyDelta);
            ApplyStyleFontsAndSizes(Text.textAreaReadOnlyStyles, _baseTextAreaReadOnlyFontSizes, font, scale, tinyDelta);

            if (GUI.skin != null)
            {
                GUI.skin.font = font;
                GUI.skin.label.font = font;
                GUI.skin.button.font = font;
                GUI.skin.textField.font = font;
                GUI.skin.textArea.font = font;
            }
        }

        public static Material GetWorldFeatureMaterial()
        {
            if (PersianFont == null || PersianFont.material == null) return null;
            if (_worldFeatureMaterial == null || _worldFeatureMaterialFont != PersianFont)
            {
                _worldFeatureMaterial = new Material(PersianFont.material);
                _worldFeatureMaterial.renderQueue = 3610;
                _worldFeatureMaterialFont = PersianFont;
            }
            return _worldFeatureMaterial;
        }

        private static void InitDebugLog()
        {
            try
            {
                _logFilePath = Path.Combine(_contentPack.RootDir, "error.log");
                File.WriteAllText(_logFilePath, $"--- RTL Persian Support Error Log ---\nTime: {DateTime.Now}\nVersion: RimWorld 1.6\n\n");
                Application.logMessageReceived += HandleLog;
                Log.Message($"[RTL Support] Logging to: {_logFilePath}");
            }
            catch (UnauthorizedAccessException)
            {
                string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                _logFilePath = Path.Combine(desktopPath, "RTL_Persian_Error.log");
                try
                {
                    File.WriteAllText(_logFilePath, $"--- RTL Persian Support Error Log (Fallback) ---\nTime: {DateTime.Now}\n\n");
                    Application.logMessageReceived += HandleLog;
                    Log.Warning($"[RTL Support] Could not write to mod folder. Logging to Desktop instead: {_logFilePath}");
                }
                catch { _logFilePath = null; }
            }
            catch (Exception e)
            {
                Log.Warning($"[RTL Support] Logging initialization failed: {e.Message}");
            }
        }

        private static void HandleLog(string logString, string stackTrace, LogType type)
        {
            if (string.IsNullOrEmpty(_logFilePath)) return;

            lock (_logLock)
            {
                try
                {
                    using (StreamWriter writer = new StreamWriter(_logFilePath, true))
                    {
                        writer.WriteLine($"[{DateTime.Now:HH:mm:ss}] [{type}] {logString}");
                        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
                        {
                            writer.WriteLine(stackTrace);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logFilePath = null;
                    Application.logMessageReceived -= HandleLog;
                    Log.WarningOnce($"[RTL Support] Stopped file logging after write failure: {ex.Message}", 0x52544C01);
                }
            }
        }

        public static void LogFile(string message)
        {
            if (string.IsNullOrEmpty(_logFilePath)) return;

            lock (_logLock)
            {
                try
                {
                    using (StreamWriter writer = new StreamWriter(_logFilePath, true))
                    {
                        writer.WriteLine($"[{DateTime.Now:HH:mm:ss}] [Info] {message}");
                    }
                }
                catch (Exception ex)
                {
                    _logFilePath = null;
                    Log.WarningOnce($"[RTL Support] Stopped file logging after write failure: {ex.Message}", 0x52544C02);
                }
            }
        }

        private static void LogLoadedMods()
        {
            LogFile("--- Active Mod List ---");
            foreach (var mod in LoadedModManager.RunningMods)
            {
                LogFile($"- {mod.Name} [{mod.PackageId}]");
            }
            LogFile("-----------------------");
        }
    }

    // Patch 1: Trigger update and invalidate caches when language changes
    [HarmonyPatch(typeof(LanguageDatabase), "SelectLanguage")]
    public static class Patch_SelectLanguage
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            RTL_Support.LogFile("Language changed.");
            RTL_Support.dirty = true;
            PersianFixer.ClearCache();
            Widgets.ClearLabelCache();
        }
    }

    // Patch 2: Apply font/worker updates cleanly when dirty at the start of OnGUI
    [HarmonyPatch(typeof(Text), "StartOfOnGUI")]
    public static class Patch_StartOfOnGUI
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            if (RTL_Support.dirty)
            {
                RTL_Support.ApplyChanges();
                RTL_Support.dirty = false;
            }
        }
    }

    // Patch 3: Protect Widgets.ButtonTextSubtle from right-edge clipping
    // (ButtonTextSubtle adds textLeftMargin to rect.x without shrinking rect.width,
    // so flipping MiddleLeft -> MiddleRight pushes labels past rect.xMax.)
    [HarmonyPatch(typeof(Widgets), "ButtonTextSubtle")]
    public static class Patch_Widgets_ButtonTextSubtle
    {
        [HarmonyPrefix]
        public static void Prefix(out bool __state)
        {
            __state = RTL_Support.suppressAnchorPatch;
            if (RTL_Support.IsPersianActive())
            {
                RTL_Support.suppressAnchorPatch = true;
            }
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, bool __state)
        {
            RTL_Support.suppressAnchorPatch = __state;
            return __exception;
        }
    }

    // Patch 4: Keep ModSummaryWindow DLC/Mod card labels MiddleLeft next to their icon
    // (Ludeon calculates rect.width without subtracting itemListInnerMargin, so right-aligning overlaps adjacent cards.)
    [HarmonyPatch(typeof(ModSummaryWindow), "DrawContents")]
    public static class Patch_ModSummaryWindow_DrawContents
    {
        [HarmonyPrefix]
        public static void Prefix(out bool __state)
        {
            __state = RTL_Support.suppressMiddleLeftFlip;
            if (RTL_Support.IsPersianActive())
            {
                RTL_Support.suppressMiddleLeftFlip = true;
            }
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, bool __state)
        {
            RTL_Support.suppressMiddleLeftFlip = __state;
            return __exception;
        }
    }

    // Patch 5: Keep Bill card title & repeat counter left-aligned inside their designated sub-rects
    // so UpperRight doesn't collide with top-right suspend/copy/delete icons or +/- buttons.
    [HarmonyPatch(typeof(Bill), "DoInterface")]
    public static class Patch_Bill_DoInterface
    {
        public struct BillAnchorState
        {
            public bool Active;
            public bool PrevSuppress;
        }

        [HarmonyPrefix]
        public static void Prefix(out BillAnchorState __state)
        {
            if (RTL_Support.IsPersianActive())
            {
                __state = new BillAnchorState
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
        public static Exception Finalizer(Exception __exception, BillAnchorState __state)
        {
            if (__state.Active)
            {
                RTL_Support.suppressAnchorPatch = __state.PrevSuppress;
            }
            return __exception;
        }
    }

    // Patch 5b: Keep FloatMenuOption labels left-aligned when extraPartOnGUI (e.g. [i] info button)
    // is positioned after Text.CalcSize(Label).x from the left edge.
    [HarmonyPatch(typeof(FloatMenuOption), "DoGUI")]
    public static class Patch_FloatMenuOption_DoGUI
    {
        public struct FloatMenuState
        {
            public bool Active;
            public bool PrevSuppressAnchor;
            public bool PrevSuppressMiddle;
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
                    PrevSuppressAnchor = RTL_Support.suppressAnchorPatch,
                    PrevSuppressMiddle = RTL_Support.suppressMiddleLeftFlip
                };
                RTL_Support.suppressAnchorPatch = true;
                RTL_Support.suppressMiddleLeftFlip = true;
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
            {
                RTL_Support.suppressAnchorPatch = __state.PrevSuppressAnchor;
                RTL_Support.suppressMiddleLeftFlip = __state.PrevSuppressMiddle;
            }
            return __exception;
        }
    }

    // Patch 9: Assign Vazirmatn font to WorldFeatureTextMesh_Legacy so world map labels have Persian shaping glyphs
    [HarmonyPatch(typeof(RimWorld.Planet.WorldFeatureTextMesh_Legacy), "Init")]
    public static class Patch_WorldFeatureTextMesh_Legacy_Init
    {
        private static readonly FieldInfo TextMeshField = AccessTools.Field(typeof(RimWorld.Planet.WorldFeatureTextMesh_Legacy), "textMesh");

        [HarmonyPostfix]
        public static void Postfix(RimWorld.Planet.WorldFeatureTextMesh_Legacy __instance)
        {
            if (!RTL_Support.IsPersianActive() || RTL_Support.PersianFont == null || TextMeshField == null)
                return;

            TextMesh tm = TextMeshField.GetValue(__instance) as TextMesh;
            if (tm != null)
            {
                tm.font = RTL_Support.PersianFont;
                MeshRenderer mr = tm.GetComponent<MeshRenderer>();
                Material mat = RTL_Support.GetWorldFeatureMaterial();
                if (mr != null && mat != null)
                {
                    mr.sharedMaterial = mat;
                }
            }
        }
    }

    // Patch 10: Shape & reorder World Map feature names (Ocean, Lake, Mountains, etc.) on both Legacy and TMP backends
    [HarmonyPatch]
    public static class Patch_WorldFeatureTextMesh_SetText
    {
        [HarmonyTargetMethods]
        public static System.Collections.Generic.IEnumerable<MethodBase> TargetMethods()
        {
            MethodBase legacy = AccessTools.PropertySetter(typeof(RimWorld.Planet.WorldFeatureTextMesh_Legacy), "Text");
            if (legacy != null) yield return legacy;

            MethodBase tmp = AccessTools.PropertySetter("RimWorld.Planet.WorldFeatureTextMesh_TextMeshPro:Text");
            if (tmp != null) yield return tmp;
        }

        [HarmonyPrefix]
        public static void Prefix(ref string value)
        {
            if (RTL_Support.IsPersianActive())
            {
                ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
                if (settings != null && settings.enablePersianFixer)
                {
                    value = PersianFixer.FixNoMarker(value);
                }
            }
        }
    }

    // Font Choice Enum
    public enum PersianFontChoice
    {
        Vazirmatn = 0,
        IranianSans = 1,
        SystemDefault = 2
    }

    // Mod Settings
    public class ModSettings_RTL_Persian_Support : ModSettings
    {
        public bool enablePersianFont = true;
        public bool enableRTLAlignment = true;
        public bool enablePersianFixer = true;
        public bool enableDebugLogging = false;
        public PersianFontChoice selectedFont = PersianFontChoice.Vazirmatn;
        public float fontScale = 1.0f;

        public override void ExposeData()
        {
            Scribe_Values.Look(ref enablePersianFont, "enablePersianFont", true);
            Scribe_Values.Look(ref enableRTLAlignment, "enableRTLAlignment", true);
            Scribe_Values.Look(ref enablePersianFixer, "enablePersianFixer", true);
            Scribe_Values.Look(ref enableDebugLogging, "enableDebugLogging", false);
            Scribe_Values.Look(ref selectedFont, "selectedFont", PersianFontChoice.Vazirmatn);
            Scribe_Values.Look(ref fontScale, "fontScale", 1.0f);
        }
    }

    // Mod Main Class
    public class Mod_RTL_Persian_Support : Verse.Mod
    {
        public ModSettings_RTL_Persian_Support settings;

        public Mod_RTL_Persian_Support(ModContentPack content) : base(content)
        {
            settings = GetSettings<ModSettings_RTL_Persian_Support>();
        }

        public override void DoSettingsWindowContents(Rect inRect)
        {
            Listing_Standard listing = new Listing_Standard();
            listing.Begin(inRect);

            listing.CheckboxLabeled("Enable Persian font (default: Enabled)", ref settings.enablePersianFont);
            listing.CheckboxLabeled("Enable RTL text alignments (default: Enabled)", ref settings.enableRTLAlignment);
            listing.CheckboxLabeled("Enable Persian text fixing (letter shaping, default: Enabled)", ref settings.enablePersianFixer);
            listing.CheckboxLabeled("Enable debug logging to error.log (default: Off, requires restart)", ref settings.enableDebugLogging);

            listing.Gap(12f);
            listing.Label("Persian Typeface / قلم فارسی:");
            if (listing.RadioButton("Vazirmatn (وزیرمتن - Modern UI, Recommended)", settings.selectedFont == PersianFontChoice.Vazirmatn))
            {
                if (settings.selectedFont != PersianFontChoice.Vazirmatn)
                {
                    settings.selectedFont = PersianFontChoice.Vazirmatn;
                    RTL_Support.UpdateSelectedFont();
                    RTL_Support.dirty = true;
                }
            }
            if (listing.RadioButton("Iranian Sans (ایرانیان سنس - Classic)", settings.selectedFont == PersianFontChoice.IranianSans))
            {
                if (settings.selectedFont != PersianFontChoice.IranianSans)
                {
                    settings.selectedFont = PersianFontChoice.IranianSans;
                    RTL_Support.UpdateSelectedFont();
                    RTL_Support.dirty = true;
                }
            }
            if (listing.RadioButton("System / OS Default (قلم سیستم)", settings.selectedFont == PersianFontChoice.SystemDefault))
            {
                if (settings.selectedFont != PersianFontChoice.SystemDefault)
                {
                    settings.selectedFont = PersianFontChoice.SystemDefault;
                    RTL_Support.UpdateSelectedFont();
                    RTL_Support.dirty = true;
                }
            }

            listing.Gap(12f);
            int scalePct = Mathf.RoundToInt(settings.fontScale * 100);
            string scaleLabel = $"Font Scale: {scalePct}% (Steam Deck / Handheld: 110%-120%)";
            float newScale = listing.SliderLabeled(scaleLabel, settings.fontScale, 0.8f, 1.4f, 0.5f);
            if (Mathf.Abs(newScale - settings.fontScale) > 0.01f)
            {
                settings.fontScale = (float)Math.Round(newScale, 2);
                RTL_Support.dirty = true;
            }

            listing.End();
        }

        public override string SettingsCategory() => "RTL Persian Support";
    }
}
