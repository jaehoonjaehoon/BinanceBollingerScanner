using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

if (args.Length == 0)
{
    Console.Error.WriteLine("Usage: ScanCacheAnalyzer <scan-cache-json>");
    return 2;
}

string path = args[0];
bool gridOnly = args.Any(a => string.Equals(a, "--grid-only", StringComparison.OrdinalIgnoreCase));
bool reboundRsi70Approx = args.Any(a => string.Equals(a, "--rebound-rsi70-approx", StringComparison.OrdinalIgnoreCase));
if (!File.Exists(path))
{
    Console.Error.WriteLine($"File not found: {path}");
    return 2;
}

var options = new JsonSerializerOptions
{
    PropertyNameCaseInsensitive = true,
    NumberHandling = JsonNumberHandling.AllowReadingFromString
};

var rows = new List<RowLite>(capacity: 800_000);
ReadRows(path, options, rows.Add);

Console.WriteLine($"Rows: {rows.Count:N0}");
Console.WriteLine($"TargetTpOk=O: {rows.Count(r => IsOk(r.TargetTpOk)):N0}");
Console.WriteLine($"Die!=X: {rows.Count(r => IsDie(r.Die)):N0}");
Console.WriteLine($"Good(O && !Die): {rows.Count(IsGood):N0}");
Console.WriteLine($"Bad(Die): {rows.Count(IsBad):N0}");
Console.WriteLine();

if (gridOnly)
{
    RunGridSearch(rows);
    return 0;
}

if (reboundRsi70Approx)
{
    RunReboundRsi70Approx(rows);
    return 0;
}

PrintMetricSummary(rows, "H4Br/?дь║Ф BandBreak", r => r.BandBreakPct);
PrintMetricSummary(rows, "15mBr", r => r.FifteenMinBandBreakPct);
PrintMetricSummary(rows, "15mRSI", r => r.FifteenMinRsiAtBreak);
PrintMetricSummary(rows, "Prev15RSI", r => r.FifteenMinPrevRsiAtBreak);
PrintMetricSummary(rows, "1mBr", r => r.OneMinBandBreakPctAtFifteenMinBreak);
PrintMetricSummary(rows, "1mRSI", r => r.OneMinRsiMinAtFifteenMinBreak);
PrintMetricSummary(rows, "MAE", r => r.MaePctAtUpperNEntry);
PrintMetricSummary(rows, "WorstReturn", r => r.WorstReturnPct);

Console.WriteLine("=== Threshold Sweeps: remain / good / bad ===");
PrintMinSweep(rows, "H4Br >=", r => r.BandBreakPct, [-200m, -100m, -50m, -20m, -10m, -5m, -2m, 0m, 1m, 2m, 3m, 4m, 5m, 8m, 10m, 12m, 15m]);
PrintMaxSweep(rows, "H4Br <=", r => r.BandBreakPct, [-20m, -10m, -5m, -2m, 0m, 2m, 5m, 8m, 10m, 12m, 14m, 14.8m, 16m, 18m, 20m, 25m, 50m, 100m]);
PrintMinSweep(rows, "15mBr >=", r => r.FifteenMinBandBreakPct, [0m, 1m, 2m, 3m, 4m, 5m, 6m, 6.5m, 7m, 7.5m, 8m, 8.5m, 9m, 9.5m, 10m, 12m, 15m]);
PrintMinSweep(rows, "1mBr >=", r => r.OneMinBandBreakPctAtFifteenMinBreak, [0m, 1m, 2m, 3m, 4m, 5m, 6m, 7m, 8m, 10m, 12m]);
PrintMaxSweep(rows, "15mRSI <=", r => r.FifteenMinRsiAtBreak, [70m, 75m, 80m, 85m, 88m, 90m, 92m, 94m, 96m, 100m]);
PrintMinSweep(rows, "Prev15RSI >=", r => r.FifteenMinPrevRsiAtBreak, [0m, 50m, 60m, 70m, 75m, 80m, 85m, 90m]);

