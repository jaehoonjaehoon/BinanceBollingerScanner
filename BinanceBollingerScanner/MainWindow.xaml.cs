using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;

namespace BinanceBollingerScanner;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainVm();
    }
}

public sealed class MainVm : INotifyPropertyChanged
{
    private static readonly object CandleCacheLock = new();
    private static readonly Dictionary<string, List<Candle>> CandleMemoryCache = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions CandleCacheJsonOptions = new() { WriteIndented = false };
    private static readonly string CandleCacheDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "candle-cache");
    private const string ScanResultCacheVersion = "scan-v11-symbol-candle-coverage";
    private static readonly object ScanResultCacheLock = new();
    private static readonly JsonSerializerOptions ScanResultCacheJsonOptions = new() { WriteIndented = false };
    private static readonly string ScanResultCacheDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "scan-result-cache");

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

    public UiTabState Tab1m { get; } = new(Granularity.m1);
    public UiTabState Tab15m { get; } = new(Granularity.m15);
    public UiTabState Tab1h { get; } = new(Granularity.H1);
    public UiTabState Tab4h { get; } = new(Granularity.H4);
    public UiTabState Tab1d { get; } = new(Granularity.D1);

    public ObservableCollection<ProductType> ProductTypes { get; } = new(Enum.GetValues<ProductType>());
    private ProductType _selectedProductType = ProductType.USDT_FUTURES;
    public ProductType SelectedProductType
    {
        get => _selectedProductType;
        set { _selectedProductType = value; OnPropertyChanged(); }
    }

    private int _selectedTabIndex = 3;
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            _selectedTabIndex = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CurrentSearchBreakLabel));
            RaiseCanExecChanged();
        }
    }

    private string _statusText = "¥Î±‚";
    public string StatusText
    {
        get => _statusText;
        set { _statusText = value; OnPropertyChanged(); }
    }

    private bool _isUpperMode = true;
    public bool IsUpperMode
    {
        get => _isUpperMode;
        set
        {
            _isUpperMode = value;
            if (value) { _isLowerMode = false; OnPropertyChanged(nameof(IsLowerMode)); }
            OnPropertyChanged();
        }
    }

    private bool _isLowerMode;
    public bool IsLowerMode
    {
        get => _isLowerMode;
        set
        {
            _isLowerMode = value;
            if (value) { _isUpperMode = false; OnPropertyChanged(nameof(IsUpperMode)); }
            OnPropertyChanged();
        }
    }

    public string SymbolLimitText { get; set; } = "0";
    public string BbPeriodText { get; set; } = "20";
    public string BbKText { get; set; } = "2";

    public string MinBandBreakPctText { get; set; } = "-200";

    public string UpperEntryPctText { get; set; } = "0";

    private bool _isUpperNEntryMode = true;
    public bool IsUpperNEntryMode
    {
        get => _isUpperNEntryMode;
        set
        {
            _isUpperNEntryMode = value;
            if (value) { _isLiveConditionEntryMode = false; OnPropertyChanged(nameof(IsLiveConditionEntryMode)); }
            OnPropertyChanged();
        }
    }

    private bool _isLiveConditionEntryMode;
    public bool IsLiveConditionEntryMode
    {
        get => _isLiveConditionEntryMode;
        set
        {
            _isLiveConditionEntryMode = value;
            if (value) { _isUpperNEntryMode = false; OnPropertyChanged(nameof(IsUpperNEntryMode)); }
            OnPropertyChanged();
        }
    }

    public string LiveTriggerPctText { get; set; } = "0";
    public string LiveRsi15MinText { get; set; } = "0";
    public string LiveRsi1MaxText { get; set; } = "0";
    public string LiveOneMinBreakPctText { get; set; } = "0";
    public bool UseFifteenFirstH4Scan { get; set; } = true;

    private string _targetProfitPctText = "0";
    public string TargetProfitPctText
    {
        get => _targetProfitPctText;
        set
        {
            if (_targetProfitPctText == value) return;
            _targetProfitPctText = value;
            OnPropertyChanged();
            RecalculateDieForAllRows();
        }
    }

    // ¡∂»∏ ±‚∞£(KST ±‚¡ÿ). ∫ÒøˆµŒ∏È ¿¸√º ±‚∞£¿ª ¡∂»∏/Ω∫ƒµ«’¥œ¥Ÿ.
    private DateTime? _startDate = new DateTime(2025, 1, 1);
    public DateTime? StartDate
    {
        get => _startDate;
        set { _startDate = value; OnPropertyChanged(); }
    }

    private DateTime? _endDate = DateTime.Today;
    public DateTime? EndDate
    {
        get => _endDate;
        set { _endDate = value; OnPropertyChanged(); }
    }

    public ICommand ScanCurrentTabCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand ExtractResultsCommand { get; }
    public ICommand CleanupCacheCommand { get; }

    private CancellationTokenSource? _cts;

    public MainVm()
    {
        ScanCurrentTabCommand = new RelayCommand(async _ => await ScanCurrentTabAsync(), _ => _cts == null);
        CancelCommand = new RelayCommand(_ => Cancel(), _ => _cts != null);
        ExtractResultsCommand = new RelayCommand(_ => OpenResultExtraction());
        CleanupCacheCommand = new RelayCommand(async _ => await CleanupCacheAsync(), _ => _cts == null);
    }

    private void Cancel() => _cts?.Cancel();

    private void OpenResultExtraction()
    {
        var rows = CurrentTabState.Rows.ToList();
        if (rows.Count == 0)
        {
            MessageBox.Show(
                "«ˆ¿Á º±≈√«— ≈«ø° ∞·∞˙∞° æ¯Ω¿¥œ¥Ÿ.\n∞·∞˙∞° ¿÷¥¬ ≈«¿ª º±≈√«œ∞≈≥™ Ω∫ƒµ¿ª ∏’¿˙ Ω««‡«ÿ ¡÷ººø‰.",
                "∞·∞˙√ﬂ√‚",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        Window window = IsLowerMode
            ? new LongResultExtractionWindow(
                rows,
                TargetProfitPct,
                CurrentTabState.Granularity,
                SelectedProductType,
                ScanMode.LowerSell_CloseBuy)
            : new ResultExtractionWindow(
                rows,
                TargetProfitPct,
                CurrentTabState.Granularity,
                SelectedProductType,
                ScanMode.UpperSell_CloseBuy);

        window.Owner = Application.Current.MainWindow;

        window.ShowDialog();
    }

    private UiTabState CurrentTabState => SelectedTabIndex switch
    {
        0 => Tab1m,
        1 => Tab15m,
        2 => Tab1h,
        3 => Tab4h,
        4 => Tab1d,
        _ => Tab1m
    };

    public string CurrentSearchBreakLabel => $"{GetGranularityLabel(CurrentTabState.Granularity)} ∞Àªˆ ¿Ã≈ª √÷º“%:";

    private static string GetGranularityLabel(Granularity granularity) => granularity switch
    {
        Granularity.m1 => "1∫–∫¿",
        Granularity.m15 => "15∫–∫¿",
        Granularity.H1 => "1Ω√∞£∫¿",
        Granularity.H4 => "4Ω√∞£∫¿",
        Granularity.D1 => "¿œ∫¿",
        _ => granularity.ToString()
    };

    private async Task ScanCurrentTabAsync()
    {
        if (IsLowerMode)
            await ScanCurrentTabLongAsync();
        else
            await ScanCurrentTabShortAsync();
    }
    private async Task ScanCurrentTabShortAsync()
    {
        if (_cts != null) return;

        int bbPeriod = TryParseInt(BbPeriodText, 20, min: 5, max: 200);
        decimal bbK = TryParseDecimal(BbKText, 2m, min: 0.5m, max: 10m);
        int symbolLimit = TryParseInt(SymbolLimitText, 0, min: 0, max: 999999);
        decimal minBandBreakPct = TryParseDecimal(MinBandBreakPctText, 0m, min: -10000m, max: 10000m);
        decimal upperEntryPct = TryParseDecimal(UpperEntryPctText, 15m, min: 0m, max: 10000m);
        decimal targetProfitPct = TargetProfitPct;
        decimal liveTriggerPct = TryParseDecimal(LiveTriggerPctText, 15m, min: 0m, max: 10000m);
        decimal liveOneMinBreakPct = TryParseDecimal(LiveOneMinBreakPctText, 0m, min: 0m, max: 10000m);
        decimal liveRsi15Min = TryParseDecimal(LiveRsi15MinText, 85m, min: 0m, max: 100m);
        decimal liveRsi1Max = TryParseDecimal(LiveRsi1MaxText, 70m, min: 0m, max: 100m);
        bool useLiveConditionEntry = IsLiveConditionEntryMode;
        bool useFifteenFirstH4Scan = UseFifteenFirstH4Scan;

        DateTime? startUtc = StartDate.HasValue ? StartDate.Value.Date.AddHours(-9) : null;
        DateTime? endUtcExclusive = EndDate.HasValue ? EndDate.Value.Date.AddDays(1).AddHours(-9) : null;
        DateTime? requestedStartUtc = startUtc;
        DateTime? requestedEndUtcExclusive = endUtcExclusive;

        if (startUtc.HasValue && endUtcExclusive.HasValue && startUtc.Value >= endUtcExclusive.Value)
        {
            StatusText = "ø¿∑˘: Ω√¿€¿œ¿Ã ¡æ∑·¿œ∫∏¥Ÿ ∫¸∏£∞≈≥™ ∞∞æ∆æﬂ «’¥œ¥Ÿ.";
            return;
        }

        string rangeText = GetRangeText(StartDate, EndDate);

        var mode = ScanMode.UpperSell_CloseBuy;

        var tab = CurrentTabState;
        tab.Rows.Clear();
        RaiseCanExecChanged();

        _cts = new CancellationTokenSource();
        RaiseCanExecChanged();
        var ct = _cts.Token;

        try
        {
            StatusText = $"¡æ∏Ò ∏Ò∑œ ∫“∑Øø¿¥¬ ¡ﬂ... ({SelectedProductType})";

            using var api = new BinanceApi();
            var symbols = await api.GetAllSymbolsAsync(SelectedProductType, ct);

            if (symbolLimit > 0 && symbols.Count > symbolLimit)
                symbols = symbols.Take(symbolLimit).ToList();

            int maxCandlesPerSymbol = tab.Granularity switch
            {
                Granularity.m1 => 120_000,
                Granularity.m15 => 200_000,
                Granularity.H1 => 250_000,
                Granularity.H4 => 300_000,
                Granularity.D1 => 300_000,
                _ => 200_000
            };

            string? scanCacheKey = null;
            ScanResultCacheFile? scanResultCache = null;
            var cachedScanRows = new List<ScanResultRow>();
            var cachedScanRanges = new List<CachedScanRange>();
            var cachedCompletedSymbols = new HashSet<string>(StringComparer.Ordinal);
            var cachedSymbolLatestCandleUtc = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            CachedScanRange? scannedCoverage = null;
            bool scanResultCacheEnabled = requestedStartUtc.HasValue && requestedEndUtcExclusive.HasValue;

            if (scanResultCacheEnabled)
            {
                scanCacheKey = BuildScanResultCacheKey(
                    SelectedProductType,
                    tab.Granularity,
                    mode,
                    bbPeriod,
                    bbK,
                    symbolLimit,
                    minBandBreakPct,
                    upperEntryPct,
                    targetProfitPct,
                    useLiveConditionEntry,
                    useFifteenFirstH4Scan,
                    liveTriggerPct,
                    liveOneMinBreakPct,
                    liveRsi15Min,
                    liveRsi1Max,
                    symbols);

                scanResultCache = await LoadScanResultCacheAsync(scanCacheKey, ct);
                if (scanResultCache is null)
                {
                    string legacyScanCacheKey = BuildLegacyScanResultCacheKey(
                        SelectedProductType,
                        tab.Granularity,
                        mode,
                        bbPeriod,
                        bbK,
                        symbolLimit,
                        minBandBreakPct,
                        upperEntryPct,
                        targetProfitPct,
                        useLiveConditionEntry,
                        useFifteenFirstH4Scan,
                        liveTriggerPct,
                        liveOneMinBreakPct,
                        liveRsi15Min,
                        liveRsi1Max,
                        symbols);
                    scanResultCache = await LoadScanResultCacheAsync(legacyScanCacheKey, ct);
                }
                if (scanResultCache is not null)
                {
                    cachedScanRows = scanResultCache.Rows ?? new List<ScanResultRow>();
                    cachedScanRanges = MergeScanRanges(scanResultCache.Ranges ?? new List<CachedScanRange>());
                    cachedCompletedSymbols = new HashSet<string>(
                        scanResultCache.CompletedSymbols ?? new List<string>(),
                        StringComparer.Ordinal);
                    cachedSymbolLatestCandleUtc = new Dictionary<string, DateTime>(
                        scanResultCache.SymbolLatestCandleUtc ?? new Dictionary<string, DateTime>(),
                        StringComparer.Ordinal);

                    ApplyRecentScanCacheFreshness(
                        requestedEndUtcExclusive!.Value,
                        ref cachedScanRows,
                        ref cachedScanRanges,
                        ref cachedCompletedSymbols,
                        ref cachedSymbolLatestCandleUtc);

                    PruneIncompleteCompletedSymbols(
                        requestedEndUtcExclusive.Value,
                        tab.Granularity,
                        cachedCompletedSymbols,
                        cachedSymbolLatestCandleUtc);
                }

                var missingRanges = GetMissingScanRanges(
                    requestedStartUtc!.Value,
                    requestedEndUtcExclusive!.Value,
                    cachedScanRanges);

                if (missingRanges.Count == 0)
                {
                    var cachedDisplayRows = FilterSortRankScanRows(
                        cachedScanRows,
                        requestedStartUtc.Value,
                        requestedEndUtcExclusive.Value);

                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        tab.Rows.Clear();

                        foreach (var r in cachedDisplayRows)
                            tab.Rows.Add(r);

                        StatusText = $"øœ∑·: {cachedDisplayRows.Count}∞« (Ω∫ƒµ ƒ≥Ω√)";
                        RaiseCanExecChanged();
                    });

                    return;
                }

                if (missingRanges.Count == 1)
                {
                    var missing = missingRanges[0];
                    TimeSpan overlap = GetGranularityDuration(tab.Granularity);
                    startUtc = MaxUtc(requestedStartUtc.Value, missing.StartUtc - overlap);
                    endUtcExclusive = missing.EndUtcExclusive;
                    scannedCoverage = new CachedScanRange { StartUtc = startUtc.Value, EndUtcExclusive = endUtcExclusive.Value };
                    rangeText = $"{startUtc.Value.AddHours(9):yyyy-MM-dd HH:mm}~{endUtcExclusive.Value.AddHours(9):yyyy-MM-dd HH:mm} √ﬂ∞°";
                }
                else
                {
                    // If the requested range has holes on both sides, scan the whole request once.
                    startUtc = requestedStartUtc.Value;
                    endUtcExclusive = requestedEndUtcExclusive.Value;
                    scannedCoverage = new CachedScanRange { StartUtc = startUtc.Value, EndUtcExclusive = endUtcExclusive.Value };
                }

                if (scannedCoverage is not null && cachedCompletedSymbols.Count >= symbols.Count)
                    cachedCompletedSymbols.Clear();
            }

            StatusText = $"Ω∫ƒµ Ω√¿€: {symbols.Count}∞≥ ¡æ∏Ò, {tab.Granularity}, mode={mode}, √÷º“¿Ã≈ª={minBandBreakPct}%, Upper¡¯¿‘={upperEntryPct}%, 15mFirst={useFifteenFirstH4Scan}, ±‚∞£={rangeText}";

            int maxConcurrency = 2;
            using var gate = new SemaphoreSlim(maxConcurrency);

            var results = new List<ScanResultRow>(symbols.Count * 3);
            object scanProgressCacheStateLock = new();
            var incrementalRows = MergeScanRows(cachedScanRows, Enumerable.Empty<ScanResultRow>());
            var incrementalCompletedSymbols = new HashSet<string>(cachedCompletedSymbols, StringComparer.Ordinal);
            var incrementalSymbolLatestCandleUtc = new Dictionary<string, DateTime>(cachedSymbolLatestCandleUtc, StringComparer.Ordinal);
            var pendingSymbols = scanResultCacheEnabled
                ? symbols.Where(s => !incrementalCompletedSymbols.Contains(s)).ToList()
                : symbols;
            int done = 0;
            int skipped = symbols.Count - pendingSymbols.Count;

            if (skipped > 0)
                StatusText = $"¿ÃæÓ«œ±‚: øœ∑·µ» ¡æ∏Ò {skipped}∞≥ ∞«≥ ∂‹, ≥≤¿∫ ¡æ∏Ò {pendingSymbols.Count}∞≥";

            async Task SaveIncrementalScanProgressAsync(string completedSymbol, IReadOnlyList<ScanResultRow> symbolRows, DateTime? latestCandleUtc)
            {
                if (!scanResultCacheEnabled ||
                    scanCacheKey is null ||
                    requestedStartUtc is null ||
                    requestedEndUtcExclusive is null)
                    return;

                ScanResultCacheFile snapshot;
                lock (scanProgressCacheStateLock)
                {
                    incrementalRows = MergeScanRows(incrementalRows, symbolRows);
                    if (latestCandleUtc.HasValue)
                    {
                        incrementalSymbolLatestCandleUtc[completedSymbol] = latestCandleUtc.Value;
                        if (IsSymbolCandleCoverageComplete(latestCandleUtc.Value, requestedEndUtcExclusive.Value, tab.Granularity))
                            incrementalCompletedSymbols.Add(completedSymbol);
                        else
                            incrementalCompletedSymbols.Remove(completedSymbol);
                    }
                    else
                    {
                        incrementalCompletedSymbols.Remove(completedSymbol);
                    }

                    var ranges = new List<CachedScanRange>(cachedScanRanges);
                    if (incrementalCompletedSymbols.Count >= symbols.Count)
                    {
                        ranges.Add(scannedCoverage ?? new CachedScanRange
                        {
                            StartUtc = requestedStartUtc.Value,
                            EndUtcExclusive = requestedEndUtcExclusive.Value
                        });
                    }

                    snapshot = new ScanResultCacheFile
                    {
                        Key = scanCacheKey,
                        Ranges = MergeScanRanges(ranges),
                        CompletedSymbols = incrementalCompletedSymbols
                            .OrderBy(s => s, StringComparer.Ordinal)
                            .ToList(),
                        SymbolLatestCandleUtc = incrementalSymbolLatestCandleUtc
                            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal),
                        Rows = incrementalRows
                    };
                }

                await SaveScanResultCacheAsync(snapshot, CancellationToken.None);
            }

            var tasks = pendingSymbols.Select(async sym =>
            {
                await gate.WaitAsync(ct);

                var localRowsForCache = new List<ScanResultRow>();
                DateTime? latestCandleUtc = null;
                bool failed = false;

                try
                {
                    var candles = await GetCandlesMaxCachedAsync(
                        api,
                        SelectedProductType,
                        sym,
                        tab.Granularity,
                        maxCandlesPerSymbol,
                        ct);

                    latestCandleUtc = candles.Count > 0 ? candles[^1].TimeUtc : null;
                    if (candles.Count < bbPeriod) return;

                    var indexByTime = new Dictionary<DateTime, int>(candles.Count);
                    for (int i = 0; i < candles.Count; i++)
                        indexByTime[candles[i].TimeUtc] = i;

                    var bb = Bollinger.Compute(candles, bbPeriod, bbK);
                    if (bb.Count == 0) return;

                    var bbIndexByTime = new Dictionary<DateTime, int>(bb.Count);
                    for (int i = 0; i < bb.Count; i++)
                        bbIndexByTime[bb[i].TimeUtc] = i;

                    var candidates = new List<(decimal ret, decimal bandBreakPct, BollingerPoint p)>(128);
                    var fifteenFirstByH4Time = new Dictionary<DateTime, FifteenFirstH4Candidate>();

                    if (useFifteenFirstH4Scan &&
                        tab.Granularity == Granularity.H4)
                    {
                        var fifteenFirst = await FindH4CandidatesByFifteenFirstAsync(
                            api,
                            SelectedProductType,
                            sym,
                            candles,
                            bb,
                            indexByTime,
                            startUtc,
                            endUtcExclusive,
                            bbPeriod,
                            bbK,
                            liveTriggerPct,
                            mode,
                            ct);

                        foreach (var item in fifteenFirst)
                        {
                            candidates.Add((item.Ret, item.H4BandBreakPct, item.H4Bollinger));
                            fifteenFirstByH4Time[item.H4TimeUtc] = item;
                        }
                    }
                    else
                    {
                        foreach (var p in bb)
                        {
                            if (!indexByTime.TryGetValue(p.TimeUtc, out int candleIndex))
                                continue;

                            if (startUtc.HasValue && p.TimeUtc < startUtc.Value)
                                continue;

                            if (endUtcExclusive.HasValue && p.TimeUtc >= endUtcExclusive.Value)
                                continue;

                            if (mode == ScanMode.UpperSell_CloseBuy)
                            {
                                decimal upper = p.Upper;
                                if (upper <= 0m) continue;

                                decimal close = p.Close;
                                decimal high = candles[candleIndex].High;

                                decimal closeBreakPct = (close - upper) / upper * 100m;
                                decimal highBreakPct = (high - upper) / upper * 100m;
                                decimal bandBreakPct = Math.Max(closeBreakPct, highBreakPct);
                                decimal ret = -bandBreakPct / 100m;

                                if (PassSearchBandBreakFilter(ret, bandBreakPct, minBandBreakPct))
                                    candidates.Add((ret, bandBreakPct, p));
                            }
                            else
                            {
                                decimal lower = p.Lower;
                                if (lower <= 0m) continue;

                                decimal close = p.Close;

                                decimal ret = (close - lower) / lower;
                                decimal bandBreakPct = (lower - close) / lower * 100m;

                                if (PassSearchBandBreakFilter(ret, bandBreakPct, minBandBreakPct))
                                    candidates.Add((ret, bandBreakPct, p));
                            }
                        }
                    }

                    if (candidates.Count == 0) return;

                    candidates.Sort((a, b) => b.bandBreakPct.CompareTo(a.bandBreakPct));
                    int take = candidates.Count;

                    var localRows = new List<ScanResultRow>(take);

                    for (int i = 0; i < take; i++)
                    {
                        var (ret, bandBreakPct, p) = candidates[i];

                        if (!indexByTime.TryGetValue(p.TimeUtc, out int idx))
                            continue;

                        var refCandle = candles[idx];

                        decimal openAtWorst = refCandle.Open;
                        decimal closeAtWorst = refCandle.Close;
                        decimal midOc = (openAtWorst + closeAtWorst) / 2m;
                        decimal? fifteenMinBandBreakPct = null;
                        decimal? oneMinBandBreakPctAtFifteenMinBreak = null;
                        decimal? oneMinRsiMinAtFifteenMinBreak = null;
                        decimal? fifteenMinRsiAtBreak = null;
                        decimal? fifteenMinPrevRsiAtBreak = null;
                        LiveEntrySignal? liveEntrySignal = null;

                        if (tab.Granularity == Granularity.H4)
                        {
                            if (fifteenFirstByH4Time.TryGetValue(p.TimeUtc, out var fifteenFirstInfo))
                            {
                                fifteenMinBandBreakPct = fifteenFirstInfo.FifteenMinBandBreakPct;
                                oneMinBandBreakPctAtFifteenMinBreak = fifteenFirstInfo.OneMinBandBreakPct;
                                oneMinRsiMinAtFifteenMinBreak = fifteenFirstInfo.OneMinRsiMin;
                                fifteenMinRsiAtBreak = fifteenFirstInfo.FifteenMinRsi;
                                fifteenMinPrevRsiAtBreak = fifteenFirstInfo.FifteenMinPrevRsi;
                            }
                            else
                            {
                                var fifteenMinBreak = await GetMax15mBandBreakWithOneMinRsiAsync(
                                    api,
                                    SelectedProductType,
                                    sym,
                                    p.TimeUtc,
                                    bbPeriod,
                                    bbK,
                                    mode,
                                    ct);

                                fifteenMinBandBreakPct = fifteenMinBreak.BandBreakPct;
                                oneMinBandBreakPctAtFifteenMinBreak = fifteenMinBreak.OneMinBandBreakPct;
                                oneMinRsiMinAtFifteenMinBreak = fifteenMinBreak.OneMinRsiMin;
                                fifteenMinRsiAtBreak = fifteenMinBreak.FifteenMinRsi;
                                fifteenMinPrevRsiAtBreak = fifteenMinBreak.FifteenMinPrevRsi;
                            }

                            if (useLiveConditionEntry)
                            {
                                liveEntrySignal = await FindLiveShortEntrySignalAsync(
                                    api,
                                    SelectedProductType,
                                    sym,
                                    p.TimeUtc,
                                    bbPeriod,
                                    bbK,
                                    liveTriggerPct,
                                    liveOneMinBreakPct,
                                    liveRsi15Min,
                                    liveRsi1Max,
                                    targetProfitPct,
                                    mode,
                                    ct);

                                if (liveEntrySignal == null)
                                    continue;
                            }
                        }

                        decimal? nextOpen = null;
                        decimal? nextClose = null;

                        int nextCandleIndex = idx + 1;
                        if (nextCandleIndex < candles.Count)
                        {
                            nextOpen = candles[nextCandleIndex].Open;
                            nextClose = candles[nextCandleIndex].Close;
                        }

                        decimal worstHigh = refCandle.High;
                        decimal highDiv10Target = worstHigh / 10m;

                        int? candlesToHighDiv10 = null;
                        decimal? maxHighAboveWorstHigh = null;
                        int? candlesToBelowWorstOpen = null;

                        int? candlesToBelowLowerBand = null;
                        decimal? lowAtBelowLowerBand = null;
                        decimal? entryPriceUpperNPct = null;
                        int? candlesToReEnterUpper = null;
                        decimal? tpLowAtReEnter = null;
                        decimal? profitPctAtReEnterLow = null;
                        decimal? maePctAtUpperNEntry = null;
                        decimal? maxHighForUpperNMae = null;
                        bool? targetTpDie = null;
                        bool? targetTpOk = null;
                        decimal? targetTpMaePct = null;
                        decimal? maxHighForTargetTp = null;

                        if (mode == ScanMode.UpperSell_CloseBuy && p.Upper > 0m)
                        {
                            entryPriceUpperNPct = liveEntrySignal?.EntryPrice ?? p.Upper * (1m + upperEntryPct / 100m);
                            maxHighForUpperNMae = liveEntrySignal?.MaxHighAfterEntryInWindow ?? refCandle.High;
                            maxHighForTargetTp = liveEntrySignal?.MaxHighAfterEntryInWindow ?? refCandle.High;
                            targetTpDie = liveEntrySignal?.TargetTpDie;
                            targetTpOk = liveEntrySignal?.TargetTpOk;
                            targetTpMaePct = liveEntrySignal?.TargetTpMaePct;

                            if (targetProfitPct > 0m && entryPriceUpperNPct.Value > 0m)
                            {
                                decimal diePrice = GetShortSeed50Leverage10DiePrice(entryPriceUpperNPct.Value);
                                if (!targetTpDie.HasValue && !targetTpOk.HasValue && maxHighForTargetTp >= diePrice)
                                {
                                    targetTpDie = true;
                                    targetTpOk = false;
                                    targetTpMaePct = CalcShortMaePct(entryPriceUpperNPct.Value, maxHighForTargetTp);
                                }
                            }
                        }

                        for (int j = idx + 1; j < candles.Count; j++)
                        {
                            var future = candles[j];
                            int candleCount = j - idx;

                            if (mode == ScanMode.UpperSell_CloseBuy &&
                                targetProfitPct > 0m &&
                                entryPriceUpperNPct.HasValue &&
                                entryPriceUpperNPct.Value > 0m &&
                                !targetTpDie.HasValue &&
                                !targetTpOk.HasValue)
                            {
                                if (!maxHighForTargetTp.HasValue || future.High > maxHighForTargetTp.Value)
                                    maxHighForTargetTp = future.High;

                                decimal targetTpPrice = GetShortTargetTpPrice(entryPriceUpperNPct.Value, targetProfitPct);
                                decimal diePrice = GetShortSeed50Leverage10DiePrice(entryPriceUpperNPct.Value);

                                // If both happen in one candle, the intrabar order is unknown, so use the safer death-first rule.
                                if (future.High >= diePrice)
                                {
                                    targetTpDie = true;
                                    targetTpOk = false;
                                    targetTpMaePct = CalcShortMaePct(entryPriceUpperNPct.Value, maxHighForTargetTp);
                                }
                                else if (future.Low <= targetTpPrice)
                                {
                                    targetTpDie = false;
                                    targetTpOk = true;
                                    targetTpMaePct = CalcShortMaePct(entryPriceUpperNPct.Value, maxHighForTargetTp);
                                }
                            }

                            if (!candlesToHighDiv10.HasValue &&
                                highDiv10Target > 0m &&
                                future.Low <= highDiv10Target)
                            {
                                candlesToHighDiv10 = candleCount;
                            }

                            if (future.High > worstHigh)
                            {
                                if (!maxHighAboveWorstHigh.HasValue || future.High > maxHighAboveWorstHigh.Value)
                                    maxHighAboveWorstHigh = future.High;
                            }

                            if (!candlesToBelowWorstOpen.HasValue && future.Low < openAtWorst)
                            {
                                candlesToBelowWorstOpen = candleCount;
                            }

                            // ============================================================
                            // ???µÏã¨ ?òÏ†ï Î∂ÄÎ∂?                            //
                            // Í∏∞Ï°¥:
                            // future.Low < futureBb.Lower
                            //
                            // Î¨∏Ï†ú:
                            // ?¥Í±¥ "?òÎã® Î∞¥Îìú ?ÑÎûòÎ°?Ï∂îÍ? ?¥ÌÉà"??Ï∞æÎäî Î°úÏßÅ?¥Îùº??                            // TACUSDT/PEOPLEUSDTÏ≤òÎüº Î∞îÎ°ú ?§Ïùå Î¥âÏù¥ Î∞¥Îìú ?àÏúºÎ°?Î≥µÍ??¥ÎèÑ 1?????òÏôî??
                            //
                            // ?òÏ†ï:
                            // ??Î™®Îìú?êÏÑú???åÏä§?∏Î¥â??Upper ?ÑÏóê ?àÏóà?ºÎ?Î°?
                            // ?¥ÌõÑ Ï∫îÎì§??CloseÍ∞Ä ?¥Îãπ Ï∫îÎì§ ?úÏ†ê??Upper ?¥ÌïòÎ°??¥Î†§?§Î©¥ ?¨ÏßÑ?ÖÏúºÎ°??êÎã®.
                            //
                            // Î°?Î™®Îìú?êÏÑú???åÏä§?∏Î¥â??Lower ?ÑÎûò???àÏóà?ºÎ?Î°?
                            // ?¥ÌõÑ Ï∫îÎì§??CloseÍ∞Ä ?¥Îãπ Ï∫îÎì§ ?úÏ†ê??Lower ?¥ÏÉÅ?ºÎ°ú ?¨Îùº?§Î©¥ ?¨ÏßÑ?ÖÏúºÎ°??êÎã®.
                            // ============================================================
                            if (!candlesToBelowLowerBand.HasValue &&
                                bbIndexByTime.TryGetValue(future.TimeUtc, out int futureBbIdx))
                            {
                                var futureBb = bb[futureBbIdx];

                                if (mode == ScanMode.UpperSell_CloseBuy)
                                {
                                    if (futureBb.Upper > 0m && future.Close <= futureBb.Upper)
                                    {
                                        candlesToBelowLowerBand = candleCount;
                                        lowAtBelowLowerBand = future.Close;
                                    }
                                }
                                else
                                {
                                    if (futureBb.Lower > 0m && future.Close >= futureBb.Lower)
                                    {
                                        candlesToBelowLowerBand = candleCount;
                                        lowAtBelowLowerBand = future.Close;
                                    }
                                }
                            }

                            // Upper + N% entry simulation.
                            if (mode == ScanMode.UpperSell_CloseBuy &&
                                entryPriceUpperNPct.HasValue &&
                                !candlesToReEnterUpper.HasValue &&
                                bbIndexByTime.TryGetValue(future.TimeUtc, out int upperNFutureBbIdx))
                            {
                                if (!maxHighForUpperNMae.HasValue || future.High > maxHighForUpperNMae.Value)
                                    maxHighForUpperNMae = future.High;

                                var upperNFutureBb = bb[upperNFutureBbIdx];

                                if (upperNFutureBb.Upper > 0m && future.Close <= upperNFutureBb.Upper)
                                {
                                    candlesToReEnterUpper = candleCount;
                                    tpLowAtReEnter = future.Low;

                                    if (entryPriceUpperNPct.Value > 0m)
                                    {
                                        maePctAtUpperNEntry = CalcShortMaePct(entryPriceUpperNPct.Value, maxHighForUpperNMae);

                                        profitPctAtReEnterLow =
                                            (entryPriceUpperNPct.Value - tpLowAtReEnter.Value)
                                            / entryPriceUpperNPct.Value
                                            * 100m;
                                    }
                                }
                            }
                        }

                        if (!maePctAtUpperNEntry.HasValue && entryPriceUpperNPct.HasValue)
                            maePctAtUpperNEntry = CalcShortMaePct(entryPriceUpperNPct.Value, maxHighForUpperNMae);

                        int? daysToBreak = null;
                        int next = idx + 1;

                        if (next < candles.Count)
                        {
                            int foundIndex = -1;

                            if (mode == ScanMode.UpperSell_CloseBuy)
                            {
                                for (int j = next; j < candles.Count; j++)
                                {
                                    if (candles[j].Low < midOc)
                                    {
                                        foundIndex = j;
                                        break;
                                    }
                                }
                            }
                            else
                            {
                                for (int j = next; j < candles.Count; j++)
                                {
                                    if (candles[j].High > midOc)
                                    {
                                        foundIndex = j;
                                        break;
                                    }
                                }
                            }

                            if (foundIndex >= 0)
                            {
                                var dt = candles[foundIndex].TimeUtc - p.TimeUtc;
                                var days = (int)Math.Ceiling(dt.TotalDays);
                                if (days < 1) days = 1;
                                daysToBreak = days;
                            }
                        }

                        int? daysToHitMinus5FromMinus10Entry = null;

                        if (mode == ScanMode.UpperSell_CloseBuy)
                        {
                            decimal worstPct = ret * 100m;

                            if (worstPct < -10m && daysToBreak.HasValue && daysToBreak.Value > 0)
                            {
                                if (bbIndexByTime.TryGetValue(p.TimeUtc, out int bbIdx))
                                {
                                    var entryUpper = bb[bbIdx].Upper;

                                    if (entryUpper > 0m)
                                    {
                                        decimal entryPrice = entryUpper * (1m - 0.10m);
                                        decimal targetPrice = entryPrice * (1m - 0.05m);

                                        DateTime endTime = p.TimeUtc.AddDays(daysToBreak.Value);
                                        int endIdx = candles.Count - 1;

                                        for (int j = idx + 1; j < candles.Count; j++)
                                        {
                                            if (candles[j].TimeUtc >= endTime)
                                            {
                                                endIdx = j;
                                                break;
                                            }
                                        }

                                        int found = -1;

                                        for (int j = idx + 1; j <= endIdx && j < candles.Count; j++)
                                        {
                                            if (candles[j].Low <= targetPrice)
                                            {
                                                found = j;
                                                break;
                                            }
                                        }

                                        if (found >= 0)
                                        {
                                            var dt = candles[found].TimeUtc - p.TimeUtc;
                                            var days = (int)Math.Ceiling(dt.TotalDays);
                                            if (days < 1) days = 1;
                                            daysToHitMinus5FromMinus10Entry = days;
                                        }
                                    }
                                }
                            }
                        }

                        localRows.Add(new ScanResultRow
                        {
                            RankInSymbol = i + 1,
                            Symbol = sym,
                            ProductType = SelectedProductType.ToString(),
                            Granularity = tab.Granularity.ToString(),

                            WorstReturnPct = ret * 100m,
                            BandBreakPct = bandBreakPct,
                            FifteenMinBandBreakPct = fifteenMinBandBreakPct,
                            FifteenMinRsiAtBreak = fifteenMinRsiAtBreak,
                            FifteenMinPrevRsiAtBreak = fifteenMinPrevRsiAtBreak,
                            OneMinBandBreakPctAtFifteenMinBreak = oneMinBandBreakPctAtFifteenMinBreak,
                            OneMinRsiMinAtFifteenMinBreak = oneMinRsiMinAtFifteenMinBreak,
                            EntrySignalTimeUtc = liveEntrySignal?.TimeUtc,
                            EntrySignalTimeKst = liveEntrySignal?.TimeUtc.AddHours(9),
                            EntrySignalPrice = liveEntrySignal?.EntryPrice,
                            EntrySignalFifteenMinBandBreakPct = liveEntrySignal?.FifteenMinBandBreakPct,
                            EntrySignalOneMinBandBreakPct = liveEntrySignal?.OneMinBandBreakPct,
                            EntrySignalOneMinRsi = liveEntrySignal?.OneMinRsi,
                            EntrySignalFifteenMinRsi = liveEntrySignal?.FifteenMinRsi,
                            EntrySignalFifteenMinPrevRsi = liveEntrySignal?.FifteenMinPrevRsi,
                            MaePctAtUpperNEntry = maePctAtUpperNEntry,
                            TargetTpMaePct = targetTpMaePct,
                            Die = GetDieText(maePctAtUpperNEntry, targetTpDie, targetProfitPct),
                            TargetTpOk = GetTargetTpOkText(maePctAtUpperNEntry, profitPctAtReEnterLow, targetTpOk, targetProfitPct),

                            WorstTimeUtc = p.TimeUtc,
                            WorstTimeKst = p.TimeUtc.AddHours(9),

                            OpenAtWorst = openAtWorst,
                            CloseAtWorst = closeAtWorst,

                            NextOpen = nextOpen,
                            NextClose = nextClose,

                            CandlesToHighDiv10 = candlesToHighDiv10,
                            MaxHighAboveWorstHigh = maxHighAboveWorstHigh,
                            CandlesToBelowWorstOpen = candlesToBelowWorstOpen,

                            // ??Í∏∞Ï°¥ ?çÏÑ±Î™?Í∑∏Î?Î°??¨Ïö©
                            // UI?êÏÑú??Í∞Ä?•ÌïòÎ©?Cnt ReEnterBand / Close@ReEnterBand Î°??¥Î¶Ñ Î∞îÍæ∏??Í±?Ï∂îÏ≤ú
                            CandlesToBelowLowerBand = candlesToBelowLowerBand,
                            LowAtBelowLowerBand = lowAtBelowLowerBand,

                            // ??Ï∂îÍ?: Upper + N% ??ÏßÑÏûÖ ?úÎ??àÏù¥??Í≤∞Í≥º
                            EntryPriceUpperNPct = entryPriceUpperNPct,
                            CandlesToReEnterUpper = candlesToReEnterUpper,
                            TpLowAtReEnter = tpLowAtReEnter,
                            ProfitPctAtReEnterLow = profitPctAtReEnterLow,

                            MidOcAtWorst = midOc,
                            DaysToBreak = daysToBreak,

                            DaysToHitMinus5PctFromMinus10Entry = daysToHitMinus5FromMinus10Entry,

                            Close = p.Close,
                            Upper = p.Upper,
                            Lower = p.Lower,
                            Middle = p.Middle
                        });
                    }

                    if (localRows.Count > 0)
                    {
                        localRowsForCache = localRows;
                        lock (results) results.AddRange(localRows);
                    }
                }
                catch (OperationCanceledException)
                {
                    failed = true;
                    throw;
                }
                catch
                {
                    failed = true;
                }
                finally
                {
                    if (!failed)
                        await SaveIncrementalScanProgressAsync(sym, localRowsForCache, latestCandleUtc);

                    gate.Release();

                    int now = Interlocked.Increment(ref done);

                    if (now % 5 == 0)
                    {
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            StatusText = skipped > 0
                                ? $"¡¯«‡¡ﬂ... {now}/{pendingSymbols.Count} (¿ÃæÓ«œ±‚ {skipped}∞≥ ∞«≥ ∂‹, {rangeText})"
                                : $"¡¯«‡¡ﬂ... {now}/{symbols.Count} ({rangeText})";
                        });
                    }
                }
            }).ToList();

            await Task.WhenAll(tasks);

            results.Sort((a, b) =>
            {
                int c = b.BandBreakPct.CompareTo(a.BandBreakPct);
                if (c != 0) return c;

                c = string.Compare(a.Symbol, b.Symbol, StringComparison.Ordinal);
                if (c != 0) return c;

                return a.WorstTimeUtc.CompareTo(b.WorstTimeUtc);
            });

            for (int i = 0; i < results.Count; i++)
                results[i].RankInSymbol = i + 1;

            var displayResults = results;
            if (scanResultCacheEnabled &&
                scanCacheKey is not null &&
                requestedStartUtc.HasValue &&
                requestedEndUtcExclusive.HasValue)
            {
                var mergedRows = MergeScanRows(cachedScanRows, results);
                var mergedRanges = new List<CachedScanRange>(cachedScanRanges);

                if (incrementalCompletedSymbols.Count >= symbols.Count)
                {
                    if (scannedCoverage is not null)
                        mergedRanges.Add(scannedCoverage);
                    else
                        mergedRanges.Add(new CachedScanRange { StartUtc = requestedStartUtc.Value, EndUtcExclusive = requestedEndUtcExclusive.Value });
                }

                mergedRanges = MergeScanRanges(mergedRanges);

                var cacheToSave = new ScanResultCacheFile
                {
                    Key = scanCacheKey,
                    Ranges = mergedRanges,
                    CompletedSymbols = incrementalCompletedSymbols
                        .OrderBy(s => s, StringComparer.Ordinal)
                        .ToList(),
                    SymbolLatestCandleUtc = incrementalSymbolLatestCandleUtc
                        .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                        .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal),
                    Rows = mergedRows
                };

                await SaveScanResultCacheAsync(cacheToSave, ct);

                displayResults = FilterSortRankScanRows(
                    mergedRows,
                    requestedStartUtc.Value,
                    requestedEndUtcExclusive.Value);
            }

            Application.Current.Dispatcher.Invoke(() =>
            {
                tab.Rows.Clear();

                foreach (var r in displayResults)
                    tab.Rows.Add(r);

                StatusText = scanResultCacheEnabled
                    ? $"øœ∑·: {displayResults.Count}∞« (√ﬂ∞° Ω∫ƒµ {results.Count}∞«)"
                    : $"øœ∑·: {displayResults.Count}∞«";
                RaiseCanExecChanged();
            });
        }
        catch (OperationCanceledException)
        {
            StatusText = "√Îº“µ ";
        }
        catch (Exception ex)
        {
            StatusText = $"ø¿∑˘: {ex.Message}";
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            RaiseCanExecChanged();
        }
    }

    private async Task ScanCurrentTabLongAsync()
    {
        if (_cts != null) return;

        int bbPeriod = TryParseInt(BbPeriodText, 20, min: 5, max: 200);
        decimal bbK = TryParseDecimal(BbKText, 2m, min: 0.5m, max: 10m);
        int symbolLimit = TryParseInt(SymbolLimitText, 0, min: 0, max: 999999);
        decimal minBandBreakPct = TryParseDecimal(MinBandBreakPctText, 0m, min: -10000m, max: 10000m);
        decimal upperEntryPct = TryParseDecimal(UpperEntryPctText, 15m, min: 0m, max: 10000m);
        decimal targetProfitPct = TargetProfitPct;
        decimal liveTriggerPct = TryParseDecimal(LiveTriggerPctText, 15m, min: 0m, max: 10000m);
        decimal liveOneMinBreakPct = TryParseDecimal(LiveOneMinBreakPctText, 0m, min: 0m, max: 10000m);
        decimal liveRsi15Min = TryParseDecimal(LiveRsi15MinText, 85m, min: 0m, max: 100m);
        decimal liveRsi1Max = TryParseDecimal(LiveRsi1MaxText, 70m, min: 0m, max: 100m);
        bool useLiveConditionEntry = IsLiveConditionEntryMode;
        bool useFifteenFirstH4Scan = UseFifteenFirstH4Scan;

        DateTime? startUtc = StartDate.HasValue ? StartDate.Value.Date.AddHours(-9) : null;
        DateTime? endUtcExclusive = EndDate.HasValue ? EndDate.Value.Date.AddDays(1).AddHours(-9) : null;
        DateTime? requestedStartUtc = startUtc;
        DateTime? requestedEndUtcExclusive = endUtcExclusive;

        if (startUtc.HasValue && endUtcExclusive.HasValue && startUtc.Value >= endUtcExclusive.Value)
        {
            StatusText = "ø¿∑˘: Ω√¿€¿œ¿Ã ¡æ∑·¿œ∫∏¥Ÿ ∫¸∏£∞≈≥™ ∞∞æ∆æﬂ «’¥œ¥Ÿ.";
            return;
        }

        string rangeText = GetRangeText(StartDate, EndDate);

        var mode = ScanMode.LowerSell_CloseBuy;

        var tab = CurrentTabState;
        tab.Rows.Clear();
        RaiseCanExecChanged();

        _cts = new CancellationTokenSource();
        RaiseCanExecChanged();
        var ct = _cts.Token;

        try
        {
            StatusText = $"¡æ∏Ò ∏Ò∑œ ∫“∑Øø¿¥¬ ¡ﬂ... ({SelectedProductType})";

            using var api = new BinanceApi();
            var symbols = await api.GetAllSymbolsAsync(SelectedProductType, ct);

            if (symbolLimit > 0 && symbols.Count > symbolLimit)
                symbols = symbols.Take(symbolLimit).ToList();

            int maxCandlesPerSymbol = tab.Granularity switch
            {
                Granularity.m1 => 120_000,
                Granularity.m15 => 200_000,
                Granularity.H1 => 250_000,
                Granularity.H4 => 300_000,
                Granularity.D1 => 300_000,
                _ => 200_000
            };

            string? scanCacheKey = null;
            ScanResultCacheFile? scanResultCache = null;
            var cachedScanRows = new List<ScanResultRow>();
            var cachedScanRanges = new List<CachedScanRange>();
            var cachedCompletedSymbols = new HashSet<string>(StringComparer.Ordinal);
            var cachedSymbolLatestCandleUtc = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            CachedScanRange? scannedCoverage = null;
            bool scanResultCacheEnabled = requestedStartUtc.HasValue && requestedEndUtcExclusive.HasValue;

            if (scanResultCacheEnabled)
            {
                scanCacheKey = BuildScanResultCacheKey(
                    SelectedProductType,
                    tab.Granularity,
                    mode,
                    bbPeriod,
                    bbK,
                    symbolLimit,
                    minBandBreakPct,
                    upperEntryPct,
                    targetProfitPct,
                    useLiveConditionEntry,
                    useFifteenFirstH4Scan,
                    liveTriggerPct,
                    liveOneMinBreakPct,
                    liveRsi15Min,
                    liveRsi1Max,
                    symbols);

                scanResultCache = await LoadScanResultCacheAsync(scanCacheKey, ct);
                if (scanResultCache is null)
                {
                    string legacyScanCacheKey = BuildLegacyScanResultCacheKey(
                        SelectedProductType,
                        tab.Granularity,
                        mode,
                        bbPeriod,
                        bbK,
                        symbolLimit,
                        minBandBreakPct,
                        upperEntryPct,
                        targetProfitPct,
                        useLiveConditionEntry,
                        useFifteenFirstH4Scan,
                        liveTriggerPct,
                        liveOneMinBreakPct,
                        liveRsi15Min,
                        liveRsi1Max,
                        symbols);
                    scanResultCache = await LoadScanResultCacheAsync(legacyScanCacheKey, ct);
                }
                if (scanResultCache is not null)
                {
                    cachedScanRows = scanResultCache.Rows ?? new List<ScanResultRow>();
                    cachedScanRanges = MergeScanRanges(scanResultCache.Ranges ?? new List<CachedScanRange>());
                    cachedCompletedSymbols = new HashSet<string>(
                        scanResultCache.CompletedSymbols ?? new List<string>(),
                        StringComparer.Ordinal);
                    cachedSymbolLatestCandleUtc = new Dictionary<string, DateTime>(
                        scanResultCache.SymbolLatestCandleUtc ?? new Dictionary<string, DateTime>(),
                        StringComparer.Ordinal);

                    ApplyRecentScanCacheFreshness(
                        requestedEndUtcExclusive!.Value,
                        ref cachedScanRows,
                        ref cachedScanRanges,
                        ref cachedCompletedSymbols,
                        ref cachedSymbolLatestCandleUtc);

                    PruneIncompleteCompletedSymbols(
                        requestedEndUtcExclusive.Value,
                        tab.Granularity,
                        cachedCompletedSymbols,
                        cachedSymbolLatestCandleUtc);
                }

                var missingRanges = GetMissingScanRanges(
                    requestedStartUtc!.Value,
                    requestedEndUtcExclusive!.Value,
                    cachedScanRanges);

                if (missingRanges.Count == 0)
                {
                    var cachedDisplayRows = FilterSortRankScanRows(
                        cachedScanRows,
                        requestedStartUtc.Value,
                        requestedEndUtcExclusive.Value);

                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        tab.Rows.Clear();

                        foreach (var r in cachedDisplayRows)
                            tab.Rows.Add(r);

                        StatusText = $"øœ∑·: {cachedDisplayRows.Count}∞« (Ω∫ƒµ ƒ≥Ω√)";
                        RaiseCanExecChanged();
                    });

                    return;
                }

                if (missingRanges.Count == 1)
                {
                    var missing = missingRanges[0];
                    TimeSpan overlap = GetGranularityDuration(tab.Granularity);
                    startUtc = MaxUtc(requestedStartUtc.Value, missing.StartUtc - overlap);
                    endUtcExclusive = missing.EndUtcExclusive;
                    scannedCoverage = new CachedScanRange { StartUtc = startUtc.Value, EndUtcExclusive = endUtcExclusive.Value };
                    rangeText = $"{startUtc.Value.AddHours(9):yyyy-MM-dd HH:mm}~{endUtcExclusive.Value.AddHours(9):yyyy-MM-dd HH:mm} √ﬂ∞°";
                }
                else
                {
                    // If the requested range has holes on both sides, scan the whole request once.
                    startUtc = requestedStartUtc.Value;
                    endUtcExclusive = requestedEndUtcExclusive.Value;
                    scannedCoverage = new CachedScanRange { StartUtc = startUtc.Value, EndUtcExclusive = endUtcExclusive.Value };
                }

                if (scannedCoverage is not null && cachedCompletedSymbols.Count >= symbols.Count)
                    cachedCompletedSymbols.Clear();
            }

            StatusText = $"Ω∫ƒµ Ω√¿€: {symbols.Count}∞≥ ¡æ∏Ò, {tab.Granularity}, mode={mode}, √÷º“¿Ã≈ª={minBandBreakPct}%, Upper¡¯¿‘={upperEntryPct}%, 15mFirst={useFifteenFirstH4Scan}, ±‚∞£={rangeText}";

            int maxConcurrency = 2;
            using var gate = new SemaphoreSlim(maxConcurrency);

            var results = new List<ScanResultRow>(symbols.Count * 3);
            object scanProgressCacheStateLock = new();
            var incrementalRows = MergeScanRows(cachedScanRows, Enumerable.Empty<ScanResultRow>());
            var incrementalCompletedSymbols = new HashSet<string>(cachedCompletedSymbols, StringComparer.Ordinal);
            var incrementalSymbolLatestCandleUtc = new Dictionary<string, DateTime>(cachedSymbolLatestCandleUtc, StringComparer.Ordinal);
            var pendingSymbols = scanResultCacheEnabled
                ? symbols.Where(s => !incrementalCompletedSymbols.Contains(s)).ToList()
                : symbols;
            int done = 0;
            int skipped = symbols.Count - pendingSymbols.Count;

            if (skipped > 0)
                StatusText = $"¿ÃæÓ«œ±‚: øœ∑·µ» ¡æ∏Ò {skipped}∞≥ ∞«≥ ∂‹, ≥≤¿∫ ¡æ∏Ò {pendingSymbols.Count}∞≥";

            async Task SaveIncrementalScanProgressAsync(string completedSymbol, IReadOnlyList<ScanResultRow> symbolRows, DateTime? latestCandleUtc)
            {
                if (!scanResultCacheEnabled ||
                    scanCacheKey is null ||
                    requestedStartUtc is null ||
                    requestedEndUtcExclusive is null)
                    return;

                ScanResultCacheFile snapshot;
                lock (scanProgressCacheStateLock)
                {
                    incrementalRows = MergeScanRows(incrementalRows, symbolRows);
                    if (latestCandleUtc.HasValue)
                    {
                        incrementalSymbolLatestCandleUtc[completedSymbol] = latestCandleUtc.Value;
                        if (IsSymbolCandleCoverageComplete(latestCandleUtc.Value, requestedEndUtcExclusive.Value, tab.Granularity))
                            incrementalCompletedSymbols.Add(completedSymbol);
                        else
                            incrementalCompletedSymbols.Remove(completedSymbol);
                    }
                    else
                    {
                        incrementalCompletedSymbols.Remove(completedSymbol);
                    }

                    var ranges = new List<CachedScanRange>(cachedScanRanges);
                    if (incrementalCompletedSymbols.Count >= symbols.Count)
                    {
                        ranges.Add(scannedCoverage ?? new CachedScanRange
                        {
                            StartUtc = requestedStartUtc.Value,
                            EndUtcExclusive = requestedEndUtcExclusive.Value
                        });
                    }

                    snapshot = new ScanResultCacheFile
                    {
                        Key = scanCacheKey,
                        Ranges = MergeScanRanges(ranges),
                        CompletedSymbols = incrementalCompletedSymbols
                            .OrderBy(s => s, StringComparer.Ordinal)
                            .ToList(),
                        SymbolLatestCandleUtc = incrementalSymbolLatestCandleUtc
                            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal),
                        Rows = incrementalRows
                    };
                }

                await SaveScanResultCacheAsync(snapshot, CancellationToken.None);
            }

            var tasks = pendingSymbols.Select(async sym =>
            {
                await gate.WaitAsync(ct);

                var localRowsForCache = new List<ScanResultRow>();
                DateTime? latestCandleUtc = null;
                bool failed = false;

                try
                {
                    var candles = await GetCandlesMaxCachedAsync(
                        api,
                        SelectedProductType,
                        sym,
                        tab.Granularity,
                        maxCandlesPerSymbol,
                        ct);

                    latestCandleUtc = candles.Count > 0 ? candles[^1].TimeUtc : null;
                    if (candles.Count < bbPeriod) return;

                    var indexByTime = new Dictionary<DateTime, int>(candles.Count);
                    for (int i = 0; i < candles.Count; i++)
                        indexByTime[candles[i].TimeUtc] = i;

                    var bb = Bollinger.Compute(candles, bbPeriod, bbK);
                    if (bb.Count == 0) return;

                    var bbIndexByTime = new Dictionary<DateTime, int>(bb.Count);
                    for (int i = 0; i < bb.Count; i++)
                        bbIndexByTime[bb[i].TimeUtc] = i;

                    var candidates = new List<(decimal ret, decimal bandBreakPct, BollingerPoint p)>(128);
                    var fifteenFirstByH4Time = new Dictionary<DateTime, FifteenFirstH4Candidate>();

                    if (useFifteenFirstH4Scan &&
                        tab.Granularity == Granularity.H4)
                    {
                        var fifteenFirst = await FindH4CandidatesByFifteenFirstAsync(
                            api,
                            SelectedProductType,
                            sym,
                            candles,
                            bb,
                            indexByTime,
                            startUtc,
                            endUtcExclusive,
                            bbPeriod,
                            bbK,
                            liveTriggerPct,
                            mode,
                            ct);

                        foreach (var item in fifteenFirst)
                        {
                            candidates.Add((item.Ret, item.H4BandBreakPct, item.H4Bollinger));
                            fifteenFirstByH4Time[item.H4TimeUtc] = item;
                        }
                    }
                    else
                    {
                        foreach (var p in bb)
                        {
                            if (!indexByTime.TryGetValue(p.TimeUtc, out int candleIndex))
                                continue;

                            if (startUtc.HasValue && p.TimeUtc < startUtc.Value)
                                continue;

                            if (endUtcExclusive.HasValue && p.TimeUtc >= endUtcExclusive.Value)
                                continue;

                            if (mode == ScanMode.UpperSell_CloseBuy)
                            {
                                decimal upper = p.Upper;
                                if (upper <= 0m) continue;

                                decimal close = p.Close;
                                decimal high = candles[candleIndex].High;

                                decimal closeBreakPct = (close - upper) / upper * 100m;
                                decimal highBreakPct = (high - upper) / upper * 100m;
                                decimal bandBreakPct = Math.Max(closeBreakPct, highBreakPct);
                                decimal ret = -bandBreakPct / 100m;

                                if (PassSearchBandBreakFilter(ret, bandBreakPct, minBandBreakPct))
                                    candidates.Add((ret, bandBreakPct, p));
                            }
                            else
                            {
                                decimal lower = p.Lower;
                                if (lower <= 0m) continue;

                                decimal close = p.Close;

                                decimal ret = (close - lower) / lower;
                                decimal bandBreakPct = (lower - close) / lower * 100m;

                                if (PassSearchBandBreakFilter(ret, bandBreakPct, minBandBreakPct))
                                    candidates.Add((ret, bandBreakPct, p));
                            }
                        }
                    }

                    if (candidates.Count == 0) return;

                    candidates.Sort((a, b) => b.bandBreakPct.CompareTo(a.bandBreakPct));
                    int take = candidates.Count;

                    var localRows = new List<ScanResultRow>(take);

                    for (int i = 0; i < take; i++)
                    {
                        var (ret, bandBreakPct, p) = candidates[i];

                        if (!indexByTime.TryGetValue(p.TimeUtc, out int idx))
                            continue;

                        var refCandle = candles[idx];

                        decimal openAtWorst = refCandle.Open;
                        decimal closeAtWorst = refCandle.Close;
                        decimal midOc = (openAtWorst + closeAtWorst) / 2m;
                        decimal? fifteenMinBandBreakPct = null;
                        decimal? oneMinBandBreakPctAtFifteenMinBreak = null;
                        decimal? oneMinRsiMinAtFifteenMinBreak = null;
                        decimal? fifteenMinRsiAtBreak = null;
                        decimal? fifteenMinPrevRsiAtBreak = null;
                        LiveEntrySignal? liveEntrySignal = null;

                        if (tab.Granularity == Granularity.H4)
                        {
                            if (fifteenFirstByH4Time.TryGetValue(p.TimeUtc, out var fifteenFirstInfo))
                            {
                                fifteenMinBandBreakPct = fifteenFirstInfo.FifteenMinBandBreakPct;
                                oneMinBandBreakPctAtFifteenMinBreak = fifteenFirstInfo.OneMinBandBreakPct;
                                oneMinRsiMinAtFifteenMinBreak = fifteenFirstInfo.OneMinRsiMin;
                                fifteenMinRsiAtBreak = fifteenFirstInfo.FifteenMinRsi;
                                fifteenMinPrevRsiAtBreak = fifteenFirstInfo.FifteenMinPrevRsi;
                            }
                            else
                            {
                                var fifteenMinBreak = await GetMax15mBandBreakWithOneMinRsiAsync(
                                    api,
                                    SelectedProductType,
                                    sym,
                                    p.TimeUtc,
                                    bbPeriod,
                                    bbK,
                                    mode,
                                    ct);

                                fifteenMinBandBreakPct = fifteenMinBreak.BandBreakPct;
                                oneMinBandBreakPctAtFifteenMinBreak = fifteenMinBreak.OneMinBandBreakPct;
                                oneMinRsiMinAtFifteenMinBreak = fifteenMinBreak.OneMinRsiMin;
                                fifteenMinRsiAtBreak = fifteenMinBreak.FifteenMinRsi;
                                fifteenMinPrevRsiAtBreak = fifteenMinBreak.FifteenMinPrevRsi;
                            }

                            if (useLiveConditionEntry)
                            {
                                liveEntrySignal = await FindLiveShortEntrySignalAsync(
                                    api,
                                    SelectedProductType,
                                    sym,
                                    p.TimeUtc,
                                    bbPeriod,
                                    bbK,
                                    liveTriggerPct,
                                    liveOneMinBreakPct,
                                    liveRsi15Min,
                                    liveRsi1Max,
                                    targetProfitPct,
                                    mode,
                                    ct);

                                if (liveEntrySignal == null)
                                    continue;
                            }
                        }

                        decimal? nextOpen = null;
                        decimal? nextClose = null;

                        int nextCandleIndex = idx + 1;
                        if (nextCandleIndex < candles.Count)
                        {
                            nextOpen = candles[nextCandleIndex].Open;
                            nextClose = candles[nextCandleIndex].Close;
                        }

                        decimal worstHigh = refCandle.High;
                        decimal highDiv10Target = worstHigh / 10m;

                        int? candlesToHighDiv10 = null;
                        decimal? maxHighAboveWorstHigh = null;
                        int? candlesToBelowWorstOpen = null;

                        int? candlesToBelowLowerBand = null;
                        decimal? lowAtBelowLowerBand = null;
                        decimal? entryPriceUpperNPct = null;
                        int? candlesToReEnterUpper = null;
                        decimal? tpLowAtReEnter = null;
                        decimal? profitPctAtReEnterLow = null;
                        decimal? maePctAtUpperNEntry = null;
                        decimal? maxHighForUpperNMae = null;
                        bool? targetTpDie = null;
                        bool? targetTpOk = null;
                        decimal? targetTpMaePct = null;
                        decimal? maxHighForTargetTp = null;

                        if (mode == ScanMode.UpperSell_CloseBuy && p.Upper > 0m)
                        {
                            entryPriceUpperNPct = liveEntrySignal?.EntryPrice ?? p.Upper * (1m + upperEntryPct / 100m);
                            maxHighForUpperNMae = liveEntrySignal?.MaxHighAfterEntryInWindow ?? refCandle.High;
                            maxHighForTargetTp = liveEntrySignal?.MaxHighAfterEntryInWindow ?? refCandle.High;
                            targetTpDie = liveEntrySignal?.TargetTpDie;
                            targetTpOk = liveEntrySignal?.TargetTpOk;
                            targetTpMaePct = liveEntrySignal?.TargetTpMaePct;

                            if (targetProfitPct > 0m && entryPriceUpperNPct.Value > 0m)
                            {
                                decimal diePrice = GetShortSeed50Leverage10DiePrice(entryPriceUpperNPct.Value);
                                if (!targetTpDie.HasValue && !targetTpOk.HasValue && maxHighForTargetTp >= diePrice)
                                {
                                    targetTpDie = true;
                                    targetTpOk = false;
                                    targetTpMaePct = CalcShortMaePct(entryPriceUpperNPct.Value, maxHighForTargetTp);
                                }
                            }
                        }

                        for (int j = idx + 1; j < candles.Count; j++)
                        {
                            var future = candles[j];
                            int candleCount = j - idx;

                            if (mode == ScanMode.UpperSell_CloseBuy &&
                                targetProfitPct > 0m &&
                                entryPriceUpperNPct.HasValue &&
                                entryPriceUpperNPct.Value > 0m &&
                                !targetTpDie.HasValue &&
                                !targetTpOk.HasValue)
                            {
                                if (!maxHighForTargetTp.HasValue || future.High > maxHighForTargetTp.Value)
                                    maxHighForTargetTp = future.High;

                                decimal targetTpPrice = GetShortTargetTpPrice(entryPriceUpperNPct.Value, targetProfitPct);
                                decimal diePrice = GetShortSeed50Leverage10DiePrice(entryPriceUpperNPct.Value);

                                // If both happen in one candle, the intrabar order is unknown, so use the safer death-first rule.
                                if (future.High >= diePrice)
                                {
                                    targetTpDie = true;
                                    targetTpOk = false;
                                    targetTpMaePct = CalcShortMaePct(entryPriceUpperNPct.Value, maxHighForTargetTp);
                                }
                                else if (future.Low <= targetTpPrice)
                                {
                                    targetTpDie = false;
                                    targetTpOk = true;
                                    targetTpMaePct = CalcShortMaePct(entryPriceUpperNPct.Value, maxHighForTargetTp);
                                }
                            }

                            if (!candlesToHighDiv10.HasValue &&
                                highDiv10Target > 0m &&
                                future.Low <= highDiv10Target)
                            {
                                candlesToHighDiv10 = candleCount;
                            }

                            if (future.High > worstHigh)
                            {
                                if (!maxHighAboveWorstHigh.HasValue || future.High > maxHighAboveWorstHigh.Value)
                                    maxHighAboveWorstHigh = future.High;
                            }

                            if (!candlesToBelowWorstOpen.HasValue && future.Low < openAtWorst)
                            {
                                candlesToBelowWorstOpen = candleCount;
                            }

                            // ============================================================
                            // ???µÏã¨ ?òÏ†ï Î∂ÄÎ∂?                            //
                            // Í∏∞Ï°¥:
                            // future.Low < futureBb.Lower
                            //
                            // Î¨∏Ï†ú:
                            // ?¥Í±¥ "?òÎã® Î∞¥Îìú ?ÑÎûòÎ°?Ï∂îÍ? ?¥ÌÉà"??Ï∞æÎäî Î°úÏßÅ?¥Îùº??                            // TACUSDT/PEOPLEUSDTÏ≤òÎüº Î∞îÎ°ú ?§Ïùå Î¥âÏù¥ Î∞¥Îìú ?àÏúºÎ°?Î≥µÍ??¥ÎèÑ 1?????òÏôî??
                            //
                            // ?òÏ†ï:
                            // ??Î™®Îìú?êÏÑú???åÏä§?∏Î¥â??Upper ?ÑÏóê ?àÏóà?ºÎ?Î°?
                            // ?¥ÌõÑ Ï∫îÎì§??CloseÍ∞Ä ?¥Îãπ Ï∫îÎì§ ?úÏ†ê??Upper ?¥ÌïòÎ°??¥Î†§?§Î©¥ ?¨ÏßÑ?ÖÏúºÎ°??êÎã®.
                            //
                            // Î°?Î™®Îìú?êÏÑú???åÏä§?∏Î¥â??Lower ?ÑÎûò???àÏóà?ºÎ?Î°?
                            // ?¥ÌõÑ Ï∫îÎì§??CloseÍ∞Ä ?¥Îãπ Ï∫îÎì§ ?úÏ†ê??Lower ?¥ÏÉÅ?ºÎ°ú ?¨Îùº?§Î©¥ ?¨ÏßÑ?ÖÏúºÎ°??êÎã®.
                            // ============================================================
                            if (!candlesToBelowLowerBand.HasValue &&
                                bbIndexByTime.TryGetValue(future.TimeUtc, out int futureBbIdx))
                            {
                                var futureBb = bb[futureBbIdx];

                                if (mode == ScanMode.UpperSell_CloseBuy)
                                {
                                    if (futureBb.Upper > 0m && future.Close <= futureBb.Upper)
                                    {
                                        candlesToBelowLowerBand = candleCount;
                                        lowAtBelowLowerBand = future.Close;
                                    }
                                }
                                else
                                {
                                    if (futureBb.Lower > 0m && future.Close >= futureBb.Lower)
                                    {
                                        candlesToBelowLowerBand = candleCount;
                                        lowAtBelowLowerBand = future.Close;
                                    }
                                }
                            }

                            // Upper + N% entry simulation.
                            if (mode == ScanMode.UpperSell_CloseBuy &&
                                entryPriceUpperNPct.HasValue &&
                                !candlesToReEnterUpper.HasValue &&
                                bbIndexByTime.TryGetValue(future.TimeUtc, out int upperNFutureBbIdx))
                            {
                                if (!maxHighForUpperNMae.HasValue || future.High > maxHighForUpperNMae.Value)
                                    maxHighForUpperNMae = future.High;

                                var upperNFutureBb = bb[upperNFutureBbIdx];

                                if (upperNFutureBb.Upper > 0m && future.Close <= upperNFutureBb.Upper)
                                {
                                    candlesToReEnterUpper = candleCount;
                                    tpLowAtReEnter = future.Low;

                                    if (entryPriceUpperNPct.Value > 0m)
                                    {
                                        maePctAtUpperNEntry = CalcShortMaePct(entryPriceUpperNPct.Value, maxHighForUpperNMae);

                                        profitPctAtReEnterLow =
                                            (entryPriceUpperNPct.Value - tpLowAtReEnter.Value)
                                            / entryPriceUpperNPct.Value
                                            * 100m;
                                    }
                                }
                            }
                        }

                        if (!maePctAtUpperNEntry.HasValue && entryPriceUpperNPct.HasValue)
                            maePctAtUpperNEntry = CalcShortMaePct(entryPriceUpperNPct.Value, maxHighForUpperNMae);

                        int? daysToBreak = null;
                        int next = idx + 1;

                        if (next < candles.Count)
                        {
                            int foundIndex = -1;

                            if (mode == ScanMode.UpperSell_CloseBuy)
                            {
                                for (int j = next; j < candles.Count; j++)
                                {
                                    if (candles[j].Low < midOc)
                                    {
                                        foundIndex = j;
                                        break;
                                    }
                                }
                            }
                            else
                            {
                                for (int j = next; j < candles.Count; j++)
                                {
                                    if (candles[j].High > midOc)
                                    {
                                        foundIndex = j;
                                        break;
                                    }
                                }
                            }

                            if (foundIndex >= 0)
                            {
                                var dt = candles[foundIndex].TimeUtc - p.TimeUtc;
                                var days = (int)Math.Ceiling(dt.TotalDays);
                                if (days < 1) days = 1;
                                daysToBreak = days;
                            }
                        }

                        int? daysToHitMinus5FromMinus10Entry = null;

                        if (mode == ScanMode.UpperSell_CloseBuy)
                        {
                            decimal worstPct = ret * 100m;

                            if (worstPct < -10m && daysToBreak.HasValue && daysToBreak.Value > 0)
                            {
                                if (bbIndexByTime.TryGetValue(p.TimeUtc, out int bbIdx))
                                {
                                    var entryUpper = bb[bbIdx].Upper;

                                    if (entryUpper > 0m)
                                    {
                                        decimal entryPrice = entryUpper * (1m - 0.10m);
                                        decimal targetPrice = entryPrice * (1m - 0.05m);

                                        DateTime endTime = p.TimeUtc.AddDays(daysToBreak.Value);
                                        int endIdx = candles.Count - 1;

                                        for (int j = idx + 1; j < candles.Count; j++)
                                        {
                                            if (candles[j].TimeUtc >= endTime)
                                            {
                                                endIdx = j;
                                                break;
                                            }
                                        }

                                        int found = -1;

                                        for (int j = idx + 1; j <= endIdx && j < candles.Count; j++)
                                        {
                                            if (candles[j].Low <= targetPrice)
                                            {
                                                found = j;
                                                break;
                                            }
                                        }

                                        if (found >= 0)
                                        {
                                            var dt = candles[found].TimeUtc - p.TimeUtc;
                                            var days = (int)Math.Ceiling(dt.TotalDays);
                                            if (days < 1) days = 1;
                                            daysToHitMinus5FromMinus10Entry = days;
                                        }
                                    }
                                }
                            }
                        }

                        localRows.Add(new ScanResultRow
                        {
                            RankInSymbol = i + 1,
                            Symbol = sym,
                            ProductType = SelectedProductType.ToString(),
                            Granularity = tab.Granularity.ToString(),

                            WorstReturnPct = ret * 100m,
                            BandBreakPct = bandBreakPct,
                            FifteenMinBandBreakPct = fifteenMinBandBreakPct,
                            FifteenMinRsiAtBreak = fifteenMinRsiAtBreak,
                            FifteenMinPrevRsiAtBreak = fifteenMinPrevRsiAtBreak,
                            OneMinBandBreakPctAtFifteenMinBreak = oneMinBandBreakPctAtFifteenMinBreak,
                            OneMinRsiMinAtFifteenMinBreak = oneMinRsiMinAtFifteenMinBreak,
                            EntrySignalTimeUtc = liveEntrySignal?.TimeUtc,
                            EntrySignalTimeKst = liveEntrySignal?.TimeUtc.AddHours(9),
                            EntrySignalPrice = liveEntrySignal?.EntryPrice,
                            EntrySignalFifteenMinBandBreakPct = liveEntrySignal?.FifteenMinBandBreakPct,
                            EntrySignalOneMinBandBreakPct = liveEntrySignal?.OneMinBandBreakPct,
                            EntrySignalOneMinRsi = liveEntrySignal?.OneMinRsi,
                            EntrySignalFifteenMinRsi = liveEntrySignal?.FifteenMinRsi,
                            EntrySignalFifteenMinPrevRsi = liveEntrySignal?.FifteenMinPrevRsi,
                            MaePctAtUpperNEntry = maePctAtUpperNEntry,
                            TargetTpMaePct = targetTpMaePct,
                            Die = GetDieText(maePctAtUpperNEntry, targetTpDie, targetProfitPct),
                            TargetTpOk = GetTargetTpOkText(maePctAtUpperNEntry, profitPctAtReEnterLow, targetTpOk, targetProfitPct),

                            WorstTimeUtc = p.TimeUtc,
                            WorstTimeKst = p.TimeUtc.AddHours(9),

                            OpenAtWorst = openAtWorst,
                            CloseAtWorst = closeAtWorst,

                            NextOpen = nextOpen,
                            NextClose = nextClose,

                            CandlesToHighDiv10 = candlesToHighDiv10,
                            MaxHighAboveWorstHigh = maxHighAboveWorstHigh,
                            CandlesToBelowWorstOpen = candlesToBelowWorstOpen,

                            // ??Í∏∞Ï°¥ ?çÏÑ±Î™?Í∑∏Î?Î°??¨Ïö©
                            // UI?êÏÑú??Í∞Ä?•ÌïòÎ©?Cnt ReEnterBand / Close@ReEnterBand Î°??¥Î¶Ñ Î∞îÍæ∏??Í±?Ï∂îÏ≤ú
                            CandlesToBelowLowerBand = candlesToBelowLowerBand,
                            LowAtBelowLowerBand = lowAtBelowLowerBand,

                            // ??Ï∂îÍ?: Upper + N% ??ÏßÑÏûÖ ?úÎ??àÏù¥??Í≤∞Í≥º
                            EntryPriceUpperNPct = entryPriceUpperNPct,
                            CandlesToReEnterUpper = candlesToReEnterUpper,
                            TpLowAtReEnter = tpLowAtReEnter,
                            ProfitPctAtReEnterLow = profitPctAtReEnterLow,

                            MidOcAtWorst = midOc,
                            DaysToBreak = daysToBreak,

                            DaysToHitMinus5PctFromMinus10Entry = daysToHitMinus5FromMinus10Entry,

                            Close = p.Close,
                            Upper = p.Upper,
                            Lower = p.Lower,
                            Middle = p.Middle
                        });
                    }

                    if (localRows.Count > 0)
                    {
                        localRowsForCache = localRows;
                        lock (results) results.AddRange(localRows);
                    }
                }
                catch (OperationCanceledException)
                {
                    failed = true;
                    throw;
                }
                catch
                {
                    failed = true;
                }
                finally
                {
                    if (!failed)
                        await SaveIncrementalScanProgressAsync(sym, localRowsForCache, latestCandleUtc);

                    gate.Release();

                    int now = Interlocked.Increment(ref done);

                    if (now % 5 == 0)
                    {
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            StatusText = skipped > 0
                                ? $"¡¯«‡¡ﬂ... {now}/{pendingSymbols.Count} (¿ÃæÓ«œ±‚ {skipped}∞≥ ∞«≥ ∂‹, {rangeText})"
                                : $"¡¯«‡¡ﬂ... {now}/{symbols.Count} ({rangeText})";
                        });
                    }
                }
            }).ToList();

            await Task.WhenAll(tasks);

            results.Sort((a, b) =>
            {
                int c = b.BandBreakPct.CompareTo(a.BandBreakPct);
                if (c != 0) return c;

                c = string.Compare(a.Symbol, b.Symbol, StringComparison.Ordinal);
                if (c != 0) return c;

                return a.WorstTimeUtc.CompareTo(b.WorstTimeUtc);
            });

            for (int i = 0; i < results.Count; i++)
                results[i].RankInSymbol = i + 1;

            var displayResults = results;
            if (scanResultCacheEnabled &&
                scanCacheKey is not null &&
                requestedStartUtc.HasValue &&
                requestedEndUtcExclusive.HasValue)
            {
                var mergedRows = MergeScanRows(cachedScanRows, results);
                var mergedRanges = new List<CachedScanRange>(cachedScanRanges);

                if (incrementalCompletedSymbols.Count >= symbols.Count)
                {
                    if (scannedCoverage is not null)
                        mergedRanges.Add(scannedCoverage);
                    else
                        mergedRanges.Add(new CachedScanRange { StartUtc = requestedStartUtc.Value, EndUtcExclusive = requestedEndUtcExclusive.Value });
                }

                mergedRanges = MergeScanRanges(mergedRanges);

                var cacheToSave = new ScanResultCacheFile
                {
                    Key = scanCacheKey,
                    Ranges = mergedRanges,
                    CompletedSymbols = incrementalCompletedSymbols
                        .OrderBy(s => s, StringComparer.Ordinal)
                        .ToList(),
                    SymbolLatestCandleUtc = incrementalSymbolLatestCandleUtc
                        .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                        .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal),
                    Rows = mergedRows
                };

                await SaveScanResultCacheAsync(cacheToSave, ct);

                displayResults = FilterSortRankScanRows(
                    mergedRows,
                    requestedStartUtc.Value,
                    requestedEndUtcExclusive.Value);
            }

            Application.Current.Dispatcher.Invoke(() =>
            {
                tab.Rows.Clear();

                foreach (var r in displayResults)
                    tab.Rows.Add(r);

                StatusText = scanResultCacheEnabled
                    ? $"øœ∑·: {displayResults.Count}∞« (√ﬂ∞° Ω∫ƒµ {results.Count}∞«)"
                    : $"øœ∑·: {displayResults.Count}∞«";
                RaiseCanExecChanged();
            });
        }
        catch (OperationCanceledException)
        {
            StatusText = "√Îº“µ ";
        }
        catch (Exception ex)
        {
            StatusText = $"ø¿∑˘: {ex.Message}";
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            RaiseCanExecChanged();
        }
    }

    private sealed class ScanResultCacheFile
    {
        public string Key { get; set; } = "";
        public List<CachedScanRange> Ranges { get; set; } = new();
        public List<string> CompletedSymbols { get; set; } = new();
        public Dictionary<string, DateTime> SymbolLatestCandleUtc { get; set; } = new(StringComparer.Ordinal);
        public List<ScanResultRow> Rows { get; set; } = new();
    }

    private sealed class CachedScanRange
    {
        public DateTime StartUtc { get; set; }
        public DateTime EndUtcExclusive { get; set; }
    }

    private sealed record FifteenFirstH4Candidate(
        DateTime H4TimeUtc,
        BollingerPoint H4Bollinger,
        decimal Ret,
        decimal H4BandBreakPct,
        decimal FifteenMinBandBreakPct,
        decimal? OneMinBandBreakPct,
        decimal? OneMinRsiMin,
        decimal? FifteenMinRsi,
        decimal? FifteenMinPrevRsi);

    private static string BuildScanResultCacheKey(
        ProductType productType,
        Granularity granularity,
        ScanMode mode,
        int bbPeriod,
        decimal bbK,
        int symbolLimit,
        decimal minBandBreakPct,
        decimal upperEntryPct,
        decimal targetProfitPct,
        bool useLiveConditionEntry,
        bool useFifteenFirstH4Scan,
        decimal liveTriggerPct,
        decimal liveOneMinBreakPct,
        decimal liveRsi15Min,
        decimal liveRsi1Max,
        IReadOnlyList<string> symbols)
    {
        return BuildScanResultCacheKeyCore(
            productType,
            granularity,
            mode,
            bbPeriod,
            bbK,
            symbolLimit,
            minBandBreakPct,
            upperEntryPct,
            targetProfitPct,
            useLiveConditionEntry,
            useFifteenFirstH4Scan,
            liveTriggerPct,
            liveOneMinBreakPct,
            liveRsi15Min,
            liveRsi1Max,
            "dynamic-symbol-set");
    }

    private static string BuildLegacyScanResultCacheKey(
        ProductType productType,
        Granularity granularity,
        ScanMode mode,
        int bbPeriod,
        decimal bbK,
        int symbolLimit,
        decimal minBandBreakPct,
        decimal upperEntryPct,
        decimal targetProfitPct,
        bool useLiveConditionEntry,
        bool useFifteenFirstH4Scan,
        decimal liveTriggerPct,
        decimal liveOneMinBreakPct,
        decimal liveRsi15Min,
        decimal liveRsi1Max,
        IReadOnlyList<string> symbols)
    {
        string symbolSetHash = BuildStringHash(string.Join(",", symbols.OrderBy(s => s, StringComparer.Ordinal)));
        return BuildScanResultCacheKeyCore(
            productType,
            granularity,
            mode,
            bbPeriod,
            bbK,
            symbolLimit,
            minBandBreakPct,
            upperEntryPct,
            targetProfitPct,
            useLiveConditionEntry,
            useFifteenFirstH4Scan,
            liveTriggerPct,
            liveOneMinBreakPct,
            liveRsi15Min,
            liveRsi1Max,
            symbolSetHash);
    }

    private static string BuildScanResultCacheKeyCore(
        ProductType productType,
        Granularity granularity,
        ScanMode mode,
        int bbPeriod,
        decimal bbK,
        int symbolLimit,
        decimal minBandBreakPct,
        decimal upperEntryPct,
        decimal targetProfitPct,
        bool useLiveConditionEntry,
        bool useFifteenFirstH4Scan,
        decimal liveTriggerPct,
        decimal liveOneMinBreakPct,
        decimal liveRsi15Min,
        decimal liveRsi1Max,
        string symbolSetKey)
    {
        static string D(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

        string raw = string.Join("|",
            ScanResultCacheVersion,
            productType,
            granularity,
            mode,
            bbPeriod.ToString(CultureInfo.InvariantCulture),
            D(bbK),
            symbolLimit.ToString(CultureInfo.InvariantCulture),
            D(minBandBreakPct),
            D(upperEntryPct),
            D(targetProfitPct),
            useLiveConditionEntry ? "live" : "fixed",
            useFifteenFirstH4Scan ? "15m-first" : "h4-first",
            D(liveTriggerPct),
            D(liveOneMinBreakPct),
            D(liveRsi15Min),
            D(liveRsi1Max),
            symbolSetKey);

        return BuildStringHash(raw);
    }

    private static string BuildStringHash(string text)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static async Task<ScanResultCacheFile?> LoadScanResultCacheAsync(string key, CancellationToken ct)
    {
        string path = GetScanResultCachePath(key);
        if (!System.IO.File.Exists(path))
            return null;
        if (new System.IO.FileInfo(path).Length == 0)
            return null;

        try
        {
            await using var readStream = System.IO.File.OpenRead(path);
            var cache = await JsonSerializer.DeserializeAsync<ScanResultCacheFile>(readStream, ScanResultCacheJsonOptions, ct);
            if (cache is null || !string.Equals(cache.Key, key, StringComparison.Ordinal))
                return null;

            cache.Ranges = MergeScanRanges(cache.Ranges ?? new List<CachedScanRange>());
            cache.Rows ??= new List<ScanResultRow>();
            cache.CompletedSymbols ??= new List<string>();
            cache.SymbolLatestCandleUtc ??= new Dictionary<string, DateTime>(StringComparer.Ordinal);
            return cache;
        }
        catch
        {
            return null;
        }
    }

    private static async Task SaveScanResultCacheAsync(ScanResultCacheFile cache, CancellationToken ct)
    {
        try
        {
            System.IO.Directory.CreateDirectory(ScanResultCacheDirectory);
            string path = GetScanResultCachePath(cache.Key);
            string tempPath = path + ".tmp";

            lock (ScanResultCacheLock)
            {
                using (var writeStream = System.IO.File.Create(tempPath))
                {
                    JsonSerializer.Serialize(writeStream, cache, ScanResultCacheJsonOptions);
                }

                System.IO.File.Move(tempPath, path, true);
            }

            await Task.CompletedTask;
        }
        catch
        {
            // Result-cache failures should not break the scan itself.
        }
    }

    private static string GetScanResultCachePath(string key)
    {
        return System.IO.Path.Combine(ScanResultCacheDirectory, key + ".json");
    }

    private static List<CachedScanRange> GetMissingScanRanges(
        DateTime requestedStartUtc,
        DateTime requestedEndUtcExclusive,
        IReadOnlyList<CachedScanRange> cachedRanges)
    {
        var missing = new List<CachedScanRange>();
        DateTime cursor = requestedStartUtc;

        foreach (var range in MergeScanRanges(cachedRanges))
        {
            if (range.EndUtcExclusive <= requestedStartUtc)
                continue;

            if (range.StartUtc >= requestedEndUtcExclusive)
                break;

            if (range.StartUtc > cursor)
            {
                missing.Add(new CachedScanRange
                {
                    StartUtc = cursor,
                    EndUtcExclusive = MinUtc(range.StartUtc, requestedEndUtcExclusive)
                });
            }

            if (range.EndUtcExclusive > cursor)
                cursor = range.EndUtcExclusive;

            if (cursor >= requestedEndUtcExclusive)
                break;
        }

        if (cursor < requestedEndUtcExclusive)
        {
            missing.Add(new CachedScanRange
            {
                StartUtc = cursor,
                EndUtcExclusive = requestedEndUtcExclusive
            });
        }

        return missing
            .Where(r => r.StartUtc < r.EndUtcExclusive)
            .ToList();
    }

    private static void ApplyRecentScanCacheFreshness(
        DateTime requestedEndUtcExclusive,
        ref List<ScanResultRow> rows,
        ref List<CachedScanRange> ranges,
        ref HashSet<string> completedSymbols,
        ref Dictionary<string, DateTime> symbolLatestCandleUtc)
    {
        DateTime boundaryUtc = GetRecentMarketDataBoundaryUtc();
        if (requestedEndUtcExclusive <= boundaryUtc)
            return;

        rows = rows
            .Where(r => r.WorstTimeUtc < boundaryUtc)
            .ToList();

        ranges = ranges
            .Select(r => new CachedScanRange
            {
                StartUtc = r.StartUtc,
                EndUtcExclusive = MinUtc(r.EndUtcExclusive, boundaryUtc)
            })
            .Where(r => r.StartUtc < r.EndUtcExclusive)
            .ToList();

        completedSymbols.Clear();
        symbolLatestCandleUtc.Clear();
    }

    private static DateTime GetRecentMarketDataBoundaryUtc() =>
        DateTime.UtcNow.AddDays(-3);

    private static void PruneIncompleteCompletedSymbols(
        DateTime requestedEndUtcExclusive,
        Granularity granularity,
        HashSet<string> completedSymbols,
        IReadOnlyDictionary<string, DateTime> symbolLatestCandleUtc)
    {
        completedSymbols.RemoveWhere(symbol =>
            !symbolLatestCandleUtc.TryGetValue(symbol, out DateTime latestCandleUtc) ||
            !IsSymbolCandleCoverageComplete(latestCandleUtc, requestedEndUtcExclusive, granularity));
    }

    private static bool IsSymbolCandleCoverageComplete(
        DateTime latestCandleUtc,
        DateTime requestedEndUtcExclusive,
        Granularity granularity)
    {
        TimeSpan duration = GetGranularityDuration(granularity);
        if (duration <= TimeSpan.Zero)
            return true;

        DateTime latestRequestedUtc = FloorToGranularity(requestedEndUtcExclusive.AddTicks(-1), granularity);
        DateTime latestPossibleUtc = FloorToGranularity(DateTime.UtcNow, granularity);
        DateTime expectedUtc = MinUtc(latestRequestedUtc, latestPossibleUtc);
        DateTime minimumAcceptableUtc = expectedUtc - duration;

        return latestCandleUtc >= minimumAcceptableUtc;
    }

    private static List<CachedScanRange> MergeScanRanges(IEnumerable<CachedScanRange> ranges)
    {
        var sorted = ranges
            .Where(r => r.StartUtc < r.EndUtcExclusive)
            .OrderBy(r => r.StartUtc)
            .ToList();

        var merged = new List<CachedScanRange>();
        foreach (var range in sorted)
        {
            if (merged.Count == 0 || range.StartUtc > merged[^1].EndUtcExclusive)
            {
                merged.Add(new CachedScanRange
                {
                    StartUtc = range.StartUtc,
                    EndUtcExclusive = range.EndUtcExclusive
                });
                continue;
            }

            if (range.EndUtcExclusive > merged[^1].EndUtcExclusive)
                merged[^1].EndUtcExclusive = range.EndUtcExclusive;
        }

        return merged;
    }

    private static List<ScanResultRow> MergeScanRows(
        IEnumerable<ScanResultRow> cachedRows,
        IEnumerable<ScanResultRow> newRows)
    {
        var merged = new Dictionary<string, ScanResultRow>(StringComparer.Ordinal);

        foreach (var row in cachedRows)
            merged[BuildScanRowKey(row)] = row;

        foreach (var row in newRows)
            merged[BuildScanRowKey(row)] = row;

        return merged.Values.ToList();
    }

    private static List<ScanResultRow> FilterSortRankScanRows(
        IEnumerable<ScanResultRow> rows,
        DateTime startUtc,
        DateTime endUtcExclusive)
    {
        var filtered = rows
            .Where(r => r.WorstTimeUtc >= startUtc && r.WorstTimeUtc < endUtcExclusive)
            .ToList();

        filtered.Sort((a, b) =>
        {
            int c = b.BandBreakPct.CompareTo(a.BandBreakPct);
            if (c != 0) return c;

            c = string.Compare(a.Symbol, b.Symbol, StringComparison.Ordinal);
            if (c != 0) return c;

            return a.WorstTimeUtc.CompareTo(b.WorstTimeUtc);
        });

        for (int i = 0; i < filtered.Count; i++)
            filtered[i].RankInSymbol = i + 1;

        return filtered;
    }

    private static string BuildScanRowKey(ScanResultRow row)
    {
        return string.Join("|",
            row.ProductType ?? "",
            row.Granularity ?? "",
            row.Symbol ?? "",
            row.WorstTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture));
    }

    private static DateTime MaxUtc(DateTime a, DateTime b) => a >= b ? a : b;
    private static DateTime MinUtc(DateTime a, DateTime b) => a <= b ? a : b;

    private static TimeSpan GetGranularityDuration(Granularity granularity)
    {
        return granularity switch
        {
            Granularity.m1 => TimeSpan.FromMinutes(1),
            Granularity.m15 => TimeSpan.FromMinutes(15),
            Granularity.H1 => TimeSpan.FromHours(1),
            Granularity.H4 => TimeSpan.FromHours(4),
            Granularity.D1 => TimeSpan.FromDays(1),
            _ => TimeSpan.Zero
        };
    }

    private static int? CalcDaysToHitMinus5PctFromMinus10Entry(
    List<Candle> candles,
    Dictionary<DateTime, int> indexByTime,
    List<BollingerPoint> bb,
    Dictionary<DateTime, int> bbIndexByTime,
    BollingerPoint worstBbPoint,
    int limitDays,
    decimal entryWorstPct = -10m,
    decimal targetDropPct = 5m)
    {
        if (!bbIndexByTime.TryGetValue(worstBbPoint.TimeUtc, out int worstBbIdx))
            return null;

        // 1) worst ?¥Ï†Ñ?êÏÑú "-10"??Ï≤òÏùå ?òÌñ• ?åÌåå(> -10 ??<= -10) Íµ¨Í∞Ñ Ï∞æÍ∏∞
        int crossIdx = -1;
        for (int i = worstBbIdx; i >= 1; i--)
        {
            var prev = bb[i - 1];
            var cur = bb[i];

            decimal prevWR = GetWorstReturnPct(prev);
            decimal curWR = GetWorstReturnPct(cur);

            if (prevWR > entryWorstPct && curWR <= entryWorstPct)
            {
                crossIdx = i;
                break;
            }
        }

        if (crossIdx < 0) return null;

        var p0 = bb[crossIdx - 1];
        var p1 = bb[crossIdx];

        decimal wr0 = GetWorstReturnPct(p0);
        decimal wr1 = GetWorstReturnPct(p1);
        decimal denom = (wr1 - wr0);
        if (denom == 0m) return null;

        // 2) -10 ?ïÌôï ?úÏ†ê/Í∞ÄÍ≤?Ï¢ÖÍ?) ?†ÌòïÎ≥¥Í∞Ñ
        decimal t = (entryWorstPct - wr0) / denom; // 0~1
        if (t < 0m) t = 0m;
        if (t > 1m) t = 1m;

        DateTime entryTimeUtc = p0.TimeUtc + TimeSpan.FromTicks((long)((p1.TimeUtc - p0.TimeUtc).Ticks * (double)t));
        decimal entryPrice = p0.Close + (p1.Close - p0.Close) * t;
        if (entryPrice <= 0m) return null;

        decimal targetPrice = entryPrice * (1m - (targetDropPct / 100m)); // -5% => *0.95
        DateTime limitTimeUtc = entryTimeUtc.AddDays(limitDays);

        // ?úÏûë ?∏Îç±?? p1(?¨Î°ú???¥ÌõÑ Ï∫îÎì§)Î∂Ä???êÏÉâ
        if (!indexByTime.TryGetValue(p1.TimeUtc, out int startIdx))
        {
            // fallback: worst ?úÍ∞ÑÎ∂Ä?∞Îùº??            if (!indexByTime.TryGetValue(worstBbPoint.TimeUtc, out startIdx))
                return null;
        }

        for (int j = startIdx; j < candles.Count; j++)
        {
            var c = candles[j];

            if (c.TimeUtc > limitTimeUtc) break;
            if (c.TimeUtc < entryTimeUtc) continue;

            // ???µÏ†à: Í∞ÄÍ≤©Ïù¥ -5% ?òÎùΩ => LowÍ∞Ä Î™©ÌëúÍ∞Ä ?¥Ìïò
            if (c.Low <= targetPrice)
            {
                double d = (c.TimeUtc - entryTimeUtc).TotalDays;
                int dd = (int)Math.Ceiling(d);
                if (dd < 0) dd = 0;
                return dd;
            }
        }

        return null;

        static decimal GetWorstReturnPct(BollingerPoint p)
        {
            if (p.Upper <= 0m) return 0m;
            return (p.Close - p.Upper) / p.Upper * 100m;
        }
    }

    private void RaiseCanExecChanged()
    {
        (ScanCurrentTabCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CancelCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (ExtractResultsCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (CleanupCacheCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private async Task CleanupCacheAsync()
    {
        var before = await Task.Run(() => GetCacheSummary());
        string message =
            "ƒµµÈ ƒ≥Ω√ ¡ﬂ ∫ÒæÓ ¿÷∞≈≥™ 30¿œ ¿ÃªÛ ¡ˆ≥≠ ∆ƒ¿œ¿ª ªË¡¶«’¥œ¥Ÿ.\n" +
            "Ω∫ƒµ ∞·∞˙ ƒ≥Ω√øÕ ∞·∞˙√ﬂ√‚ ±‚∑œ¿∫ ªË¡¶«œ¡ˆ æ Ω¿¥œ¥Ÿ.\n\n" +
            before.ToDisplayText("«ˆ¿Á ƒ≥Ω√ ªÛ≈¬") +
            "\n∞Ëº”«“±Óø‰?";

        var confirm = MessageBox.Show(
            message,
            "ƒ≥Ω√ ¡§∏Æ",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
            return;

        StatusText = "ƒ≥Ω√ ¡§∏Æ ¡ﬂ...";
        try
        {
            var result = await Task.Run(() => CleanupCandleCache(TimeSpan.FromDays(30)));
            lock (CandleCacheLock)
                CandleMemoryCache.Clear();
            var after = await Task.Run(() => GetCacheSummary());
            StatusText =
                $"ƒ≥Ω√ ¡§∏Æ øœ∑·: {result.DeletedFiles:N0}∞≥ ªË¡¶, {FormatBytes(result.DeletedBytes)} »Æ∫∏ / " +
                $"≥≤¿∫ ƒµµÈ ƒ≥Ω√ {after.CandleFiles:N0}∞≥, {FormatBytes(after.CandleBytes)}";
        }
        catch (Exception ex)
        {
            StatusText = $"ƒ≥Ω√ ¡§∏Æ ø¿∑˘: {ex.Message}";
        }
    }

    private static CacheCleanupResult CleanupCandleCache(TimeSpan maxAge)
    {
        if (!System.IO.Directory.Exists(CandleCacheDirectory))
            return new CacheCleanupResult(0, 0);

        DateTime cutoff = DateTime.Now - maxAge;
        long deletedFiles = 0;
        long deletedBytes = 0;

        foreach (string path in System.IO.Directory.EnumerateFiles(CandleCacheDirectory, "*.json"))
        {
            System.IO.FileInfo info;
            try
            {
                info = new System.IO.FileInfo(path);
            }
            catch
            {
                continue;
            }

            bool delete = info.Length <= 2 || info.LastWriteTime < cutoff;
            if (!delete)
                continue;

            try
            {
                long length = info.Length;
                info.Delete();
                deletedFiles++;
                deletedBytes += length;
            }
            catch
            {
                // A cache file can be in use while scanning; leave it for the next cleanup.
            }
        }

        return new CacheCleanupResult(deletedFiles, deletedBytes);
    }

    private static CacheSummary GetCacheSummary()
    {
        var candle = GetDirectorySummary(CandleCacheDirectory);
        var scan = GetDirectorySummary(ScanResultCacheDirectory);
        string resultHistoryDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "result-history");
        var history = GetDirectorySummary(resultHistoryDirectory);
        return new CacheSummary(candle.Files, candle.Bytes, scan.Files, scan.Bytes, history.Files, history.Bytes);
    }

    private static (long Files, long Bytes) GetDirectorySummary(string path)
    {
        if (!System.IO.Directory.Exists(path))
            return (0, 0);

        long files = 0;
        long bytes = 0;
        foreach (string file in System.IO.Directory.EnumerateFiles(path, "*", System.IO.SearchOption.TopDirectoryOnly))
        {
            try
            {
                var info = new System.IO.FileInfo(file);
                files++;
                bytes += info.Length;
            }
            catch
            {
                // Ignore files that disappear or cannot be inspected.
            }
        }

        return (files, bytes);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024L * 1024L)
            return $"{bytes / 1024d / 1024d / 1024d:0.##}GB";
        if (bytes >= 1024L * 1024L)
            return $"{bytes / 1024d / 1024d:0.##}MB";
        if (bytes >= 1024L)
            return $"{bytes / 1024d:0.##}KB";
        return $"{bytes}B";
    }

    private readonly record struct CacheCleanupResult(long DeletedFiles, long DeletedBytes);

    private readonly record struct CacheSummary(
        long CandleFiles,
        long CandleBytes,
        long ScanFiles,
        long ScanBytes,
        long HistoryFiles,
        long HistoryBytes)
    {
        public string ToDisplayText(string title)
        {
            return
                $"{title}\n" +
                $"- ƒµµÈ ƒ≥Ω√: {CandleFiles:N0}∞≥, {FormatBytes(CandleBytes)}\n" +
                $"- Ω∫ƒµ ƒ≥Ω√: {ScanFiles:N0}∞≥, {FormatBytes(ScanBytes)}\n" +
                $"- ∞·∞˙ ±‚∑œ: {HistoryFiles:N0}∞≥, {FormatBytes(HistoryBytes)}";
        }
    }

    private static int TryParseInt(string? s, int fallback, int min, int max)
    {
        if (!int.TryParse(s, out var v)) v = fallback;
        if (v < min) v = min;
        if (v > max) v = max;
        return v;
    }

    private static string GetRangeText(DateTime? startDate, DateTime? endDate)
    {
        string s = startDate.HasValue ? startDate.Value.ToString("yyyy-MM-dd") : "¿¸√º";
        string e = endDate.HasValue ? endDate.Value.ToString("yyyy-MM-dd") : "¿¸√º";
        return $"{s}~{e}";
    }

    private static bool PassSearchBandBreakFilter(decimal ret, decimal bandBreakPct, decimal minBandBreakPct)
    {
        if (minBandBreakPct >= 0m)
            return ret < 0m && bandBreakPct >= minBandBreakPct;

        return bandBreakPct >= minBandBreakPct;
    }

    private static async Task<List<FifteenFirstH4Candidate>> FindH4CandidatesByFifteenFirstAsync(
        BinanceApi api,
        ProductType productType,
        string symbol,
        IReadOnlyList<Candle> h4Candles,
        IReadOnlyList<BollingerPoint> h4Bollinger,
        IReadOnlyDictionary<DateTime, int> h4IndexByTime,
        DateTime? startUtc,
        DateTime? endUtcExclusive,
        int bbPeriod,
        decimal bbK,
        decimal minFifteenBreakPct,
        ScanMode mode,
        CancellationToken ct)
    {
        if (h4Candles.Count < bbPeriod || h4Bollinger.Count == 0)
            return new List<FifteenFirstH4Candidate>();

        DateTime scanStartUtc = startUtc ?? h4Candles[0].TimeUtc;
        DateTime scanEndUtc = endUtcExclusive ?? h4Candles[^1].TimeUtc.AddHours(4);
        DateTime fetchStartUtc = scanStartUtc.AddMinutes(-15 * (bbPeriod + 10));
        if (fetchStartUtc < DateTime.UnixEpoch)
            fetchStartUtc = DateTime.UnixEpoch;

        var candles15m = await GetHistoryCandlesRangeAsync(
            api,
            productType,
            symbol,
            Granularity.m15,
            fetchStartUtc,
            scanEndUtc.AddMinutes(15),
            ct);

        if (candles15m.Count < bbPeriod)
            return new List<FifteenFirstH4Candidate>();

        var h4BbByTime = h4Bollinger.ToDictionary(p => p.TimeUtc);
        var rsi15m = ComputeRsi(candles15m, 14).ToDictionary(p => p.TimeUtc, p => p.Value);
        var bb15m = Bollinger.Compute(candles15m, bbPeriod, bbK);
        var candle15ByTime = candles15m.ToDictionary(c => c.TimeUtc);
        var bestByH4Time = new Dictionary<DateTime, (DateTime Time15m, decimal BreakPct)>();

        foreach (var p15 in bb15m)
        {
            if (p15.TimeUtc < scanStartUtc || p15.TimeUtc >= scanEndUtc)
                continue;

            if (!candle15ByTime.TryGetValue(p15.TimeUtc, out var candle15))
                continue;

            decimal fifteenBreakPct;
            if (mode == ScanMode.UpperSell_CloseBuy)
            {
                if (p15.Upper <= 0m || candle15.High <= p15.Upper)
                    continue;

                fifteenBreakPct = (candle15.High - p15.Upper) / p15.Upper * 100m;
            }
            else
            {
                if (p15.Lower <= 0m || candle15.Low >= p15.Lower)
                    continue;

                fifteenBreakPct = (p15.Lower - candle15.Low) / p15.Lower * 100m;
            }

            if (fifteenBreakPct < minFifteenBreakPct)
                continue;

            DateTime h4TimeUtc = FloorToGranularity(p15.TimeUtc, Granularity.H4);
            if (!h4IndexByTime.ContainsKey(h4TimeUtc) || !h4BbByTime.ContainsKey(h4TimeUtc))
                continue;

            if (!bestByH4Time.TryGetValue(h4TimeUtc, out var existing) || fifteenBreakPct > existing.BreakPct)
                bestByH4Time[h4TimeUtc] = (p15.TimeUtc, fifteenBreakPct);
        }

        var result = new List<FifteenFirstH4Candidate>(bestByH4Time.Count);
        foreach (var kv in bestByH4Time)
        {
            DateTime h4TimeUtc = kv.Key;
            if (!h4IndexByTime.TryGetValue(h4TimeUtc, out int h4Index))
                continue;

            var h4Candle = h4Candles[h4Index];
            var h4Bb = h4BbByTime[h4TimeUtc];
            decimal h4BandBreakPct;
            if (mode == ScanMode.UpperSell_CloseBuy)
            {
                if (h4Bb.Upper <= 0m)
                    continue;

                decimal closeBreakPct = (h4Candle.Close - h4Bb.Upper) / h4Bb.Upper * 100m;
                decimal highBreakPct = (h4Candle.High - h4Bb.Upper) / h4Bb.Upper * 100m;
                h4BandBreakPct = Math.Max(closeBreakPct, highBreakPct);
            }
            else
            {
                if (h4Bb.Lower <= 0m)
                    continue;

                decimal closeBreakPct = (h4Bb.Lower - h4Candle.Close) / h4Bb.Lower * 100m;
                decimal lowBreakPct = (h4Bb.Lower - h4Candle.Low) / h4Bb.Lower * 100m;
                h4BandBreakPct = Math.Max(closeBreakPct, lowBreakPct);
            }

            decimal ret = -h4BandBreakPct / 100m;

            var oneMin = await GetOneMinStatsAsync(
                api,
                productType,
                symbol,
                kv.Value.Time15m,
                bbPeriod,
                bbK,
                mode,
                ct);

            rsi15m.TryGetValue(kv.Value.Time15m, out var current15Rsi);
            rsi15m.TryGetValue(kv.Value.Time15m.AddMinutes(-15), out var prev15Rsi);

            result.Add(new FifteenFirstH4Candidate(
                h4TimeUtc,
                h4Bb,
                ret,
                h4BandBreakPct,
                kv.Value.BreakPct,
                oneMin.BandBreakPct,
                oneMin.RsiMin,
                current15Rsi,
                prev15Rsi));
        }

        return result;
    }

    private static async Task<(decimal? BandBreakPct, decimal? OneMinBandBreakPct, decimal? OneMinRsiMin, decimal? FifteenMinRsi, decimal? FifteenMinPrevRsi)> GetMax15mBandBreakWithOneMinRsiAsync(
        BinanceApi api,
        ProductType productType,
        string symbol,
        DateTime fourHourCandleTimeUtc,
        int bbPeriod,
        decimal bbK,
        ScanMode mode,
        CancellationToken ct)
    {
        DateTime windowStartUtc = fourHourCandleTimeUtc;
        DateTime windowEndUtc = fourHourCandleTimeUtc.AddHours(4);

        // 15Î∂ÑÎ¥â Î≥ºÎ¶∞?Ä Í≥ÑÏÇ∞?êÎäî ?¥Îãπ 4?úÍ∞Ñ Íµ¨Í∞Ñ ?¥Ï†Ñ Ï∫îÎì§???ÑÏöî?©Îãà??
        DateTime fetchStartUtc = windowStartUtc.AddMinutes(-15 * (bbPeriod + 10));
        DateTime fetchEndUtc = windowEndUtc.AddMinutes(15);

        if (fetchStartUtc < DateTime.UnixEpoch)
            fetchStartUtc = DateTime.UnixEpoch;

        long startMs = new DateTimeOffset(DateTime.SpecifyKind(fetchStartUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        long endMs = new DateTimeOffset(DateTime.SpecifyKind(fetchEndUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

        var candles15m = await GetHistoryCandlesCachedAsync(
            api,
            productType,
            symbol,
            Granularity.m15,
            startMs,
            endMs,
            200,
            ct);

        if (candles15m.Count < bbPeriod)
            return (null, null, null, null, null);

        var bb15m = Bollinger.Compute(candles15m, bbPeriod, bbK);
        var candle15ByTime = candles15m.ToDictionary(c => c.TimeUtc);
        var rsi15m = ComputeRsi(candles15m, 14).ToDictionary(p => p.TimeUtc, p => p.Value);
        decimal? maxBreakPct = null;
        DateTime? maxBreakTimeUtc = null;

        foreach (var p15 in bb15m)
        {
            if (p15.TimeUtc < windowStartUtc || p15.TimeUtc >= windowEndUtc)
                continue;

            if (!candle15ByTime.TryGetValue(p15.TimeUtc, out var candle15))
                continue;

            decimal breakPct;

            if (mode == ScanMode.UpperSell_CloseBuy)
            {
                if (p15.Upper <= 0m || candle15.High <= p15.Upper)
                    continue;

                breakPct = (candle15.High - p15.Upper) / p15.Upper * 100m;
            }
            else
            {
                if (p15.Lower <= 0m || candle15.Low >= p15.Lower)
                    continue;

                breakPct = (p15.Lower - candle15.Low) / p15.Lower * 100m;
            }

            if (!maxBreakPct.HasValue || breakPct > maxBreakPct.Value)
            {
                maxBreakPct = breakPct;
                maxBreakTimeUtc = p15.TimeUtc;
            }
        }

        decimal? oneMinRsiMin = null;
        decimal? oneMinBandBreakPct = null;
        decimal? fifteenMinRsi = null;
        decimal? fifteenMinPrevRsi = null;
        if (maxBreakTimeUtc.HasValue)
        {
            var oneMin = await GetOneMinStatsAsync(api, productType, symbol, maxBreakTimeUtc.Value, bbPeriod, bbK, mode, ct);
            oneMinBandBreakPct = oneMin.BandBreakPct;
            oneMinRsiMin = oneMin.RsiMin;

            if (rsi15m.TryGetValue(maxBreakTimeUtc.Value, out var currentRsi))
                fifteenMinRsi = currentRsi;

            if (rsi15m.TryGetValue(maxBreakTimeUtc.Value.AddMinutes(-15), out var prevRsi))
                fifteenMinPrevRsi = prevRsi;
        }

        return (maxBreakPct, oneMinBandBreakPct, oneMinRsiMin, fifteenMinRsi, fifteenMinPrevRsi);
    }

    private static async Task<LiveEntrySignal?> FindLiveShortEntrySignalAsync(
        BinanceApi api,
        ProductType productType,
        string symbol,
        DateTime fourHourCandleTimeUtc,
        int bbPeriod,
        decimal bbK,
        decimal triggerPct,
        decimal minOneMinBreakPct,
        decimal minRsi15,
        decimal maxRsi1,
        decimal targetProfitPct,
        ScanMode mode,
        CancellationToken ct)
    {
        const int rsiPeriod = 14;

        DateTime windowStartUtc = fourHourCandleTimeUtc;
        DateTime windowEndUtc = fourHourCandleTimeUtc.AddHours(4);
        int warmupMinutes = Math.Max(bbPeriod + 60, rsiPeriod + 60);

        DateTime fetchStartUtc = windowStartUtc.AddMinutes(-warmupMinutes);
        DateTime fetchEndUtc = windowEndUtc.AddMinutes(1);
        if (fetchStartUtc < DateTime.UnixEpoch)
            fetchStartUtc = DateTime.UnixEpoch;

        long startMs = new DateTimeOffset(DateTime.SpecifyKind(fetchStartUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        long endMs = new DateTimeOffset(DateTime.SpecifyKind(fetchEndUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

        var candles1m = await GetHistoryCandlesRangeAsync(api, productType, symbol, Granularity.m1, fetchStartUtc, fetchEndUtc, ct);
        var candles15m = await GetHistoryCandlesCachedAsync(
            api,
            productType,
            symbol,
            Granularity.m15,
            new DateTimeOffset(DateTime.SpecifyKind(fetchStartUtc.AddMinutes(-15 * 8), DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            new DateTimeOffset(DateTime.SpecifyKind(windowEndUtc.AddMinutes(15), DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
            200,
            ct);

        if (candles1m.Count <= rsiPeriod || candles15m.Count <= rsiPeriod)
            return null;

        var bb1m = Bollinger.Compute(candles1m, bbPeriod, bbK).ToDictionary(p => p.TimeUtc);
        var bb15m = Bollinger.Compute(candles15m, bbPeriod, bbK).ToDictionary(p => p.TimeUtc);
        var rsi1m = ComputeRsi(candles1m, rsiPeriod).ToDictionary(p => p.TimeUtc, p => p.Value);
        var rsi15m = ComputeRsi(candles15m, rsiPeriod).ToDictionary(p => p.TimeUtc, p => p.Value);
        var candle15ByTime = candles15m.ToDictionary(c => c.TimeUtc);

        for (int i = 1; i < candles1m.Count; i++)
        {
            var cur1 = candles1m[i];
            var prev1 = candles1m[i - 1];

            if (cur1.TimeUtc < windowStartUtc || cur1.TimeUtc >= windowEndUtc)
                continue;

            if (prev1.TimeUtc < windowStartUtc)
                continue;

            DateTime cur15Time = FloorToMinutes(cur1.TimeUtc, 15);
            DateTime prev15Time = cur15Time.AddMinutes(-15);

            if (!bb1m.TryGetValue(prev1.TimeUtc, out var prevBb1) ||
                !bb1m.TryGetValue(cur1.TimeUtc, out var curBb1) ||
                !bb15m.TryGetValue(cur15Time, out var curBb15) ||
                !bb15m.TryGetValue(prev15Time, out var prevBb15) ||
                !candle15ByTime.TryGetValue(cur15Time, out var cur15) ||
                !candle15ByTime.TryGetValue(prev15Time, out var prev15) ||
                !rsi1m.TryGetValue(cur1.TimeUtc, out var curRsi1) ||
                !rsi1m.TryGetValue(prev1.TimeUtc, out var prevRsi1) ||
                !rsi15m.TryGetValue(cur15Time, out var curRsi15) ||
                !rsi15m.TryGetValue(prev15Time, out var prevRsi15))
            {
                continue;
            }

            decimal oneMinBreak;
            if (mode == ScanMode.UpperSell_CloseBuy)
            {
                if (prevBb1.Upper >= prev1.High)
                    continue;

                if (curBb15.Upper >= cur15.High)
                    continue;

                oneMinBreak = curBb1.Upper > 0m && cur1.Close > curBb1.Upper
                    ? (cur1.Close - curBb1.Upper) / curBb1.Upper * 100m
                    : 0m;

                if (curBb1.Upper <= 0m || cur1.Close <= curBb1.Upper || oneMinBreak < minOneMinBreakPct)
                    continue;
            }
            else
            {
                if (prevBb1.Lower <= 0m || prevBb1.Lower <= prev1.Low)
                    continue;

                if (curBb15.Lower <= 0m || curBb15.Lower <= cur15.Low)
                    continue;

                oneMinBreak = curBb1.Lower > 0m && cur1.Close < curBb1.Lower
                    ? (curBb1.Lower - cur1.Close) / curBb1.Lower * 100m
                    : 0m;

                if (curBb1.Lower <= 0m || cur1.Close >= curBb1.Lower || oneMinBreak < minOneMinBreakPct)
                    continue;
            }

            if (maxRsi1 > 0m && (curRsi1 >= maxRsi1 || prevRsi1 >= maxRsi1 || prevRsi1 == 0m))
                continue;

            if (mode == ScanMode.UpperSell_CloseBuy && minRsi15 > 0m && curRsi15 <= minRsi15)
                continue;

            if (mode == ScanMode.LowerSell_CloseBuy && minRsi15 > 0m && curRsi15 >= minRsi15)
                continue;

            decimal curTrigger = CalcBreakPct(curBb15, cur15, mode);
            decimal prevTrigger = CalcBreakPct(prevBb15, prev15, mode);

            bool triggerOk = mode == ScanMode.UpperSell_CloseBuy
                ? curTrigger > triggerPct || (prevTrigger > triggerPct && prev15.Close < prev1.Close)
                : curTrigger > triggerPct || (prevTrigger > triggerPct && prev15.Close > prev1.Close);

            if (!triggerOk)
                continue;

            var signal = new LiveEntrySignal
            {
                TimeUtc = cur1.TimeUtc,
                EntryPrice = cur1.Close,
                FifteenMinBandBreakPct = curTrigger,
                OneMinBandBreakPct = oneMinBreak,
                OneMinRsi = curRsi1,
                FifteenMinRsi = curRsi15,
                FifteenMinPrevRsi = prevRsi15,
                MaxHighAfterEntryInWindow = cur1.Close
            };

            if (targetProfitPct > 0m && signal.EntryPrice > 0m)
            {
                decimal targetPrice = mode == ScanMode.UpperSell_CloseBuy
                    ? GetShortTargetTpPrice(signal.EntryPrice, targetProfitPct)
                    : signal.EntryPrice * (1m + targetProfitPct / 100m);
                decimal diePrice = mode == ScanMode.UpperSell_CloseBuy
                    ? GetShortSeed50Leverage10DiePrice(signal.EntryPrice)
                    : signal.EntryPrice * 0m;
                decimal adverseExtreme = signal.EntryPrice;

                for (int j = i + 1; j < candles1m.Count; j++)
                {
                    var future = candles1m[j];
                    if (future.TimeUtc >= windowEndUtc)
                        break;

                    if (mode == ScanMode.UpperSell_CloseBuy)
                        adverseExtreme = Math.Max(adverseExtreme, future.High);
                    else
                        adverseExtreme = Math.Min(adverseExtreme, future.Low);

                    if (mode == ScanMode.UpperSell_CloseBuy && future.High >= diePrice)
                    {
                        signal.TargetTpDie = true;
                        signal.TargetTpOk = false;
                        signal.TargetTpMaePct = CalcMaePct(signal.EntryPrice, adverseExtreme, mode);
                        break;
                    }

                    if (mode == ScanMode.LowerSell_CloseBuy && future.Low <= diePrice)
                    {
                        signal.TargetTpDie = true;
                        signal.TargetTpOk = false;
                        signal.TargetTpMaePct = CalcMaePct(signal.EntryPrice, adverseExtreme, mode);
                        break;
                    }

                    if (mode == ScanMode.UpperSell_CloseBuy ? future.Low <= targetPrice : future.High >= targetPrice)
                    {
                        signal.TargetTpDie = false;
                        signal.TargetTpOk = true;
                        signal.TargetTpMaePct = CalcMaePct(signal.EntryPrice, adverseExtreme, mode);
                        break;
                    }
                }

                signal.MaxHighAfterEntryInWindow = adverseExtreme;
                signal.TargetTpMaePct ??= CalcMaePct(signal.EntryPrice, adverseExtreme, mode);
            }

            return signal;
        }

        return null;

        static decimal CalcBreakPct(BollingerPoint bb, Candle candle, ScanMode mode)
        {
            if (mode == ScanMode.UpperSell_CloseBuy)
            {
                if (bb.Upper <= 0m || candle.High <= bb.Upper)
                    return 0m;

                return (candle.High - bb.Upper) / bb.Upper * 100m;
            }

            if (bb.Lower <= 0m || candle.Low >= bb.Lower)
                return 0m;

            return (bb.Lower - candle.Low) / bb.Lower * 100m;
        }
    }

    private static async Task<List<Candle>> GetHistoryCandlesRangeAsync(
        BinanceApi api,
        ProductType productType,
        string symbol,
        Granularity granularity,
        DateTime startUtc,
        DateTime endUtc,
        CancellationToken ct)
    {
        const int limit = 200;
        TimeSpan step = granularity switch
        {
            Granularity.m1 => TimeSpan.FromMinutes(180),
            Granularity.m15 => TimeSpan.FromMinutes(15 * 180),
            Granularity.H1 => TimeSpan.FromHours(180),
            Granularity.H4 => TimeSpan.FromHours(4 * 180),
            Granularity.D1 => TimeSpan.FromDays(180),
            _ => TimeSpan.FromMinutes(180)
        };

        var map = new Dictionary<DateTime, Candle>();
        DateTime cursor = startUtc;

        while (cursor < endUtc)
        {
            DateTime next = cursor + step;
            if (next > endUtc)
                next = endUtc;

            long startMs = new DateTimeOffset(DateTime.SpecifyKind(cursor, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
            long endMs = new DateTimeOffset(DateTime.SpecifyKind(next, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

            var batch = await GetHistoryCandlesCachedAsync(api, productType, symbol, granularity, startMs, endMs, limit, ct);
            foreach (var candle in batch)
                map[candle.TimeUtc] = candle;

            cursor = next;
            await Task.Delay(30, ct);
        }

        return map.Values.OrderBy(c => c.TimeUtc).ToList();
    }

    private static async Task<List<Candle>> GetCandlesMaxCachedAsync(
        BinanceApi api,
        ProductType productType,
        string symbol,
        Granularity granularity,
        int maxCandlesPerSymbol,
        CancellationToken ct)
    {
        const int limit = 200;
        const long windowMs = 90L * 24L * 60L * 60L * 1000L;

        long endMs = new DateTimeOffset(FloorToGranularity(DateTime.UtcNow, granularity)).ToUnixTimeMilliseconds();
        long startMs = endMs - windowMs;
        var map = new Dictionary<long, Candle>(capacity: 4096);
        long lastOldestMs = long.MaxValue;

        while (!ct.IsCancellationRequested)
        {
            if (startMs < 0)
                startMs = 0;

            var batch = await GetHistoryCandlesCachedResultAsync(api, productType, symbol, granularity, startMs, endMs, limit, ct);
            if (batch.Candles.Count == 0)
                break;

            foreach (var candle in batch.Candles)
            {
                long timeMs = new DateTimeOffset(candle.TimeUtc).ToUnixTimeMilliseconds();
                map.TryAdd(timeMs, candle);
            }

            if (map.Count >= maxCandlesPerSymbol)
                break;

            long oldestMs = new DateTimeOffset(batch.Candles[0].TimeUtc).ToUnixTimeMilliseconds();
            if (oldestMs >= lastOldestMs)
                break;

            lastOldestMs = oldestMs;
            endMs = oldestMs - 1;
            if (endMs <= 0)
                break;

            startMs = endMs - windowMs;
            if (batch.FromCache)
                await Task.Yield();
            else
                await Task.Delay(60, ct);
        }

        return map
            .OrderBy(kv => kv.Key)
            .Select(kv => kv.Value)
            .ToList();
    }

    private static async Task<List<Candle>> GetHistoryCandlesCachedAsync(
        BinanceApi api,
        ProductType productType,
        string symbol,
        Granularity granularity,
        long startMs,
        long endMs,
        int limit,
        CancellationToken ct)
    {
        var result = await GetHistoryCandlesCachedResultAsync(api, productType, symbol, granularity, startMs, endMs, limit, ct);
        return result.Candles;
    }

    private static async Task<CandleCacheResult> GetHistoryCandlesCachedResultAsync(
        BinanceApi api,
        ProductType productType,
        string symbol,
        Granularity granularity,
        long startMs,
        long endMs,
        int limit,
        CancellationToken ct)
    {
        string key = BuildCandleCacheKey(productType, symbol, granularity, startMs, endMs, limit);
        bool allowCache = !TouchesRecentMarketData(endMs);
        string path = GetCandleCachePath(key);

        if (allowCache)
        {
            lock (CandleCacheLock)
            {
                if (CandleMemoryCache.TryGetValue(key, out var cached))
                    return new CandleCacheResult(cached.ToList(), true);
            }

            if (System.IO.File.Exists(path))
            {
                try
                {
                    await using var readStream = System.IO.File.OpenRead(path);
                    var fileCached = await JsonSerializer.DeserializeAsync<List<Candle>>(readStream, CandleCacheJsonOptions, ct);
                    if (fileCached is not null)
                    {
                        fileCached.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
                        lock (CandleCacheLock)
                            CandleMemoryCache[key] = fileCached;

                        return new CandleCacheResult(fileCached.ToList(), true);
                    }
                }
                catch
                {
                    // Broken cache files are ignored and refreshed from the API.
                }
            }
        }

        var fresh = await api.GetHistoryCandlesAsync(productType, symbol, granularity, startMs, endMs, limit, ct);
        fresh.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));

        lock (CandleCacheLock)
            CandleMemoryCache[key] = fresh;

        try
        {
            System.IO.Directory.CreateDirectory(CandleCacheDirectory);
            await using var writeStream = System.IO.File.Create(path);
            await JsonSerializer.SerializeAsync(writeStream, fresh, CandleCacheJsonOptions, ct);
        }
        catch
        {
            // Cache write failures should never break scanning.
        }

        return new CandleCacheResult(fresh.ToList(), false);
    }

    private readonly record struct CandleCacheResult(List<Candle> Candles, bool FromCache);

    private static bool TouchesRecentMarketData(long endMs)
    {
        long freshBoundaryMs = DateTimeOffset.UtcNow.AddDays(-3).ToUnixTimeMilliseconds();
        return endMs >= freshBoundaryMs;
    }

    private static string BuildCandleCacheKey(ProductType productType, string symbol, Granularity granularity, long startMs, long endMs, int limit)
    {
        string safeSymbol = string.Concat(symbol.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));
        return $"{productType}_{safeSymbol}_{granularity}_{limit}_{startMs}_{endMs}";
    }

    private static string GetCandleCachePath(string key)
    {
        return System.IO.Path.Combine(CandleCacheDirectory, key + ".json");
    }

    private static DateTime FloorToGranularity(DateTime utc, Granularity granularity)
    {
        utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return granularity switch
        {
            Granularity.m1 => FloorToMinutes(utc, 1),
            Granularity.m15 => FloorToMinutes(utc, 15),
            Granularity.H1 => FloorToMinutes(utc, 60),
            Granularity.H4 => FloorToMinutes(utc, 240),
            Granularity.D1 => utc.Date,
            _ => utc
        };
    }

    private static async Task<(decimal? BandBreakPct, decimal? RsiMin)> GetOneMinStatsAsync(
        BinanceApi api,
        ProductType productType,
        string symbol,
        DateTime fifteenMinCandleTimeUtc,
        int bbPeriod,
        decimal bbK,
        ScanMode mode,
        CancellationToken ct)
    {
        const int rsiPeriod = 14;

        int warmup = Math.Max(rsiPeriod + 50, bbPeriod + 50);
        DateTime fetchStartUtc = fifteenMinCandleTimeUtc.AddMinutes(-warmup);
        DateTime fetchEndUtc = fifteenMinCandleTimeUtc.AddMinutes(15);

        if (fetchStartUtc < DateTime.UnixEpoch)
            fetchStartUtc = DateTime.UnixEpoch;

        long startMs = new DateTimeOffset(DateTime.SpecifyKind(fetchStartUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        long endMs = new DateTimeOffset(DateTime.SpecifyKind(fetchEndUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();

        var candles1m = await GetHistoryCandlesCachedAsync(
            api,
            productType,
            symbol,
            Granularity.m1,
            startMs,
            endMs,
            200,
            ct);

        if (candles1m.Count <= rsiPeriod)
            return (null, null);

        var rsi = ComputeRsi(candles1m, rsiPeriod);
        var bb1m = Bollinger.Compute(candles1m, bbPeriod, bbK);
        var candle1mByTime = candles1m.ToDictionary(c => c.TimeUtc);
        DateTime targetEndUtc = fifteenMinCandleTimeUtc.AddMinutes(15);
        decimal? rsiMin = null;
        decimal? bandBreakMax = null;

        foreach (var p in rsi)
        {
            if (p.TimeUtc < fifteenMinCandleTimeUtc || p.TimeUtc >= targetEndUtc)
                continue;

            if (!rsiMin.HasValue || p.Value < rsiMin.Value)
                rsiMin = p.Value;
        }

        foreach (var p in bb1m)
        {
            if (p.TimeUtc < fifteenMinCandleTimeUtc || p.TimeUtc >= targetEndUtc)
                continue;

            if (!candle1mByTime.TryGetValue(p.TimeUtc, out var candle1m))
                continue;

            decimal breakPct;
            if (mode == ScanMode.UpperSell_CloseBuy)
            {
                if (p.Upper <= 0m || candle1m.High <= p.Upper)
                    continue;

                breakPct = (candle1m.High - p.Upper) / p.Upper * 100m;
            }
            else
            {
                if (p.Lower <= 0m || candle1m.Low >= p.Lower)
                    continue;

                breakPct = (p.Lower - candle1m.Low) / p.Lower * 100m;
            }

            if (!bandBreakMax.HasValue || breakPct > bandBreakMax.Value)
                bandBreakMax = breakPct;
        }

        return (bandBreakMax, rsiMin);
    }

    private static bool TryGetRealtimeH4MaxUpperBreakPct(
        IReadOnlyList<Candle> h4Candles,
        IReadOnlyList<Candle> oneMinuteCandles,
        DateTime h4TimeUtc,
        int bbPeriod,
        decimal bbK,
        out decimal maxBreakPct)
    {
        maxBreakPct = decimal.MinValue;
        int h4Index = -1;
        for (int i = 0; i < h4Candles.Count; i++)
        {
            if (h4Candles[i].TimeUtc == h4TimeUtc)
            {
                h4Index = i;
                break;
            }
        }

        if (h4Index < bbPeriod - 1)
            return false;

        DateTime h4EndUtc = h4TimeUtc.AddHours(4);
        var h4Window = new List<Candle>(bbPeriod);

        for (int i = h4Index - (bbPeriod - 1); i < h4Index; i++)
            h4Window.Add(h4Candles[i]);

        var partialOneMinutes = oneMinuteCandles
            .Where(c => c.TimeUtc >= h4TimeUtc && c.TimeUtc < h4EndUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        if (partialOneMinutes.Count == 0)
            return false;

        decimal open = partialOneMinutes[0].Open;
        decimal high = decimal.MinValue;
        decimal low = decimal.MaxValue;
        decimal volume = 0m;
        bool found = false;

        foreach (var one in partialOneMinutes)
        {
            if (one.High > high)
                high = one.High;
            if (one.Low < low)
                low = one.Low;
            volume += one.Volume;

            decimal candidatePrice = one.High;
            var currentPartial = new Candle
            {
                TimeUtc = h4TimeUtc,
                Open = open,
                High = high,
                Low = low,
                Close = candidatePrice,
                Volume = volume
            };

            h4Window.Add(currentPartial);
            var bb = Bollinger.Compute(h4Window, bbPeriod, bbK).LastOrDefault();
            h4Window.RemoveAt(h4Window.Count - 1);

            if (bb is null || bb.Upper <= 0m)
                continue;

            decimal breakPct = (candidatePrice - bb.Upper) / bb.Upper * 100m;
            if (!found || breakPct > maxBreakPct)
            {
                maxBreakPct = breakPct;
                found = true;
            }
        }

        return found;
    }

    private static List<(DateTime TimeUtc, decimal Value)> ComputeRsi(IReadOnlyList<Candle> candles, int period)
    {
        var result = new List<(DateTime TimeUtc, decimal Value)>();
        if (candles.Count <= period)
            return result;

        decimal gainSum = 0m;
        decimal lossSum = 0m;

        for (int i = 1; i <= period; i++)
        {
            decimal change = candles[i].Close - candles[i - 1].Close;
            if (change > 0m)
                gainSum += change;
            else
                lossSum -= change;
        }

        decimal avgGain = gainSum / period;
        decimal avgLoss = lossSum / period;
        result.Add((candles[period].TimeUtc, CalcRsi(avgGain, avgLoss)));

        for (int i = period + 1; i < candles.Count; i++)
        {
            decimal change = candles[i].Close - candles[i - 1].Close;
            decimal gain = change > 0m ? change : 0m;
            decimal loss = change < 0m ? -change : 0m;

            avgGain = ((avgGain * (period - 1)) + gain) / period;
            avgLoss = ((avgLoss * (period - 1)) + loss) / period;

            result.Add((candles[i].TimeUtc, CalcRsi(avgGain, avgLoss)));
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

    private static decimal TryParseDecimal(string? s, decimal fallback, decimal min, decimal max)
    {
        if (!decimal.TryParse(s, out var v)) v = fallback;
        if (v < min) v = min;
        if (v > max) v = max;
        return v;
    }

    private static decimal? CalcShortMaePct(decimal entryPrice, decimal? maxHigh)
    {
        if (entryPrice <= 0m || !maxHigh.HasValue)
            return null;

        decimal adverse = maxHigh.Value - entryPrice;
        if (adverse < 0m)
            adverse = 0m;

        return adverse / entryPrice * 100m;
    }

    private static decimal? CalcLongMaePct(decimal entryPrice, decimal? minLow)
    {
        if (entryPrice <= 0m || !minLow.HasValue)
            return null;

        decimal adverse = entryPrice - minLow.Value;
        if (adverse < 0m)
            adverse = 0m;

        return adverse / entryPrice * 100m;
    }

    private static decimal? CalcMaePct(decimal entryPrice, decimal? adverseExtreme, ScanMode mode) =>
        mode == ScanMode.LowerSell_CloseBuy
            ? CalcLongMaePct(entryPrice, adverseExtreme)
            : CalcShortMaePct(entryPrice, adverseExtreme);

    private static decimal GetShortTargetTpPrice(decimal entryPrice, decimal targetProfitPct) =>
        entryPrice * (1m - targetProfitPct / 100m);

    private static decimal GetShortSeed50Leverage10DiePrice(decimal entryPrice) =>
        entryPrice * 6m;

    private static string GetDieText(decimal? maePct, bool? targetTpDie, decimal targetProfitPct)
    {
        if (targetProfitPct > 0m && targetTpDie.HasValue)
            return targetTpDie.Value ? "O" : "X";

        return IsDeadBySeed50Leverage10(maePct) ? "O" : "X";
    }

    private static string GetTargetTpOkText(decimal? maePct, decimal? profitPct, bool? targetTpOk, decimal targetProfitPct)
    {
        if (targetProfitPct > 0m && targetTpOk.HasValue)
            return targetTpOk.Value ? "O" : "X";

        return IsTargetProfitReachable(maePct, profitPct, targetProfitPct) ? "O" : "X";
    }

    private static DateTime FloorToMinutes(DateTime time, int minutes)
    {
        long ticks = TimeSpan.FromMinutes(minutes).Ticks;
        return new DateTime(time.Ticks / ticks * ticks, time.Kind);
    }

    private decimal TargetProfitPct => TryParseDecimal(TargetProfitPctText, 0m, min: 0m, max: 10000m);

    private void RecalculateDieForAllRows()
    {
        decimal targetProfitPct = TargetProfitPct;

        foreach (var row in Tab1m.Rows.Concat(Tab15m.Rows).Concat(Tab1h.Rows).Concat(Tab4h.Rows).Concat(Tab1d.Rows))
        {
            row.Die = IsDeadBySeed50Leverage10(row.MaePctAtUpperNEntry) ? "O" : "X";
            row.TargetTpOk = IsTargetProfitReachable(row.MaePctAtUpperNEntry, row.ProfitPctAtReEnterLow, targetProfitPct) ? "O" : "X";
        }
    }

    private static bool IsTargetProfitReachable(decimal? maePct, decimal? profitPct, decimal targetProfitPct)
    {
        if (IsDeadBySeed50Leverage10(maePct))
            return false;

        if (targetProfitPct <= 0m)
            return true;

        return profitPct.HasValue && profitPct.Value >= targetProfitPct;
    }

    private static bool IsDeadBySeed50Leverage10(decimal? maePct)
    {
        // seed/50 position with 10x leverage loses the whole seed at about 500% adverse move.
        return maePct.HasValue && maePct.Value >= 500m;
    }
}

public sealed class RelayCommand : ICommand
{
    private readonly Predicate<object?>? _can;
    private readonly Action<object?> _run;

    public RelayCommand(Action<object?> run, Predicate<object?>? can = null)
    {
        _run = run;
        _can = can;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _can?.Invoke(parameter) ?? true;

    public void Execute(object? parameter) => _run(parameter);

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class LiveEntrySignal
{
    public DateTime TimeUtc { get; init; }
    public decimal EntryPrice { get; init; }
    public decimal FifteenMinBandBreakPct { get; init; }
    public decimal OneMinBandBreakPct { get; init; }
    public decimal OneMinRsi { get; init; }
    public decimal FifteenMinRsi { get; init; }
    public decimal FifteenMinPrevRsi { get; init; }
    public decimal MaxHighAfterEntryInWindow { get; set; }
    public bool? TargetTpDie { get; set; }
    public bool? TargetTpOk { get; set; }
    public decimal? TargetTpMaePct { get; set; }
}
