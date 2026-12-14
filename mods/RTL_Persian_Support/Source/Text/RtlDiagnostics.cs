using System;
using System.Collections.Generic;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Deduplicates DevMode diagnostics when a wrapped RTL/Persian label is drawn into a
    /// single-line box that silently clips lines after the first.
    /// </summary>
    public sealed class RtlDiagnostics
    {
        private const int MaxRecordedKeys = 1024;
        private readonly object _lock = new object();
        private readonly HashSet<int> _reportedKeys = new HashSet<int>();

        public void Clear()
        {
            lock (_lock)
            {
                _reportedKeys.Clear();
            }
        }

        public bool TryClaimHiddenLineReport(
            string text,
            int fontIndex,
            float boxWidth,
            float boxHeight,
            float singleLineHeight,
            int lineCount)
        {
            if (string.IsNullOrEmpty(text)
                || lineCount <= 1
                || boxWidth <= 0f
                || boxHeight <= 0f
                || singleLineHeight <= 0f
                || boxHeight >= singleLineHeight * 1.45f)
            {
                return false;
            }

            int key = ComputeReportKey(text, fontIndex, boxWidth);
            lock (_lock)
            {
                if (_reportedKeys.Count >= MaxRecordedKeys)
                    _reportedKeys.Clear();

                return _reportedKeys.Add(key);
            }
        }

        private static int ComputeReportKey(string text, int fontIndex, float boxWidth)
        {
            unchecked
            {
                int hash = 17;
                hash = (hash * 31) ^ StringComparer.Ordinal.GetHashCode(text);
                hash = (hash * 31) ^ fontIndex;
                hash = (hash * 31) ^ (int)Math.Round(boxWidth);
                return hash;
            }
        }
    }
}