Console.WriteLine("=== Simple Combined Presets ===");
PrintCombined(rows, "Loose analysis", r => true);
PrintCombined(rows, "15m>=8", r => Ge(r.FifteenMinBandBreakPct, 8m));
PrintCombined(rows, "15m>=8 & H4>=-2", r => Ge(r.FifteenMinBandBreakPct, 8m) && Ge(r.BandBreakPct, -2m));
PrintCombined(rows, "15m>=8 & H4[-2,14.8]", r => Ge(r.FifteenMinBandBreakPct, 8m) && Ge(r.BandBreakPct, -2m) && Le(r.BandBreakPct, 14.8m));
PrintCombined(rows, "15m>=8 & 1m>=5 & H4[-2,23]", r => Ge(r.FifteenMinBandBreakPct, 8m) && Ge(r.OneMinBandBreakPctAtFifteenMinBreak, 5m) && Ge(r.BandBreakPct, -2m) && Le(r.BandBreakPct, 23m));

Console.WriteLine();
Console.WriteLine("=== Grid Search: high remain with low bad ===");
RunGridSearch(rows);

return 0;

static void ReadRows(string path, JsonSerializerOptions options, Action<RowLite> onRow)
{
    const int BufferSize = 16 * 1024 * 1024;
    byte[] buffer = new byte[BufferSize];
    int bytesInBuffer = 0;
    var state = new JsonReaderState();
    bool inRows = false;

    using var stream = File.OpenRead(path);
    while (true)
    {
        int bytesRead = stream.Read(buffer, bytesInBuffer, buffer.Length - bytesInBuffer);
        bool isFinalBlock = bytesRead == 0;
        var span = new ReadOnlySpan<byte>(buffer, 0, bytesInBuffer + bytesRead);
        var reader = new Utf8JsonReader(span, isFinalBlock, state);
        int? rewindTo = null;
        JsonReaderState? rewindState = null;

        while (true)
        {
            JsonReaderState beforeReadState = reader.CurrentState;
            if (!reader.Read())
                break;

            if (!inRows)
            {
                if (reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals("Rows"))
                {
                    if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
                        throw new InvalidDataException("Rows property is not an array.");
                    inRows = true;
                }
                continue;
            }

            if (reader.TokenType == JsonTokenType.EndArray)
                return;

            if (reader.TokenType == JsonTokenType.StartObject)
            {
                int objectStart = (int)reader.TokenStartIndex;
                if (!isFinalBlock && span.Length - objectStart < 256 * 1024)
                {
                    int rewindIndex = objectStart;
                    while (rewindIndex > 0 && char.IsWhiteSpace((char)span[rewindIndex - 1]))
                        rewindIndex--;
                    if (rewindIndex > 0 && span[rewindIndex - 1] == (byte)',')
                        rewindIndex--;

                    rewindTo = rewindIndex;
                    rewindState = beforeReadState;
                    break;
                }

                RowLite? row = JsonSerializer.Deserialize<RowLite>(ref reader, options);
                if (row is not null)
                    onRow(row);
            }
        }

        int consumed = rewindTo ?? (int)reader.BytesConsumed;
        int remaining = span.Length - consumed;
        if (remaining > 0)
            Buffer.BlockCopy(buffer, consumed, buffer, 0, remaining);
        bytesInBuffer = remaining;
        state = rewindState ?? reader.CurrentState;

        if (isFinalBlock)
            break;
        if (bytesInBuffer == buffer.Length)
            throw new InvalidDataException("JSON token exceeded parser buffer size.");
    }
}

static bool IsOk(string? value) => string.Equals(value, "O", StringComparison.OrdinalIgnoreCase);
static bool IsDie(string? value) => !string.IsNullOrWhiteSpace(value) && !string.Equals(value, "X", StringComparison.OrdinalIgnoreCase);
static bool IsGood(RowLite row) => IsOk(row.TargetTpOk) && !IsDie(row.Die);
static bool IsBad(RowLite row) => IsDie(row.Die);
static bool Ge(decimal? value, decimal threshold) => value.HasValue && value.Value >= threshold;
static bool Le(decimal? value, decimal threshold) => value.HasValue && value.Value <= threshold;

