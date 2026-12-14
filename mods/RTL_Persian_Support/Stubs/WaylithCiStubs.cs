#nullable disable
using System;
using System.Collections.Generic;

// Minimal compile-time reference stubs matching RimWorld 1.7 (Waylith / UnityStubs)
// Compiled ONLY when UseLocalManaged != 'true' (e.g. GitHub Actions CI without game binaries).

namespace Waylith.Assets
{
    public static class ContentPack
    {
        public static string ContentRoot { get; set; }
        public static bool TryGetStoredFile(string fullPath, out ReadOnlySpan<byte> data) { data = ReadOnlySpan<byte>.Empty; return false; }
        public static bool TryReadFile(string fullPath, out byte[] data) { data = null; return false; }
    }
}

namespace Waylith.Rendering
{
    public class Material { }
}

namespace UnityEngine
{
    public enum FontStyle { Normal = 0, Bold = 1, Italic = 2, BoldAndItalic = 3 }
    public enum TextAnchor
    {
        UpperLeft = 0, UpperCenter = 1, UpperRight = 2,
        MiddleLeft = 3, MiddleCenter = 4, MiddleRight = 5,
        LowerLeft = 6, LowerCenter = 7, LowerRight = 8
    }
    public enum ScaleMode { StretchToFill = 0, ScaleAndCrop = 1, ScaleToFit = 2 }
    public enum TextureFormat { RGBA32 = 4 }
    public enum FilterMode { Point = 0, Bilinear = 1, Trilinear = 2 }
    public enum LogType { Error = 0, Assert = 1, Warning = 2, Log = 3, Exception = 4 }
    public enum EventType { MouseDown = 0, MouseUp = 1, KeyDown = 4, KeyUp = 5 }
    public enum KeyCode
    {
        None = 0,
        LeftArrow = 276,
        RightArrow = 275,
        F5 = 286
    }

    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
    }

    public struct Rect
    {
        public float x, y, width, height;
        public float xMax => x + width;
        public float yMax => y + height;
        public Rect(float x, float y, float width, float height) { this.x = x; this.y = y; this.width = width; this.height = height; }
    }

    public struct Matrix4x4 { }

    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b, float a = 1f) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static implicit operator Color32(Color c)
            => new Color32((byte)(c.r * 255f), (byte)(c.g * 255f), (byte)(c.b * 255f), (byte)(c.a * 255f));
    }

    public struct Color32
    {
        public byte r, g, b, a;
        public Color32(byte r, byte g, byte b, byte a) { this.r = r; this.g = g; this.b = b; this.a = a; }
    }

    public class Object
    {
        public string name { get; set; }
        public static void Destroy(Object obj) { }
    }

    public class Texture : Object { }
    public class RenderTexture : Texture { }
    public class Material : Object { }

    public sealed class Texture2D : Texture
    {
        public FilterMode filterMode { get; set; }
        public Texture2D(int width, int height, TextureFormat textureFormat, bool mipChain) { }
        public void SetPixels32(Color32[] colors) { }
        public void Apply(bool updateMipmaps, bool makeNoLongerReadable) { }
    }

    public sealed class Font : Object
    {
        public int GameFontIndex { get; set; }
        public Font(string name) { this.name = name; }
        public static string[] GetPathsToOSFonts() => Array.Empty<string>();
    }

    public sealed class GUIStyle
    {
        public Font font { get; set; }
        public int fontSize { get; set; }
        public TextAnchor alignment { get; set; }
    }

    public sealed class GUISkin
    {
        public Font font { get; set; }
        public GUIStyle label { get; } = new GUIStyle();
        public GUIStyle button { get; } = new GUIStyle();
        public GUIStyle textField { get; } = new GUIStyle();
        public GUIStyle textArea { get; } = new GUIStyle();
    }

    public sealed class Event
    {
        public static Event current { get; set; }
        public EventType type { get; set; }
        public KeyCode keyCode { get; set; }
        public bool control { get; set; }
        public void Use() { }
    }

    public static class GUI
    {
        public static GUISkin skin { get; set; }
        public static float AlignOffsetX(float width, string text, int fontIndex, TextAnchor alignment, UnityStubs.Gui.IGuiBackend be) => 0f;
        public static void DrawTextFieldChrome(Rect rect, string text, int fontIndex, bool focused, bool multiline, GUIStyle style, UnityStubs.Gui.IGuiBackend be) { }
        public static void DrawTextAreaContent(Rect rect, string text, int fontIndex, bool focused, GUIStyle style, Color textColor, UnityStubs.Gui.IGuiBackend be, int caret, int selA, int selB, int compA, int compB) { }
        public static void ApplyTextKey(string text, Event e, bool multiline) { }
        public static int WordStart(string text, int index) => 0;
        public static int WordEnd(string text, int index) => text?.Length ?? 0;
    }

    public static class Input
    {
        public static bool GetMouseButton(int button) => false;
    }

    public static class Application
    {
        public delegate void LogCallback(string condition, string stackTrace, LogType type);
        public static event LogCallback logMessageReceived;
        internal static void RaiseStub() => logMessageReceived?.Invoke(string.Empty, string.Empty, LogType.Log);
    }

    public static class Mathf
    {
        public static int RoundToInt(float f) => (int)Math.Round(f);
        public static float Round(float f) => (float)Math.Round(f);
        public static float Max(float a, float b) => Math.Max(a, b);
        public static float Abs(float f) => Math.Abs(f);
    }
}

