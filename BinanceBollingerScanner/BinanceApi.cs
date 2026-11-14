using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace BinanceBollingerScanner;

public sealed class BinanceApi : IDisposable
{
    private static readonly BinanceRequestBudget SharedBudget = new();
    private static readonly SemaphoreSlim SharedGate = new(1, 1);
    private readonly HttpClient _http;
    private readonly BinanceRequestBudget _budget;
    private readonly SemaphoreSlim _gate;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public BinanceApi() : this(new HttpClient
    {
        BaseAddress = new Uri("https://fapi.binance.com"),
        Timeout = TimeSpan.FromSeconds(30)
    }, SharedBudget, SharedGate) { }

    internal BinanceApi(HttpClient http, BinanceRequestBudget budget, SemaphoreSlim gate,
        Func<DateTimeOffset>? now = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _http = http;
        _budget = budget;
        _gate = gate;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _delay = delay ?? ((duration, ct) => Task.Delay(duration, ct));
    }

    public void Dispose() => _http.Dispose();

    public static string ProductTypeToApi(ProductType pt) => pt switch
    {
        ProductType.USDT_FUTURES => "USDT",
        ProductType.USDC_FUTURES => "USDC",
        _ => throw new NotSupportedException("This scanner supports linear USDT/USDC futures only; COIN-M requires a different PnL model.")
    };

    public static string GranularityToApi(Granularity g) => g switch
    {
        Granularity.m1 => "1m", Granularity.m3 => "3m", Granularity.m5 => "5m",
        Granularity.m15 => "15m", Granularity.H1 => "1h",
        Granularity.H4 => "4h", Granularity.D1 => "1d", Granularity.W1 => "1w",
        _ => throw new ArgumentOutOfRangeException(nameof(g))
    };

    public async Task<List<string>> GetAllSymbolsAsync(ProductType pt, CancellationToken ct)
    {
        string quoteAsset = ProductTypeToApi(pt);
        using var res = await GetWithRetryAsync("/fapi/v1/exchangeInfo", 1, ct);
        using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        _budget.Configure(doc.RootElement);
        var symbols = doc.RootElement.GetProperty("symbols");
        var list = new List<string>(symbols.GetArrayLength());
        foreach (var item in symbols.EnumerateArray())
        {
            string? status = item.TryGetProperty("status", out var s) ? s.GetString() : null;
            string? contractType = item.TryGetProperty("contractType", out var c) ? c.GetString() : null;
            string? quote = item.TryGetProperty("quoteAsset", out var q) ? q.GetString() : null;
            string? margin = item.TryGetProperty("marginAsset", out var m) ? m.GetString() : null;
            string? symbol = item.TryGetProperty("symbol", out var sym) ? sym.GetString() : null;
            if (status == "TRADING" && contractType == "PERPETUAL" &&
                string.Equals(quote, quoteAsset, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(margin, quoteAsset, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(symbol)) list.Add(symbol);
        }
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    public async Task<List<Candle>> GetHistoryCandlesAsync(ProductType pt, string symbol, Granularity g,
        long startTimeMs, long endTimeMs, int limit, CancellationToken ct)
    {
        _ = ProductTypeToApi(pt);
        if (startTimeMs < 0 || endTimeMs <= 0 || startTimeMs > endTimeMs)
            throw new ArgumentOutOfRangeException(nameof(startTimeMs));
        int binanceLimit = Math.Clamp(limit, 1, 1500);
        // Omit startTime for backward pagination; startTime=0 selects the oldest data.
        string start = startTimeMs > 0 ? $"&startTime={startTimeMs}" : "";
        string url = $"/fapi/v1/klines?symbol={Uri.EscapeDataString(symbol)}" +
            $"&interval={GranularityToApi(g)}{start}&endTime={endTimeMs}&limit={binanceLimit}";
        using var res = await GetWithRetryAsync(url, BinanceRequestBudget.KlineWeight(binanceLimit), ct);
        using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Array) throw new JsonException("Expected Binance kline array.");
        var list = new List<Candle>(root.GetArrayLength());
        foreach (var row in root.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < 6)
                throw new JsonException("Incomplete Binance kline.");
            long tsMs = ParseLong(row[0]);
            if (tsMs < startTimeMs || tsMs > endTimeMs) continue;
            list.Add(new Candle
            {
                TimeUtc = DateTimeOffset.FromUnixTimeMilliseconds(tsMs).UtcDateTime,
                Open = ParseDecimal(row[1]), High = ParseDecimal(row[2]), Low = ParseDecimal(row[3]),
                Close = ParseDecimal(row[4]), Volume = ParseDecimal(row[5])
            });
        }
        list.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
        return list;
    }

    public async Task<List<Candle>> GetCandlesMaxAsync(ProductType pt, string symbol, Granularity g,
        int maxCandlesPerSymbol, CancellationToken ct)
    {
        if (maxCandlesPerSymbol <= 0) throw new ArgumentOutOfRangeException(nameof(maxCandlesPerSymbol));
        const int limit = 499;
        long endMs = _now().ToUnixTimeMilliseconds();
        var map = new Dictionary<long, Candle>();
        long lastOldestMs = long.MaxValue;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var batch = await GetHistoryCandlesAsync(pt, symbol, g, 0, endMs, limit, ct);
            if (batch.Count == 0) break;
            foreach (var c in batch) map.TryAdd(new DateTimeOffset(c.TimeUtc).ToUnixTimeMilliseconds(), c);
            if (map.Count >= maxCandlesPerSymbol) break;
            long oldestMs = new DateTimeOffset(batch[0].TimeUtc).ToUnixTimeMilliseconds();
            if (oldestMs >= lastOldestMs) break;
            lastOldestMs = oldestMs;
            endMs = oldestMs - 1;
            if (endMs <= 0) break;
        }
        return map.OrderBy(kv => kv.Key).Select(kv => kv.Value).TakeLast(maxCandlesPerSymbol).ToList();
    }