static void PrintMetricSummary(IReadOnlyList<RowLite> rows, string name, Func<RowLite, decimal?> selector)
{
    var all = rows.Select(selector).Where(v => v.HasValue).Select(v => v!.Value).OrderBy(v => v).ToArray();
    var good = rows.Where(IsGood).Select(selector).Where(v => v.HasValue).Select(v => v!.Value).OrderBy(v => v).ToArray();
    var bad = rows.Where(IsBad).Select(selector).Where(v => v.HasValue).Select(v => v!.Value).OrderBy(v => v).ToArray();

    Console.WriteLine($"=== {name} ===");
    Console.WriteLine($"ALL  n={all.Length:N0} p10={Pct(all, .10m)} p25={Pct(all, .25m)} p50={Pct(all, .50m)} p75={Pct(all, .75m)} p90={Pct(all, .90m)}");
    Console.WriteLine($"GOOD n={good.Length:N0} p10={Pct(good, .10m)} p25={Pct(good, .25m)} p50={Pct(good, .50m)} p75={Pct(good, .75m)} p90={Pct(good, .90m)}");
    Console.WriteLine($"BAD  n={bad.Length:N0} p10={Pct(bad, .10m)} p25={Pct(bad, .25m)} p50={Pct(bad, .50m)} p75={Pct(bad, .75m)} p90={Pct(bad, .90m)}");
    Console.WriteLine();
}

static string Pct(decimal[] sorted, decimal p)
{
    if (sorted.Length == 0)
        return "-";
    int idx = (int)Math.Round((sorted.Length - 1) * (double)p, MidpointRounding.AwayFromZero);
    return sorted[Math.Clamp(idx, 0, sorted.Length - 1)].ToString("0.####", CultureInfo.InvariantCulture);
}

static void PrintMinSweep(IReadOnlyList<RowLite> rows, string label, Func<RowLite, decimal?> selector, decimal[] thresholds)
{
    Console.WriteLine($"-- {label} --");
    foreach (decimal threshold in thresholds)
    {
        var selected = rows.Where(r => Ge(selector(r), threshold)).ToArray();
        PrintCounts(threshold, selected);
    }
    Console.WriteLine();
}

static void PrintMaxSweep(IReadOnlyList<RowLite> rows, string label, Func<RowLite, decimal?> selector, decimal[] thresholds)
{
    Console.WriteLine($"-- {label} --");
    foreach (decimal threshold in thresholds)
    {
        var selected = rows.Where(r => Le(selector(r), threshold)).ToArray();
        PrintCounts(threshold, selected);
    }
    Console.WriteLine();
}

static void PrintCounts(decimal threshold, IReadOnlyList<RowLite> selected)
{
    int good = selected.Count(IsGood);
    int bad = selected.Count(IsBad);
    int ok = selected.Count(r => IsOk(r.TargetTpOk));
    decimal ratio = bad == 0 ? 9999m : (decimal)good / bad;
    Console.WriteLine($"{threshold,8:0.####} remain={selected.Count,8:N0} ok={ok,8:N0} good={good,8:N0} bad={bad,6:N0} good/bad={ratio,8:0.##}");
}

static void PrintCombined(IReadOnlyList<RowLite> rows, string name, Func<RowLite, bool> predicate)
{
    var selected = rows.Where(predicate).ToArray();
    int good = selected.Count(IsGood);
    int bad = selected.Count(IsBad);
    int ok = selected.Count(r => IsOk(r.TargetTpOk));
    decimal ratio = bad == 0 ? 9999m : (decimal)good / bad;
    Console.WriteLine($"{name,-36} remain={selected.Length,8:N0} ok={ok,8:N0} good={good,8:N0} bad={bad,6:N0} good/bad={ratio,8:0.##}");
}

