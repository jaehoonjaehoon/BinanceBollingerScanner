using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace BinanceBollingerScanner;

// Process-lifetime totals; overlapping stages are not additive wall-clock time.
internal static class ScanTiming
{
    private sealed class Counter
    {
        public long Completed;
        public double TotalMs;
        public double MaxMs;
        public readonly Dictionary<long, long> Active = new();
    }

    private static readonly object Gate = new();
    private static readonly object WriteGate = new();
    private static readonly Dictionary<string, Counter> Counters = new();
    private static readonly string Session = Guid.NewGuid().ToString("N");
    private static readonly System.Threading.Timer Timer = new(_ => Flush(), null, 30000, 30000);
    private static long nextId;
    private static bool dirty;

    internal static IDisposable Start(string stage)
    {
        lock (Gate)
        {
            if (!Counters.TryGetValue(stage, out var counter))
                Counters[stage] = counter = new Counter();
            long id = ++nextId;
            long start = Stopwatch.GetTimestamp();
            counter.Active[id] = start;
            dirty = true;
            return new Scope(counter, id, start);
        }
    }

    private sealed class Scope : IDisposable
    {
        private readonly Counter counter;
        private readonly long id;
        private readonly long start;
        private bool disposed;
        internal Scope(Counter counter, long id, long start)
        { this.counter = counter; this.id = id; this.start = start; }
        public void Dispose()
        {
            lock (Gate)
            {
                if (disposed) return;
                disposed = true;
                double ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                counter.Active.Remove(id);
                counter.Completed++;
                counter.TotalMs += ms;
                counter.MaxMs = Math.Max(counter.MaxMs, ms);
                dirty = true;
            }
        }
    }

    internal static async Task<T> MeasureAsync<T>(string stage, Func<Task<T>> action)
    {
        using var scope = Start(stage);
        return await action().ConfigureAwait(false);
    }

    internal static void Flush()
    {
        // Diagnostic I/O must never fail a scan or hold the measurement lock.
        try
        {
            lock (WriteGate)
            {
                var text = new StringBuilder();
                lock (Gate)
                {
                    if (!dirty && !Counters.Values.Any(c => c.Active.Count > 0)) return;
                    long now = Stopwatch.GetTimestamp();
                    text.AppendLine($"{DateTimeOffset.Now:O} session={Session} cumulative; completed includes failed/canceled; overlapping stages are not additive");
                    foreach (var pair in Counters.OrderBy(p => p.Key, StringComparer.Ordinal))
                    {
                        var c = pair.Value;
                        double oldest = c.Active.Count == 0 ? 0 : (now - c.Active.Values.Min()) * 1000.0 / Stopwatch.Frequency;
                        text.AppendLine(FormattableString.Invariant($"{pair.Key} completed={c.Completed} totalMs={c.TotalMs:F1} maxMs={c.MaxMs:F1} active={c.Active.Count} oldestActiveMs={oldest:F1}"));
                    }
                    dirty = false;
                }
                string directory = Path.Combine(AppContext.BaseDirectory, "logs");
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "scan-timing.log");
                if (File.Exists(path) && new FileInfo(path).Length >= 5 * 1024 * 1024)
                    File.Move(path, path + ".previous", true);
                File.AppendAllText(path, text.ToString());
            }
        }
        catch { /* Diagnostics are best effort, including full/read-only disks. */ }
    }
}