    private static long ParseLong(JsonElement e) => e.ValueKind == JsonValueKind.Number
        ? e.GetInt64() : long.Parse(e.GetString()!, CultureInfo.InvariantCulture);
    private static decimal ParseDecimal(JsonElement e) => e.ValueKind == JsonValueKind.Number
        ? e.GetDecimal() : decimal.Parse(e.GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture);

    private async Task<HttpResponseMessage> GetWithRetryAsync(string url, int weight, CancellationToken ct)
    {
        const int maxAttempts = 8;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            await _gate.WaitAsync(ct);
            try
            {
                TimeSpan ban = _budget.BanRemaining(_now());
                if (ban > TimeSpan.Zero)
                    throw new BinanceApiException((HttpStatusCode)418, url, $"Shared IP ban cooldown remains: {ban}. No request was sent.");
                TimeSpan wait;
                while ((wait = _budget.GetDelay(_now(), weight)) > TimeSpan.Zero)
                    await _delay(wait > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : wait, ct);
                ct.ThrowIfCancellationRequested();
                _budget.Reserve(_now(), weight);
                var res = await _http.GetAsync(url, ct);
                try
                {
                    _budget.Observe(res, _now());
                    if (res.IsSuccessStatusCode) return res;
                    string body = await res.Content.ReadAsStringAsync(ct);
                    int status = (int)res.StatusCode;
                    bool transient = status == 408 || status >= 500;
                    if (status is 418 or 429)
                    {
                        TimeSpan retry = BinanceRequestBudget.RetryDelay(res, body, _now());
                        _budget.BlockUntil(_now() + retry, status == 418);
                        Trace.TraceWarning($"Binance HTTP {status}: shared cooldown {retry}. {body}");
                    }
                    // A ban stops this operation. Never add an unthrottled final retry.
                    if (status == 418 || (!transient && status != 429) || attempt == maxAttempts)
                        throw new BinanceApiException(res.StatusCode, url, body);
                }
                catch
                {
                    res.Dispose();
                    throw;
                }
                res.Dispose();
            }
            catch (HttpRequestException) when (attempt < maxAttempts) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested && attempt < maxAttempts) { }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"Binance request timed out after {maxAttempts} attempts: {url}", ex);
            }
            finally { _gate.Release(); }
            await _delay(TimeSpan.FromMilliseconds(Math.Min(30000, 500 * Math.Pow(2, attempt - 1))), ct);
        }
        throw new InvalidOperationException("Binance retries exhausted.");
    }
}

public sealed class BinanceApiException : Exception
{
    public BinanceApiException(HttpStatusCode statusCode, string url, string body)
        : base($"Binance API error {(int)statusCode} ({statusCode}): {url} Body={body}")
    {
        StatusCode = statusCode;
        Url = url;
        Body = body;
    }
    public HttpStatusCode StatusCode { get; }
    public string Url { get; }
    public string Body { get; }
    public bool IsInvalidSymbol
    {
        get
        {
            try
            {
                using var doc = JsonDocument.Parse(Body);
                return doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("code", out var code) &&
                    code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out int value) && value == -1121;
            }
            catch (JsonException) { return false; }
        }
    }
}