namespace UnityStubs.Gui
{
    public struct GuiVertex
    {
        public UnityEngine.Vector2 position;
        public UnityEngine.Vector2 uv;
        public UnityEngine.Color32 color;
    }

    public interface IGuiBackend
    {
        bool MouseOutsideHitClip { get; }
        UnityEngine.Vector2 MeasureText(int fontIndex, float fontSize, UnityEngine.FontStyle fontStyle, string text, float wrapWidth, bool richText);
        float LineSpacing(int fontIndex, float fontSize);
        void FontMetrics(int fontIndex, out float importSize, out float ascent, out float lineSpacing);
        int RegisterFont(string name, byte[] fontData, float importSize, int renderingMode);
        void UnregisterFont(int fontIndex);
        int TextIndexAt(int fontIndex, float fontSize, UnityEngine.FontStyle fontStyle, string text, float wrapWidth, UnityEngine.Vector2 local, bool richText);
        UnityEngine.Vector2 TextCursorPos(int fontIndex, float fontSize, UnityEngine.FontStyle fontStyle, string text, float wrapWidth, int index, out float lineHeight, bool richText);
        void TextSelectionRects(int fontIndex, float fontSize, UnityEngine.FontStyle fontStyle, string text, float wrapWidth, int from, int to, List<UnityEngine.Rect> rects, bool richText);
        void DrawText(UnityEngine.Rect rect, string text, int fontIndex, float fontSize, UnityEngine.FontStyle fontStyle, UnityEngine.TextAnchor anchor, bool wordWrap, UnityEngine.Color color, UnityEngine.Rect clipRect, bool richText);
        void DrawTexture(UnityEngine.Rect rect, UnityEngine.Texture image, UnityEngine.ScaleMode scaleMode, UnityEngine.Color color);
        void DrawTextureWithTexCoords(UnityEngine.Rect rect, UnityEngine.Texture image, UnityEngine.Rect texCoords, UnityEngine.Color color);
        void DrawTextureWithMaterial(UnityEngine.Rect rect, UnityEngine.Texture image, UnityEngine.Rect texCoords, UnityEngine.Color color, UnityEngine.Material material, Waylith.Rendering.Material passMaterial);
        void FillRect(UnityEngine.Rect rect, UnityEngine.Color color);
        void FillRectRounded(UnityEngine.Rect rect, UnityEngine.Color color, float rounding);
        void DrawTextureQuad(UnityEngine.Vector2 p0, UnityEngine.Vector2 p1, UnityEngine.Vector2 p2, UnityEngine.Vector2 p3, UnityEngine.Texture image, UnityEngine.Color color);
        void DrawPrimitives(int mode, ReadOnlySpan<GuiVertex> vertices, UnityEngine.Texture texture, bool screenSpace);
        void SetMatrix(UnityEngine.Matrix4x4 matrix);
        void PushGroup(UnityEngine.Rect rect);
        void PushScrollView(UnityEngine.Rect clipRect, UnityEngine.Vector2 contentOffset);
        void PopGroup();
        int GroupCount { get; }
        void GetGroup(int index, out UnityEngine.Rect rect, out UnityEngine.Vector2 contentOrigin);
        void BeginWindowContent(UnityEngine.Rect windowRect);
        void EndWindowContent();
        bool InlineControlsObscured { get; }
        void PushClipRect(UnityEngine.Rect rect);
        void PopClipRect();
        void ActiveRenderTextureChanged(UnityEngine.RenderTexture active);
        void SetTextLanguage(string languageFolderName);
        UnityEngine.Vector2 ScreenToGuiPoint(UnityEngine.Vector2 screenPoint);
        UnityEngine.Vector2 GuiToScreenPoint(UnityEngine.Vector2 guiPoint);
        UnityEngine.Vector2 GuiToDevicePoint(UnityEngine.Vector2 guiPoint);
    }

