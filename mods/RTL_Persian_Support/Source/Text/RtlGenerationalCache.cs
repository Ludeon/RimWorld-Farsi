using System;
using System.Collections.Generic;

namespace RTL_Persian.TextRendering
{
    /// <summary>
    /// Bounded two-generation ("hot" / "cold") cache.
    /// Hits in cold promote the entry back into hot; when hot reaches capacity,
    /// cold is cleared and swapped with hot in O(1) without per-entry queue/node churn.
    /// Callers must synchronize externally if accessed from multiple threads.
    /// </summary>
    public sealed class RtlGenerationalCache<TKey, TValue>
    {
        private Dictionary<TKey, TValue> _hot;
        private Dictionary<TKey, TValue> _cold;
        private readonly int _generationSize;

        public RtlGenerationalCache(int maxEntries, IEqualityComparer<TKey> comparer = null)
        {
            _generationSize = Math.Max(16, maxEntries / 2);
            _hot = new Dictionary<TKey, TValue>(_generationSize, comparer);
            _cold = new Dictionary<TKey, TValue>(_generationSize, comparer);
        }

        public int Count => _hot.Count + _cold.Count;

        public bool TryGetValue(TKey key, out TValue value)
        {
            if (_hot.TryGetValue(key, out value))
                return true;

            if (_cold.TryGetValue(key, out value))
            {
                Promote(key, value);
                return true;
            }

            return false;
        }

        public void Set(TKey key, TValue value)
        {
            if (_hot.ContainsKey(key))
            {
                _hot[key] = value;
                return;
            }

            _cold.Remove(key);
            Promote(key, value);
        }

        public void Clear()
        {
            _hot.Clear();
            _cold.Clear();
        }

        private void Promote(TKey key, TValue value)
        {
            if (_hot.Count >= _generationSize)
            {
                Dictionary<TKey, TValue> recycled = _cold;
                _cold = _hot;
                _hot = recycled;
                _hot.Clear();
            }

            _hot[key] = value;
        }
    }
}
