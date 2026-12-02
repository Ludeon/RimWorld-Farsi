namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Abstraction over RTL shaping, BiDi reordering, line wrapping,
    /// and truncation backends used by Waylith GUI hooks and fallback tests.
    /// </summary>
    internal interface IRtlTextBackend
    {
        string Name { get; }

        bool IsRtlParagraph(string text, bool parseRichText = true);

        string ShapeSingleLine(string text, bool parseRichText = true);

        string ShapeForWidth(string text, float width, float fontSize, bool parseRichText = true);

        void ClearCaches();
    }

    internal static class RtlBackends
    {
        public static IRtlTextBackend ManagedFallback { get; } = new ManagedImGuiBackend();

        public static IRtlTextBackend Active { get; set; } = ManagedFallback;
    }
}