    public static class GuiBackend
    {
        public static IGuiBackend Current { get; set; }
    }
}

namespace TMPro
{
    public class TMP_FontAsset
    {
        public static TMP_FontAsset CreateFontAsset(UnityEngine.Font font) => new TMP_FontAsset();
    }

    public class TMP_Text
    {
        public TMP_FontAsset font { get; set; }
    }

    public class TextMeshPro : TMP_Text
    {
        public void UpdateFontAsset() { }
    }
}

namespace Verse
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct)]
    public sealed class StaticConstructorOnStartup : Attribute { }

    public enum Gender { None = 0, Male = 1, Female = 2 }
    public enum GameFont { Tiny = 0, Small = 1, Medium = 2 }
    public enum ProgramState { Entry = 0, MapInitializing = 1, Playing = 2 }

    public class ModContentPack
    {
        public string PackageId => string.Empty;
        public string Name => string.Empty;
        public string RootDir => string.Empty;
    }

    public abstract class ModSettings
    {
        public virtual void ExposeData() { }
    }

    public abstract class Mod
    {
        protected Mod(ModContentPack content) { }
        public T GetSettings<T>() where T : ModSettings, new() => new T();
        public virtual void DoSettingsWindowContents(UnityEngine.Rect inRect) { }
        public virtual string SettingsCategory() => string.Empty;
    }

    public static class Scribe_Values
    {
        public static void Look<T>(ref T value, string label, T defaultValue = default, bool forceSave = false) { }
    }

    public struct TaggedString
    {
        public string RawText;
        public TaggedString(string raw) { RawText = raw; }
        public override string ToString() => RawText ?? string.Empty;
        public static implicit operator string(TaggedString ts) => ts.RawText ?? string.Empty;
        public static implicit operator TaggedString(string s) => new TaggedString(s);
    }

    public static class Translator
    {
        public static bool CanTranslate(string key) => false;
        public static bool TryTranslate(string key, out TaggedString result)
        {
            result = default;
            return false;
        }
    }

    public class Listing_Standard
    {
        public void Begin(UnityEngine.Rect rect) { }
        public void End() { }
        public void Gap(float gapHeight = 12f) { }
        public void Label(string label, float maxHeight = -1f, string tooltip = null) { }
        public void CheckboxLabeled(string label, ref bool checkOn, string tooltip = null, float height = 0f, float labelPct = 1f) { }
        public float SliderLabeled(string label, float val, float min, float max, float labelPct = 0.5f, string tooltip = null) => val;
        public bool ButtonText(string label, string highlightTag = null, float widthPct = 1f) => false;
        public UnityEngine.Rect GetRect(float height, float widthPct = 1f) => new UnityEngine.Rect(0f, 0f, 300f, height);
    }

    public static class LoadedModManager
    {
        public static IEnumerable<ModContentPack> RunningMods => Array.Empty<ModContentPack>();
        public static T GetMod<T>() where T : Mod => default;
    }

    public class LanguageInfo
    {
        public string friendlyNameEnglish;
    }

    public class LanguageWorker
    {
        public virtual int TotalNumCaseCount => 1;
        public virtual string Pluralize(string str, Gender gender, int count = -1) => str;
        public virtual string WithIndefiniteArticle(string str, Gender gender, bool plural = false, bool name = false) => str;
        public virtual string WithDefiniteArticle(string str, Gender gender, bool plural = false, bool name = false) => str;
        public virtual string OrdinalNumber(int number, Gender gender = Gender.None) => number.ToString();
        public virtual string ResolveNumCase(float number, List<string> args) => string.Empty;
        protected virtual string GetFormForNumber(int num, string formOne, string formSeveral, string formMany) => formOne;
        public virtual string ResolveFunction(string functionName, List<string> args, string fullStringForReference) => string.Empty;
        public virtual string PostProcessed(string str) => str;
        protected bool TryLookupPluralForm(string str, Gender gender, out string plural, int count = -1) { plural = null; return false; }
        protected bool TryLookUp(string category, string word, int index, out string result, string fullStringForReference = null, bool capitalize = false) { result = null; return false; }
    }

    public class LoadedLanguage
    {
        private LanguageWorker workerInt = new LanguageWorker();
        public string folderName;
        public LanguageInfo info;
        public void LoadData() { }
        internal LanguageWorker WorkerRef => workerInt;
    }

    public static class LanguageDatabase
    {
        public static LoadedLanguage activeLanguage;
        public static void SelectLanguage(LoadedLanguage lang) { }
    }

    public static class Text
    {
        private static UnityEngine.Font[] fonts = Array.Empty<UnityEngine.Font>();
        private static float[] lineHeights = Array.Empty<float>();
        private static float[] spaceBetweenLines = Array.Empty<float>();
        public static UnityEngine.GUIStyle[] fontStyles = Array.Empty<UnityEngine.GUIStyle>();
        public static UnityEngine.GUIStyle[] textFieldStyles = Array.Empty<UnityEngine.GUIStyle>();
        public static UnityEngine.GUIStyle[] textAreaStyles = Array.Empty<UnityEngine.GUIStyle>();
        public static UnityEngine.GUIStyle[] textAreaReadOnlyStyles = Array.Empty<UnityEngine.GUIStyle>();
        public static void StartOfOnGUI() { }
        internal static int TouchUnused() => fonts.Length + lineHeights.Length + spaceBetweenLines.Length;
    }

    public static class Widgets
    {
        public static void ClearLabelCache() { }
        public static void Label(UnityEngine.Rect rect, string label) { }
        public static void DrawBoxSolidWithOutline(UnityEngine.Rect rect, UnityEngine.Color solidColor, UnityEngine.Color outlineColor, int outlineThickness = 1) { }
        public static bool ButtonText(UnityEngine.Rect rect, string label, bool drawBackground = true, bool doMouseoverSound = true, bool active = true, UnityEngine.TextAnchor? overrideTextAnchor = null) => false;
        public static bool ButtonTextSubtle(UnityEngine.Rect rect, string label, float barPercent = 0f, float textLeftMargin = -1f) => false;
    }

    public static class ModSummaryWindow
    {
        public static void DrawContents(UnityEngine.Rect rect) { }
    }

    public class FloatMenuOption
    {
        public Func<UnityEngine.Rect, bool> extraPartOnGUI;
        public bool extraPartRightJustified;
        public virtual bool DoGUI(UnityEngine.Rect rect, bool colonistOrdering, object floatMenu) => false;
    }

    public static class GenText
    {
        public static string Truncate(this string str, float width, Dictionary<string, string> cache = null) => str;
    }

    public class UIRoot
    {
        public virtual void UIRootOnGUI() { }
    }

    public static class Current
    {
        public static ProgramState ProgramState => ProgramState.Entry;
    }

    public class MessageTypeDef { }

    public static class Messages
    {
        public static void Message(string text, MessageTypeDef def, bool historical = true) { }
    }

    public static class Log
    {
        public static void Message(string text) { }
        public static void Warning(string text) { }
        public static void WarningOnce(string text, int key) { }
        public static void Error(string text) { }
    }

    public static class Prefs
    {
        public static bool DevMode => false;
    }
}

namespace RimWorld
{
    public static class MessageTypeDefOf
    {
        public static Verse.MessageTypeDef TaskCompletion = new Verse.MessageTypeDef();
    }

    public class Bill
    {
        public virtual void DoInterface(float x, float y, float width, int index) { }
    }

    public static class GramUtility { }
}

namespace RimWorld.Planet
{
    public class WorldFeatureTextMesh_TextMeshPro
    {
        private TMPro.TextMeshPro textMesh = null;
        public virtual void Init() { _ = textMesh; }
        public virtual string Text { get; set; }
    }
}
