namespace BinanceBollingerScanner;

// MainVm owns synchronization. Limits retained pages, not candles currently being analyzed.
internal sealed class BoundedCandleCache
{
    private readonly int _maxCandles;
    private readonly int _maxPages;
    private readonly Dictionary<string, LinkedListNode<(string Key, List<Candle> Value)>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<(string Key, List<Candle> Value)> _lru = new();
    internal int CandleCount { get; private set; }
    internal int Count => _entries.Count;
    internal BoundedCandleCache(int maxCandles = 200000, int maxPages = 2048)
    {
        if (maxCandles <= 0 || maxPages <= 0) throw new ArgumentOutOfRangeException();
        _maxCandles = maxCandles;
        _maxPages = maxPages;
    }
    internal bool TryGetValue(string key, out List<Candle> value)
    {
        if (!_entries.TryGetValue(key, out var node)) { value = null!; return false; }
        _lru.Remove(node);
        _lru.AddLast(node);
        value = node.Value.Value;
        return true;
    }
    internal List<Candle> this[string key]
    {
        set
        {
            if (_entries.TryGetValue(key, out var old)) Remove(old);
            if (value.Count > _maxCandles) return;
            while (_entries.Count >= _maxPages || CandleCount + value.Count > _maxCandles)
                Remove(_lru.First!);
            var node = _lru.AddLast((key, value));
            _entries.Add(key, node);
            CandleCount += value.Count;
        }
    }
    private void Remove(LinkedListNode<(string Key, List<Candle> Value)> node)
    {
        _entries.Remove(node.Value.Key);
        _lru.Remove(node);
        CandleCount -= node.Value.Value.Count;
    }
    internal void Clear() { _entries.Clear(); _lru.Clear(); CandleCount = 0; }
}