static void RunGridSearch(IReadOnlyList<RowLite> rows)
{
    rows = rows
        .Where(r => Ge(r.FifteenMinBandBreakPct, 5m) || Ge(r.OneMinBandBreakPctAtFifteenMinBreak, 5m) || Ge(r.BandBreakPct, 8m))
        .ToArray();
    Console.WriteLine($"Grid universe: {rows.Count:N0}");

    decimal[] h4Mins = [-5m, -2m, 0m, 3m, 5m, 8m, 10m, 12m, 15m];
    decimal[] h4Maxes = [10m, 12m, 14m, 14.8m, 16m, 20m, 23m, 25m, 50m, 100m];
    decimal[] fifteenMins = [5m, 6m, 6.5m, 7m, 7.5m, 8m, 9m, 10m, 12m, 15m];
    decimal[] oneMins = [0m, 3m, 5m, 6m, 7m, 8m];
    decimal[] rsiMaxes = [0m, 75m, 80m, 85m, 90m, 92m];
    decimal[] prevRsiMins = [0m, 70m, 80m, 85m, 90m];

    var candidates = new List<(decimal H4Min, decimal H4Max, decimal FifteenMin, decimal OneMin, decimal RsiMax, decimal PrevRsiMin)>();

    foreach (var fifteenMin in new[] { 6m, 6.5m, 7m, 7.5m, 8m, 8.5m, 9m, 10m })
    foreach (var h4Max in new[] { 12m, 14m, 14.8m, 16m, 20m })
    foreach (var rsiMax in new[] { 0m, 80m, 85m, 90m, 92m })
        candidates.Add((-2m, h4Max, fifteenMin, 0m, rsiMax, 0m));

    foreach (var oneMin in new[] { 4m, 5m, 6m, 7m, 8m })
    foreach (var fifteenMin in new[] { 0m, 5m, 7m, 8m })
    foreach (var h4Max in new[] { 14.8m, 20m, 23m, 25m, 50m })
    foreach (var rsiMax in new[] { 0m, 80m, 90m })
        candidates.Add((-2m, h4Max, fifteenMin, oneMin, rsiMax, 0m));

    foreach (var h4Min in new[] { 8m, 10m, 12m, 15m })
    foreach (var h4Max in new[] { 20m, 25m, 50m, 100m })
    foreach (var fifteenMin in new[] { 0m, 3m, 5m, 7m })
    foreach (var rsiMax in new[] { 0m, 70m, 75m, 80m })
        candidates.Add((h4Min, h4Max, fifteenMin, 0m, rsiMax, 0m));

    var scored = new List<GridScore>(candidates.Count);

    foreach (var c in candidates.Distinct())
    {
        int remain = 0;
        int good = 0;
        int bad = 0;
        foreach (var row in rows)
        {
            if (!Ge(row.BandBreakPct, c.H4Min) || !Le(row.BandBreakPct, c.H4Max))
                continue;
            if (c.FifteenMin > 0m && !Ge(row.FifteenMinBandBreakPct, c.FifteenMin))
                continue;
            if (c.OneMin > 0m && !Ge(row.OneMinBandBreakPctAtFifteenMinBreak, c.OneMin))
                continue;
            if (c.RsiMax > 0m && !Le(row.FifteenMinRsiAtBreak, c.RsiMax))
                continue;
            if (c.PrevRsiMin > 0m && !Ge(row.FifteenMinPrevRsiAtBreak, c.PrevRsiMin))
                continue;

            remain++;
            if (IsGood(row))
                good++;
            if (IsBad(row))
                bad++;
        }

        if (remain > 0)
            scored.Add(new GridScore(c.H4Min, c.H4Max, c.FifteenMin, c.OneMin, c.RsiMax, c.PrevRsiMin, remain, good, bad));
    }

    PrintTop("bad=0 top remain", scored.Where(s => s.Bad == 0).OrderByDescending(s => s.Good).Take(15));
    PrintTop("bad<=1 top remain", scored.Where(s => s.Bad <= 1).OrderByDescending(s => s.Good).Take(15));
    PrintTop("bad<=2 top remain", scored.Where(s => s.Bad <= 2).OrderByDescending(s => s.Good).Take(15));
    PrintTop("bad<=4 top remain", scored.Where(s => s.Bad <= 4).OrderByDescending(s => s.Good).Take(15));
}

