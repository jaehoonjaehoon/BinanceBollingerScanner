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
    W1,
    m3,
    m5
}

public enum ScanMode
{
    UpperSell_CloseBuy, // 볼린저 상단(매도) -> 종가(매수) [숏]
    LowerSell_CloseBuy  // 볼린저 하단(매수) -> 종가(매도) [롱] (enum 이름은 유지)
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
    // 0 = legacy/unknown, 1 = upper, 2 = lower, 3 = either.
    public int ScanFrameBand { get; set; }
    public int ScanFifteenBand { get; set; }
    public int ScanOneMinuteBand { get; set; }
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

    // 기존 컬럼명 유지
    // 현재 로직상 의미:
    // 숏 모드: Upper 내부 재진입 캔들 수 / 재진입 캔들의 Close
    // 롱 모드: Lower 내부 재진입 캔들 수 / 재진입 캔들의 Close
    public int? CandlesToBelowLowerBand { get; set; }
    public decimal? LowAtBelowLowerBand { get; set; }

    // ✅ 추가: Upper + N% 숏 진입 시뮬레이션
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
