using System;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RTL_Persian.Patches;
using RTL_Persian.Waylith;
using UnityEngine;
using UnityStubs.Gui;
using Verse;

namespace RTL_Persian
{
    [StaticConstructorOnStartup]
    public static class RTL_Support
    {
        private static ModContentPack _contentPack;
        private static Mod_RTL_Persian_Support _cachedMod;
        private static string _logFilePath;
        private static readonly object _logLock = new object();
        private static readonly FieldInfo WorkerIntField = AccessTools.Field(typeof(LoadedLanguage), "workerInt");

        internal static WaylithFontManager FontManager { get; } = new WaylithFontManager();
        internal static RtlGuiBackend ActiveGuiBackend { get; set; }

        public static bool dirty = true;
        public static bool suppressAnchorPatch = false;

        static RTL_Support()
        {
            _contentPack = LoadedModManager.RunningMods.FirstOrDefault(
                m => string.Equals(m.PackageId, "danial.rtlpersiansupport", StringComparison.OrdinalIgnoreCase));

            if (_contentPack == null)
            {
                Log.Error("RTL_Persian_Support: Could not find own ModContentPack.");
                return;
            }

            ModSettings_RTL_Persian_Support initSettings = GetModSettings();
            if (initSettings != null && initSettings.enableDebugLogging)
            {
                InitDebugLog();
                LogFile("RTL_Persian_Support (RimWorld 1.7 Waylith native) initialized.");
                LogLoadedMods();
            }

            if (!FontManager.Initialize(_contentPack.RootDir))
            {
                Log.Warning("[RTL Support] Could not load Vazirmatn.ttf from mod root.");
            }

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

            WaylithGuiHooks.InstallImmediate();

            Log.Message(
                $"[RTL Support] 1.7 Waylith ready: Font={FontManager.HasVazirmatnData}, " +
                $"Atlas={FontManager.Atlas.IsAvailable} ({FontManager.Atlas.LastError ?? "ok"}), " +
                $"NativeShaper={RTL_Persian.TextRendering.NativeShaperInterop.IsAvailable} ({RTL_Persian.TextRendering.NativeShaperInterop.LastLoadError ?? "ok"}), " +
                $"GuiBackend={GuiBackend.Current?.GetType().Name ?? "null"}, IsPersian={IsPersianActive()}"
            );
        }

        public static ModSettings_RTL_Persian_Support GetModSettings()
        {
            if (_cachedMod == null)
                _cachedMod = LoadedModManager.GetMod<Mod_RTL_Persian_Support>();
            return _cachedMod?.settings;
        }

        public static bool IsPersianActive()
        {
            LoadedLanguage lang = LanguageDatabase.activeLanguage;
            if (lang == null)
                return false;

            return string.Equals(lang.folderName, "Persian", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lang.folderName, "Persian (فارسی)", StringComparison.OrdinalIgnoreCase)
                || string.Equals(lang.info?.friendlyNameEnglish, "Persian", StringComparison.OrdinalIgnoreCase);
        }

        public static void EnsurePersianLanguageWorker()
        {
            try
            {
                LoadedLanguage lang = LanguageDatabase.activeLanguage;
                if (lang == null || WorkerIntField == null)
                    return;

                object current = WorkerIntField.GetValue(lang);
                if (!(current is LanguageWorker_Persian))
                {
                    WorkerIntField.SetValue(lang, new LanguageWorker_Persian());
                    LogFile("Injected LanguageWorker_Persian at runtime.");
                }
            }
            catch (Exception ex)
            {
                LogFile($"Failed to inject LanguageWorker_Persian: {ex.Message}");
            }
        }

        public static void ApplyChanges()
        {
            if (GUI.skin == null)
                return;

            bool isPersian = IsPersianActive();
            LogFile($"Applying Waylith GUI changes. IsPersian={isPersian}");

            if (isPersian)
                EnsurePersianLanguageWorker();

            ModSettings_RTL_Persian_Support settings = GetModSettings();
            bool enableFont = settings == null || settings.enablePersianFont;
            float fontScale = settings?.fontScale ?? 1.0f;

            IGuiBackend innerOrCurrent = ActiveGuiBackend?.Inner ?? GuiBackend.Current;
            if (innerOrCurrent != null)
            {
                FontManager.ApplyFontsToRimWorld(innerOrCurrent, isPersian, enableFont, fontScale);
            }

            if (ActiveGuiBackend != null)
            {
                ActiveGuiBackend.UserFontScale = fontScale;
                ActiveGuiBackend.ClearLayoutCache();
            }

            // Do not destroy active FreeType Texture2D atlas pages mid-session: Vulkan may still
            // reference them in in-flight command buffers, and glyphs are keyed cleanly by pixel size.
            PersianFixer.ClearCache();
        }

