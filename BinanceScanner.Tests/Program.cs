using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Windows.Controls;
using BinanceBollingerScanner;

internal static class Program
{
    private static int _passed;
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            TestUiAndFrames();
            TestBudget();
            TestHttpAsync().GetAwaiter().GetResult();
            if (args.Contains("--live")) LiveAsync().GetAwaiter().GetResult();
            Console.WriteLine($"PASS: {_passed} assertions");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Check(bool value, string label)
    {
        if (!value) throw new Exception("FAIL: " + label);
        _passed++;
        Console.WriteLine("PASS " + label);
    }

    private static object? Call(object? target, string name, params object[] args) =>
        typeof(ResultExtractionWindow).GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)!.Invoke(target, args);
    private static T Field<T>(object target, string name) =>
        (T)typeof(ResultExtractionWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(target)!;

    private static void TestUiAndFrames()
    {
        var shortWindow = new ResultExtractionWindow(new(), 3m, Granularity.H4, ProductType.USDT_FUTURES, ScanMode.UpperSell_CloseBuy);
        foreach (string preset in new[] { "ApplyQuickFifteenShortPreset", "ApplyQuickOneMinuteShortPreset",
            "ApplyQuickH4ExtremeShortPreset", "ApplyQuickFifthShortPreset", "ApplyQuickFourteenBreakShortPreset",
            "ApplyQuickVer6ShortPreset", "ApplyQuickBtcEth1Preset", "ApplyQuickBtcEth2Preset",
            "ApplyQuickBtcEth3Preset", "ApplyQuickBtcEth4Preset", "ApplyQuickBtcEth5Preset",
            "ApplyQuickOneHourShortPreset", "ApplyQuickBeforeShortPreset", "ApplyQuickSixthShortPreset",
            "ApplyQuickFifteenH4LowShortPreset" })
        {
            Call(shortWindow, preset);
            Check(Field<ComboBox>(shortWindow, "_primaryEntryBandCombo").SelectedIndex == 1, preset + " short upper band");
        }
        Check(BinanceApi.GranularityToApi(Granularity.m3) == "3m", "Binance native 3m interval");
        Check(BinanceApi.GranularityToApi(Granularity.m5) == "5m", "Binance native 5m interval");
        shortWindow.Close();

        var longWindow = new ResultExtractionWindow(new(), 3m, Granularity.H4, ProductType.USDT_FUTURES, ScanMode.LowerSell_CloseBuy);
        Call(longWindow, "ApplyQuickLongTrendPreset");
        Check(Field<ComboBox>(longWindow, "_longH4BreakBandCombo").SelectedIndex == 0, "long H4 upper band");
        Check(Field<ComboBox>(longWindow, "_longH4BreakPriceCombo").SelectedIndex == 0, "long H4 high price");
        Check(Field<TextBox>(longWindow, "_longH4BreakMinText").Text == "3", "long H4 minimum3");
        longWindow.Close();
        DateTime t = new(2026, 9, 20, 17, 30, 0, DateTimeKind.Utc);
        Check((DateTime)Call(null, "FloorToBinanceDailyUtc", t)! == t.Date, "Binance D1 starts UTC00 not UTC16");
        Check((DateTime)Call(null, "FloorToWeekUtc", t)! == new DateTime(2026, 9, 14, 0, 0, 0, DateTimeKind.Utc), "Binance W1 Monday UTC00");
        var wick = new Candle { Open = 100, High = 111, Low = 90, Close = 95 };
        Check((bool)Call(null, "IsStopTouched", wick, 110m, false)!, "short stop sees high despite lower close");
        Check(!(bool)Call(null, "IsStopTouched", wick, 112m, false)!, "short stop below threshold false");
        Check((bool)Call(null, "IsStopTouched", wick, 90m, true)!, "long stop sees low inclusive");
        Check(ResultExtractionWindow.PassPreviousH4Direction(100, 101, 1), "previous bull filter");
        Check(!ResultExtractionWindow.PassPreviousH4Direction(100, 100, 1), "flat is not bull");
        Check(new MainVm().ProductTypes.All(p => p != ProductType.COIN_FUTURES), "unsupported inverse product hidden");
    }

    private static void TestBudget()
    {
        foreach (var (limit, weight) in new[] { (1, 1), (99, 1), (100, 2), (499, 2), (500, 5), (1000, 5), (1001, 10), (1500, 10) })
            Check(BinanceRequestBudget.KlineWeight(limit) == weight, $"weight limit={limit}");
        var now = DateTimeOffset.Parse("2026-09-20T12:00:00Z");
        var budget = new BinanceRequestBudget();
        using var limits = JsonDocument.Parse("{\"rateLimits\":[{\"rateLimitType\":\"REQUEST_WEIGHT\",\"interval\":\"MINUTE\",\"intervalNum\":1,\"limit\":10}]}");
        budget.Configure(limits.RootElement);
        budget.Reserve(now, 5);
        Check(budget.GetDelay(now, 5) >= TimeSpan.FromSeconds(61), "local weighted budget blocks before overflow");
        Check(budget.GetDelay(now.AddSeconds(62), 5) == TimeSpan.Zero, "local budget recovers");
        budget = new BinanceRequestBudget();
        using var used = new HttpResponseMessage(HttpStatusCode.OK);
        used.Headers.Date = now.AddSeconds(59);
        used.Headers.TryAddWithoutValidation("X-MBX-USED-WEIGHT-1M", "1920");
        budget.Observe(used, now.AddSeconds(59));
        Check(budget.GetDelay(now.AddSeconds(59), 2) >= TimeSpan.FromSeconds(2), "IP used weight header blocks");
        using var fresh = new HttpResponseMessage(HttpStatusCode.OK);
        fresh.Headers.Date = now.AddMinutes(1);
        fresh.Headers.TryAddWithoutValidation("X-MBX-USED-WEIGHT-1M", "2");
        budget.Observe(fresh, now.AddMinutes(1));
        Check(budget.GetDelay(now.AddMinutes(1), 2) == TimeSpan.Zero, "server minute reset does not carry old weight");
        budget.Observe(used, now.AddMinutes(1));
        Check(budget.GetDelay(now.AddMinutes(1), 2) == TimeSpan.Zero, "stale header cannot restore previous minute");

        using var retry = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        retry.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(123));
        Check(BinanceRequestBudget.RetryDelay(retry, "", now).TotalSeconds == 123, "Retry-After seconds");
        retry.Headers.Date = now;
        retry.Headers.RetryAfter = new RetryConditionHeaderValue(now.AddMinutes(2));
        Check(BinanceRequestBudget.RetryDelay(retry, "", now.AddSeconds(50)).TotalSeconds == 120, "Retry-After date uses server clock");
        using var banned = new HttpResponseMessage((HttpStatusCode)418);
        Check(BinanceRequestBudget.RetryDelay(banned, $"IP banned until {now.AddMinutes(2).ToUnixTimeMilliseconds()}", now).TotalSeconds == 121, "418 parses ban expiry");
        Check(BinanceRequestBudget.RetryDelay(banned, "", now) == TimeSpan.FromDays(3), "418 unknown ban conservative fallback");
        foreach (string body in new[] { "[]", "null", "{}", "{\"code\":\"-1121\"}", "bad gateway" })
            Check(!new BinanceApiException(HttpStatusCode.BadRequest, "test", body).IsInvalidSymbol, "error classification " + body);
        Check(new BinanceApiException(HttpStatusCode.BadRequest, "test", "{\"code\":-1121}").IsInvalidSymbol, "invalid symbol recognized");
        long endMs = now.ToUnixTimeMilliseconds();
        Check(!BinanceCandleCachePolicy.IsFinalSnapshot(now.UtcDateTime.AddSeconds(30), endMs, TimeSpan.FromMinutes(1)), "unfinished cached candle rejected");
        Check(BinanceCandleCachePolicy.IsFinalSnapshot(now.UtcDateTime.AddMinutes(1), endMs, TimeSpan.FromMinutes(1)), "closed cached candle accepted");
        Check(!BinanceCandleCachePolicy.IsFinalSnapshot(now.UtcDateTime.AddDays(1), endMs, TimeSpan.FromDays(7)), "unfinished weekly cache rejected");
    }

    private static async Task TestHttpAsync()
    {
        var clock = new FakeClock();
        int calls = 0;
        var handler = new Handler((r, ct) =>
        {
            calls++;
            if (calls != 1) return Task.FromResult(Json("[]"));
            var response = Json("{}", HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(120));
            return Task.FromResult(response);
        });
        using (var api = Api(handler, clock)) await History(api);
        Check(calls == 2 && clock.Elapsed >= TimeSpan.FromSeconds(120), "429 waits then retries through limiter");

        calls = 0;
        handler = new Handler((r, ct) => { calls++; return Task.FromResult(Json("{}", (HttpStatusCode)418)); });
        var shared = new BinanceRequestBudget();
        using (var api = Api(handler, clock, shared))
            await Throws<BinanceApiException>(() => History(api), "418 stops instead of retries");
        Check(calls == 1 && shared.GetDelay(clock.Now, 2) >= TimeSpan.FromDays(3), "418 blocks shared clients");
        using (var api = Api(new Handler((r, ct) => { calls++; return Task.FromResult(Json("[]")); }), clock, shared))
            await Throws<BinanceApiException>(() => History(api), "another window reports ban promptly");
        Check(calls == 1, "shared ban does not send or sleep for days");

        calls = 0;
        handler = new Handler((r, ct) => { calls++; return Task.FromResult(Json("{}", calls == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, calls > 1 ? "[]" : null)); });
        using (var api = Api(handler, clock)) await History(api);
        Check(calls == 2, "503 retries GET safely");

        calls = 0;
        handler = new Handler((r, ct) => { calls++; throw new TaskCanceledException("network timeout"); });
        using (var api = Api(handler, clock))
            await Throws<TimeoutException>(() => History(api), "exhausted network timeout is not user cancellation");
        Check(calls == 8, "retry bounded to eight without ninth request");
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel(); calls = 0;
            using var api = Api(new Handler((r, ct) => { calls++; return Task.FromResult(Json("[]")); }), clock);
            await Throws<OperationCanceledException>(() => History(api, cts.Token), "cancellation propagates");
            Check(calls == 0, "canceled request never sends");
        }
        using (var api = Api(new Handler((r, ct) => Task.FromResult(Json("{\"code\":-1100}", HttpStatusCode.BadRequest))), clock))
            await Throws<BinanceApiException>(() => History(api), "bad request not treated as missing candles");
        using (var waitCts = new CancellationTokenSource())
        {
            var waitingBudget = new BinanceRequestBudget();
            waitingBudget.BlockUntil(clock.Now.AddMinutes(1));
            var waitingGate = new SemaphoreSlim(1, 1);
            int sends = 0;
            using var client = new HttpClient(new Handler((r, ct) => { sends++; return Task.FromResult(Json("[]")); })) { BaseAddress = new Uri("https://fapi.binance.com") };
            using var api = new BinanceApi(client, waitingBudget, waitingGate, () => clock.Now,
                (duration, ct) => { waitCts.Cancel(); ct.ThrowIfCancellationRequested(); return Task.CompletedTask; });
            await Throws<OperationCanceledException>(() => History(api, waitCts.Token), "cancellation interrupts shared limiter wait");
            Check(sends == 0 && waitingGate.CurrentCount == 1, "canceled limiter releases gate without request");
        }
        using (var retryCts = new CancellationTokenSource())
        {
            int sends = 0;
            var retryGate = new SemaphoreSlim(1, 1);
            using var client = new HttpClient(new Handler((r, ct) => { sends++; return Task.FromResult(Json("{}", HttpStatusCode.ServiceUnavailable)); })) { BaseAddress = new Uri("https://fapi.binance.com") };
            using var api = new BinanceApi(client, new(), retryGate, () => clock.Now,
                (duration, ct) => { retryCts.Cancel(); ct.ThrowIfCancellationRequested(); return Task.CompletedTask; });
            await Throws<OperationCanceledException>(() => History(api, retryCts.Token), "cancellation interrupts retry backoff");
            Check(sends == 1 && retryGate.CurrentCount == 1, "canceled backoff never retries");
        }

        var urls = new List<Uri>();
        long start = 1_700_000_000_000;
        calls = 0;
        handler = new Handler((r, ct) =>
        {
            urls.Add(r.RequestUri!); calls++;
            return Task.FromResult(Json(calls == 1 ? Rows(start + 120000, start + 180000, start + 240000) : Rows(start, start + 60000)));
        });
        using (var api = Api(handler, clock))
        {
            var candles = await api.GetCandlesMaxAsync(ProductType.USDT_FUTURES, "BTCUSDT", Granularity.m1, 5, CancellationToken.None);
            Check(candles.Count == 5 && candles[0].TimeUtc < candles[^1].TimeUtc, "backward pages joined in order without gap");
        }
        Check(urls.All(u => !u.Query.Contains("startTime=")), "backward page omits startTime");
        Check(urls[1].Query.Contains("endTime=" + (start + 119999)), "backward cursor immediately precedes oldest bar");
        urls.Clear();
        handler = new Handler((r, ct) => { urls.Add(r.RequestUri!); return Task.FromResult(Json("[]")); });
        using (var api = Api(handler, clock)) await api.GetHistoryCandlesAsync(ProductType.USDT_FUTURES, "BTCUSDT", Granularity.m1, start, start + 60000, 200, default);
        Check(urls[0].Query.Contains("startTime=" + start), "forward page retains startTime");

        int active = 0, maxActive = 0;
        var gate = new SemaphoreSlim(1, 1);
        shared = new BinanceRequestBudget();
        Task<HttpResponseMessage> Concurrent(HttpRequestMessage request, CancellationToken ct) => SendAsync();
        async Task<HttpResponseMessage> SendAsync()
        {
            int n = Interlocked.Increment(ref active); maxActive = Math.Max(maxActive, n);
            await Task.Delay(10); Interlocked.Decrement(ref active); return Json("[]");
        }
        using (var a = Api(new Handler(Concurrent), clock, shared, gate))
        using (var b = Api(new Handler(Concurrent), clock, shared, gate))
            await Task.WhenAll(History(a), History(b));
        Check(maxActive == 1, "multiple windows serialize transport through shared gate");
        await TestCachedScanPaginationAsync();
    }

    private static async Task TestCachedScanPaginationAsync()
    {
        var clock = new FakeClock();
        int calls = 0;
        var handler = new Handler((request, ct) =>
        {
            calls++;
            var query = request.RequestUri!.Query.TrimStart('?').Split('&')
                .Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => x[1]);
            Check(!query.ContainsKey("startTime"), "scan backward request omits startTime");
            long end = long.Parse(query["endTime"]);
            long last = end / 60000 * 60000;
            return Task.FromResult(Json(Rows(Enumerable.Range(0, 200).Select(i => last - (199 - i) * 60000).ToArray())));
        });
        DateTime required = DateTime.UtcNow.AddMinutes(-250);
        using var api = Api(handler, clock);
        var method = typeof(MainVm).GetMethod("GetCandlesMaxCachedAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
        var task = (Task<List<Candle>>)method.Invoke(null, new object?[] { api, ProductType.USDT_FUTURES, "MOCK_SCAN_HISTORY", Granularity.m1, 100, CancellationToken.None, required })!;
        var candles = await task;
        Check(calls == 2 && candles.Count == 400, "scan date range overrides old candle cap");
        Check(candles[0].TimeUtc <= required, "scan reaches requested start plus warmup");
        Check(candles.Zip(candles.Skip(1)).All(p => p.Second.TimeUtc - p.First.TimeUtc == TimeSpan.FromMinutes(1)), "cached scan pagination continuous");
    }

    private static async Task LiveAsync()
    {
        using var api = new BinanceApi();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var symbols = await api.GetAllSymbolsAsync(ProductType.USDT_FUTURES, cts.Token);
        Check(symbols.Contains("BTCUSDT"), "live exchangeInfo linear symbols");
        var candles = await api.GetCandlesMaxAsync(ProductType.USDT_FUTURES, "BTCUSDT", Granularity.m1, 520, cts.Token);
        Check(candles.Count == 520, "live backward pagination 520 candles");
        Check(candles.Zip(candles.Skip(1)).All(pair => pair.Second.TimeUtc - pair.First.TimeUtc == TimeSpan.FromMinutes(1)), "live candles continuous across page boundary");
        long end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var daily = await api.GetHistoryCandlesAsync(ProductType.USDT_FUTURES, "BTCUSDT", Granularity.D1, end - 3 * 86400000L, end, 10, cts.Token);
        Check(daily.Count > 0 && daily.All(c => c.TimeUtc.TimeOfDay == TimeSpan.Zero), "live daily UTC00 alignment");
    }

    private static Task<List<Candle>> History(BinanceApi api, CancellationToken ct = default) =>
        api.GetHistoryCandlesAsync(ProductType.USDT_FUTURES, "BTCUSDT", Granularity.m1, 1_700_000_000_000, 1_700_000_060_000, 200, ct);
    private static BinanceApi Api(Handler handler, FakeClock clock, BinanceRequestBudget? budget = null, SemaphoreSlim? gate = null) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("https://fapi.binance.com") }, budget ?? new(), gate ?? new(1, 1), () => clock.Now, clock.Delay);
    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK, string? overrideBody = null) =>
        new(status) { Content = new StringContent(overrideBody ?? body) };
    private static string Rows(params long[] times) => JsonSerializer.Serialize(times.Select(t => new object[] { t, "100", "101", "99", "100", "1" }));
    private static async Task Throws<T>(Func<Task> run, string label) where T : Exception
    {
        try { await run(); } catch (T) { Check(true, label); return; }
        throw new Exception("Expected " + typeof(T).Name + ": " + label);
    }
    private sealed class FakeClock
    {
        public DateTimeOffset Now = DateTimeOffset.Parse("2026-09-20T12:00:00Z");
        public TimeSpan Elapsed;
        public Task Delay(TimeSpan duration, CancellationToken ct) { ct.ThrowIfCancellationRequested(); Now += duration; Elapsed += duration; return Task.CompletedTask; }
    }
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request, ct);
    }
}
