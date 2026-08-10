using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace BinanceBollingerScanner;

public sealed class BinanceApi : IDisposable
{
    private readonly HttpClient _http = new()
    {
        BaseAddress = new Uri("https://fapi.binance.com")
    };

    public void Dispose() => _http.Dispose();

    public static string ProductTypeToApi(ProductType pt) => pt switch
    {
        ProductType.USDT_FUTURES => "USDT",
        ProductType.USDC_FUTURES => "USDC",
        ProductType.COIN_FUTURES => "COIN",
        _ => "USDT"
    };

    public static string GranularityToApi(Granularity g) => g switch
    {
        Granularity.m1 => "1m",
        Granularity.m15 => "15m",
        Granularity.H1 => "1h",
        Granularity.H4 => "4h",
        Granularity.D1 => "1d",
        Granularity.W1 => "1w",
        _ => "1m"
    };

    public async Task<List<string>> GetAllSymbolsAsync(ProductType pt, CancellationToken ct)
    {
        using var res = await GetWithRetryAsync("/fapi/v1/exchangeInfo", ct);
        using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        string quoteAsset = ProductTypeToApi(pt);
        var symbols = doc.RootElement.GetProperty("symbols");
        var list = new List<string>(symbols.GetArrayLength());

        foreach (var item in symbols.EnumerateArray())
        {
            string? status = item.TryGetProperty("status", out var s) ? s.GetString() : null;
            string? contractType = item.TryGetProperty("contractType", out var c) ? c.GetString() : null;
            string? quote = item.TryGetProperty("quoteAsset", out var q) ? q.GetString() : null;
            string? symbol = item.TryGetProperty("symbol", out var sym) ? sym.GetString() : null;

            if (status == "TRADING" &&
                contractType == "PERPETUAL" &&
                string.Equals(quote, quoteAsset, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(symbol))
            {
                list.Add(symbol);
            }
        }

        list.Sort(StringComparer.Ordinal);
        return list;
    }

    public async Task<List<Candle>> GetHistoryCandlesAsync(
        ProductType pt,
        string symbol,
        Granularity g,
        long startTimeMs,
        long endTimeMs,
        int limit,
        CancellationToken ct)
    {
        string interval = GranularityToApi(g);
        int binanceLimit = Math.Clamp(limit, 1, 1500);
        string url =
            $"/fapi/v1/klines" +
            $"?symbol={Uri.EscapeDataString(symbol)}" +
            $"&interval={interval}" +
            $"&startTime={startTimeMs}" +
            $"&endTime={endTimeMs}" +
            $"&limit={binanceLimit}";

        using var res = await GetWithRetryAsync(url, ct);
        using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        var root = doc.RootElement;
        var list = new List<Candle>(root.GetArrayLength());

        foreach (var row in root.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array) continue;
            var arr = row.EnumerateArray().ToArray();
            if (arr.Length < 6) continue;

            long tsMs = ParseLong(arr[0]);
            list.Add(new Candle
            {
                TimeUtc = DateTimeOffset.FromUnixTimeMilliseconds(tsMs).UtcDateTime,
                Open = ParseDecimal(arr[1]),
                High = ParseDecimal(arr[2]),
                Low = ParseDecimal(arr[3]),
                Close = ParseDecimal(arr[4]),
                Volume = ParseDecimal(arr[5]),
            });
        }

        list.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
        return list;
    }

    public async Task<List<Candle>> GetCandlesMaxAsync(
        ProductType pt,
        string symbol,
        Granularity g,
        int maxCandlesPerSymbol,
        CancellationToken ct)
    {
        const int limit = 1500;
        long endMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var map = new Dictionary<long, Candle>(capacity: Math.Min(maxCandlesPerSymbol, 10000));
        long lastOldestMs = long.MaxValue;

        while (!ct.IsCancellationRequested)
        {
            var batch = await GetHistoryCandlesAsync(pt, symbol, g, 0, endMs, limit, ct);
            if (batch.Count == 0) break;

            foreach (var c in batch)
            {
                long t = new DateTimeOffset(c.TimeUtc).ToUnixTimeMilliseconds();
                map.TryAdd(t, c);
            }

            if (map.Count >= maxCandlesPerSymbol) break;

            long oldestMs = new DateTimeOffset(batch[0].TimeUtc).ToUnixTimeMilliseconds();
            if (oldestMs >= lastOldestMs) break;
            lastOldestMs = oldestMs;

            endMs = oldestMs - 1;
            if (endMs <= 0) break;

            await Task.Delay(80, ct);
        }

        return map
            .OrderBy(kv => kv.Key)
            .Select(kv => kv.Value)
            .TakeLast(maxCandlesPerSymbol)
            .ToList();
    }

    private static long ParseLong(JsonElement e)
    {
        return e.ValueKind switch
        {
            JsonValueKind.Number => e.GetInt64(),
            JsonValueKind.String when long.TryParse(e.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) => v,
            _ => 0L
        };
    }

    private static decimal ParseDecimal(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Number) return e.GetDecimal();
        if (e.ValueKind == JsonValueKind.String && decimal.TryParse(e.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v)) return v;
        return 0m;
    }

    private async Task<HttpResponseMessage> GetWithRetryAsync(string url, CancellationToken ct)
    {
        const int maxAttempts = 10;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                var res = await _http.GetAsync(url, ct);
                if ((int)res.StatusCode != 418 &&
                    (int)res.StatusCode != 429 &&
                    res.StatusCode != HttpStatusCode.RequestTimeout &&
                    res.StatusCode != HttpStatusCode.BadGateway &&
                    res.StatusCode != HttpStatusCode.ServiceUnavailable &&
                    res.StatusCode != HttpStatusCode.GatewayTimeout)
                {
                    if (!res.IsSuccessStatusCode)
                    {
                        string body = await res.Content.ReadAsStringAsync(ct);
                        var statusCode = res.StatusCode;
                        res.Dispose();
                        throw new BinanceApiException(statusCode, url, body);
                    }

                    return res;
                }

                res.Dispose();
            }
            catch (HttpRequestException) when (attempt < maxAttempts)
            {
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested && attempt < maxAttempts)
            {
            }

            int delayMs = Math.Min(30000, 700 * attempt * attempt);
            await Task.Delay(delayMs, ct);
        }

        try
        {
            var final = await _http.GetAsync(url, ct);
            if (!final.IsSuccessStatusCode)
            {
                string body = await final.Content.ReadAsStringAsync(ct);
                var statusCode = final.StatusCode;
                final.Dispose();
                throw new BinanceApiException(statusCode, url, body);
            }

            return final;
        }
        catch (HttpRequestException ex)
        {
            throw new Exception($"Binance request failed after retries: {url}", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new Exception($"Binance request timed out after retries: {url}", ex);
        }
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
}
