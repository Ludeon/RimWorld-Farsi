using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RTL_Persian.Waylith;
using UnityStubs.Gui;

namespace RTL_Persian.Patches
{
    /// <summary>
    /// Implements Waylith's recommended <see cref="IGuiBackend"/> Decorator pattern without
    /// hooking internal <c>ImGuiGuiBackend</c> methods: swaps <see cref="GuiBackend.Current"/>
    /// with <see cref="RtlGuiBackend"/> around every <c>ImguiDispatch.Dispatch</c> pass
    /// (covering both input dispatch and frame rendering) and restores any outer wrapper cleanly.
    /// </summary>
    internal static class WaylithGuiHooks
    {
        private static readonly object MapLock = new object();
        private static readonly Dictionary<IGuiBackend, RtlGuiBackend> BackendsByInner = new Dictionary<IGuiBackend, RtlGuiBackend>();
        private static readonly Type ImGuiHostType = AccessTools.TypeByName("RimWorldWaylith.Imgui.ImGuiHost");
        private static readonly FieldInfo HostsField = ImGuiHostType != null ? AccessTools.Field(ImGuiHostType, "hosts") : null;
        private static readonly FieldInfo HostGuiBackendField = ImGuiHostType != null ? AccessTools.Field(ImGuiHostType, "guiBackend") : null;

        public static RtlGuiBackend GetOrWrapBackend(IGuiBackend raw)
        {
            if (raw == null)
                return null;

            if (raw is RtlGuiBackend already)
            {
                RTL_Support.ActiveGuiBackend = already;
                return already;
            }

            lock (MapLock)
            {
                if (BackendsByInner.TryGetValue(raw, out RtlGuiBackend existing))
                {
                    RTL_Support.ActiveGuiBackend = existing;
                    return existing;
                }

                WaylithFontManager mgr = RTL_Support.FontManager;
                if (mgr == null)
                    return null;

                mgr.EnsureFontsRegistered(raw);
                ModSettings_RTL_Persian_Support settings = RTL_Support.GetModSettings();
                var wrapped = new RtlGuiBackend(raw, mgr)
                {
                    UserFontScale = settings?.fontScale ?? 1.0f,
                    WrapMarginPx = settings?.wrapMargin ?? 0
                };
                BackendsByInner[raw] = wrapped;
                RTL_Support.ActiveGuiBackend = wrapped;
                RTL_Support.dirty = true;
                return wrapped;
            }
        }

        public static void InstallImmediate()
        {
            try
            {
                int foundHosts = 0;
                if (HostsField != null && HostGuiBackendField != null && HostsField.GetValue(null) is IEnumerable hosts)
                {
                    foreach (object host in hosts)
                    {
                        if (host == null)
                            continue;
                        if (HostGuiBackendField.GetValue(host) is IGuiBackend raw)
                        {
                            GetOrWrapBackend(raw);
                            foundHosts++;
                        }
                    }
                }

                IGuiBackend current = GuiBackend.Current;
                if (current != null && !(current is RtlGuiBackend))
                {
                    RtlGuiBackend wrapped = GetOrWrapBackend(current);
                    if (wrapped != null)
                        GuiBackend.Current = wrapped;
                }

                RTL_Support.LogFile($"InstallImmediate ready for IGuiBackend wrapper (hosts={foundHosts}).");
            }
            catch (Exception ex)
            {
                RTL_Support.LogFile($"InstallImmediate failed: {ex}");
                Verse.Log.Error($"[RTL Support] IGuiBackend wrapper init failed: {ex.Message}");
            }
        }
    }

    [HarmonyPatch]
    internal static class Patch_ImGuiHost_SetGuiBackend
    {
        [HarmonyPrepare]
        public static bool Prepare() => AccessTools.Method("RimWorldWaylith.Imgui.ImGuiHost:SetGuiBackend") != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => AccessTools.Method("RimWorldWaylith.Imgui.ImGuiHost:SetGuiBackend");

        [HarmonyPostfix]
        public static void Postfix(object __0)
        {
            if (__0 is IGuiBackend raw)
                WaylithGuiHooks.GetOrWrapBackend(raw);
        }
    }

    [HarmonyPatch]
    internal static class Patch_ImguiDispatch_Dispatch
    {
        private static readonly MethodBase DispatchMethod = AccessTools.Method("RimWorldWaylith.Imgui.ImguiDispatch:Dispatch");

        [HarmonyPrepare]
        public static bool Prepare() => DispatchMethod != null;

        [HarmonyTargetMethod]
        public static MethodBase TargetMethod() => DispatchMethod;

        [HarmonyPrefix]
        public static void Prefix(out IGuiBackend __state)
        {
            IGuiBackend current = GuiBackend.Current;
            __state = current;

            if (current != null && !(current is RtlGuiBackend))
            {
                RtlGuiBackend wrapped = WaylithGuiHooks.GetOrWrapBackend(current);
                if (wrapped != null)
                    GuiBackend.Current = wrapped;
            }
        }

        [HarmonyFinalizer]
        public static Exception Finalizer(Exception __exception, IGuiBackend __state)
        {
            if (__state != null)
                GuiBackend.Current = __state;
            return __exception;
        }
    }
}