        private static void InitDebugLog()
        {
            try
            {
                _logFilePath = Path.Combine(_contentPack.RootDir, "error.log");
                File.WriteAllText(_logFilePath, $"--- RTL Persian Support Error Log ---\nTime: {DateTime.Now}\nVersion: RimWorld 1.7\n\n");
                Application.logMessageReceived += HandleLog;
                Log.Message($"[RTL Support] Logging to: {_logFilePath}");
            }
            catch (UnauthorizedAccessException)
            {
                string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                _logFilePath = Path.Combine(desktopPath, "RTL_Persian_Error.log");
                try
                {
                    File.WriteAllText(_logFilePath, $"--- RTL Persian Support Error Log (Fallback) ---\nTime: {DateTime.Now}\nVersion: RimWorld 1.7\n\n");
                    Application.logMessageReceived += HandleLog;
                    Log.Warning($"[RTL Support] Could not write to mod folder. Logging to Desktop instead: {_logFilePath}");
                }
                catch
                {
                    _logFilePath = null;
                }
            }
            catch (Exception e)
            {
                Log.Warning($"[RTL Support] Logging initialization failed: {e.Message}");
            }
        }

        private static void HandleLog(string logString, string stackTrace, LogType type)
        {
            if (string.IsNullOrEmpty(_logFilePath))
                return;

            lock (_logLock)
            {
                try
                {
                    using (var writer = new StreamWriter(_logFilePath, true))
                    {
                        writer.WriteLine($"[{DateTime.Now:HH:mm:ss}] [{type}] {logString}");
                        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
                            writer.WriteLine(stackTrace);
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
            if (string.IsNullOrEmpty(_logFilePath))
                return;

            lock (_logLock)
            {
                try
                {
                    using (var writer = new StreamWriter(_logFilePath, true))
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
            foreach (ModContentPack mod in LoadedModManager.RunningMods)
            {
                LogFile($"- {mod.Name} [{mod.PackageId}]");
            }
            LogFile("-----------------------");
        }
    }

    public class ModSettings_RTL_Persian_Support : ModSettings
    {
        public bool enablePersianFont = true;
        public bool enableRTLAlignment = true;
        public bool enablePersianFixer = true;
        public bool enableDebugLogging = false;
        public float fontScale = 1.0f;

        public override void ExposeData()
        {
            Scribe_Values.Look(ref enablePersianFont, "enablePersianFont", true);
            Scribe_Values.Look(ref enableRTLAlignment, "enableRTLAlignment", true);
            Scribe_Values.Look(ref enablePersianFixer, "enablePersianFixer", true);
            Scribe_Values.Look(ref enableDebugLogging, "enableDebugLogging", false);
            Scribe_Values.Look(ref fontScale, "fontScale", 1.0f);
        }
    }

    public class Mod_RTL_Persian_Support : Verse.Mod
    {
        public ModSettings_RTL_Persian_Support settings;

        public Mod_RTL_Persian_Support(ModContentPack content) : base(content)
        {
            settings = GetSettings<ModSettings_RTL_Persian_Support>();
        }

        public override void DoSettingsWindowContents(Rect inRect)
        {
            var listing = new Listing_Standard();
            listing.Begin(inRect);

            bool prevFont = settings.enablePersianFont;
            listing.CheckboxLabeled("Enable Persian font - Vazirmatn (default: Enabled)", ref settings.enablePersianFont);
            listing.CheckboxLabeled("Enable RTL text alignments (default: Enabled)", ref settings.enableRTLAlignment);
            listing.CheckboxLabeled("Enable Persian text fixing - world labels (default: Enabled)", ref settings.enablePersianFixer);
            listing.CheckboxLabeled("Enable debug logging to error.log (default: Off, requires restart)", ref settings.enableDebugLogging);

            if (prevFont != settings.enablePersianFont)
                RTL_Support.dirty = true;

            listing.Gap(12f);
            int scalePct = Mathf.RoundToInt(settings.fontScale * 100);
            string scaleLabel = $"Font Scale: {scalePct}% (Handheld / 4K: 110%-125%)";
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
