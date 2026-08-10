using System.Globalization;
using System.Net;
using System.Text.Json;

namespace BinanceConditionExplorer;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var options = ExplorerOptions.Parse(args);

        Console.WriteLine("Binance Condition Explorer");
        Console.WriteLine("-------------------------");
        Console.WriteLine($"Symbol        : {options.Symbol}");
        Console.WriteLine($"Side          : {options.Side}");
        Console.WriteLine($"From/To KST   : {options.StartKst:yyyy-MM-dd} ~ {options.EndKst:yyyy-MM-dd}");
        Console.WriteLine($"Target/Stop   : {options.TargetProfitPct:0.####}% / {options.StopLossPct:0.####}%");
        Console.WriteLine($"Break Sweep   : {options.MinBreakPct:0.####}% ~ {options.MaxBreakPct:0.####}% step {options.BreakStepPct:0.####}%");
        Console.WriteLine($"UI Filters    : Prev15RSI={options.Prev15RsiMins.Label()}, 1mRSI={options.OneMinRsiMins.Label()}, H1={options.H1BreakMins.Label()}, H4={options.H4BreakMins.Label()}, D1={options.D1BreakMins.Label()}, VolX={options.VolXMins.Label()}, Body={options.BodyMins.Label()}");
        Console.WriteLine($"Max Hold      : {options.MaxHoldMinutes} minutes");
        Console.WriteLine();

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        try
        {
            var explorer = new ConditionExplorer(options);
            if (HasArg(args, "--verify-frames"))
            {
                DateTime sessionStartKst = ParseKstDateTime(GetArg(args, "--session-start", options.EndKst.ToString("yyyy-MM-dd 09:00", CultureInfo.InvariantCulture)));
                DateTime atKst = ParseKstDateTime(GetArg(args, "--at", sessionStartKst.AddDays(1).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));

                await explorer.RunFrameVerificationAsync(sessionStartKst, atKst, cts.Token);
                return 0;
            }

            if (HasArg(args, "--compare-entry"))
            {
                DateTime sessionStartKst = ParseKstDateTime(GetArg(args, "--session-start", options.EndKst.ToString("yyyy-MM-dd 09:00", CultureInfo.InvariantCulture)));
                DateTime atKst = ParseKstDateTime(GetArg(args, "--at", sessionStartKst.AddDays(1).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
                decimal h4Break = ParseDecimal(GetArg(args, "--h4-break-pct", "-2"));
                decimal fifteenBreak = ParseDecimal(GetArg(args, "--fifteen-break-pct", "8"));
                decimal d1Break = ParseDecimal(GetArg(args, "--d1-break-pct", "3"));

                await explorer.RunEntryModeCompareAsync(sessionStartKst, atKst, h4Break, fifteenBreak, d1Break, cts.Token);
                return 0;
            }

            if (HasArg(args, "--dump-d1-series"))
            {
                DateTime atKst = ParseKstDateTime(GetArg(args, "--at", options.StartKst.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
                decimal entryPrice = ParseDecimal(GetArg(args, "--entry-price", "0"));
                string mode = GetArg(args, "--d1-series-mode", "legacy-kst09");

                await explorer.RunD1SeriesDumpAsync(atKst, entryPrice, mode, cts.Token);
                return 0;
            }

            if (HasArg(args, "--diagnose-entry") || HasArg(args, "--diagnose"))
            {
                DateTime atKst = ParseKstDateTime(GetArg(args, "--at", options.StartKst.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
                int minutes = ParseInt(GetArg(args, "--minutes", "240"), 240);
                decimal d1Min = ParseDecimal(GetArg(args, "--d1-min", "3"));
                decimal h4Break = ParseDecimal(GetArg(args, "--h4-break-pct", "-2"));
                decimal fifteenBreak = ParseDecimal(GetArg(args, "--fifteen-break-pct", "8"));
                decimal? h4Max = TryParseOptionalDecimal(GetArg(args, "--h4-max", "-"));
                decimal? entryPrice = TryParseOptionalDecimal(GetArg(args, "--entry-price", "-"));

                await explorer.RunEntryDiagnosticAsync(atKst, minutes, h4Break, fifteenBreak, d1Min, h4Max, entryPrice, cts.Token);
                return 0;
            }

            var results = await explorer.RunAsync(cts.Token);

            Console.WriteLine();
            Console.WriteLine("Top UI Presets");
            Console.WriteLine("--------------");
            Console.WriteLine("15m%  Prev15RSI  1mRSI  H1Br  H4Br  D1Br  VolX  Body  Trades  Win  Loss  Timeout  WinRate  Net%    Scanner UI Mapping");
            foreach (var result in results.OrderByDescending(r => r.NetReturnPct).ThenByDescending(r => r.WinRatePct).Take(options.Top))
            {
                Console.WriteLine(
                    $"{result.Filter.FifteenBreak,4:0.##} " +
                    $"{FormatFilter(result.Filter.Prev15RsiMin),9} " +
                    $"{FormatFilter(result.Filter.OneMinRsiMin),6} " +
                    $"{FormatFilter(result.Filter.H1BreakMin),5} " +
                    $"{FormatFilter(result.Filter.H4BreakMin),5} " +
                    $"{FormatFilter(result.Filter.D1BreakMin),5} " +
                    $"{FormatFilter(result.Filter.VolXMin),5} " +
                    $"{FormatFilter(result.Filter.BodyMin),5} " +
                    $"{result.Trades,7} " +
                    $"{result.Wins,4} " +
                    $"{result.Losses,5} " +
                    $"{result.Timeouts,8} " +
                    $"{result.WinRatePct,7:0.##} " +
                    $"{result.NetReturnPct,7:0.##}   " +
                    $"{result.Filter.ToScannerUiText()}");
            }

            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("Canceled.");
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static string FormatFilter(decimal? value) =>
        value.HasValue ? value.Value.ToString("0.##", CultureInfo.InvariantCulture) : "-";

    private static bool HasArg(IReadOnlyList<string> args, string name) =>
        args.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

    private static string GetArg(IReadOnlyList<string> args, string name, string fallback)
    {
        for (int i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }

        return fallback;
    }

    private static DateTime ParseKstDateTime(string value)
    {
        string[] formats = ["yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd"];
        return DateTime.TryParseExact(value, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : DateTime.UtcNow.AddHours(9);
    }

    private static decimal ParseDecimal(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0m;

    private static decimal? TryParseOptionalDecimal(string value) =>
        string.IsNullOrWhiteSpace(value) || value.Trim() == "-"
            ? null
            : ParseDecimal(value);

    private static int ParseInt(string value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
}

internal sealed class ConditionExplorer
{
    private readonly ExplorerOptions _options;

    public ConditionExplorer(ExplorerOptions options)
    {
        _options = options;
    }

    public async Task<List<SweepResult>> RunAsync(CancellationToken ct)
    {
        var startUtc = _options.StartKst.AddHours(-9);
        var endUtc = _options.EndKst.AddDays(1).AddHours(-9);
        var warmupStartUtc = startUtc.AddDays(-10);

        using var api = new BinanceMarketApi();
        var cache = new CandleCache(Path.Combine(AppContext.BaseDirectory, "candle-cache"));

        Console.WriteLine("Loading 15m candles...");
        var candles15m = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.M15, warmupStartUtc, endUtc, ct);
        Console.WriteLine($"15m candles: {candles15m.Count}");

        Console.WriteLine("Loading 1m candles...");
        var candles1m = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.M1, startUtc, endUtc.AddMinutes(_options.MaxHoldMinutes + 5), ct);
        Console.WriteLine($"1m candles : {candles1m.Count}");

        Console.WriteLine("Loading H1/H4/D1 frame candles...");
        var candlesH1 = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.H1, startUtc.AddDays(-120), endUtc, ct);
        var candlesH4 = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.H4, startUtc.AddDays(-120), endUtc, ct);
        var candlesD1 = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.D1, startUtc.AddDays(-120), endUtc, ct);
        Console.WriteLine($"H1/H4/D1    : {candlesH1.Count}/{candlesH4.Count}/{candlesD1.Count}");

        var oneMinuteByTime = candles1m.ToDictionary(c => c.TimeUtc);
        var orderedOneMinute = candles1m.OrderBy(c => c.TimeUtc).ToList();
        var oneMinuteIndex = new Dictionary<DateTime, int>(orderedOneMinute.Count);
        for (int i = 0; i < orderedOneMinute.Count; i++)
            oneMinuteIndex[orderedOneMinute[i].TimeUtc] = i;

        var bb15 = Bollinger.Compute(candles15m, 20, 2m).ToDictionary(p => p.TimeUtc);
        var candidateFrames = candles15m
            .Where(c => c.TimeUtc >= startUtc && c.TimeUtc < endUtc)
            .Where(c => bb15.ContainsKey(c.TimeUtc))
            .OrderBy(c => c.TimeUtc)
            .ToList();

        var results = new List<SweepResult>();
        foreach (var filter in _options.BuildUiFilters())
        {
            ct.ThrowIfCancellationRequested();
            var trades = EvaluateFilter(
                candidateFrames,
                candles15m,
                bb15,
                oneMinuteByTime,
                orderedOneMinute,
                oneMinuteIndex,
                candlesH1,
                candlesH4,
                candlesD1,
                filter);
            results.Add(SweepResult.FromTrades(filter, trades));
        }

        return results;
    }

    public async Task RunEntryDiagnosticAsync(
        DateTime atKst,
        int minutes,
        decimal h4BreakPct,
        decimal fifteenBreakPct,
        decimal d1MinBreak,
        decimal? h4MaxBreak,
        decimal? fixedEntryPrice,
        CancellationToken ct)
    {
        DateTime startUtc = atKst.AddHours(-9);
        DateTime endUtc = startUtc.AddMinutes(Math.Max(1, minutes));
        DateTime warmupStartUtc = startUtc.Date.AddDays(-120);

        using var api = new BinanceMarketApi();
        var cache = new CandleCache(Path.Combine(AppContext.BaseDirectory, "candle-cache"));

        Console.WriteLine("Entry Diagnostic");
        Console.WriteLine("----------------");
        Console.WriteLine($"At KST        : {atKst:yyyy-MM-dd HH:mm}");
        Console.WriteLine($"Window        : {minutes} minutes");
        Console.WriteLine($"H4/15 Break   : {h4BreakPct:0.####}% / {fifteenBreakPct:0.####}%");
        Console.WriteLine($"H4 Max        : {(h4MaxBreak.HasValue ? h4MaxBreak.Value.ToString("0.####", CultureInfo.InvariantCulture) + "%" : "-")}");
        Console.WriteLine($"D1 Min        : {d1MinBreak:0.####}%");
        Console.WriteLine($"Entry Price   : {(fixedEntryPrice.HasValue ? fixedEntryPrice.Value.ToString("0.########", CultureInfo.InvariantCulture) : "1m extreme")}");
        Console.WriteLine();

        Console.WriteLine("Loading diagnostic candles...");
        var candles1m = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.M1, startUtc.Date.AddDays(-1), endUtc.AddMinutes(1), ct);
        var candles15m = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.M15, warmupStartUtc, endUtc.AddMinutes(15), ct);
        var candlesH4 = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.H4, warmupStartUtc, endUtc.AddHours(4), ct);
        var candlesD1 = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.D1, warmupStartUtc, endUtc.AddDays(1), ct);
        Console.WriteLine($"1m/15m/H4/D1  : {candles1m.Count}/{candles15m.Count}/{candlesH4.Count}/{candlesD1.Count}");
        Console.WriteLine();

        Console.WriteLine("KST              1mLow       1mHigh      H4Req      15Req      FinalReq   H4Br@Final D1Upper    D1Req      D1Br@Final Status");

        foreach (var candle in candles1m.Where(c => c.TimeUtc >= startUtc && c.TimeUtc < endUtc).OrderBy(c => c.TimeUtc))
        {
            decimal candidatePrice = fixedEntryPrice ?? (_options.Side == TradeSide.Short ? candle.High : candle.Low);
            decimal? h4Req = TryFindFrameRequired(candlesH4, candles1m, Granularity.H4, candle.TimeUtc, h4BreakPct, candle.Low, candle.High);
            decimal? fifteenReq = TryFindFrameRequired(candles15m, candles1m, Granularity.M15, candle.TimeUtc, fifteenBreakPct, candle.Low, candle.High);
            decimal? d1Req = TryFindFrameRequired(candlesD1, candles1m, Granularity.D1, candle.TimeUtc, d1MinBreak, candle.Low, candle.High);
            decimal finalReq = CombineRequirements(_options.Side, h4Req, fifteenReq);

            var h4AtFinal = finalReq > 0m
                ? GetRealtimeFrameSnapshot(candlesH4, candles1m, Granularity.H4, candle.TimeUtc, finalReq)
                : new FrameSnapshot(ResolveFrameTimeUtc(candlesH4, Granularity.H4, candle.TimeUtc), null, null);
            var d1AtFinal = finalReq > 0m
                ? GetRealtimeFrameSnapshot(candlesD1, candles1m, Granularity.D1, candle.TimeUtc, finalReq)
                : new FrameSnapshot(ResolveFrameTimeUtc(candlesD1, Granularity.D1, candle.TimeUtc), null, null);

            bool h4Pass = h4Req.HasValue;
            bool fifteenPass = fifteenReq.HasValue;
            bool touched = finalReq > 0m && IsTouched(candle.Low, candle.High, finalReq, _options.Side);
            bool d1Pass = d1AtFinal.BreakPct.HasValue && d1AtFinal.BreakPct.Value >= d1MinBreak;
            bool h4MaxPass = !h4MaxBreak.HasValue || (h4AtFinal.BreakPct.HasValue && h4AtFinal.BreakPct.Value < h4MaxBreak.Value);
            string status =
                !h4Pass ? "NO_H4" :
                !fifteenPass ? "NO_15" :
                !touched ? "NO_TOUCH" :
                !h4MaxPass ? "H4_MAX_REJECT" :
                !d1Pass ? "D1_REJECT" :
                "ENTRY";

            if (h4Pass || fifteenPass || d1Req.HasValue || status == "ENTRY")
            {
                Console.WriteLine(
                    $"{candle.TimeUtc.AddHours(9):yyyy-MM-dd HH:mm} " +
                    $"{candle.Low,11:0.########} " +
                    $"{candle.High,11:0.########} " +
                    $"{FormatDiag(h4Req),10} " +
                    $"{FormatDiag(fifteenReq),10} " +
                    $"{FormatDiag(finalReq > 0m ? finalReq : null),10} " +
                    $"{FormatDiag(h4AtFinal.BreakPct),11} " +
                    $"{FormatDiag(d1AtFinal.Band),10} " +
                    $"{FormatDiag(d1Req),10} " +
                    $"{FormatDiag(d1AtFinal.BreakPct),11} " +
                    status);
            }
        }
    }

    public async Task RunD1SeriesDumpAsync(
        DateTime atKst,
        decimal entryPrice,
        string mode,
        CancellationToken ct)
    {
        if (entryPrice <= 0m)
            throw new InvalidOperationException("--entry-price must be greater than zero.");

        DateTime atUtc = atKst.AddHours(-9);
        DateTime loadStartUtc = atUtc.AddDays(-140);
        DateTime loadEndUtc = atUtc.AddDays(2);

        using var api = new BinanceMarketApi();
        var cache = new CandleCache(Path.Combine(AppContext.BaseDirectory, "candle-cache"));

        Console.WriteLine("D1 Series Dump");
        Console.WriteLine("--------------");
        Console.WriteLine($"Symbol        : {_options.Symbol}");
        Console.WriteLine($"At KST        : {atKst:yyyy-MM-dd HH:mm}");
        Console.WriteLine($"Entry Price   : {FormatDiag(entryPrice)}");
        Console.WriteLine($"Mode          : {mode}");
        Console.WriteLine();

        var candlesD1 = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.D1, loadStartUtc, loadEndUtc, ct);
        DateTime currentStartUtc = mode.Equals("api-start", StringComparison.OrdinalIgnoreCase)
            ? ResolveApiFrameStart(candlesD1, atUtc, Granularity.D1)
            : atUtc.Date;

        var candles1m = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.M1, currentStartUtc, atUtc.AddMinutes(1), ct);
        var previous = candlesD1
            .Where(c => c.TimeUtc < currentStartUtc)
            .OrderBy(c => c.TimeUtc)
            .TakeLast(19)
            .ToList();

        var current = BuildCurrentCandleAtPrice(candles1m, currentStartUtc, atUtc, entryPrice);
        var series = new List<Candle>(previous);
        if (current is not null)
            series.Add(current);

        Console.WriteLine($"Current Start : {currentStartUtc.AddHours(9):yyyy-MM-dd HH:mm} KST");
        Console.WriteLine($"D1/API count  : {candlesD1.Count}");
        Console.WriteLine($"1m count      : {candles1m.Count}");
        Console.WriteLine($"Series count  : {series.Count}");
        Console.WriteLine();
        Console.WriteLine("Idx Source    Time(KST)         Open        High        Low         Close       Volume");

        for (int i = 0; i < series.Count; i++)
        {
            string source = i < previous.Count ? "API" : "CURRENT";
            var c = series[i];
            Console.WriteLine(
                $"{i + 1,3} {source,-9} {c.TimeUtc.AddHours(9):yyyy-MM-dd HH:mm} " +
                $"{FormatDiag(c.Open),11} {FormatDiag(c.High),11} {FormatDiag(c.Low),11} {FormatDiag(c.Close),11} {FormatDiag(c.Volume),11}");
        }

        Console.WriteLine();
        var bb = series.Count >= 20 ? Bollinger.Compute(series, 20, 2m).LastOrDefault() : null;
        if (bb is null)
        {
            Console.WriteLine("Bollinger    : -");
            return;
        }

        decimal band = _options.Side == TradeSide.Short ? bb.Upper : bb.Lower;
        decimal breakPct = _options.Side == TradeSide.Short
            ? (entryPrice - band) / band * 100m
            : (band - entryPrice) / band * 100m;
        Console.WriteLine($"Bollinger    : Upper={FormatDiag(bb.Upper)}, Middle={FormatDiag(bb.Middle)}, Lower={FormatDiag(bb.Lower)}");
        Console.WriteLine($"Break@Entry  : {FormatDiag(breakPct)}%");
    }

    private static Candle? BuildCurrentCandleAtPrice(
        IReadOnlyList<Candle> candles1m,
        DateTime startUtc,
        DateTime current1mTimeUtc,
        decimal candidatePrice)
    {
        var partialBeforeCurrent = candles1m
            .Where(c => c.TimeUtc >= startUtc && c.TimeUtc < current1mTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        var current1m = candles1m.FirstOrDefault(c => c.TimeUtc == current1mTimeUtc);
        if (current1m is null)
            return null;

        decimal open = partialBeforeCurrent.Count > 0 ? partialBeforeCurrent[0].Open : current1m.Open;
        decimal high = partialBeforeCurrent.Count > 0 ? partialBeforeCurrent.Max(c => c.High) : current1m.Open;
        decimal low = partialBeforeCurrent.Count > 0 ? partialBeforeCurrent.Min(c => c.Low) : current1m.Open;
        decimal volume = partialBeforeCurrent.Sum(c => c.Volume) + current1m.Volume;

        return new Candle
        {
            TimeUtc = startUtc,
            Open = open,
            High = Math.Max(high, candidatePrice),
            Low = Math.Min(low, candidatePrice),
            Close = candidatePrice,
            Volume = volume
        };
    }

    public async Task RunFrameVerificationAsync(DateTime sessionStartKst, DateTime atKst, CancellationToken ct)
    {
        DateTime sessionStartUtc = sessionStartKst.AddHours(-9);
        DateTime sessionEndUtc = sessionStartUtc.AddDays(1);
        DateTime atUtc = atKst.AddHours(-9);
        if (atUtc < sessionStartUtc)
            atUtc = sessionStartUtc;
        if (atUtc > sessionEndUtc)
            atUtc = sessionEndUtc;

        DateTime loadStartUtc = sessionStartUtc.AddDays(-25);
        DateTime loadEndUtc = sessionEndUtc.AddMinutes(1);

        using var api = new BinanceMarketApi();
        var cache = new CandleCache(Path.Combine(AppContext.BaseDirectory, "candle-cache"));

        Console.WriteLine("Frame Verification");
        Console.WriteLine("------------------");
        Console.WriteLine($"Symbol        : {_options.Symbol}");
        Console.WriteLine($"Side          : {_options.Side}");
        Console.WriteLine($"Session KST   : {sessionStartUtc.AddHours(9):yyyy-MM-dd HH:mm} ~ {sessionEndUtc.AddHours(9):yyyy-MM-dd HH:mm}");
        Console.WriteLine($"At KST        : {atUtc.AddHours(9):yyyy-MM-dd HH:mm}");
        Console.WriteLine();

        Console.WriteLine("Loading candles...");
        var candles1m = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.M1, loadStartUtc, loadEndUtc, ct);
        var candles15m = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.M15, loadStartUtc, loadEndUtc, ct);
        var candlesH4 = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.H4, loadStartUtc, loadEndUtc, ct);
        var candlesD1 = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.D1, loadStartUtc, loadEndUtc, ct);
        Console.WriteLine($"1m/15m/H4/D1  : {candles1m.Count}/{candles15m.Count}/{candlesH4.Count}/{candlesD1.Count}");
        Console.WriteLine();

        PrintFrameCompare("1m", Granularity.M1, candles1m, candles1m, atUtc);
        PrintFrameCompare("15m", Granularity.M15, candles15m, candles1m, atUtc);
        PrintFrameCompare("H4", Granularity.H4, candlesH4, candles1m, atUtc);
        PrintFrameCompare("D1-current", Granularity.D1, candlesD1, candles1m, atUtc);
        Console.WriteLine();

        var apiSessionD1 = candlesD1.FirstOrDefault(c => c.TimeUtc == sessionStartUtc);
        var rebuiltSessionD1 = BuildAggregatedCandle(candles1m, sessionStartUtc, sessionEndUtc);
        Console.WriteLine("D1 Session OHLC Compare");
        Console.WriteLine("-----------------------");
        PrintCandleDiff("API 1D", apiSessionD1);
        PrintCandleDiff("1m rebuilt", rebuiltSessionD1);
        PrintDiff(apiSessionD1, rebuiltSessionD1);
        Console.WriteLine();

        var apiD1Series = candlesD1
            .Where(c => c.TimeUtc <= sessionStartUtc)
            .OrderBy(c => c.TimeUtc)
            .TakeLast(20)
            .ToList();
        var rebuiltD1Series = BuildSessionSeries(candles1m, sessionStartUtc, 20, sessionEndUtc);
        var apiBb = apiD1Series.Count >= 20 ? Bollinger.Compute(apiD1Series, 20, 2m).LastOrDefault() : null;
        var rebuiltBb = rebuiltD1Series.Count >= 20 ? Bollinger.Compute(rebuiltD1Series, 20, 2m).LastOrDefault() : null;

        Console.WriteLine("D1 Bollinger Compare");
        Console.WriteLine("--------------------");
        PrintBollinger("API 1D", apiBb);
        PrintBollinger("1m rebuilt", rebuiltBb);
        if (apiBb is not null && rebuiltBb is not null)
        {
            Console.WriteLine($"Upper diff    : {FormatDiag(rebuiltBb.Upper - apiBb.Upper)}");
            Console.WriteLine($"Middle diff   : {FormatDiag(rebuiltBb.Middle - apiBb.Middle)}");
            Console.WriteLine($"Lower diff    : {FormatDiag(rebuiltBb.Lower - apiBb.Lower)}");
        }
    }

    public async Task RunEntryModeCompareAsync(
        DateTime sessionStartKst,
        DateTime atKst,
        decimal h4BreakPct,
        decimal fifteenBreakPct,
        decimal d1BreakPct,
        CancellationToken ct)
    {
        DateTime sessionStartUtc = sessionStartKst.AddHours(-9);
        DateTime sessionEndUtc = sessionStartUtc.AddDays(1);
        DateTime atUtc = atKst.AddHours(-9);
        if (atUtc < sessionStartUtc)
            atUtc = sessionStartUtc;
        if (atUtc > sessionEndUtc)
            atUtc = sessionEndUtc;

        DateTime loadStartUtc = sessionStartUtc.AddDays(-25);
        DateTime loadEndUtc = sessionEndUtc.AddMinutes(1);

        using var api = new BinanceMarketApi();
        var cache = new CandleCache(Path.Combine(AppContext.BaseDirectory, "candle-cache"));

        Console.WriteLine("Entry Mode Compare");
        Console.WriteLine("------------------");
        Console.WriteLine($"Symbol        : {_options.Symbol}");
        Console.WriteLine($"Session KST   : {sessionStartUtc.AddHours(9):yyyy-MM-dd HH:mm} ~ {sessionEndUtc.AddHours(9):yyyy-MM-dd HH:mm}");
        Console.WriteLine($"Scan Until KST: {atUtc.AddHours(9):yyyy-MM-dd HH:mm}");
        Console.WriteLine($"Breaks        : H4={h4BreakPct:0.####}%, 15m={fifteenBreakPct:0.####}%, D1={d1BreakPct:0.####}%");
        Console.WriteLine();

        Console.WriteLine("Loading candles...");
        var candles1m = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.M1, loadStartUtc, loadEndUtc, ct);
        var candles15m = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.M15, loadStartUtc, loadEndUtc, ct);
        var candlesH4 = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.H4, loadStartUtc, loadEndUtc, ct);
        var candlesD1 = await cache.GetOrLoadAsync(api, _options.ProductType, _options.Symbol, Granularity.D1, loadStartUtc, loadEndUtc, ct);
        Console.WriteLine($"1m/15m/H4/D1  : {candles1m.Count}/{candles15m.Count}/{candlesH4.Count}/{candlesD1.Count}");
        Console.WriteLine();

        var scanMinutes = candles1m
            .Where(c => c.TimeUtc >= sessionStartUtc && c.TimeUtc <= atUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        var legacy = FindFirstEntryByMode(scanMinutes, candles1m, candles15m, candlesH4, candlesD1, sessionStartUtc, h4BreakPct, fifteenBreakPct, d1BreakPct, false);
        var rebuilt = FindFirstEntryByMode(scanMinutes, candles1m, candles15m, candlesH4, candlesD1, sessionStartUtc, h4BreakPct, fifteenBreakPct, d1BreakPct, true);

        PrintEntryCompare("Legacy D1(API+current)", legacy);
        PrintEntryCompare("KST09 rebuilt", rebuilt);
    }

    private List<TradeResult> EvaluateFilter(
        IReadOnlyList<Candle> candidateFrames,
        IReadOnlyList<Candle> candles15m,
        IReadOnlyDictionary<DateTime, BollingerPoint> bb15,
        IReadOnlyDictionary<DateTime, Candle> oneMinuteByTime,
        IReadOnlyList<Candle> orderedOneMinute,
        IReadOnlyDictionary<DateTime, int> oneMinuteIndex,
        IReadOnlyList<Candle> candlesH1,
        IReadOnlyList<Candle> candlesH4,
        IReadOnlyList<Candle> candlesD1,
        UiFilter filter)
    {
        var trades = new List<TradeResult>();
        DateTime nextAllowedUtc = DateTime.MinValue;
        var rsi1m = ComputeRsi(orderedOneMinute, 14).ToDictionary(p => p.TimeUtc, p => p.Value);
        var rsi15m = ComputeRsi(candles15m.OrderBy(c => c.TimeUtc).ToList(), 14).ToDictionary(p => p.TimeUtc, p => p.Value);

        foreach (var frame in candidateFrames)
        {
            if (frame.TimeUtc < nextAllowedUtc)
                continue;

            var bb = bb15[frame.TimeUtc];
            decimal entryPrice = GetRequiredBreakPrice(bb, filter.FifteenBreak, _options.Side);
            bool touched = _options.Side == TradeSide.Short
                ? frame.High >= entryPrice
                : frame.Low <= entryPrice;

            if (!touched)
                continue;

            DateTime? entryTimeUtc = FindEntryMinute(frame.TimeUtc, frame.TimeUtc.AddMinutes(15), entryPrice, oneMinuteByTime);
            if (!entryTimeUtc.HasValue || !oneMinuteIndex.TryGetValue(entryTimeUtc.Value, out int entryIndex))
                continue;

            var features = BuildEntryFeatures(
                candles15m,
                bb15,
                orderedOneMinute,
                oneMinuteByTime,
                rsi1m,
                rsi15m,
                candlesH1,
                candlesH4,
                candlesD1,
                frame.TimeUtc,
                entryTimeUtc.Value,
                entryPrice);

            if (!filter.Passes(features))
                continue;

            var trade = EvaluateTrade(orderedOneMinute, entryIndex, entryPrice);
            trades.Add(trade);
            nextAllowedUtc = trade.ExitTimeUtc.AddMinutes(1);
        }

        return trades;
    }

    private DateTime? FindEntryMinute(DateTime startUtc, DateTime endUtc, decimal entryPrice, IReadOnlyDictionary<DateTime, Candle> oneMinuteByTime)
    {
        for (var t = startUtc; t < endUtc; t = t.AddMinutes(1))
        {
            if (!oneMinuteByTime.TryGetValue(t, out var candle))
                continue;

            bool touched = _options.Side == TradeSide.Short
                ? candle.High >= entryPrice
                : candle.Low <= entryPrice;

            if (touched)
                return t;
        }

        return null;
    }

    private TradeResult EvaluateTrade(IReadOnlyList<Candle> orderedOneMinute, int entryIndex, decimal entryPrice)
    {
        var entry = orderedOneMinute[entryIndex];
        DateTime maxExitTimeUtc = entry.TimeUtc.AddMinutes(_options.MaxHoldMinutes);
        decimal bestReturnPct = 0m;
        decimal worstReturnPct = 0m;

        for (int i = entryIndex; i < orderedOneMinute.Count; i++)
        {
            var candle = orderedOneMinute[i];
            if (candle.TimeUtc > maxExitTimeUtc)
                break;

            decimal favorablePct = _options.Side == TradeSide.Short
                ? (entryPrice - candle.Low) / entryPrice * 100m
                : (candle.High - entryPrice) / entryPrice * 100m;

            decimal adversePct = _options.Side == TradeSide.Short
                ? (candle.High - entryPrice) / entryPrice * 100m
                : (entryPrice - candle.Low) / entryPrice * 100m;

            if (favorablePct > bestReturnPct)
                bestReturnPct = favorablePct;
            if (adversePct > worstReturnPct)
                worstReturnPct = adversePct;

            bool targetHit = favorablePct >= _options.TargetProfitPct;
            bool stopHit = adversePct >= _options.StopLossPct;

            if (targetHit && stopHit)
            {
                return new TradeResult(entry.TimeUtc, candle.TimeUtc, TradeOutcome.AmbiguousStopFirst, -_options.StopLossPct, bestReturnPct, worstReturnPct);
            }

            if (targetHit)
            {
                return new TradeResult(entry.TimeUtc, candle.TimeUtc, TradeOutcome.Win, _options.TargetProfitPct, bestReturnPct, worstReturnPct);
            }

            if (stopHit)
            {
                return new TradeResult(entry.TimeUtc, candle.TimeUtc, TradeOutcome.Loss, -_options.StopLossPct, bestReturnPct, worstReturnPct);
            }
        }

        var exit = orderedOneMinute
            .Where(c => c.TimeUtc <= maxExitTimeUtc)
            .LastOrDefault(c => c.TimeUtc >= entry.TimeUtc) ?? entry;
        decimal timeoutReturn = _options.Side == TradeSide.Short
            ? (entryPrice - exit.Close) / entryPrice * 100m
            : (exit.Close - entryPrice) / entryPrice * 100m;

        return new TradeResult(entry.TimeUtc, exit.TimeUtc, TradeOutcome.Timeout, timeoutReturn, bestReturnPct, worstReturnPct);
    }

    private static decimal GetRequiredBreakPrice(BollingerPoint bb, decimal breakPct, TradeSide side)
    {
        return side == TradeSide.Short
            ? bb.Upper * (1m + breakPct / 100m)
            : bb.Lower * (1m - breakPct / 100m);
    }

    private EntryFeatures BuildEntryFeatures(
        IReadOnlyList<Candle> candles15m,
        IReadOnlyDictionary<DateTime, BollingerPoint> bb15,
        IReadOnlyList<Candle> candles1m,
        IReadOnlyDictionary<DateTime, Candle> candles1mByTime,
        IReadOnlyDictionary<DateTime, decimal> rsi1m,
        IReadOnlyDictionary<DateTime, decimal> rsi15m,
        IReadOnlyList<Candle> candlesH1,
        IReadOnlyList<Candle> candlesH4,
        IReadOnlyList<Candle> candlesD1,
        DateTime current15TimeUtc,
        DateTime entryTimeUtc,
        decimal entryPrice)
    {
        DateTime prev15TimeUtc = current15TimeUtc.AddMinutes(-15);
        decimal? prev15Rsi = rsi15m.TryGetValue(prev15TimeUtc, out var prev15RsiValue) ? prev15RsiValue : null;
        decimal? cur1Rsi = rsi1m.TryGetValue(entryTimeUtc, out var cur1RsiValue) ? cur1RsiValue : null;

        var trend = BuildFifteenTrend(candles15m, candles1m, current15TimeUtc, entryTimeUtc);

        decimal? h1Break = GetRealtimeFrameBreak(candlesH1, candles1m, Granularity.H1, entryTimeUtc, entryPrice);
        decimal? h4Break = GetRealtimeFrameBreak(candlesH4, candles1m, Granularity.H4, entryTimeUtc, entryPrice);
        decimal? d1Break = GetRealtimeFrameBreak(candlesD1, candles1m, Granularity.D1, entryTimeUtc, entryPrice);

        return new EntryFeatures(prev15Rsi, cur1Rsi, h1Break, h4Break, d1Break, trend.VolX, trend.BodyPct);
    }

    private FifteenTrend BuildFifteenTrend(
        IReadOnlyList<Candle> candles15m,
        IReadOnlyList<Candle> candles1m,
        DateTime current15TimeUtc,
        DateTime entryTimeUtc)
    {
        var ordered15m = candles15m.OrderBy(c => c.TimeUtc).ToList();
        var partial1m = candles1m
            .Where(c => c.TimeUtc >= current15TimeUtc && c.TimeUtc <= entryTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        if (partial1m.Count == 0)
            return new FifteenTrend(null, null);

        decimal open = partial1m[0].Open;
        decimal close = partial1m[^1].Close;
        decimal volume = partial1m.Sum(c => c.Volume);

        decimal? bodyPct = open > 0m ? Math.Abs(close - open) / open * 100m : null;
        var previousVolumes = ordered15m
            .Where(c => c.TimeUtc < current15TimeUtc && c.Volume > 0m)
            .TakeLast(20)
            .Select(c => c.Volume)
            .ToList();

        decimal? volX = null;
        if (previousVolumes.Count > 0)
        {
            decimal avg = previousVolumes.Average();
            if (avg > 0m)
                volX = volume / avg;
        }

        return new FifteenTrend(volX, bodyPct);
    }

    private decimal? GetRealtimeFrameBreak(
        IReadOnlyList<Candle> higherCandles,
        IReadOnlyList<Candle> candles1m,
        Granularity granularity,
        DateTime entryTimeUtc,
        decimal entryPrice)
    {
        DateTime frameTimeUtc = ResolveFrameTimeUtc(higherCandles, granularity, entryTimeUtc);

        var bb = BuildRealtimeHigherBollingerAtPrice(higherCandles, candles1m, frameTimeUtc, entryTimeUtc, entryPrice);
        if (bb is null)
            return null;

        decimal band = _options.Side == TradeSide.Short ? bb.Upper : bb.Lower;
        if (band <= 0m)
            return null;

        return _options.Side == TradeSide.Short
            ? (entryPrice - band) / band * 100m
            : (band - entryPrice) / band * 100m;
    }

    private FrameSnapshot GetRealtimeFrameSnapshot(
        IReadOnlyList<Candle> higherCandles,
        IReadOnlyList<Candle> candles1m,
        Granularity granularity,
        DateTime entryTimeUtc,
        decimal entryPrice)
    {
        DateTime frameTimeUtc = ResolveFrameTimeUtc(higherCandles, granularity, entryTimeUtc);

        var bb = BuildRealtimeHigherBollingerAtPrice(higherCandles, candles1m, frameTimeUtc, entryTimeUtc, entryPrice);
        if (bb is null)
            return new FrameSnapshot(frameTimeUtc, null, null);

        decimal band = _options.Side == TradeSide.Short ? bb.Upper : bb.Lower;
        decimal? breakPct = band > 0m
            ? _options.Side == TradeSide.Short
                ? (entryPrice - band) / band * 100m
                : (band - entryPrice) / band * 100m
            : null;

        return new FrameSnapshot(frameTimeUtc, band, breakPct);
    }

    private static string FormatDiag(decimal? value) =>
        value.HasValue ? value.Value.ToString("0.########", CultureInfo.InvariantCulture) : "-";

    private static void PrintFrameCompare(
        string label,
        Granularity granularity,
        IReadOnlyList<Candle> nativeCandles,
        IReadOnlyList<Candle> oneMinuteCandles,
        DateTime atUtc)
    {
        DateTime frameStartUtc = ResolveFrameStartUtc(granularity, atUtc);
        DateTime frameEndUtc = frameStartUtc.Add(GetGranularityDuration(granularity));
        if (granularity == Granularity.M1)
            frameEndUtc = frameStartUtc.AddMinutes(1);

        var native = nativeCandles.FirstOrDefault(c => c.TimeUtc == frameStartUtc);
        var rebuilt = granularity == Granularity.M1
            ? native
            : BuildAggregatedCandle(oneMinuteCandles, frameStartUtc, frameEndUtc);

        Console.WriteLine($"{label} Compare ({frameStartUtc.AddHours(9):yyyy-MM-dd HH:mm} ~ {frameEndUtc.AddHours(9):yyyy-MM-dd HH:mm} KST)");
        PrintCandleDiff("API", native);
        PrintCandleDiff("1m rebuilt", rebuilt);
        PrintDiff(native, rebuilt);
        Console.WriteLine();
    }

    private static void PrintCandleDiff(string label, Candle? candle)
    {
        if (candle is null)
        {
            Console.WriteLine($"{label,-11}: -");
            return;
        }

        Console.WriteLine(
            $"{label,-11}: T={candle.TimeUtc.AddHours(9):yyyy-MM-dd HH:mm} " +
            $"O={FormatDiag(candle.Open)} H={FormatDiag(candle.High)} L={FormatDiag(candle.Low)} C={FormatDiag(candle.Close)} V={FormatDiag(candle.Volume)}");
    }

    private static void PrintDiff(Candle? native, Candle? rebuilt)
    {
        if (native is null || rebuilt is null)
        {
            Console.WriteLine("Diff       : -");
            return;
        }

        Console.WriteLine(
            $"Diff       : O={FormatDiag(rebuilt.Open - native.Open)} H={FormatDiag(rebuilt.High - native.High)} " +
            $"L={FormatDiag(rebuilt.Low - native.Low)} C={FormatDiag(rebuilt.Close - native.Close)} V={FormatDiag(rebuilt.Volume - native.Volume)}");
    }

    private static void PrintBollinger(string label, BollingerPoint? bb)
    {
        if (bb is null)
        {
            Console.WriteLine($"{label,-11}: -");
            return;
        }

        Console.WriteLine(
            $"{label,-11}: T={bb.TimeUtc.AddHours(9):yyyy-MM-dd HH:mm} " +
            $"Upper={FormatDiag(bb.Upper)} Middle={FormatDiag(bb.Middle)} Lower={FormatDiag(bb.Lower)}");
    }

    private EntryCompareResult? FindFirstEntryByMode(
        IReadOnlyList<Candle> scanMinutes,
        IReadOnlyList<Candle> candles1m,
        IReadOnlyList<Candle> candles15m,
        IReadOnlyList<Candle> candlesH4,
        IReadOnlyList<Candle> candlesD1,
        DateTime sessionStartUtc,
        decimal h4BreakPct,
        decimal fifteenBreakPct,
        decimal d1BreakPct,
        bool rebuildD1)
    {
        EntryCompareResult? maxSeen = null;
        foreach (var minute in scanMinutes)
        {
            decimal? h4Req = TryFindFrameRequired(candlesH4, candles1m, Granularity.H4, minute.TimeUtc, h4BreakPct, minute.Low, minute.High);
            decimal? fifteenReq = TryFindFrameRequired(candles15m, candles1m, Granularity.M15, minute.TimeUtc, fifteenBreakPct, minute.Low, minute.High);
            decimal? d1Req = rebuildD1
                ? TryFindRebuiltD1Required(candles1m, sessionStartUtc, minute.TimeUtc, d1BreakPct, minute.Low, minute.High)
                : TryFindFrameRequired(candlesD1, candles1m, Granularity.D1, minute.TimeUtc, d1BreakPct, minute.Low, minute.High);

            if (!h4Req.HasValue || !fifteenReq.HasValue || !d1Req.HasValue)
                continue;

            decimal combinedReq = CombineShortRequirements(h4Req, fifteenReq, d1Req);
            var current = new EntryCompareResult(minute.TimeUtc, minute.Low, minute.High, h4Req, fifteenReq, d1Req, combinedReq, minute.High >= combinedReq);
            if (maxSeen is null || minute.High > maxSeen.High)
                maxSeen = current;

            if (current.Touched)
                return current;
        }

        return maxSeen;
    }

    private decimal? TryFindFrameRequired(
        IReadOnlyList<Candle> higherCandles,
        IReadOnlyList<Candle> candles1m,
        Granularity granularity,
        DateTime atUtc,
        decimal breakPct,
        decimal lowLimit,
        decimal highLimit)
    {
        DateTime frameStartUtc = granularity == Granularity.D1
            ? ResolveApiFrameStart(higherCandles, atUtc, granularity)
            : ResolveFrameStartUtc(granularity, atUtc);
        return TryFindRequiredByBisection(
            price => BuildRealtimeHigherBollingerAtPrice(higherCandles, candles1m, frameStartUtc, atUtc, price),
            breakPct,
            lowLimit,
            highLimit);
    }

    private decimal? TryFindRebuiltD1Required(
        IReadOnlyList<Candle> candles1m,
        DateTime sessionStartUtc,
        DateTime atUtc,
        decimal breakPct,
        decimal lowLimit,
        decimal highLimit)
    {
        return TryFindRequiredByBisection(
            price =>
            {
                var series = BuildSessionSeriesAtPrice(candles1m, sessionStartUtc, atUtc, price);
                return series.Count < 20 ? null : Bollinger.Compute(series, 20, 2m).LastOrDefault();
            },
            breakPct,
            lowLimit,
            highLimit);
    }

    private decimal? TryFindRequiredByBisection(
        Func<decimal, BollingerPoint?> buildBollinger,
        decimal breakPct,
        decimal lowLimit,
        decimal highLimit)
    {
        if (lowLimit <= 0m || highLimit <= 0m || lowLimit > highLimit)
            return null;

        decimal multiplier = _options.Side == TradeSide.Short ? 1m + breakPct / 100m : 1m - breakPct / 100m;
        bool Pass(decimal price)
        {
            var bb = buildBollinger(price);
            if (bb is null)
                return false;

            decimal band = _options.Side == TradeSide.Short ? bb.Upper : bb.Lower;
            if (band <= 0m)
                return false;

            return _options.Side == TradeSide.Short
                ? price >= band * multiplier
                : price <= band * multiplier;
        }

        if (_options.Side == TradeSide.Short)
        {
            if (!Pass(highLimit))
                return null;
            if (Pass(lowLimit))
                return lowLimit;

            decimal low = lowLimit;
            decimal high = highLimit;
            for (int i = 0; i < 32; i++)
            {
                decimal mid = (low + high) / 2m;
                if (Pass(mid))
                    high = mid;
                else
                    low = mid;
            }

            return high;
        }
        else
        {
            if (!Pass(lowLimit))
                return null;
            if (Pass(highLimit))
                return highLimit;

            decimal low = lowLimit;
            decimal high = highLimit;
            for (int i = 0; i < 32; i++)
            {
                decimal mid = (low + high) / 2m;
                if (Pass(mid))
                    low = mid;
                else
                    high = mid;
            }

            return low;
        }
    }

    private static decimal CombineShortRequirements(params decimal?[] values)
    {
        decimal result = 0m;
        foreach (var value in values)
        {
            if (value.HasValue && value.Value > result)
                result = value.Value;
        }

        return result;
    }

    private static decimal CombineRequirements(TradeSide side, params decimal?[] values)
    {
        var present = values
            .Where(v => v.HasValue && v.Value > 0m)
            .Select(v => v!.Value)
            .ToList();

        if (present.Count == 0)
            return 0m;

        return side == TradeSide.Short ? present.Max() : present.Min();
    }

    private static bool IsTouched(decimal low, decimal high, decimal price, TradeSide side) =>
        side == TradeSide.Short ? high >= price : low <= price;

    private static List<Candle> BuildSessionSeriesAtPrice(IReadOnlyList<Candle> candles1m, DateTime sessionStartUtc, DateTime atUtc, decimal candidatePrice)
    {
        var result = new List<Candle>(20);
        for (int i = 19; i >= 1; i--)
        {
            DateTime startUtc = sessionStartUtc.AddDays(-i);
            var candle = BuildAggregatedCandle(candles1m, startUtc, startUtc.AddDays(1));
            if (candle is not null)
                result.Add(candle);
        }

        var current = BuildCurrentSessionCandleAtPrice(candles1m, sessionStartUtc, atUtc, candidatePrice);
        if (current is not null)
            result.Add(current);

        return result;
    }

    private static Candle? BuildCurrentSessionCandleAtPrice(IReadOnlyList<Candle> candles1m, DateTime startUtc, DateTime atUtc, decimal candidatePrice)
    {
        var items = candles1m
            .Where(c => c.TimeUtc >= startUtc && c.TimeUtc < atUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();
        var current = candles1m.FirstOrDefault(c => c.TimeUtc == atUtc);
        if (current is null)
            return null;

        decimal open = items.Count > 0 ? items[0].Open : current.Open;
        decimal high = items.Count > 0 ? items.Max(c => c.High) : current.Open;
        decimal low = items.Count > 0 ? items.Min(c => c.Low) : current.Open;
        decimal volume = items.Sum(c => c.Volume) + current.Volume;

        return new Candle
        {
            TimeUtc = startUtc,
            Open = open,
            High = Math.Max(high, candidatePrice),
            Low = Math.Min(low, candidatePrice),
            Close = candidatePrice,
            Volume = volume
        };
    }

    private static void PrintEntryCompare(string label, EntryCompareResult? result)
    {
        Console.WriteLine(label);
        Console.WriteLine(new string('-', label.Length));
        if (result is null)
        {
            Console.WriteLine("-");
            Console.WriteLine();
            return;
        }

        Console.WriteLine($"Time KST   : {result.TimeUtc.AddHours(9):yyyy-MM-dd HH:mm}");
        Console.WriteLine($"1m Low/High: {FormatDiag(result.Low)} / {FormatDiag(result.High)}");
        Console.WriteLine($"H4Req      : {FormatDiag(result.H4Req)}");
        Console.WriteLine($"15Req      : {FormatDiag(result.FifteenReq)}");
        Console.WriteLine($"D1Req      : {FormatDiag(result.D1Req)}");
        Console.WriteLine($"FinalReq   : {FormatDiag(result.FinalReq)}");
        Console.WriteLine($"Touched    : {result.Touched}");
        Console.WriteLine();
    }

    private static Candle? BuildAggregatedCandle(IReadOnlyList<Candle> candles1m, DateTime startUtc, DateTime endUtc)
    {
        var items = candles1m
            .Where(c => c.TimeUtc >= startUtc && c.TimeUtc < endUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        if (items.Count == 0)
            return null;

        return new Candle
        {
            TimeUtc = startUtc,
            Open = items[0].Open,
            High = items.Max(c => c.High),
            Low = items.Min(c => c.Low),
            Close = items[^1].Close,
            Volume = items.Sum(c => c.Volume)
        };
    }

    private static List<Candle> BuildSessionSeries(IReadOnlyList<Candle> candles1m, DateTime sessionStartUtc, int count, DateTime currentSessionEndUtc)
    {
        var result = new List<Candle>(count);
        for (int i = count - 1; i >= 0; i--)
        {
            DateTime startUtc = sessionStartUtc.AddDays(-i);
            DateTime endUtc = i == 0 ? currentSessionEndUtc : startUtc.AddDays(1);
            var candle = BuildAggregatedCandle(candles1m, startUtc, endUtc);
            if (candle is not null)
                result.Add(candle);
        }

        return result;
    }

    private static DateTime ResolveFrameStartUtc(Granularity granularity, DateTime atUtc)
    {
        if (granularity == Granularity.D1)
            return atUtc.Date;

        return FloorToMinutes(atUtc, (int)GetGranularityDuration(granularity).TotalMinutes);
    }

    private static DateTime ResolveFrameTimeUtc(
        IReadOnlyList<Candle> higherCandles,
        Granularity granularity,
        DateTime entryTimeUtc)
    {
        if (granularity != Granularity.D1)
            return FloorToMinutes(entryTimeUtc, (int)GetGranularityDuration(granularity).TotalMinutes);

        return ResolveApiFrameStart(higherCandles, entryTimeUtc, granularity);
    }

    private static DateTime ResolveApiFrameStart(
        IReadOnlyList<Candle> candles,
        DateTime entryTimeUtc,
        Granularity granularity)
    {
        TimeSpan duration = GetGranularityDuration(granularity);
        var ordered = candles
            .Where(c => c.TimeUtc <= entryTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        for (int i = ordered.Count - 1; i >= 0; i--)
        {
            DateTime startUtc = ordered[i].TimeUtc;
            DateTime endUtc = i + 1 < ordered.Count
                ? ordered[i + 1].TimeUtc
                : startUtc.Add(duration);

            if (entryTimeUtc >= startUtc && entryTimeUtc < endUtc)
                return startUtc;
        }

        return granularity == Granularity.D1
            ? entryTimeUtc.Date
            : FloorToMinutes(entryTimeUtc, (int)duration.TotalMinutes);
    }

    private BollingerPoint? BuildRealtimeHigherBollingerAtPrice(
        IReadOnlyList<Candle> higherCandles,
        IReadOnlyList<Candle> candles1m,
        DateTime higherTimeUtc,
        DateTime current1mTimeUtc,
        decimal candidatePrice)
    {
        var previous = higherCandles
            .Where(c => c.TimeUtc < higherTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .TakeLast(19)
            .ToList();

        if (previous.Count < 19)
            return null;

        var partialBeforeCurrent = candles1m
            .Where(c => c.TimeUtc >= higherTimeUtc && c.TimeUtc < current1mTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        var current1m = candles1m.FirstOrDefault(c => c.TimeUtc == current1mTimeUtc);
        if (current1m is null)
            return null;

        decimal open = partialBeforeCurrent.Count > 0 ? partialBeforeCurrent[0].Open : current1m.Open;
        decimal high = partialBeforeCurrent.Count > 0 ? partialBeforeCurrent.Max(c => c.High) : current1m.Open;
        decimal low = partialBeforeCurrent.Count > 0 ? partialBeforeCurrent.Min(c => c.Low) : current1m.Open;
        decimal volume = partialBeforeCurrent.Sum(c => c.Volume) + current1m.Volume;

        high = Math.Max(high, candidatePrice);
        low = Math.Min(low, candidatePrice);

        previous.Add(new Candle
        {
            TimeUtc = higherTimeUtc,
            Open = open,
            High = high,
            Low = low,
            Close = candidatePrice,
            Volume = volume
        });

        return Bollinger.Compute(previous, 20, 2m).LastOrDefault();
    }

    private static List<(DateTime TimeUtc, decimal Value)> ComputeRsi(IReadOnlyList<Candle> candles, int period)
    {
        var ordered = candles.OrderBy(c => c.TimeUtc).ToList();
        var result = new List<(DateTime TimeUtc, decimal Value)>();
        if (ordered.Count <= period)
            return result;

        decimal gainSum = 0m;
        decimal lossSum = 0m;

        for (int i = 1; i <= period; i++)
        {
            decimal change = ordered[i].Close - ordered[i - 1].Close;
            if (change > 0m)
                gainSum += change;
            else
                lossSum -= change;
        }

        decimal avgGain = gainSum / period;
        decimal avgLoss = lossSum / period;
        result.Add((ordered[period].TimeUtc, CalcRsi(avgGain, avgLoss)));

        for (int i = period + 1; i < ordered.Count; i++)
        {
            decimal change = ordered[i].Close - ordered[i - 1].Close;
            decimal gain = change > 0m ? change : 0m;
            decimal loss = change < 0m ? -change : 0m;

            avgGain = ((avgGain * (period - 1)) + gain) / period;
            avgLoss = ((avgLoss * (period - 1)) + loss) / period;

            result.Add((ordered[i].TimeUtc, CalcRsi(avgGain, avgLoss)));
        }

        return result;

        static decimal CalcRsi(decimal avgGain, decimal avgLoss)
        {
            if (avgLoss == 0m)
                return avgGain == 0m ? 50m : 100m;

            decimal rs = avgGain / avgLoss;
            return 100m - (100m / (1m + rs));
        }
    }

    private static DateTime FloorToMinutes(DateTime time, int minutes)
    {
        long ticks = TimeSpan.FromMinutes(minutes).Ticks;
        return new DateTime(time.Ticks / ticks * ticks, time.Kind);
    }

    private static TimeSpan GetGranularityDuration(Granularity granularity) => granularity switch
    {
        Granularity.M1 => TimeSpan.FromMinutes(1),
        Granularity.M15 => TimeSpan.FromMinutes(15),
        Granularity.H1 => TimeSpan.FromHours(1),
        Granularity.H4 => TimeSpan.FromHours(4),
        Granularity.D1 => TimeSpan.FromDays(1),
        _ => TimeSpan.FromMinutes(15)
    };
}

internal sealed record ExplorerOptions(
    string Symbol,
    TradeSide Side,
    DateTime StartKst,
    DateTime EndKst,
    decimal TargetProfitPct,
    decimal StopLossPct,
    decimal MinBreakPct,
    decimal MaxBreakPct,
    decimal BreakStepPct,
    IReadOnlyList<decimal?> Prev15RsiMins,
    IReadOnlyList<decimal?> OneMinRsiMins,
    IReadOnlyList<decimal?> H1BreakMins,
    IReadOnlyList<decimal?> H4BreakMins,
    IReadOnlyList<decimal?> D1BreakMins,
    IReadOnlyList<decimal?> VolXMins,
    IReadOnlyList<decimal?> BodyMins,
    int MaxHoldMinutes,
    int Top,
    ProductType ProductType)
{
    public static ExplorerOptions Parse(IReadOnlyList<string> args)
    {
        string symbol = GetArg(args, "--symbol", "BTCUSDT").ToUpperInvariant();
        TradeSide side = Enum.TryParse(GetArg(args, "--side", "Short"), true, out TradeSide parsedSide)
            ? parsedSide
            : TradeSide.Short;

        ProductType productType = Enum.TryParse(GetArg(args, "--product", "USDT_FUTURES"), true, out ProductType parsedProduct)
            ? parsedProduct
            : ProductType.USDT_FUTURES;

        DateTime startKst = ParseDate(GetArg(args, "--from", "2025-01-01"));
        DateTime endKst = ParseDate(GetArg(args, "--to", DateTime.UtcNow.AddHours(9).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        decimal targetProfitPct = ParseDecimal(GetArg(args, "--target", "2"));
        decimal stopLossPct = ParseDecimal(GetArg(args, "--stop", "2"));
        decimal minBreakPct = ParseDecimal(GetArg(args, "--min-break", "0"));
        decimal maxBreakPct = ParseDecimal(GetArg(args, "--max-break", "10"));
        decimal breakStepPct = ParseDecimal(GetArg(args, "--step", "0.5"));
        var prev15RsiMins = ParseOptionalDecimalList(GetArg(args, "--prev15-rsi", "-"));
        var oneMinRsiMins = ParseOptionalDecimalList(GetArg(args, "--one-rsi", "-"));
        var h1BreakMins = ParseOptionalDecimalList(GetArg(args, "--h1-break", "-"));
        var h4BreakMins = ParseOptionalDecimalList(GetArg(args, "--h4-break", "-"));
        var d1BreakMins = ParseOptionalDecimalList(GetArg(args, "--d1-break", "-"));
        var volXMins = ParseOptionalDecimalList(GetArg(args, "--volx", "-"));
        var bodyMins = ParseOptionalDecimalList(GetArg(args, "--body", "-"));
        int maxHoldMinutes = ParseInt(GetArg(args, "--hold-minutes", "240"), 1);
        int top = ParseInt(GetArg(args, "--top", "20"), 1);

        if (breakStepPct <= 0m)
            breakStepPct = 0.5m;

        return new ExplorerOptions(
            symbol,
            side,
            startKst,
            endKst,
            targetProfitPct,
            stopLossPct,
            minBreakPct,
            maxBreakPct,
            breakStepPct,
            prev15RsiMins,
            oneMinRsiMins,
            h1BreakMins,
            h4BreakMins,
            d1BreakMins,
            volXMins,
            bodyMins,
            maxHoldMinutes,
            top,
            productType);
    }

    public IEnumerable<UiFilter> BuildUiFilters()
    {
        for (decimal fifteenBreak = MinBreakPct; fifteenBreak <= MaxBreakPct + 0.0000001m; fifteenBreak += BreakStepPct)
        foreach (var prev15Rsi in Prev15RsiMins)
        foreach (var oneMinRsi in OneMinRsiMins)
        foreach (var h1Break in H1BreakMins)
        foreach (var h4Break in H4BreakMins)
        foreach (var d1Break in D1BreakMins)
        foreach (var volX in VolXMins)
        foreach (var body in BodyMins)
            yield return new UiFilter(fifteenBreak, prev15Rsi, oneMinRsi, h1Break, h4Break, d1Break, volX, body);
    }

    private static string GetArg(IReadOnlyList<string> args, string name, string fallback)
    {
        for (int i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }

        return fallback;
    }

    private static DateTime ParseDate(string value) =>
        DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed.Date
            : DateTime.UtcNow.AddHours(9).Date;

    private static decimal ParseDecimal(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0m;

    private static IReadOnlyList<decimal?> ParseOptionalDecimalList(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim() == "-")
            return new decimal?[] { null };

        return value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(v => v == "-" ? (decimal?)null : ParseDecimal(v))
            .ToList();
    }

    private static int ParseInt(string value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
}

internal sealed record UiFilter(
    decimal FifteenBreak,
    decimal? Prev15RsiMin,
    decimal? OneMinRsiMin,
    decimal? H1BreakMin,
    decimal? H4BreakMin,
    decimal? D1BreakMin,
    decimal? VolXMin,
    decimal? BodyMin)
{
    public bool Passes(EntryFeatures features) =>
        Pass(features.Prev15Rsi, Prev15RsiMin) &&
        Pass(features.OneMinRsi, OneMinRsiMin) &&
        Pass(features.H1Break, H1BreakMin) &&
        Pass(features.H4Break, H4BreakMin) &&
        Pass(features.D1Break, D1BreakMin) &&
        Pass(features.VolX, VolXMin) &&
        Pass(features.BodyPct, BodyMin);

    public string ToScannerUiText()
    {
        var parts = new List<string>
        {
            $"15遺꾨큺 ?댄깉瑜?理쒖냼%={FifteenBreak:0.####}"
        };

        if (Prev15RsiMin.HasValue) parts.Add($"吏곸쟾15m RSI理쒖냼={Prev15RsiMin.Value:0.####}");
        if (OneMinRsiMin.HasValue) parts.Add($"1遺꾨큺 RSI ?섑븳={OneMinRsiMin.Value:0.####}");
        if (H1BreakMin.HasValue) parts.Add($"H1 Br 理쒖냼={H1BreakMin.Value:0.####}");
        if (H4BreakMin.HasValue) parts.Add($"4?쒓컙遊??댄깉瑜?理쒖냼%={H4BreakMin.Value:0.####}");
        if (D1BreakMin.HasValue) parts.Add($"D1 ?댄깉 理쒖냼%={D1BreakMin.Value:0.####}");
        if (VolXMin.HasValue) parts.Add($"VolX 理쒖냼={VolXMin.Value:0.####}");
        if (BodyMin.HasValue) parts.Add($"15m Body 理쒖냼%={BodyMin.Value:0.####}");

        return string.Join(", ", parts);
    }

    private static bool Pass(decimal? actual, decimal? minimum) =>
        !minimum.HasValue || (actual.HasValue && actual.Value >= minimum.Value);
}

internal sealed record EntryFeatures(
    decimal? Prev15Rsi,
    decimal? OneMinRsi,
    decimal? H1Break,
    decimal? H4Break,
    decimal? D1Break,
    decimal? VolX,
    decimal? BodyPct);

internal sealed record FifteenTrend(decimal? VolX, decimal? BodyPct);

internal sealed record FrameSnapshot(DateTime FrameTimeUtc, decimal? Band, decimal? BreakPct)
{
    public decimal? Required(decimal breakPct, TradeSide side)
    {
        if (!Band.HasValue)
            return null;

        return side == TradeSide.Short
            ? Band.Value * (1m + breakPct / 100m)
            : Band.Value * (1m - breakPct / 100m);
    }
}

internal sealed record SweepResult(
    UiFilter Filter,
    int Trades,
    int Wins,
    int Losses,
    int Timeouts,
    decimal WinRatePct,
    decimal NetReturnPct,
    decimal AverageReturnPct,
    decimal MaxDrawdownPct)
{
    public static SweepResult FromTrades(UiFilter filter, IReadOnlyList<TradeResult> trades)
    {
        int wins = trades.Count(t => t.Outcome == TradeOutcome.Win);
        int losses = trades.Count(t => t.Outcome is TradeOutcome.Loss or TradeOutcome.AmbiguousStopFirst);
        int timeouts = trades.Count(t => t.Outcome == TradeOutcome.Timeout);
        decimal net = trades.Sum(t => t.ReturnPct);
        decimal avg = trades.Count == 0 ? 0m : net / trades.Count;
        decimal winRate = trades.Count == 0 ? 0m : wins * 100m / trades.Count;
        decimal maxDrawdown = trades.Count == 0 ? 0m : trades.Max(t => t.WorstReturnPct);
        return new SweepResult(filter, trades.Count, wins, losses, timeouts, winRate, net, avg, maxDrawdown);
    }
}

internal sealed record TradeResult(
    DateTime EntryTimeUtc,
    DateTime ExitTimeUtc,
    TradeOutcome Outcome,
    decimal ReturnPct,
    decimal BestReturnPct,
    decimal WorstReturnPct);

internal sealed record EntryCompareResult(
    DateTime TimeUtc,
    decimal Low,
    decimal High,
    decimal? H4Req,
    decimal? FifteenReq,
    decimal? D1Req,
    decimal FinalReq,
    bool Touched);

internal enum TradeOutcome
{
    Win,
    Loss,
    Timeout,
    AmbiguousStopFirst
}

internal enum TradeSide
{
    Short,
    Long
}

internal enum ProductType
{
    USDT_FUTURES,
    COIN_FUTURES,
    USDC_FUTURES
}

internal enum Granularity
{
    M1,
    M15,
    H1,
    H4,
    D1
}

internal sealed class Candle
{
    public DateTime TimeUtc { get; init; }
    public decimal Open { get; init; }
    public decimal High { get; init; }
    public decimal Low { get; init; }
    public decimal Close { get; init; }
    public decimal Volume { get; init; }
}

internal sealed class BollingerPoint
{
    public DateTime TimeUtc { get; init; }
    public decimal Middle { get; init; }
    public decimal Upper { get; init; }
    public decimal Lower { get; init; }
}

internal static class Bollinger
{
    public static List<BollingerPoint> Compute(IReadOnlyList<Candle> candles, int period, decimal k)
    {
        var ordered = candles.OrderBy(c => c.TimeUtc).ToList();
        if (ordered.Count < period)
            return new List<BollingerPoint>();

        var result = new List<BollingerPoint>(ordered.Count - period + 1);
        for (int i = period - 1; i < ordered.Count; i++)
        {
            int start = i - period + 1;
            decimal mean = 0m;
            for (int j = start; j <= i; j++)
                mean += ordered[j].Close;
            mean /= period;

            decimal variance = 0m;
            for (int j = start; j <= i; j++)
            {
                decimal d = ordered[j].Close - mean;
                variance += d * d;
            }

            variance /= period;
            decimal std = Sqrt(variance);
            result.Add(new BollingerPoint
            {
                TimeUtc = ordered[i].TimeUtc,
                Middle = mean,
                Upper = mean + k * std,
                Lower = mean - k * std
            });
        }

        return result;
    }

    private static decimal Sqrt(decimal value)
    {
        if (value <= 0m)
            return 0m;

        decimal guess = (decimal)Math.Sqrt((double)value);
        for (int i = 0; i < 12; i++)
        {
            if (guess == 0m)
                break;
            guess = (guess + value / guess) / 2m;
        }

        return guess;
    }
}

internal sealed class CandleCache
{
    private readonly string _directory;

    public CandleCache(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(_directory);
    }

    public async Task<List<Candle>> GetOrLoadAsync(
        BinanceMarketApi api,
        ProductType productType,
        string symbol,
        Granularity granularity,
        DateTime startUtc,
        DateTime endUtc,
        CancellationToken ct)
    {
        string path = GetPath(productType, symbol, granularity, startUtc, endUtc);
        if (File.Exists(path))
            return await ReadAsync(path, ct);

        var candles = await api.GetCandlesRangeAsync(productType, symbol, granularity, startUtc, endUtc, ct);
        await WriteAsync(path, candles, ct);
        return candles;
    }

    private string GetPath(ProductType productType, string symbol, Granularity granularity, DateTime startUtc, DateTime endUtc)
    {
        string name = $"{productType}_{symbol}_{granularity}_{startUtc:yyyyMMddHHmm}_{endUtc:yyyyMMddHHmm}.json";
        return Path.Combine(_directory, name);
    }

    private static async Task<List<Candle>> ReadAsync(string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<Candle>>(stream, cancellationToken: ct) ?? new List<Candle>();
    }

    private static async Task WriteAsync(string path, IReadOnlyList<Candle> candles, CancellationToken ct)
    {
        await using var stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, candles, cancellationToken: ct);
    }
}

internal sealed class BinanceMarketApi : IDisposable
{
    private readonly HttpClient _http = new()
    {
        BaseAddress = new Uri("https://fapi.binance.com"),
        Timeout = TimeSpan.FromSeconds(30)
    };

    public void Dispose() => _http.Dispose();

    public async Task<List<Candle>> GetCandlesRangeAsync(
        ProductType productType,
        string symbol,
        Granularity granularity,
        DateTime startUtc,
        DateTime endUtc,
        CancellationToken ct)
    {
        const int limit = 1500;
        var map = new Dictionary<long, Candle>();
        long startMs = ToUnixMs(startUtc);
        long endMs = ToUnixMs(endUtc);
        long cursorStartMs = startMs;
        long stepMs = IntervalMs(granularity);

        while (cursorStartMs < endMs)
        {
            ct.ThrowIfCancellationRequested();

            var batch = await GetHistoryCandlesAsync(productType, symbol, granularity, cursorStartMs, endMs, limit, ct);
            if (batch.Count == 0)
                break;

            foreach (var candle in batch)
            {
                long key = ToUnixMs(candle.TimeUtc);
                if (key >= startMs && key < endMs)
                    map[key] = candle;
            }

            long newestMs = ToUnixMs(batch[^1].TimeUtc);
            long nextStartMs = newestMs + stepMs;
            if (nextStartMs <= cursorStartMs)
                break;

            cursorStartMs = nextStartMs;
            await Task.Delay(80, ct);
        }

        return map.Values.OrderBy(c => c.TimeUtc).ToList();
    }

    private async Task<List<Candle>> GetHistoryCandlesAsync(
        ProductType productType,
        string symbol,
        Granularity granularity,
        long startTimeMs,
        long endTimeMs,
        int limit,
        CancellationToken ct)
    {
        string url =
            "/fapi/v1/klines" +
            $"?symbol={Uri.EscapeDataString(symbol)}" +
            $"&interval={GranularityToApi(granularity)}" +
            $"&startTime={startTimeMs}" +
            $"&endTime={endTimeMs}" +
            $"&limit={Math.Clamp(limit, 1, 1500)}";

        using var response = await GetWithRetryAsync(url, ct);

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        var root = doc.RootElement;
        var list = new List<Candle>(root.GetArrayLength());

        foreach (var row in root.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array)
                continue;

            var values = row.EnumerateArray().ToArray();
            if (values.Length < 6)
                continue;

            list.Add(new Candle
            {
                TimeUtc = DateTimeOffset.FromUnixTimeMilliseconds(ParseLong(values[0])).UtcDateTime,
                Open = ParseDecimal(values[1]),
                High = ParseDecimal(values[2]),
                Low = ParseDecimal(values[3]),
                Close = ParseDecimal(values[4]),
                Volume = ParseDecimal(values[5])
            });
        }

        return list.OrderBy(c => c.TimeUtc).ToList();
    }

    private static string GranularityToApi(Granularity granularity) => granularity switch
    {
        Granularity.M1 => "1m",
        Granularity.M15 => "15m",
        Granularity.H1 => "1h",
        Granularity.H4 => "4h",
        Granularity.D1 => "1d",
        _ => "15m"
    };

    private static long IntervalMs(Granularity granularity) => granularity switch
    {
        Granularity.M1 => 60_000L,
        Granularity.M15 => 15L * 60_000L,
        Granularity.H1 => 60L * 60_000L,
        Granularity.H4 => 4L * 60L * 60_000L,
        Granularity.D1 => 24L * 60L * 60_000L,
        _ => 15L * 60_000L
    };

    private static long ToUnixMs(DateTime utc) =>
        new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

    private static long ParseLong(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number
            ? element.GetInt64()
            : long.Parse(element.GetString() ?? "0", CultureInfo.InvariantCulture);

    private static decimal ParseDecimal(JsonElement element) =>
        element.ValueKind == JsonValueKind.Number
            ? element.GetDecimal()
            : decimal.Parse(element.GetString() ?? "0", CultureInfo.InvariantCulture);

    private async Task<HttpResponseMessage> GetWithRetryAsync(string url, CancellationToken ct)
    {
        for (int attempt = 1; attempt <= 8; attempt++)
        {
            var response = await _http.GetAsync(url, ct);
            if ((int)response.StatusCode != 418 && response.StatusCode != HttpStatusCode.TooManyRequests)
            {
                response.EnsureSuccessStatusCode();
                return response;
            }

            TimeSpan delay = response.Headers.RetryAfter?.Delta
                ?? TimeSpan.FromSeconds(Math.Min(30, 2 * attempt));
            response.Dispose();

            Console.WriteLine($"Rate limited by Binance. Waiting {delay.TotalSeconds:0.#}s before retry {attempt}/8...");
            await Task.Delay(delay, ct);
        }

        var finalResponse = await _http.GetAsync(url, ct);
        finalResponse.EnsureSuccessStatusCode();
        return finalResponse;
    }
}
internal static class DisplayExtensions
{
    public static string Label(this IReadOnlyList<decimal?> values)
    {
        if (values.Count == 1 && !values[0].HasValue)
            return "disabled";

        return string.Join(",", values.Select(v => v.HasValue ? v.Value.ToString("0.####", CultureInfo.InvariantCulture) : "-"));
    }
}