static void RunReboundRsi70Approx(IReadOnlyList<RowLite> rows)
{
    Console.WriteLine("=== Rebound RSI70 Approx ===");
    Console.WriteLine("Approx fields: H4Br range, 1mBr>0, Cur15RSI<70, Prev15RSI<70.");
    Console.WriteLine("Missing from scan cache: previous 15m bullish body, previous 15m high>upper, trigger threshold/re-entry state.");
    Console.WriteLine();

    decimal[] h4Mins = [8m, 10m, 12m, 15m];
    decimal[] h4Maxes = [20m, 25m, 50m, 100m];
    decimal[] fifteenMins = [0m, 0.5m, 1m, 3m, 5m];
    decimal[] oneMins = [0m, 0.5m, 1m, 3m, 5m];

    var scores = new List<GridScore>();
    foreach (decimal h4Min in h4Mins)
    foreach (decimal h4Max in h4Maxes)
    foreach (decimal fifteenMin in fifteenMins)
    foreach (decimal oneMin in oneMins)
    {
        if (h4Min > h4Max)
            continue;

        int remain = 0;
        int good = 0;
        int bad = 0;
        foreach (var row in rows)
        {
            if (!Ge(row.BandBreakPct, h4Min) || !Le(row.BandBreakPct, h4Max))
                continue;
            if (fifteenMin > 0m && !Ge(row.FifteenMinBandBreakPct, fifteenMin))
                continue;
            if (oneMin > 0m && !Ge(row.OneMinBandBreakPctAtFifteenMinBreak, oneMin))
                continue;
            if (!Le(row.FifteenMinRsiAtBreak, 70m))
                continue;
            if (!Le(row.FifteenMinPrevRsiAtBreak, 70m))
                continue;

            remain++;
            if (IsGood(row))
                good++;
            if (IsBad(row))
                bad++;
        }

        if (remain > 0)
            scores.Add(new GridScore(h4Min, h4Max, fifteenMin, oneMin, 70m, 0m, remain, good, bad));
    }

    PrintTop("bad=0 top remain", scores.Where(s => s.Bad == 0).OrderByDescending(s => s.Good).Take(20));
    PrintTop("bad<=1 top remain", scores.Where(s => s.Bad <= 1).OrderByDescending(s => s.Good).Take(20));
    PrintTop("bad<=2 top remain", scores.Where(s => s.Bad <= 2).OrderByDescending(s => s.Good).Take(20));
    PrintTop("all top remain", scores.OrderByDescending(s => s.Good).Take(20));
}

static void PrintTop(string title, IEnumerable<GridScore> scores)
{
    Console.WriteLine($"-- {title} --");
    foreach (var s in scores)
    {
        decimal ratio = s.Bad == 0 ? 9999m : (decimal)s.Good / s.Bad;
        Console.WriteLine(
            $"good={s.Good,7:N0} bad={s.Bad,3:N0} remain={s.Remain,7:N0} ratio={ratio,8:0.##} | H4[{s.H4Min:0.####},{s.H4Max:0.####}] 15m>={s.FifteenMin:0.####} 1m>={s.OneMin:0.####} 15RSI<={(s.RsiMax <= 0m ? "-" : s.RsiMax.ToString("0.####", CultureInfo.InvariantCulture))} PrevRSI>={(s.PrevRsiMin <= 0m ? "-" : s.PrevRsiMin.ToString("0.####", CultureInfo.InvariantCulture))}");
    }
    Console.WriteLine();
}

internal readonly record struct GridScore(
    decimal H4Min,
    decimal H4Max,
    decimal FifteenMin,
    decimal OneMin,
    decimal RsiMax,
    decimal PrevRsiMin,
    int Remain,
    int Good,
    int Bad);

internal sealed class RowLite
{
    public string? TargetTpOk { get; set; }
    public string? Die { get; set; }
    public decimal? BandBreakPct { get; set; }
    public decimal? FifteenMinBandBreakPct { get; set; }
    public decimal? FifteenMinRsiAtBreak { get; set; }
    public decimal? FifteenMinPrevRsiAtBreak { get; set; }
    public decimal? OneMinBandBreakPctAtFifteenMinBreak { get; set; }
    public decimal? OneMinRsiMinAtFifteenMinBreak { get; set; }
    public decimal? MaePctAtUpperNEntry { get; set; }
    public decimal? WorstReturnPct { get; set; }
}
