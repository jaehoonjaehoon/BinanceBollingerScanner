using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace BinanceBollingerScanner;

public enum ProductType
{
    USDT_FUTURES,
    COIN_FUTURES,
    USDC_FUTURES
}

public enum Granularity
{
    m1,
    m15,
    H1,
    H4,
    D1,
    W1
}

public enum ScanMode
{
    UpperSell_CloseBuy, // 蹂쇰┛? ?곷떒(留ㅻ룄) -> 醫낃?(留ㅼ닔) [??
    LowerSell_CloseBuy  // 蹂쇰┛? ?섎떒(留ㅼ닔) -> 醫낃?(留ㅻ룄) [濡? (enum ?대쫫? ?좎?)
}

public sealed class Candle
{
    public DateTime TimeUtc { get; init; }
    public decimal Open { get; init; }
    public decimal High { get; init; }
    public decimal Low { get; init; }
    public decimal Close { get; init; }
    public decimal Volume { get; init; }
}

public sealed class ScanResultRow : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

    public int RankInSymbol { get; set; } // 1~10

    public string Symbol { get; set; } = "";
    public string ProductType { get; set; } = "";
    public string Granularity { get; set; } = "";

    public decimal BandBreakPct { get; set; }
    public decimal? FifteenMinBandBreakPct { get; set; }
    public decimal? FifteenMinRsiAtBreak { get; set; }
    public decimal? FifteenMinPrevRsiAtBreak { get; set; }
    public decimal? OneMinBandBreakPctAtFifteenMinBreak { get; set; }
    public decimal? OneMinRsiMinAtFifteenMinBreak { get; set; }
    public DateTime? EntrySignalTimeUtc { get; set; }
    public DateTime? EntrySignalTimeKst { get; set; }
    public decimal? EntrySignalPrice { get; set; }
    public decimal? EntrySignalFifteenMinBandBreakPct { get; set; }
    public decimal? EntrySignalOneMinBandBreakPct { get; set; }
    public decimal? EntrySignalOneMinRsi { get; set; }
    public decimal? EntrySignalFifteenMinRsi { get; set; }
    public decimal? EntrySignalFifteenMinPrevRsi { get; set; }
    public decimal? MaePctAtUpperNEntry { get; set; }
    public decimal? TargetTpMaePct { get; set; }

    private string _die = "X";
    public string Die
    {
        get => _die;
        set
        {
            if (_die == value) return;
            _die = value;
            OnPropertyChanged();
        }
    }

    private string _targetTpOk = "O";
    public string TargetTpOk
    {
        get => _targetTpOk;
        set
        {
            if (_targetTpOk == value) return;
            _targetTpOk = value;
            OnPropertyChanged();
        }
    }

    public decimal? NextOpen { get; set; }
    public decimal? NextClose { get; set; }

    public int? CandlesToHighDiv10 { get; set; }
    public decimal? MaxHighAboveWorstHigh { get; set; }
    public int? CandlesToBelowWorstOpen { get; set; }

    // 湲곗〈 而щ읆紐??좎?
    // ?꾩옱 濡쒖쭅???섎?:
    // ??紐⑤뱶: Upper ?대? ?ъ쭊??罹붾뱾 ??/ ?ъ쭊??罹붾뱾??Close
    // 濡?紐⑤뱶: Lower ?대? ?ъ쭊??罹붾뱾 ??/ ?ъ쭊??罹붾뱾??Close
    public int? CandlesToBelowLowerBand { get; set; }
    public decimal? LowAtBelowLowerBand { get; set; }

    // Added: Upper + N% entry price.
    public decimal? EntryPriceUpperNPct { get; set; }
    public int? CandlesToReEnterUpper { get; set; }
    public decimal? TpLowAtReEnter { get; set; }
    public decimal? ProfitPctAtReEnterLow { get; set; }

    public decimal WorstReturnPct { get; set; } // -12.34 (%)

    public DateTime WorstTimeUtc { get; set; }
    public DateTime WorstTimeKst { get; set; }

    public decimal OpenAtWorst { get; set; }
    public decimal CloseAtWorst { get; set; }
    public decimal MidOcAtWorst { get; set; }

    public int? DaysToBreak { get; set; }

    public decimal Close { get; set; }
    public decimal Upper { get; set; }
    public decimal Lower { get; set; }
    public decimal Middle { get; set; }

    public int? DaysToHitMinus5PctFromMinus10Entry { get; set; }
}

public sealed class UiTabState
{
    public Granularity Granularity { get; }
    public ObservableCollection<ScanResultRow> Rows { get; } = new();

    public UiTabState(Granularity g) => Granularity = g;
}
