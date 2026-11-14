using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace BinanceBollingerScanner;

public sealed class LongResultExtractionWindow : Window
{
    private static readonly object CandleCacheLock = new();
    private static readonly Dictionary<string, List<Candle>> CandleMemoryCache = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions CandleCacheJsonOptions = new() { WriteIndented = false };
    private static readonly string CandleCacheDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "candle-cache");
    private static readonly string ResultHistoryDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "result-history");

    private readonly List<ScanResultRow> _sourceRows;
    private readonly Granularity _granularity;
    private readonly ProductType _productType;
    private readonly bool _isLong;
    private readonly decimal _scanTargetTpPct;

    private readonly TextBox _initialCapitalText = new() { Text = "10000000", Width = 120 };
    private readonly TextBox _targetTpText = new() { Width = 80 };
    private readonly TextBox _trailMinProfitText = new() { Text = "3", Width = 60 };
    private readonly TextBox _trailStopText = new() { Text = "1", Width = 60 };
    private readonly TextBox _trailMaPeriodText = new() { Text = "20", Width = 50 };
    private readonly TextBox _minBandBreakText = new() { Text = "-2", Width = 80 };
    private readonly TextBox _maxH4BreakText = new() { Text = "16.5", Width = 70 };
    private readonly TextBox _minFifteenBreakText = new() { Text = "8", Width = 80 };
    private readonly TextBox _minPrevFifteenRsiText = new() { Text = "0", Width = 70 };
    private readonly TextBox _minOneMinBreakText = new() { Text = "0", Width = 80 };
    private readonly TextBox _maxRsiText = new() { Text = "0", Width = 80 };
    private readonly TextBox _upperRsiText = new() { Text = "0", Width = 60 };
    private readonly TextBox _entryBreakText = new() { Text = "-2", Width = 60 };
    private readonly TextBox _stopLossPctText = new() { Text = "75", Width = 60 };
    private readonly TextBox _maxHoldingDaysText = new() { Text = "2", Width = 60 };
    private readonly TextBox _weeklyNoBollingerFifteenBreakText = new() { Text = "9", Width = 60 };
    private readonly TextBox _weeklyLowerBreakFifteenBreakText = new() { Text = "8", Width = 60 };
    private readonly TextBox _h4NotCrossedFifteenBreakText = new() { Text = "8", Width = 60 };
    private readonly TextBox _h4MiddleBelowFifteenBreakText = new() { Text = "15", Width = 60 };
    private readonly TextBox _maxFifteenBodyText = new() { Text = "15", Width = 60 };
    private readonly TextBox _maxH1BodyText = new() { Text = "30", Width = 60 };
    private readonly TextBox _maxH4BodyText = new() { Text = "30", Width = 60 };
    private readonly TextBox _earlyFifteenStopBreakText = new() { Text = "11", Width = 60 };
    private readonly TextBox _earlyFifteenStopBodyText = new() { Text = "18", Width = 60 };
    private readonly TextBox _earlyFifteenStopProfitText = new() { Text = "-6", Width = 60 };
    private readonly TextBox _earlyFifteenStopH4BreakText = new() { Text = "0", Width = 60 };
    private readonly TextBox _earlyFifteenStopCposText = new() { Text = "0", Width = 60 };
    private readonly TextBox _entryDivisorText = new() { Text = "20", Width = 80 };
    private readonly TextBox _leverageText = new() { Text = "10", Width = 80 };
    private readonly TextBox _cooldownHoursText = new() { Text = "0", Width = 80 };
    private readonly TextBox _maxConcurrentPositionsText = new() { Text = "3", Width = 60 };
    private readonly TextBox _lossCooldownDaysText = new() { Text = "5", Width = 50 };
    private readonly TextBox _globalLossCooldownDaysText = new() { Text = "1", Width = 50 };
    private readonly TextBox _minD1BreakText = new() { Text = "2", Width = 60 };
    private readonly TextBox _d1HighLookbackText = new() { Text = "20", Width = 50 };
    private readonly TextBox _d1HighNearPctText = new() { Text = "0.5", Width = 50 };
    private readonly DatePicker _extractStartDatePicker = new() { Width = 130 };
    private readonly DatePicker _extractEndDatePicker = new() { Width = 130 };

    private readonly ComboBox _interestModeCombo = new() { Width = 150 };
    private readonly ComboBox _entryPriceModeCombo = new() { Width = 190 };
    private readonly ComboBox _entryTimingModeCombo = new() { Width = 230 };
    private readonly ComboBox _exitModeCombo = new() { Width = 210 };
    private readonly ComboBox _trailMaConditionCombo = new() { Width = 120 };
    private readonly ComboBox _prevH4LowMiddleCombo = new() { Width = 160 };
    private readonly ComboBox _currentH4LowMiddleCombo = new() { Width = 170 };
    private readonly ComboBox _duplicateModeCombo = new() { Width = 190 };
    private readonly ComboBox _oneMinFilterModeCombo = new() { Width = 220 };
    private readonly ComboBox _oneMinRsiDirectionCombo = new() { Width = 150 };
    private readonly CheckBox _allowMaxReEntryCheck = new() { Content = "MAX re-entry", IsChecked = true };
    private readonly CheckBox _lossCooldownCheck = new() { Content = "손절종목 진입금지", IsChecked = false };
    private readonly CheckBox _globalLossCooldownCheck = new() { Content = "손절후 전체 중지", IsChecked = false };
    private readonly CheckBox _useD1BreakFilterCheck = new() { Content = "일봉 이탈 필터", IsChecked = true };
    private readonly CheckBox _useD1HighBreakBlockCheck = new() { Content = "D1 저가 갱신 금지", IsChecked = false };
    private readonly CheckBox _useD1HighNearBlockCheck = new() { Content = "D1 저가 근접 금지", IsChecked = false };
    private readonly CheckBox _skipStoredBreakPrefilterCheck = new() { Content = "H4/15 저장값 사전필터 생략", IsChecked = false };
    private readonly CheckBox _ignoreH4InMaxCheck = new() { Content = "MAX 계산에서 4시간 제외", IsChecked = false };
    private readonly CheckBox _useStopLossCheck = new() { Content = "손절 사용", IsChecked = true };
    private readonly CheckBox _useWeeklyRiskFifteenAdjustCheck = new() { Content = "주봉 15분 보정", IsChecked = true };
    private readonly CheckBox _useH4NotCrossedFifteenAdjustCheck = new() { Content = "H4 미돌파 15분 보정", IsChecked = false };
    private readonly CheckBox _useH4MiddleFifteenAdjustCheck = new() { Content = "H4 중단 15분 보정", IsChecked = false };
    private readonly CheckBox _useFifteenBodyFilterCheck = new() { Content = "15분 Body 필터", IsChecked = true };
    private readonly CheckBox _useH1BodyFilterCheck = new() { Content = "1시간 Body 필터", IsChecked = false };
    private readonly CheckBox _useH4BodyFilterCheck = new() { Content = "4시간 Body 필터", IsChecked = false };
    private readonly CheckBox _useEarlyFifteenStopCheck = new() { Content = "15분 조기손절", IsChecked = true };
    private readonly CheckBox _stopOnDieCheck = new() { Content = "Die 발생 시 종료", IsChecked = true };
    private readonly Button _calcButton = new() { Content = "계산", Width = 90, Height = 30, Margin = new Thickness(16, 0, 0, 0) };
    private readonly Button _cancelButton = new() { Content = "계산 취소", Width = 90, Height = 30, Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
    private readonly Button _toggleLogSizeButton = new() { Content = "로그 크게", Width = 90, Height = 30, Margin = new Thickness(8, 0, 0, 0) };
    private CancellationTokenSource? _calcCts;
    private readonly TextBox _resultText = new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        VerticalScrollBarVisibility = ScrollBarVisibility.Visible,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        FontFamily = new System.Windows.Media.FontFamily("Consolas")
    };

    public LongResultExtractionWindow(List<ScanResultRow> sourceRows, decimal targetProfitPct, Granularity granularity, ProductType productType, ScanMode scanMode)
    {
        _sourceRows = sourceRows;
        _granularity = granularity;
        _productType = productType;
        _isLong = scanMode == ScanMode.LowerSell_CloseBuy;
        _scanTargetTpPct = targetProfitPct;
        _targetTpText.Text = targetProfitPct.ToString("0.####", CultureInfo.InvariantCulture);
        _extractStartDatePicker.SelectedDate = new DateTime(2025, 1, 1);
        _extractEndDatePicker.SelectedDate = DateTime.UtcNow.AddHours(9).Date;
        if (sourceRows.Count > 0)
        {
            var minDate = sourceRows.Min(r => GetEntryTimeKst(r)).Date;
            if (minDate > _extractStartDatePicker.SelectedDate.Value)
                _extractStartDatePicker.SelectedDate = minDate;
        }

        Title = "결과추출";
        Width = 1320;
        Height = 820;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _interestModeCombo.Items.Add("복리: 수익을 다음 투자금에 반영");
        _interestModeCombo.Items.Add("단리: 초기투자금 기준 고정");
        _interestModeCombo.SelectedIndex = 0;

        _exitModeCombo.Items.Add("고정 TP");
        _exitModeCombo.Items.Add("최소익절 + 트레일링 + 1분 MA");
        _exitModeCombo.SelectedIndex = 1;

        _trailMaConditionCombo.Items.Add("MA 조건 없음");
        _trailMaConditionCombo.Items.Add("MA20 위");
        _trailMaConditionCombo.Items.Add("MA20 아래");
        _trailMaConditionCombo.SelectedIndex = 1;

        _duplicateModeCombo.Items.Add("동시 신호 모두 진입");
        _duplicateModeCombo.Items.Add("같은 시각엔 1종목만 진입");
        _duplicateModeCombo.SelectedIndex = 0;

        _oneMinFilterModeCombo.Items.Add("1분봉 이탈률 조건만 사용");
        _oneMinFilterModeCombo.Items.Add("1분봉 RSI 조건만 사용");
        _oneMinFilterModeCombo.Items.Add("1분봉 이탈률과 RSI 둘 다 만족");
        _oneMinFilterModeCombo.Items.Add("1분봉 이탈률 또는 RSI 하나만 만족");
        _oneMinFilterModeCombo.Items.Add("1분봉 RSI <= 하한 또는 >= 상한");
        _oneMinFilterModeCombo.Items.Add("1분봉 이탈률 또는 RSI 범위밖");
        _oneMinFilterModeCombo.Items.Add("1분봉 이탈률과 RSI 범위밖");
        _oneMinFilterModeCombo.SelectedIndex = 1;

        _entryPriceModeCombo.Items.Add("4시간 상단 + 4시간 진입이탈%");
        _entryPriceModeCombo.Items.Add("실전 1분봉 신호가");
        _entryPriceModeCombo.SelectedIndex = 0;

        _entryTimingModeCombo.Items.Add("기존 MAX 방식");
        _entryTimingModeCombo.Items.Add("사용자정의 15m/1m 조건");
        _entryTimingModeCombo.Items.Add("사용자정의2 15m/1m 조건");
        _entryTimingModeCombo.Items.Add("직전15 Upper + 현재15 Close");
        _entryTimingModeCombo.SelectedIndex = 0;

        _oneMinRsiDirectionCombo.Items.Add("RSI <= N");
        _oneMinRsiDirectionCombo.Items.Add("RSI >= N");
        _oneMinRsiDirectionCombo.Items.Add("RSI <= Low OR >= High");
        _oneMinRsiDirectionCombo.SelectedIndex = 1;

        _useStopLossCheck.Content = "손절 사용";
        _useStopLossCheck.IsChecked = true;

        _prevH4LowMiddleCombo.Items.Add("사용 안 함");
        _prevH4LowMiddleCombo.Items.Add("직전 4시간 저가 > 중단");
        _prevH4LowMiddleCombo.Items.Add("직전 4시간 저가 < 중단");
        _prevH4LowMiddleCombo.SelectedIndex = 0;

        _currentH4LowMiddleCombo.Items.Add("사용 안 함");
        _currentH4LowMiddleCombo.Items.Add("현재 4시간 저가 > 중단");
        _currentH4LowMiddleCombo.Items.Add("현재 4시간 저가 < 중단");
        _currentH4LowMiddleCombo.SelectedIndex = 0;

        _calcButton.Click += async (_, _) => await CalculateAsync();
        _cancelButton.Click += (_, _) => _calcCts?.Cancel();

        Content = BuildContent();
        _ = CalculateAsync();
    }

    private UIElement BuildContent()
    {
        var root = new Grid { Margin = new Thickness(12) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var panel = new StackPanel { Orientation = Orientation.Vertical };
        var optionsHost = new ScrollViewer
        {
            Content = panel,
            MaxHeight = 520,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        panel.Children.Add(Section("자금 / 보유",
            Row(
            Labeled("초기 투자금", _initialCapitalText),
            Labeled("수익 반영 방식", _interestModeCombo),
            Labeled("목표 익절률%", _targetTpText),
            Labeled("시드 분할값", _entryDivisorText),
            Labeled("레버리지 배수", _leverageText),
            Labeled("최대 동시보유", _maxConcurrentPositionsText),
            Labeled("동일종목 재진입 대기(h)", _cooldownHoursText),
            Labeled("동시 신호 처리", _duplicateModeCombo))));

        panel.Children.Add(Section("4시간 조건",
            Row(
            Labeled("4시간 최소 이탈%", _minBandBreakText),
            Labeled("4시간 최대 이탈%", _maxH4BreakText),
            Labeled("4시간 진입 이탈%", _entryBreakText),
            Labeled("진입가 기준", _entryPriceModeCombo),
            _skipStoredBreakPrefilterCheck),
            Row(
            Labeled("직전 4시간 저가/중단", _prevH4LowMiddleCombo),
            Labeled("현재 4시간 저가/중단", _currentH4LowMiddleCombo),
            _useH4BodyFilterCheck,
            Labeled("4시간 Body 최대%", _maxH4BodyText),
            _ignoreH4InMaxCheck,
            _useH4NotCrossedFifteenAdjustCheck,
            Labeled("H4 미돌파시 15분%", _h4NotCrossedFifteenBreakText),
            _useH4MiddleFifteenAdjustCheck,
            Labeled("H4 중단아래시 15분%", _h4MiddleBelowFifteenBreakText))));

        panel.Children.Add(Section("15분 / 1분 조건",
            Row(
            Labeled("15분 최소 이탈%", _minFifteenBreakText),
            Labeled("직전15분 RSI 최소", _minPrevFifteenRsiText),
            _useFifteenBodyFilterCheck,
            Labeled("15분 Body 최대%", _maxFifteenBodyText),
            _useH1BodyFilterCheck,
            Labeled("1시간 Body 최대%", _maxH1BodyText),
            _useWeeklyRiskFifteenAdjustCheck,
            Labeled("주봉 없음시 15분%", _weeklyNoBollingerFifteenBreakText),
            Labeled("주봉 하단시 15분%", _weeklyLowerBreakFifteenBreakText)),
            Row(
            Labeled("1분 조건 방식", _oneMinFilterModeCombo),
            Labeled("1분 최소 이탈%", _minOneMinBreakText),
            Labeled("1분 RSI 하한", _maxRsiText),
            Labeled("1분 RSI 조건", _oneMinRsiDirectionCombo),
            Labeled("1분 RSI 상한", _upperRsiText))));

        panel.Children.Add(Section("일봉 조건",
            Row(
            _useD1BreakFilterCheck,
            Labeled("일봉 최소 이탈%", _minD1BreakText),
            _useD1HighBreakBlockCheck,
            Labeled("최근 N일", _d1HighLookbackText),
            _useD1HighNearBlockCheck,
            Labeled("고가 근접%", _d1HighNearPctText))));

        panel.Children.Add(Section("익절 / 손절",
            Row(
            Labeled("익절 방식", _exitModeCombo),
            Labeled("최소익절%", _trailMinProfitText),
            Labeled("트레일링%", _trailStopText),
            Labeled("1분 MA", _trailMaPeriodText),
            Labeled("MA 조건", _trailMaConditionCombo)),
            Row(
            _useStopLossCheck,
            Labeled("손절률%", _stopLossPctText),
            Labeled("보유일수 손절", _maxHoldingDaysText),
            _useEarlyFifteenStopCheck,
            Labeled("조기손절 15분 이탈%", _earlyFifteenStopBreakText),
            Labeled("조기손절 Body%", _earlyFifteenStopBodyText),
            Labeled("조기손절 손실률%", _earlyFifteenStopProfitText),
            Labeled("조기손절 H4이탈%", _earlyFifteenStopH4BreakText),
            Labeled("조기손절 CPos", _earlyFifteenStopCposText),
            _stopOnDieCheck)));

        panel.Children.Add(Section("타점 / 기간 / 중지",
            Row(
            Labeled("타점 조건", _entryTimingModeCombo),
            Labeled("결과 시작일(KST)", _extractStartDatePicker),
            Labeled("결과 종료일(KST)", _extractEndDatePicker)),
            Row(
            _allowMaxReEntryCheck,
            _lossCooldownCheck,
            Labeled("손절종목 금지일", _lossCooldownDaysText),
            _globalLossCooldownCheck,
            Labeled("전체중지일", _globalLossCooldownDaysText))));

        var buttonRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 10) };
        buttonRow.Children.Add(_calcButton);
        buttonRow.Children.Add(_cancelButton);
        buttonRow.Children.Add(_toggleLogSizeButton);

        var closeButton = new Button { Content = "닫기", Width = 90, Height = 30, Margin = new Thickness(8, 0, 0, 0) };
        closeButton.Click += (_, _) => Close();
        buttonRow.Children.Add(closeButton);

        panel.Children.Add(buttonRow);
        bool logExpanded = false;
        _toggleLogSizeButton.Click += (_, _) =>
        {
            logExpanded = !logExpanded;
            optionsHost.MaxHeight = logExpanded ? 260 : 520;
            _toggleLogSizeButton.Content = logExpanded ? "로그 기본" : "로그 크게";
        };

        Grid.SetRow(optionsHost, 0);
        root.Children.Add(optionsHost);

        Grid.SetRow(_resultText, 1);
        root.Children.Add(_resultText);

        return root;
    }

    private static StackPanel Section(string title, params UIElement[] rows)
    {
        var section = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 0, 0, 8) };
        section.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 2, 0, 4)
        });

        foreach (var row in rows)
            section.Children.Add(row);

        return section;
    }

    private static WrapPanel Row(params UIElement[] children)
    {
        var row = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 5) };
        foreach (var child in children)
            row.Children.Add(child);
        return row;
    }

    private static StackPanel Labeled(string label, Control input)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 0) };
        panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        panel.Children.Add(input);
        return panel;
    }

    private async Task CalculateAsync()
    {
        _calcCts?.Cancel();
        _calcCts = new CancellationTokenSource();
        var ct = _calcCts.Token;
        _calcButton.IsEnabled = false;
        _cancelButton.IsEnabled = true;

        try
        {
            decimal initialCapital = ParseDecimal(_initialCapitalText.Text, 1_000_000m, 0m, decimal.MaxValue);
            decimal targetTpPct = ParseDecimal(_targetTpText.Text, 0m, 0m, 10000m);
            decimal trailMinProfitPct = ParseDecimal(_trailMinProfitText.Text, 2m, 0m, 10000m);
            decimal trailStopPct = ParseDecimal(_trailStopText.Text, 1m, 0m, 10000m);
            int trailMaPeriod = (int)ParseDecimal(_trailMaPeriodText.Text, 20m, 2m, 10000m);
            decimal minBandBreak = ParseDecimal(_minBandBreakText.Text, 0m, -10000m, 10000m);
            decimal maxH4Break = ParseDecimal(_maxH4BreakText.Text, 20m, 0m, 10000m);
            decimal minFifteenBreak = ParseDecimal(_minFifteenBreakText.Text, 6m, 0m, 10000m);
            decimal minPrevFifteenRsi = ParseDecimal(_minPrevFifteenRsiText.Text, 0m, 0m, 100m);
            decimal minOneMinBreak = ParseDecimal(_minOneMinBreakText.Text, 0m, 0m, 10000m);
            decimal maxRsi = ParseDecimal(_maxRsiText.Text, 90m, 0m, 100m);
            decimal upperRsi = ParseDecimal(_upperRsiText.Text, 90m, 0m, 100m);
            decimal entryBreakPct = ParseDecimal(_entryBreakText.Text, 0m, -99.9999m, 10000m);
            int entryPriceMode = _entryPriceModeCombo.SelectedIndex;
            int entryTimingMode = _entryTimingModeCombo.SelectedIndex;
            bool ignoreH4InMax = _ignoreH4InMaxCheck.IsChecked == true && entryTimingMode == 0;
            bool resolveTimingFromOneMinute = entryTimingMode is 1 or 2 or 3;
            bool allowReEntryAfterWin = entryTimingMode is 1 or 2 || (_allowMaxReEntryCheck.IsChecked == true && entryTimingMode is 0 or 3);
            bool useStopLoss = _useStopLossCheck.IsChecked == true;
            decimal stopLossPct = ParseDecimal(_stopLossPctText.Text, 75m, 0m, 10000m);
            decimal maxHoldingDays = ParseDecimal(_maxHoldingDaysText.Text, 2m, 0m, 100000m);
            decimal entryDivisor = ParseDecimal(_entryDivisorText.Text, 30m, 1m, 100000m);
            decimal leverage = ParseDecimal(_leverageText.Text, 10m, 1m, 1000m);
            decimal cooldownHours = ParseDecimal(_cooldownHoursText.Text, 0m, 0m, 100000m);
            int maxConcurrentPositions = (int)ParseDecimal(_maxConcurrentPositionsText.Text, 4m, 0m, 100000m);
            bool useLossCooldown = _lossCooldownCheck.IsChecked == true;
            decimal lossCooldownDays = ParseDecimal(_lossCooldownDaysText.Text, 5m, 0m, 100000m);
            bool useGlobalLossCooldown = _globalLossCooldownCheck.IsChecked == true;
            decimal globalLossCooldownDays = ParseDecimal(_globalLossCooldownDaysText.Text, 2m, 0m, 100000m);
            bool useD1BreakFilter = _useD1BreakFilterCheck.IsChecked == true;
            const int d1CalculationMode = 1;
            decimal minD1Break = ParseDecimal(_minD1BreakText.Text, 0m, -10000m, 10000m);
            bool useD1HighBreakBlock = _useD1HighBreakBlockCheck.IsChecked == true;
            int d1HighLookback = (int)ParseDecimal(_d1HighLookbackText.Text, 20m, 1m, 1000m);
            bool useD1HighNearBlock = _useD1HighNearBlockCheck.IsChecked == true;
            decimal d1HighNearPct = ParseDecimal(_d1HighNearPctText.Text, 0.5m, 0m, 10000m);
            bool skipStoredBreakPrefilter = _skipStoredBreakPrefilterCheck.IsChecked == true;
            bool compound = _interestModeCombo.SelectedIndex == 0;
            bool onePerTime = _duplicateModeCombo.SelectedIndex == 1;
            bool stopOnDie = _stopOnDieCheck.IsChecked == true;
            bool useTrailingExit = _exitModeCombo.SelectedIndex == 1;
            int trailMaCondition = _trailMaConditionCombo.SelectedIndex;
            int prevH4LowMiddleMode = _prevH4LowMiddleCombo.SelectedIndex;
            int currentH4LowMiddleMode = _currentH4LowMiddleCombo.SelectedIndex;
            bool useWeeklyRiskFifteenAdjust = _useWeeklyRiskFifteenAdjustCheck.IsChecked == true;
            decimal weeklyNoBollingerFifteenBreak = ParseDecimal(_weeklyNoBollingerFifteenBreakText.Text, minFifteenBreak, 0m, 10000m);
            decimal weeklyLowerBreakFifteenBreak = ParseDecimal(_weeklyLowerBreakFifteenBreakText.Text, minFifteenBreak, 0m, 10000m);
            bool useFifteenBodyFilter = _useFifteenBodyFilterCheck.IsChecked == true;
            decimal maxFifteenBodyPct = ParseDecimal(_maxFifteenBodyText.Text, 20m, 0m, 10000m);
            bool useH1BodyFilter = _useH1BodyFilterCheck.IsChecked == true;
            decimal maxH1BodyPct = ParseDecimal(_maxH1BodyText.Text, 30m, 0m, 10000m);
            bool useH4BodyFilter = _useH4BodyFilterCheck.IsChecked == true;
            decimal maxH4BodyPct = ParseDecimal(_maxH4BodyText.Text, 30m, 0m, 10000m);
            bool useEarlyFifteenStop = _useEarlyFifteenStopCheck.IsChecked == true;
            decimal earlyFifteenStopBreakPct = ParseDecimal(_earlyFifteenStopBreakText.Text, 20m, 0m, 10000m);
            decimal earlyFifteenStopBodyPct = ParseDecimal(_earlyFifteenStopBodyText.Text, 25m, 0m, 10000m);
            decimal earlyFifteenStopProfitPct = ParseDecimal(_earlyFifteenStopProfitText.Text, 0m, -10000m, 10000m);
            decimal earlyFifteenStopH4BreakPct = ParseDecimal(_earlyFifteenStopH4BreakText.Text, 0m, 0m, 10000m);
            decimal earlyFifteenStopCpos = ParseDecimal(_earlyFifteenStopCposText.Text, 0m, 0m, 1m);
            bool useH4NotCrossedFifteenAdjust = _useH4NotCrossedFifteenAdjustCheck.IsChecked == true;
            decimal h4NotCrossedFifteenBreak = ParseDecimal(_h4NotCrossedFifteenBreakText.Text, minFifteenBreak, 0m, 10000m);
            bool useH4MiddleFifteenAdjust = _useH4MiddleFifteenAdjustCheck.IsChecked == true;
            decimal h4MiddleBelowFifteenBreak = ParseDecimal(_h4MiddleBelowFifteenBreakText.Text, minFifteenBreak, 0m, 10000m);
            int oneMinFilterMode = _oneMinFilterModeCombo.SelectedIndex;
            int oneMinRsiDirection = _oneMinRsiDirectionCombo.SelectedIndex;
            DateTime? extractStartKst = _extractStartDatePicker.SelectedDate?.Date;
            DateTime? extractEndExclusiveKst = _extractEndDatePicker.SelectedDate?.Date.AddDays(1);

            if (!useTrailingExit && targetTpPct <= 0m)
            {
                _resultText.Text = "목표 익절률%가 0이면 WIN / DIE를 계산할 수 없습니다.\r\n0보다 큰 TP를 입력해 주세요.";
                return;
            }

            if (useTrailingExit && trailStopPct <= 0m)
            {
                _resultText.Text = "트레일링 방식은 트레일링%가 0보다 커야 합니다.";
                return;
            }

            using var api = new BinanceApi();

            var dateFilteredRows = _sourceRows
                .Where(r => PassExtractionDateRange(GetTradeEntryTimeKst(r, entryPriceMode), extractStartKst, extractEndExclusiveKst))
                .ToList();

            var filtered = dateFilteredRows
                .Where(r => skipStoredBreakPrefilter || resolveTimingFromOneMinute || ignoreH4InMax || PassBandBreakFilter(r, minBandBreak, _isLong))
                .Where(r => skipStoredBreakPrefilter || resolveTimingFromOneMinute || (GetFilterFifteenMinBreakPct(r).HasValue && GetFilterFifteenMinBreakPct(r)!.Value >= minFifteenBreak))
                .Where(r => resolveTimingFromOneMinute || minPrevFifteenRsi <= 0m || (GetFilterPrevFifteenMinRsi(r).HasValue && GetFilterPrevFifteenMinRsi(r)!.Value >= minPrevFifteenRsi))
                .Where(r => resolveTimingFromOneMinute || PassOneMinuteFilter(r, minOneMinBreak, maxRsi, upperRsi, oneMinFilterMode, oneMinRsiDirection))
                .OrderBy(r => GetTradeEntryTimeUtc(r, entryPriceMode))
                .ThenByDescending(r => r.BandBreakPct)
                .ThenBy(r => r.Symbol, StringComparer.Ordinal)
                .ToList();

            if (onePerTime)
            {
                filtered = filtered
                    .GroupBy(r => GetTradeEntryTimeUtc(r, entryPriceMode))
                    .Select(g => g.OrderByDescending(r => r.BandBreakPct).ThenBy(r => r.Symbol, StringComparer.Ordinal).First())
                    .OrderBy(r => GetTradeEntryTimeUtc(r, entryPriceMode))
                    .ToList();
            }

            if (cooldownHours > 0m)
            {
                var lastEntryBySymbol = new Dictionary<string, DateTime>(StringComparer.Ordinal);
                var cooldown = TimeSpan.FromHours((double)cooldownHours);
                filtered = filtered.Where(r =>
                {
                    var entryTime = GetTradeEntryTimeUtc(r, entryPriceMode);
                    if (lastEntryBySymbol.TryGetValue(r.Symbol, out var last) && entryTime - last < cooldown)
                        return false;

                    lastEntryBySymbol[r.Symbol] = entryTime;
                    return true;
                }).ToList();
            }

            if (_granularity == Granularity.H4 && entryTimingMode != 2 && !ignoreH4InMax && !skipStoredBreakPrefilter)
                filtered = await FilterByH4LowerBandExceptionAsync(api, filtered, ct);

            if (prevH4LowMiddleMode > 0 || currentH4LowMiddleMode > 0)
            {
                if (_granularity != Granularity.H4)
                {
                    _resultText.Text = "직전/현재 H4 저가 조건은 H4 탭 결과추출에서만 사용할 수 있습니다.";
                    return;
                }

            }

            if (prevH4LowMiddleMode > 0)
                filtered = await FilterByPrevH4LowMiddleAsync(api, filtered, prevH4LowMiddleMode, ct);

            decimal balance = initialCapital;
            decimal simpleProfit = 0m;
            decimal totalWinProfit = 0m;
            decimal totalStopLossLoss = 0m;
            decimal totalRegularStopLossLoss = 0m;
            decimal totalEarlyStopLossLoss = 0m;
            decimal totalTimeStopPnl = 0m;
            decimal totalDieLoss = 0m;
            int wins = 0;
            int losses = 0;
            int regularLosses = 0;
            int earlyLosses = 0;
            int timeStops = 0;
            int deaths = 0;
            int skippedNoEntry = 0;
            int skippedNoTp = 0;
            int skippedMaxConcurrent = 0;
            int skippedLossCooldown = 0;
            int skippedGlobalLossCooldown = 0;
            int skippedCurrentH4LowMiddle = 0;
            int skippedD1Break = 0;
            int skippedD1HighBreak = 0;
            int skippedD1HighNear = 0;
            int skippedActiveSymbol = 0;
            int rechecked = 0;
            bool stopped = false;
            decimal dieMaePct = entryDivisor / leverage * 100m;
            var tradeLines = new List<string>();
            var tradeSummaries = new List<TradeSummary>();
            var activePositions = new List<ActivePosition>();
            var pendingSettlements = new List<PendingSettlement>();
            var lossCooldownUntilBySymbol = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            DateTime? globalLossCooldownUntilUtc = null;
            var weeklyRiskCandlesCache = new Dictionary<string, IReadOnlyList<Candle>>(StringComparer.Ordinal);
            var weeklyRiskOneMinuteCache = new Dictionary<string, IReadOnlyList<Candle>>(StringComparer.Ordinal);

            string liveLogHeader =
                $"결과추출 계산 시작... 대상 {_granularity}, 조건 통과 {filtered.Count}행\r\n" +
                "거래 로그\r\n" +
                "------------------------------------------------------------\r\n";
            _resultText.Text = liveLogHeader;
            DateTime lastLiveRenderUtc = DateTime.MinValue;

            void RenderLiveLog(string statusLine, bool force = false)
            {
                DateTime nowUtc = DateTime.UtcNow;
                if (!force && (nowUtc - lastLiveRenderUtc).TotalMilliseconds < 250)
                    return;

                lastLiveRenderUtc = nowUtc;
                var live = new StringBuilder();
                live.AppendLine(statusLine);
                live.Append(liveLogHeader);
                foreach (var tradeLine in tradeLines)
                    live.AppendLine(tradeLine);

                _resultText.Text = live.ToString();
                _resultText.ScrollToEnd();
            }

            RenderLiveLog("결과추출 계산 시작...", force: true);

            void AddTradeLine(string line)
            {
                tradeLines.Add(line);
                RenderLiveLog($"진행중... {rechecked}/{filtered.Count} 완료");
            }

            void SettleDue(DateTime upToUtc)
            {
                var due = pendingSettlements
                    .Where(p => p.EndUtc <= upToUtc)
                    .OrderBy(p => p.EndUtc)
                    .ThenBy(p => p.EntryTimeKst)
                    .ToList();

                foreach (var pending in due)
                {
                    pendingSettlements.Remove(pending);
                    SettlePending(pending);
                    if (stopped)
                        break;
                }
            }

            void SettlePending(PendingSettlement pending)
            {
                var tradeCheck = pending.TradeCheck;
                decimal beforeBalance = compound ? balance : initialCapital + simpleProfit;

                if (pending.Outcome == TradeOutcome.Die)
                {
                    deaths++;
                    AddTradeSummary(tradeSummaries, pending.EntryTimeKst, pending.Symbol, "DIE", pending.HoldDuration, tradeCheck);
                    decimal dieLoss = stopOnDie ? beforeBalance : Math.Min(beforeBalance, initialCapital);
                    totalDieLoss += dieLoss;

                    if (stopOnDie)
                    {
                        balance = 0m;
                        AddTradeLine(
                            $"{pending.EntryTimeKst:yyyy-MM-dd HH:mm}  {pending.Symbol,-16} DIE    " +
                            $"Before={beforeBalance:0.####} Entry={pending.EntryMargin:0.####} EntryPx={Format(pending.EntryPrice)} Notional={pending.Notional:0.####} " +
                            $"EntryInfo={pending.EntryDebugInfo} " +
                            $"Loss=-{dieLoss:0.####} After={balance:0.####} Hold={FormatDuration(pending.HoldDuration)} MinLoss={Format(tradeCheck.MaePct)}% " +
                            $"Hit={FormatTime(tradeCheck.HitTimeKst)}");
                        stopped = true;
                        return;
                    }

                    if (compound)
                        balance = 0m;
                    else
                        simpleProfit -= initialCapital;

                    AddTradeLine(
                        $"{pending.EntryTimeKst:yyyy-MM-dd HH:mm}  {pending.Symbol,-16} DIE    " +
                        $"Before={beforeBalance:0.####} Entry={pending.EntryMargin:0.####} EntryPx={Format(pending.EntryPrice)} Notional={pending.Notional:0.####} " +
                        $"EntryInfo={pending.EntryDebugInfo} " +
                        $"Loss=-{dieLoss:0.####} After={(compound ? balance : initialCapital + simpleProfit):0.####} " +
                        $"Hold={FormatDuration(pending.HoldDuration)} MinLoss={Format(tradeCheck.MaePct)}% Hit={FormatTime(tradeCheck.HitTimeKst)}");
                    return;
                }

                if (pending.Outcome == TradeOutcome.Loss)
                {
                    losses++;
                    bool isEarlyStop = tradeCheck.IsEarlyStop;
                    if (isEarlyStop)
                        earlyLosses++;
                    else
                        regularLosses++;

                    string lossLabel = isEarlyStop ? "EARLY_LOSS" : "LOSS";
                    AddTradeSummary(tradeSummaries, pending.EntryTimeKst, pending.Symbol, lossLabel, pending.HoldDuration, tradeCheck);
                    decimal lossPct = tradeCheck.StopLossPct ?? stopLossPct;
                    decimal stopLossAmount = pending.BaseCapital / entryDivisor * leverage * (lossPct / 100m);
                    if (stopLossAmount > beforeBalance)
                        stopLossAmount = beforeBalance;
                    totalStopLossLoss += stopLossAmount;
                    if (isEarlyStop)
                        totalEarlyStopLossLoss += stopLossAmount;
                    else
                        totalRegularStopLossLoss += stopLossAmount;

                    if (compound)
                        balance -= stopLossAmount;
                    else
                        simpleProfit -= stopLossAmount;

                    if (balance < 0m)
                        balance = 0m;

                    decimal afterLossBalance = compound ? balance : initialCapital + simpleProfit;
                    AddTradeLine(
                        $"{pending.EntryTimeKst:yyyy-MM-dd HH:mm}  {pending.Symbol,-16} {lossLabel,-10} " +
                        $"Before={beforeBalance:0.####} Entry={pending.EntryMargin:0.####} EntryPx={Format(pending.EntryPrice)} Notional={pending.Notional:0.####} " +
                        $"EntryInfo={pending.EntryDebugInfo} " +
                        $"Loss=-{stopLossAmount:0.####} After={afterLossBalance:0.####} StopLoss={Format(lossPct)}% Hold={FormatDuration(pending.HoldDuration)} MinLoss={Format(tradeCheck.MaePct)}% " +
                        $"Hit={FormatTime(tradeCheck.HitTimeKst)}{FormatTradeDebug(tradeCheck)}");
                    if (useLossCooldown && lossCooldownDays > 0m && tradeCheck.HitTimeKst.HasValue)
                    {
                        lossCooldownUntilBySymbol[pending.Symbol] = tradeCheck.HitTimeKst.Value
                            .AddHours(-9)
                            .AddDays((double)lossCooldownDays);
                    }

                    if (useGlobalLossCooldown && globalLossCooldownDays > 0m && tradeCheck.HitTimeKst.HasValue)
                    {
                        var blockedUntilUtc = tradeCheck.HitTimeKst.Value
                            .AddHours(-9)
                            .AddDays((double)globalLossCooldownDays);
                        if (!globalLossCooldownUntilUtc.HasValue || blockedUntilUtc > globalLossCooldownUntilUtc.Value)
                            globalLossCooldownUntilUtc = blockedUntilUtc;
                    }
                    return;
                }

                if (pending.Outcome == TradeOutcome.TimeStop)
                {
                    timeStops++;
                    AddTradeSummary(tradeSummaries, pending.EntryTimeKst, pending.Symbol, "TIME_STOP", pending.HoldDuration, tradeCheck);
                    decimal timeStopExitProfitPct = tradeCheck.ExitProfitPct ?? 0m;
                    decimal timeStopPnl = pending.BaseCapital / entryDivisor * leverage * (timeStopExitProfitPct / 100m);
                    if (timeStopPnl < 0m && -timeStopPnl > beforeBalance)
                        timeStopPnl = -beforeBalance;
                    totalTimeStopPnl += timeStopPnl;

                    if (compound)
                        balance += timeStopPnl;
                    else
                        simpleProfit += timeStopPnl;

                    if (balance < 0m)
                        balance = 0m;

                    decimal afterTimeStopBalance = compound ? balance : initialCapital + simpleProfit;
                    AddTradeLine(
                        $"{pending.EntryTimeKst:yyyy-MM-dd HH:mm}  {pending.Symbol,-16} TIME_STOP " +
                        $"Before={beforeBalance:0.####} Entry={pending.EntryMargin:0.####} EntryPx={Format(pending.EntryPrice)} Notional={pending.Notional:0.####} " +
                        $"EntryInfo={pending.EntryDebugInfo} " +
                        $"PnL={timeStopPnl:+0.####;-0.####;0} After={afterTimeStopBalance:0.####} ExitProfit={Format(timeStopExitProfitPct)}% Hold={FormatDuration(pending.HoldDuration)} MinLoss={Format(tradeCheck.MaePct)}% " +
                        $"Hit={FormatTime(tradeCheck.HitTimeKst)}{FormatPostExit(tradeCheck)}");
                    return;
                }

                wins++;
                AddTradeSummary(tradeSummaries, pending.EntryTimeKst, pending.Symbol, "WIN", pending.HoldDuration, tradeCheck);
                decimal exitProfitPct = tradeCheck.ExitProfitPct ?? targetTpPct;
                decimal tradeProfit = pending.BaseCapital / entryDivisor * leverage * (exitProfitPct / 100m);
                totalWinProfit += tradeProfit;

                if (compound)
                    balance += tradeProfit;
                else
                    simpleProfit += tradeProfit;

                decimal afterBalance = compound ? balance : initialCapital + simpleProfit;
                AddTradeLine(
                    $"{pending.EntryTimeKst:yyyy-MM-dd HH:mm}  {pending.Symbol,-16} WIN    " +
                    $"Before={beforeBalance:0.####} Entry={pending.EntryMargin:0.####} EntryPx={Format(pending.EntryPrice)} Notional={pending.Notional:0.####} " +
                    $"EntryInfo={pending.EntryDebugInfo} " +
                    $"PnL=+{tradeProfit:0.####} After={afterBalance:0.####} ExitProfit={Format(exitProfitPct)}% Hold={FormatDuration(pending.HoldDuration)} MaxProfit={Format(tradeCheck.MaxProfitPct)}% MinLoss={Format(tradeCheck.MaePct)}% " +
                    $"Hit={FormatTime(tradeCheck.HitTimeKst)}{FormatTradeDebug(tradeCheck)}{FormatPostExit(tradeCheck)}");
            }

            var resolvedCandidates = new List<ResolvedTradeCandidate>(filtered.Count);
            var finalD1SessionOneMinuteCache = new Dictionary<(string Symbol, DateTime D1TimeUtc), IReadOnlyList<Candle>>();
            for (int i = 0; i < filtered.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var row = filtered[i];
                RenderLiveLog($"진입시각 계산중... {i + 1}/{filtered.Count} {row.Symbol} {GetTradeEntryTimeKst(row, entryPriceMode):yyyy-MM-dd HH:mm}");

                void EntryResolveProgress(DateTime cursorUtc) =>
                    RenderLiveLog($"진입시각 계산중... {i + 1}/{filtered.Count} {row.Symbol} / 1분봉 {cursorUtc.AddHours(9):yyyy-MM-dd HH:mm}~");

                var entry = await ResolveTradeEntryAsync(
                    api,
                    row,
                    entryPriceMode,
                    entryTimingMode,
                    entryBreakPct,
                    minBandBreak,
                    maxH4Break,
                    minFifteenBreak,
                    minOneMinBreak,
                    maxRsi,
                    upperRsi,
                    oneMinFilterMode,
                    oneMinRsiDirection,
                    ignoreH4InMax,
                    useD1BreakFilter,
                    minD1Break,
                    useD1HighBreakBlock,
                    d1HighLookback,
                    useD1HighNearBlock,
                    d1HighNearPct,
                    d1CalculationMode,
                    currentH4LowMiddleMode,
                    useWeeklyRiskFifteenAdjust,
                    weeklyNoBollingerFifteenBreak,
                    weeklyLowerBreakFifteenBreak,
                    useH4NotCrossedFifteenAdjust,
                    h4NotCrossedFifteenBreak,
                    useH4MiddleFifteenAdjust,
                    h4MiddleBelowFifteenBreak,
                    weeklyRiskCandlesCache,
                    weeklyRiskOneMinuteCache,
                    useFifteenBodyFilter,
                    maxFifteenBodyPct,
                    useH1BodyFilter,
                    maxH1BodyPct,
                    useH4BodyFilter,
                    maxH4BodyPct,
                    EntryResolveProgress,
                    ct,
                    null);
                resolvedCandidates.Add(new ResolvedTradeCandidate(row, entry));
            }

            resolvedCandidates = resolvedCandidates
                .Where(c => PassExtractionDateRange(c.Entry.TimeUtc.AddHours(9), extractStartKst, extractEndExclusiveKst))
                .OrderBy(c => c.Entry.TimeUtc)
                .ThenByDescending(c => c.Row.BandBreakPct)
                .ThenBy(c => c.Row.Symbol, StringComparer.Ordinal)
                .ToList();

            if (currentH4LowMiddleMode > 0 && entryPriceMode == 1)
            {
                var realtimeFiltered = await FilterResolvedByCurrentH4LowMiddleAsync(
                    api,
                    resolvedCandidates,
                    currentH4LowMiddleMode,
                    ct);
                skippedCurrentH4LowMiddle = resolvedCandidates.Count - realtimeFiltered.Count;
                resolvedCandidates = realtimeFiltered;
            }

            int CompareResolvedCandidate(ResolvedTradeCandidate a, ResolvedTradeCandidate b)
            {
                int cmp = a.Entry.TimeUtc.CompareTo(b.Entry.TimeUtc);
                if (cmp != 0) return cmp;
                cmp = b.Row.BandBreakPct.CompareTo(a.Row.BandBreakPct);
                if (cmp != 0) return cmp;
                return string.Compare(a.Row.Symbol, b.Row.Symbol, StringComparison.Ordinal);
            }

            void InsertResolvedCandidateAfterCurrent(int currentIndex, ResolvedTradeCandidate candidate)
            {
                int insertIndex = currentIndex + 1;
                while (insertIndex < resolvedCandidates.Count &&
                       CompareResolvedCandidate(resolvedCandidates[insertIndex], candidate) <= 0)
                {
                    insertIndex++;
                }

                resolvedCandidates.Insert(insertIndex, candidate);
            }

            for (int i = 0; i < resolvedCandidates.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var candidate = resolvedCandidates[i];
                var row = candidate.Row;
                var entry = candidate.Entry;
                var entryTimeUtc = entry.TimeUtc;
                var entryTimeKst = entry.TimeUtc.AddHours(9);
                decimal? entryPrice = entry.Price;
                bool skipEntryCandle = entry.SkipEntryCandle;
                SettleDue(entryTimeUtc);
                if (stopped)
                    break;

                activePositions.RemoveAll(position => position.EndUtc <= entryTimeUtc);

                void Progress(DateTime cursorUtc) =>
                    RenderLiveLog($"진행중... {i + 1}/{resolvedCandidates.Count} 조회중: {row.Symbol} {entryTimeKst:yyyy-MM-dd HH:mm} / 1분봉 {cursorUtc.AddHours(9):yyyy-MM-dd HH:mm}~");

                if (entryPrice.HasValue &&
                    useGlobalLossCooldown &&
                    globalLossCooldownDays > 0m &&
                    globalLossCooldownUntilUtc.HasValue &&
                    entryTimeUtc < globalLossCooldownUntilUtc.Value)
                {
                    skippedGlobalLossCooldown++;
                    AddTradeLine(
                        $"{entryTimeKst:yyyy-MM-dd HH:mm}  {row.Symbol,-16} SKIP_GLOBAL_LOSS_COOLDOWN " +
                        $"EntryPx={Format(entryPrice)} BlockedUntil={globalLossCooldownUntilUtc.Value.AddHours(9):yyyy-MM-dd HH:mm} Reason=recent stop loss, all new entries paused");
                    continue;
                }

                if (entryPrice.HasValue &&
                    useLossCooldown &&
                    lossCooldownDays > 0m &&
                    lossCooldownUntilBySymbol.TryGetValue(row.Symbol, out var blockedUntilUtc) &&
                    entryTimeUtc < blockedUntilUtc)
                {
                    skippedLossCooldown++;
                    AddTradeLine(
                        $"{entryTimeKst:yyyy-MM-dd HH:mm}  {row.Symbol,-16} SKIP_LOSS_COOLDOWN " +
                        $"EntryPx={Format(entryPrice)} BlockedUntil={blockedUntilUtc.AddHours(9):yyyy-MM-dd HH:mm} Reason=recent stop loss");
                    continue;
                }

                if (entryPrice.HasValue && (useD1BreakFilter || useD1HighBreakBlock || useD1HighNearBlock))
                {
                    DateTime finalD1TimeUtc = await ResolveFrameTimeUtcAsync(api, row.Symbol, Granularity.D1, entryTimeUtc, Progress, ct);
                    var finalD1CacheByTime = new Dictionary<DateTime, IReadOnlyList<Candle>>();
                    if (finalD1SessionOneMinuteCache.TryGetValue((row.Symbol, finalD1TimeUtc), out var cachedFinalD1OneMinutes))
                        finalD1CacheByTime[finalD1TimeUtc] = cachedFinalD1OneMinutes;

                    decimal? d1Break = useD1BreakFilter
                        ? await GetRealtimeD1BreakPctAsync(
                            api,
                            row.Symbol,
                            entryPrice.Value,
                            entryTimeUtc,
                            finalD1CacheByTime,
                            d1CalculationMode,
                            Progress,
                            ct)
                        : null;
                    if (finalD1CacheByTime.TryGetValue(finalD1TimeUtc, out var loadedFinalD1OneMinutes))
                        finalD1SessionOneMinuteCache[(row.Symbol, finalD1TimeUtc)] = loadedFinalD1OneMinutes;

                    if (useD1BreakFilter && (!d1Break.HasValue || d1Break.Value < minD1Break))
                    {
                        skippedD1Break++;
                        AddTradeLine(
                            $"{entryTimeKst:yyyy-MM-dd HH:mm}  {row.Symbol,-16} SKIP_D1_BREAK " +
                            $"EntryPx={Format(entryPrice)} D1Br={(d1Break.HasValue ? Format(d1Break.Value) : "-")}% Min={Format(minD1Break)}% Reason=D1 realtime break below filter");
                        continue;
                    }

                    if (useD1HighBreakBlock || useD1HighNearBlock)
                    {
                        var d1Extreme = await GetRealtimeD1ExtremeStateAsync(
                            api,
                            row.Symbol,
                            entryPrice.Value,
                            entryTimeUtc,
                            d1HighLookback,
                            finalD1CacheByTime,
                            Progress,
                            ct);

                        if (d1Extreme is null)
                        {
                            skippedD1HighBreak++;
                            AddTradeLine(
                                $"{entryTimeKst:yyyy-MM-dd HH:mm}  {row.Symbol,-16} SKIP_D1_LOW_DATA " +
                                $"EntryPx={Format(entryPrice)} Reason=D1 low filter data missing");
                            continue;
                        }

                        if (useD1HighBreakBlock && d1Extreme.Value.BreaksRecentExtreme)
                        {
                            skippedD1HighBreak++;
                            AddTradeLine(
                                $"{entryTimeKst:yyyy-MM-dd HH:mm}  {row.Symbol,-16} SKIP_D1_LOW_BREAK " +
                                $"EntryPx={Format(entryPrice)} CurLow={Format(d1Extreme.Value.CurrentExtreme)} Recent{d1HighLookback}Low={Format(d1Extreme.Value.RecentExtreme)} Reason=D1 current low breaks recent low");
                            continue;
                        }

                        if (useD1HighNearBlock &&
                            d1HighNearPct > 0m &&
                            d1Extreme.Value.EntryDistanceFromCurrentExtremePct.HasValue &&
                            d1Extreme.Value.EntryDistanceFromCurrentExtremePct.Value <= d1HighNearPct)
                        {
                            skippedD1HighNear++;
                            AddTradeLine(
                                $"{entryTimeKst:yyyy-MM-dd HH:mm}  {row.Symbol,-16} SKIP_D1_LOW_NEAR " +
                                $"EntryPx={Format(entryPrice)} CurLow={Format(d1Extreme.Value.CurrentExtreme)} Gap={Format(d1Extreme.Value.EntryDistanceFromCurrentExtremePct)}% MaxGap={Format(d1HighNearPct)}% Reason=entry too close to current D1 low");
                            continue;
                        }
                    }
                }

                if (entryPrice.HasValue && activePositions.Any(position => position.Symbol == row.Symbol))
                {
                    skippedActiveSymbol++;
                    AddTradeLine(
                        $"{entryTimeKst:yyyy-MM-dd HH:mm}  {row.Symbol,-16} SKIP_ACTIVE_SYMBOL " +
                        $"EntryPx={Format(entryPrice)} Reason=same symbol position is already active");
                    continue;
                }

                if (entryPrice.HasValue && maxConcurrentPositions > 0 && activePositions.Count >= maxConcurrentPositions)
                {
                    skippedMaxConcurrent++;
                    AddTradeLine(
                        $"{entryTimeKst:yyyy-MM-dd HH:mm}  {row.Symbol,-16} SKIP_MAX " +
                        $"Active={activePositions.Count}/{maxConcurrentPositions} EntryPx={Format(entryPrice)} Reason=max concurrent positions");
                    continue;
                }

                _resultText.Text = $"결과추출 재계산 중... {i + 1}/{resolvedCandidates.Count}\r\n" +
                                   $"현재: {row.Symbol} {entryTimeKst:yyyy-MM-dd HH:mm}\r\n" +
                                   "목표 익절률을 기준으로 TP / Die 시점을 다시 조회하고 있습니다.";

                RenderLiveLog($"진행중... {i + 1}/{resolvedCandidates.Count} 조회중: {row.Symbol} {entryTimeKst:yyyy-MM-dd HH:mm}");

                var tradeCheck = !entryPrice.HasValue
                    ? new TradeCheckResult(TradeOutcome.NoEntry, null, null, null, null)
                    : useTrailingExit
                        ? await RecheckTrailingTradeAsync(api, row, entryPrice, entryTimeUtc, skipEntryCandle, trailMinProfitPct, trailStopPct, trailMaPeriod, trailMaCondition, dieMaePct, useStopLoss, stopLossPct, maxHoldingDays, useEarlyFifteenStop, earlyFifteenStopBreakPct, earlyFifteenStopBodyPct, earlyFifteenStopProfitPct, earlyFifteenStopH4BreakPct, earlyFifteenStopCpos, Progress, ct)
                        : await RecheckTradeAsync(api, row, entryPrice, entryTimeUtc, skipEntryCandle, targetTpPct, dieMaePct, useStopLoss, stopLossPct, maxHoldingDays, useEarlyFifteenStop, earlyFifteenStopBreakPct, earlyFifteenStopBodyPct, earlyFifteenStopProfitPct, earlyFifteenStopH4BreakPct, earlyFifteenStopCpos, Progress, ct);

                if (entryPrice.HasValue &&
                    tradeCheck.Outcome == TradeOutcome.Win &&
                    tradeCheck.HitTimeKst.HasValue)
                {
                    var postExit = await AnalyzePostExitAsync(
                        api,
                        row.Symbol,
                        entryPrice.Value,
                        tradeCheck.HitTimeKst.Value,
                        tradeCheck.ExitProfitPct,
                        Progress,
                        ct);

                    if (postExit is not null)
                    {
                        tradeCheck = tradeCheck with
                        {
                            PostExitMaxProfitPct = postExit.MaxProfitPct,
                            MissedAfterExitPct = postExit.MissedProfitPct,
                            PostExitLowTimeKst = postExit.LowTimeKst
                        };
                    }
                }

                rechecked++;

                decimal beforeBalance = compound ? balance : initialCapital + simpleProfit;
                decimal baseCapital = compound ? balance : initialCapital;
                decimal entryMargin = baseCapital / entryDivisor;
                decimal notional = entryMargin * leverage;
                TimeSpan? holdDuration = GetHoldDuration(entryTimeUtc, tradeCheck.HitTimeKst, tradeCheck.Outcome);
                bool noEntry = tradeCheck.Outcome == TradeOutcome.NoEntry;

                if (noEntry)
                {
                    skippedNoEntry++;
                    AddTradeLine(
                        $"{entryTimeKst:yyyy-MM-dd HH:mm}  {row.Symbol,-16} NO_ENTRY " +
                        $"Before={beforeBalance:0.####} Entry={entryMargin:0.####} EntryPx={Format(entryPrice)} Notional={notional:0.####} " +
                        $"Reason={entry.DebugInfo}");
                    continue;
                }

                if (tradeCheck.Outcome == TradeOutcome.NoTp)
                {
                    activePositions.Add(new ActivePosition(row.Symbol, GetPositionEndUtc(tradeCheck.HitTimeKst)));
                    skippedNoTp++;
                    AddTradeSummary(tradeSummaries, entryTimeKst, row.Symbol, "NO_TP", holdDuration, tradeCheck);
                    AddTradeLine(
                        $"{entryTimeKst:yyyy-MM-dd HH:mm}  {row.Symbol,-16} NO_TP  " +
                        $"Before={beforeBalance:0.####} Entry={entryMargin:0.####} EntryPx={Format(entryPrice)} Notional={notional:0.####} " +
                        $"After={beforeBalance:0.####} Hold={FormatDuration(holdDuration)} MaxProfit={Format(tradeCheck.MaxProfitPct)}% MinLoss={Format(tradeCheck.MaePct)}%");
                    continue;
                }

                activePositions.Add(new ActivePosition(row.Symbol, GetPositionEndUtc(tradeCheck.HitTimeKst)));
                pendingSettlements.Add(new PendingSettlement(
                    GetPositionEndUtc(tradeCheck.HitTimeKst),
                    entryTimeKst,
                    row.Symbol,
                    tradeCheck.Outcome,
                    entryPrice,
                    baseCapital,
                    entryMargin,
                    notional,
                    holdDuration,
                    entry.DebugInfo,
                    tradeCheck));

                if (tradeCheck.Outcome == TradeOutcome.Win &&
                    entryPriceMode != 1 &&
                    allowReEntryAfterWin &&
                    tradeCheck.HitTimeKst.HasValue)
                {
                    DateTime nextSearchStartUtc = tradeCheck.HitTimeKst.Value.AddHours(-9).AddMinutes(1);
                    DateTime rowWindowEndUtc = row.WorstTimeUtc + GetGranularityDuration(_granularity);
                    if (nextSearchStartUtc < rowWindowEndUtc)
                    {
                        void ReEntryResolveProgress(DateTime cursorUtc) =>
                            RenderLiveLog($"REENTRY 탐색중... {row.Symbol} / 1분봉 {cursorUtc.AddHours(9):yyyy-MM-dd HH:mm}~");

                        var nextEntry = await ResolveTradeEntryAsync(
                            api,
                            row,
                            entryPriceMode,
                            entryTimingMode,
                            entryBreakPct,
                            minBandBreak,
                            maxH4Break,
                            minFifteenBreak,
                            minOneMinBreak,
                            maxRsi,
                            upperRsi,
                            oneMinFilterMode,
                            oneMinRsiDirection,
                            ignoreH4InMax,
                            useD1BreakFilter,
                            minD1Break,
                            useD1HighBreakBlock,
                            d1HighLookback,
                            useD1HighNearBlock,
                            d1HighNearPct,
                            d1CalculationMode,
                            currentH4LowMiddleMode,
                            useWeeklyRiskFifteenAdjust,
                            weeklyNoBollingerFifteenBreak,
                            weeklyLowerBreakFifteenBreak,
                            useH4NotCrossedFifteenAdjust,
                            h4NotCrossedFifteenBreak,
                            useH4MiddleFifteenAdjust,
                            h4MiddleBelowFifteenBreak,
                            weeklyRiskCandlesCache,
                            weeklyRiskOneMinuteCache,
                            useFifteenBodyFilter,
                            maxFifteenBodyPct,
                            useH1BodyFilter,
                            maxH1BodyPct,
                            useH4BodyFilter,
                            maxH4BodyPct,
                            ReEntryResolveProgress,
                            ct,
                            nextSearchStartUtc);

                        if (nextEntry.Price.HasValue && nextEntry.TimeUtc < rowWindowEndUtc)
                        {
                            nextEntry = nextEntry with
                            {
                                DebugInfo = $"{nextEntry.DebugInfo}, ReEntryAfter={tradeCheck.HitTimeKst.Value:yyyy-MM-dd HH:mm}"
                            };
                            InsertResolvedCandidateAfterCurrent(i, new ResolvedTradeCandidate(row, nextEntry));
                        }
                    }
                }
            }

            if (!stopped)
                SettleDue(DateTime.MaxValue);

            if (!compound)
                balance = initialCapital + simpleProfit;

            var sb = new StringBuilder();
            sb.AppendLine($"대상 탭: {_granularity}");
            sb.AppendLine($"원본 결과 행: {_sourceRows.Count}");
            sb.AppendLine($"결과추출 기간 필터 행: {dateFilteredRows.Count}");
            sb.AppendLine($"조건 통과 행: {filtered.Count}");
            sb.AppendLine($"TP 재계산 행: {rechecked}");
            sb.AppendLine($"D1 계산 방식: {FormatD1CalculationMode()}");

            if (resolvedCandidates.Count > 0)
            {
                sb.AppendLine($"최저기간: {resolvedCandidates.Min(c => c.Entry.TimeUtc).AddHours(9):yyyy-MM-dd HH:mm}");
                sb.AppendLine($"최대기간: {resolvedCandidates.Max(c => c.Entry.TimeUtc).AddHours(9):yyyy-MM-dd HH:mm}");
            }
            else
            {
                sb.AppendLine("최저기간: -");
                sb.AppendLine("최대기간: -");
            }

            sb.AppendLine();
            sb.AppendLine($"초기투자금: {initialCapital:0.####}");
            sb.AppendLine($"최종금액: {balance:0.####}");
            sb.AppendLine($"총수익: {balance - initialCapital:0.####}");
            sb.AppendLine($"총수익률: {Percent(balance, initialCapital):0.####}%");
            sb.AppendLine($"계산방식: {(compound ? "복리" : "단리")}");
            sb.AppendLine($"Target TP: {targetTpPct:0.####}%");
            sb.AppendLine($"손절: {(useStopLoss ? $"사용, {stopLossPct:0.####}%" : "미사용")}");
            sb.AppendLine($"보유일수 손절: {(maxHoldingDays > 0m ? $"{maxHoldingDays:0.####}일" : "미사용")}");
            sb.AppendLine($"익절 방식: {(useTrailingExit ? $"최소익절 {trailMinProfitPct:0.####}% + 트레일링 {trailStopPct:0.####}% + 1분 MA{trailMaPeriod} {_trailMaConditionCombo.SelectedItem}" : "고정 TP")}");
            if (!useTrailingExit && targetTpPct != _scanTargetTpPct)
                sb.AppendLine($"참고: 스캔 TP({_scanTargetTpPct:0.####}%)와 달라서 결과추출에서 선택한 TP로 다시 조회 및 계산했습니다.");
            int effectiveSummaryRsiDirection = oneMinFilterMode is 4 or 5 or 6 ? 2 : oneMinRsiDirection;
            sb.AppendLine($"필터: 탭이탈>={minBandBreak:0.####}%, 15m이탈>={minFifteenBreak:0.####}%, 직전15mRSI>={minPrevFifteenRsi:0.####}, 1m필터={_oneMinFilterModeCombo.SelectedItem}, 1m이탈>={minOneMinBreak:0.####}%, {FormatRsiFilter(maxRsi, upperRsi, effectiveSummaryRsiDirection)}");
            sb.AppendLine($"H4/15 저장값 사전필터: {(skipStoredBreakPrefilter ? "생략, 1분봉 진입시점 재계산만 사용" : "사용")}");
            sb.AppendLine($"H4 이탈률 최대 필터: {(maxH4Break > 0m ? $"{maxH4Break:0.####}% 미만" : "사용 안 함")}");
            sb.AppendLine($"직전 H4 저가 조건: {_prevH4LowMiddleCombo.SelectedItem}");
            sb.AppendLine($"현재 H4 저가 조건: {_currentH4LowMiddleCombo.SelectedItem}");
            sb.AppendLine($"D1 이탈률 필터: {(useD1BreakFilter ? $"{minD1Break:0.####}% 이상" : "사용 안 함")}");
            sb.AppendLine($"D1 저가 갱신 금지: {(useD1HighBreakBlock ? $"사용, 최근 {d1HighLookback}일" : "사용 안 함")}");
            sb.AppendLine($"D1 저가 근접 금지: {(useD1HighNearBlock && d1HighNearPct > 0m ? $"사용, {d1HighNearPct:0.####}% 이내" : "사용 안 함")}");
            sb.AppendLine($"15분 Body 필터: {(useFifteenBodyFilter && maxFifteenBodyPct > 0m ? $"{maxFifteenBodyPct:0.####}% 이하" : "사용 안 함")}");
            sb.AppendLine($"1시간 Body 필터: {(useH1BodyFilter && maxH1BodyPct > 0m ? $"{maxH1BodyPct:0.####}% 이하" : "사용 안 함")}");
            sb.AppendLine($"4시간 Body 필터: {(useH4BodyFilter && maxH4BodyPct > 0m ? $"{maxH4BodyPct:0.####}% 이하" : "사용 안 함")}");
            sb.AppendLine($"15분 조기손절: {(useEarlyFifteenStop && earlyFifteenStopBreakPct > 0m && earlyFifteenStopBodyPct > 0m ? $"15분이탈 {earlyFifteenStopBreakPct:0.####}% 이상 + Body {earlyFifteenStopBodyPct:0.####}% 이상{(earlyFifteenStopProfitPct < 0m ? $" + 수익률 {earlyFifteenStopProfitPct:0.####}% 이하" : string.Empty)}{(earlyFifteenStopH4BreakPct > 0m ? $" + H4이탈 {earlyFifteenStopH4BreakPct:0.####}% 이상" : string.Empty)}{(earlyFifteenStopCpos > 0m ? $" + CPos {earlyFifteenStopCpos:0.####} 이상" : string.Empty)}" : "사용 안 함")}");
            sb.AppendLine($"주봉 15m 보정: {(useWeeklyRiskFifteenAdjust ? $"사용, 주봉없음 {weeklyNoBollingerFifteenBreak:0.####}%, 주봉하단 {weeklyLowerBreakFifteenBreak:0.####}%" : "사용 안 함")}");
            sb.AppendLine($"H4미돌파 15m 보정: {(useH4NotCrossedFifteenAdjust ? $"사용, {h4NotCrossedFifteenBreak:0.####}%" : "사용 안 함")}");
            sb.AppendLine($"H4중단 15m 보정: {(useH4MiddleFifteenAdjust ? $"사용, 중단아래 {h4MiddleBelowFifteenBreak:0.####}%" : "사용 안 함")}");
            sb.AppendLine($"진입분할/레버리지: 1/{entryDivisor:0.####}, {leverage:0.####}x");
            sb.AppendLine($"타점 조건: {_entryTimingModeCombo.SelectedItem}");
            sb.AppendLine($"결과추출 기간(KST): {FormatDateRange(extractStartKst, extractEndExclusiveKst)}");
            sb.AppendLine($"Die MAE 기준: {dieMaePct:0.####}%");
            sb.AppendLine($"동시진입: {(onePerTime ? "같은 시각 1개만" : "전부 진입")}");
            sb.AppendLine($"동일종목 쿨다운: {cooldownHours:0.####}h");
            sb.AppendLine($"손절종목 진입금지: {(useLossCooldown && lossCooldownDays > 0m ? $"{lossCooldownDays:0.####}일" : "사용 안 함")}");
            sb.AppendLine($"손절후 전체 중지: {(useGlobalLossCooldown && globalLossCooldownDays > 0m ? $"{globalLossCooldownDays:0.####}일" : "사용 안 함")}");
            sb.AppendLine($"최대 동시보유: {(maxConcurrentPositions > 0 ? maxConcurrentPositions.ToString(CultureInfo.InvariantCulture) : "제한 없음")}");
            sb.AppendLine($"익절 후 재진입: {(allowReEntryAfterWin ? "예" : "아니오")}");
            sb.AppendLine($"Die 발생 시 종료: {(stopOnDie ? "예" : "아니오")}");
            sb.AppendLine();
            sb.AppendLine($"성공 진입: {wins}");
            sb.AppendLine($"손절 발생: {losses}");
            sb.AppendLine($"  - 일반 손절: {regularLosses}");
            sb.AppendLine($"  - 15분 조기손절: {earlyLosses}");
            sb.AppendLine($"보유일수 손절: {timeStops}");
            sb.AppendLine($"Die 발생: {deaths}");
            sb.AppendLine($"진입 실패 제외: {skippedNoEntry}");
            sb.AppendLine($"TP 미도달 제외: {skippedNoTp}");
            sb.AppendLine($"동시보유 제한 제외: {skippedMaxConcurrent}");
            sb.AppendLine($"동일종목 보유 중 제외: {skippedActiveSymbol}");
            sb.AppendLine($"현재 H4 저가 조건 제외: {skippedCurrentH4LowMiddle}");
            sb.AppendLine($"D1 이탈률 필터 제외: {skippedD1Break}");
            sb.AppendLine($"D1 저가 갱신 제외: {skippedD1HighBreak}");
            sb.AppendLine($"D1 저가 근접 제외: {skippedD1HighNear}");
            sb.AppendLine($"손절종목 진입금지 제외: {skippedLossCooldown}");
            sb.AppendLine($"손절후 전체 중지 제외: {skippedGlobalLossCooldown}");
            sb.AppendLine($"익절 수익 합계: {totalWinProfit:0.####}");
            sb.AppendLine($"손절 손실 합계: -{totalStopLossLoss:0.####}");
            sb.AppendLine($"  - 일반 손절 손실: -{totalRegularStopLossLoss:0.####}");
            sb.AppendLine($"  - 15분 조기손절 손실: -{totalEarlyStopLossLoss:0.####}");
            sb.AppendLine($"보유일수 손익 합계: {totalTimeStopPnl:0.####}");
            sb.AppendLine($"Die 손실 합계: -{totalDieLoss:0.####}");
            sb.AppendLine($"순손익 합계: {totalWinProfit - totalStopLossLoss + totalTimeStopPnl - totalDieLoss:0.####}");
            sb.AppendLine($"중단 여부: {(stopped ? "Die로 중단" : "끝까지 계산")}");
            sb.AppendLine();
            AppendTopSections(sb, tradeSummaries);
            sb.AppendLine();
            sb.AppendLine("거래 로그");
            sb.AppendLine("------------------------------------------------------------");

            foreach (var line in tradeLines)
                sb.AppendLine(line);

            string resultText = sb.ToString();
            string? savedPath = SaveResultHistory(resultText, _granularity, Percent(balance, initialCapital));
            if (!string.IsNullOrWhiteSpace(savedPath))
                resultText += $"\r\n저장 파일: {savedPath}\r\n";

            _resultText.Text = resultText;
        }
        catch (OperationCanceledException)
        {
            _resultText.Text += "\r\n계산이 취소되었습니다.";
        }
        catch (Exception ex)
        {
            _resultText.Text = $"결과추출 계산 오류: {ex.Message}";
        }
        finally
        {
            _calcButton.IsEnabled = true;
            _cancelButton.IsEnabled = false;
            _calcCts?.Dispose();
            _calcCts = null;
        }
    }

    private static bool IsDead(ScanResultRow row, decimal dieMaePct)
    {
        if (row.Die == "O")
            return true;

        return row.MaePctAtUpperNEntry.HasValue && row.MaePctAtUpperNEntry.Value >= dieMaePct;
    }

    private static string? SaveResultHistory(string resultText, Granularity granularity, decimal totalReturnPct)
    {
        try
        {
            System.IO.Directory.CreateDirectory(ResultHistoryDirectory);

            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string returnText = totalReturnPct.ToString("+0.####;-0.####;0", CultureInfo.InvariantCulture).Replace('.', 'p');
            string fileName = $"{timestamp}_{granularity}_return{returnText}pct.txt";
            string path = System.IO.Path.Combine(ResultHistoryDirectory, fileName);

            System.IO.File.WriteAllText(path, resultText, Encoding.UTF8);
            return path;
        }
        catch
        {
            return null;
        }
    }

    private async Task<List<ScanResultRow>> FilterByPrevH4LowMiddleAsync(
        BinanceApi api,
        List<ScanResultRow> rows,
        int mode,
        CancellationToken ct)
    {
        var passed = new List<ScanResultRow>(rows.Count);
        var cache = new Dictionary<(string Symbol, DateTime TimeUtc), bool>();

        for (int i = 0; i < rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var row = rows[i];
            _resultText.Text = $"직전 H4 저가 조건 확인 중... {i + 1}/{rows.Count} {row.Symbol} {row.WorstTimeKst:yyyy-MM-dd HH:mm}";

            var key = (row.Symbol, row.WorstTimeUtc);
            if (!cache.TryGetValue(key, out bool ok))
            {
                ok = await CheckPrevH4LowMiddleAsync(api, row.Symbol, row.WorstTimeUtc, mode, ct);
                cache[key] = ok;
            }

            if (ok)
                passed.Add(row);
        }

        return passed;
    }

    private async Task<bool> CheckPrevH4LowMiddleAsync(
        BinanceApi api,
        string symbol,
        DateTime h4TimeUtc,
        int mode,
        CancellationToken ct)
    {
        DateTime startUtc = h4TimeUtc.AddDays(-30);
        DateTime endUtc = h4TimeUtc.AddMinutes(1);
        var candles = await LoadCandlesAsync(api, symbol, Granularity.H4, startUtc, endUtc, null, ct);
        if (candles.Count < 20)
            return false;

        var bb = Bollinger.Compute(candles, 20, 2m).ToDictionary(p => p.TimeUtc);
        var prev = candles
            .Where(c => c.TimeUtc < h4TimeUtc)
            .OrderByDescending(c => c.TimeUtc)
            .FirstOrDefault();

        if (prev is null || !bb.TryGetValue(prev.TimeUtc, out var prevBb))
            return false;

        return mode switch
        {
            1 => _isLong ? prev.High < prevBb.Middle : prev.Low > prevBb.Middle,
            2 => _isLong ? prev.High > prevBb.Middle : prev.Low < prevBb.Middle,
            _ => true
        };
    }

    private async Task<List<ScanResultRow>> FilterByCurrentH4LowMiddleAsync(
        BinanceApi api,
        List<ScanResultRow> rows,
        int mode,
        CancellationToken ct)
    {
        var passed = new List<ScanResultRow>(rows.Count);
        var cache = new Dictionary<(string Symbol, DateTime TimeUtc), bool>();

        for (int i = 0; i < rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var row = rows[i];
            _resultText.Text = $"현재 H4 저가 조건 확인 중... {i + 1}/{rows.Count} {row.Symbol} {row.WorstTimeKst:yyyy-MM-dd HH:mm}";

            var key = (row.Symbol, row.WorstTimeUtc);
            if (!cache.TryGetValue(key, out bool ok))
            {
                ok = await CheckCurrentH4LowMiddleAsync(api, row.Symbol, row.WorstTimeUtc, mode, ct);
                cache[key] = ok;
            }

            if (ok)
                passed.Add(row);
        }

        return passed;
    }

    private async Task<bool> CheckCurrentH4LowMiddleAsync(
        BinanceApi api,
        string symbol,
        DateTime h4TimeUtc,
        int mode,
        CancellationToken ct)
    {
        DateTime startUtc = h4TimeUtc.AddDays(-30);
        DateTime endUtc = h4TimeUtc.AddHours(4).AddMinutes(1);
        var candles = await LoadCandlesAsync(api, symbol, Granularity.H4, startUtc, endUtc, null, ct);
        if (candles.Count < 20)
            return false;

        var bb = Bollinger.Compute(candles, 20, 2m).ToDictionary(p => p.TimeUtc);
        var current = candles.FirstOrDefault(c => c.TimeUtc == h4TimeUtc);

        if (current is null || !bb.TryGetValue(current.TimeUtc, out var currentBb))
            return false;

        return mode switch
        {
            1 => _isLong ? current.High < currentBb.Middle : current.Low > currentBb.Middle,
            2 => _isLong ? current.High > currentBb.Middle : current.Low < currentBb.Middle,
            _ => true
        };
    }

    private async Task<List<ResolvedTradeCandidate>> FilterResolvedByCurrentH4LowMiddleAsync(
        BinanceApi api,
        List<ResolvedTradeCandidate> candidates,
        int mode,
        CancellationToken ct)
    {
        var passed = new List<ResolvedTradeCandidate>(candidates.Count);
        var cache = new Dictionary<(string Symbol, DateTime EntryTimeUtc), bool>();

        for (int i = 0; i < candidates.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var candidate = candidates[i];

            if (!candidate.Entry.Price.HasValue)
            {
                passed.Add(candidate);
                continue;
            }

            DateTime entryTimeUtc = candidate.Entry.TimeUtc;
            _resultText.Text = $"현재 H4 저가 조건 확인 중... {i + 1}/{candidates.Count} {candidate.Row.Symbol} {entryTimeUtc.AddHours(9):yyyy-MM-dd HH:mm}";

            var key = (candidate.Row.Symbol, entryTimeUtc);
            if (!cache.TryGetValue(key, out bool ok))
            {
                ok = await CheckRealtimeCurrentH4LowMiddleAsync(api, candidate.Row.Symbol, entryTimeUtc, mode, ct);
                cache[key] = ok;
            }

            if (ok)
                passed.Add(candidate);
        }

        return passed;
    }

    private async Task<bool> CheckRealtimeCurrentH4LowMiddleAsync(
        BinanceApi api,
        string symbol,
        DateTime entryTimeUtc,
        int mode,
        CancellationToken ct)
    {
        DateTime h4TimeUtc = FloorToMinutes(entryTimeUtc, 240);
        DateTime h4EndUtc = h4TimeUtc.AddHours(4).AddMinutes(1);

        var candlesH4 = await LoadCandlesAsync(api, symbol, Granularity.H4, h4TimeUtc.AddDays(-30), h4EndUtc, null, ct);
        var candles1m = await LoadCandlesAsync(api, symbol, Granularity.m1, h4TimeUtc, entryTimeUtc.AddMinutes(1), null, ct);
        if (candlesH4.Count < 20 || candles1m.Count == 0)
            return false;

        var currentBb = BuildRealtimeHigherBollinger(candlesH4, candles1m, h4TimeUtc, entryTimeUtc);
        if (currentBb is null)
            return false;

        decimal currentLow = candles1m
            .Where(c => c.TimeUtc >= h4TimeUtc && c.TimeUtc <= entryTimeUtc)
            .Min(c => c.Low);
        decimal currentHigh = candles1m
            .Where(c => c.TimeUtc >= h4TimeUtc && c.TimeUtc <= entryTimeUtc)
            .Max(c => c.High);

        return mode switch
        {
            1 => _isLong ? currentHigh < currentBb.Middle : currentLow > currentBb.Middle,
            2 => _isLong ? currentHigh > currentBb.Middle : currentLow < currentBb.Middle,
            _ => true
        };
    }

    private async Task<decimal?> GetRealtimeD1BreakPctAsync(
        BinanceApi api,
        string symbol,
        decimal entryPrice,
        DateTime entryTimeUtc,
        Dictionary<DateTime, IReadOnlyList<Candle>> d1SessionOneMinuteCache,
        int d1CalculationMode,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        if (entryPrice <= 0m)
            return null;

        DateTime d1TimeUtc = await ResolveFrameTimeUtcAsync(api, symbol, Granularity.D1, entryTimeUtc, progress, ct);
        DateTime currentH4TimeUtc = FloorToMinutes(entryTimeUtc, 240);
        var d1Candles = await LoadCandlesAsync(api, symbol, Granularity.D1, d1TimeUtc.AddDays(-90), entryTimeUtc.AddMinutes(1), progress, ct);
        var h4Candles = await LoadCandlesAsync(api, symbol, Granularity.H4, d1TimeUtc, currentH4TimeUtc.AddMinutes(1), progress, ct);

        if (!d1SessionOneMinuteCache.TryGetValue(currentH4TimeUtc, out var candles1m))
        {
            DateTime startUtc = currentH4TimeUtc;
            DateTime endUtc = currentH4TimeUtc.AddHours(4).AddMinutes(1);
            candles1m = await LoadCandlesAsync(api, symbol, Granularity.m1, startUtc, endUtc, progress, ct);
            d1SessionOneMinuteCache[currentH4TimeUtc] = candles1m;
        }

        var bb = BuildHybridD1BollingerAtPrice(d1Candles, h4Candles, candles1m, d1TimeUtc, entryTimeUtc, entryPrice);
        if (bb is null || GetBreakBand(bb, _isLong) <= 0m)
            return null;

        return CalcBreakPct(bb, entryPrice, _isLong);
    }

    private async Task<D1ExtremeState?> GetRealtimeD1ExtremeStateAsync(
        BinanceApi api,
        string symbol,
        decimal entryPrice,
        DateTime entryTimeUtc,
        int lookbackDays,
        Dictionary<DateTime, IReadOnlyList<Candle>> d1SessionOneMinuteCache,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        if (entryPrice <= 0m || lookbackDays <= 0)
            return null;

        DateTime d1TimeUtc = await ResolveFrameTimeUtcAsync(api, symbol, Granularity.D1, entryTimeUtc, progress, ct);
        DateTime currentH4TimeUtc = FloorToMinutes(entryTimeUtc, 240);
        int previousCount = Math.Max(19, lookbackDays);
        var d1Candles = await LoadCandlesAsync(api, symbol, Granularity.D1, d1TimeUtc.AddDays(-(previousCount + 40)), entryTimeUtc.AddMinutes(1), progress, ct);
        var h4Candles = await LoadCandlesAsync(api, symbol, Granularity.H4, d1TimeUtc, currentH4TimeUtc.AddMinutes(1), progress, ct);

        if (!d1SessionOneMinuteCache.TryGetValue(currentH4TimeUtc, out var candles1m))
        {
            DateTime startUtc = currentH4TimeUtc;
            DateTime endUtc = currentH4TimeUtc.AddHours(4).AddMinutes(1);
            candles1m = await LoadCandlesAsync(api, symbol, Granularity.m1, startUtc, endUtc, progress, ct);
            d1SessionOneMinuteCache[currentH4TimeUtc] = candles1m;
        }

        var series = BuildHybridD1CandleSeriesAtPrice(d1Candles, h4Candles, candles1m, d1TimeUtc, entryTimeUtc, entryPrice, previousCount);
        if (series.Count < lookbackDays + 1)
            return null;

        var current = series[^1];
        var previous = series
            .Take(series.Count - 1)
            .TakeLast(lookbackDays)
            .ToList();
        if (previous.Count < lookbackDays)
            return null;

        decimal currentExtreme = _isLong ? current.Low : current.High;
        decimal recentExtreme = _isLong ? previous.Min(c => c.Low) : previous.Max(c => c.High);
        bool breaksRecentExtreme = _isLong
            ? currentExtreme < recentExtreme
            : currentExtreme > recentExtreme;

        decimal? distancePct = null;
        if (currentExtreme > 0m)
        {
            distancePct = _isLong
                ? Math.Abs(entryPrice - currentExtreme) / currentExtreme * 100m
                : Math.Abs(currentExtreme - entryPrice) / currentExtreme * 100m;
        }

        return new D1ExtremeState(currentExtreme, recentExtreme, breaksRecentExtreme, distancePct);
    }

    private async Task<List<ScanResultRow>> FilterByH4LowerBandExceptionAsync(
        BinanceApi api,
        List<ScanResultRow> rows,
        CancellationToken ct)
    {
        const decimal requiredCurrentH4UpperBreakPct = 15m;
        var passed = new List<ScanResultRow>(rows.Count);
        var cache = new Dictionary<(string Symbol, DateTime TimeUtc), bool>();

        for (int i = 0; i < rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var row = rows[i];
            _resultText.Text = $"H4 하단 예외 조건 확인 중... {i + 1}/{rows.Count} {row.Symbol} {row.WorstTimeKst:yyyy-MM-dd HH:mm}";

            var key = (row.Symbol, row.WorstTimeUtc);
            if (!cache.TryGetValue(key, out bool ok))
            {
                ok = await CheckH4LowerBandExceptionAsync(api, row.Symbol, row.WorstTimeUtc, requiredCurrentH4UpperBreakPct, ct);
                cache[key] = ok;
            }

            if (ok)
                passed.Add(row);
        }

        return passed;
    }

    private async Task<bool> CheckH4LowerBandExceptionAsync(
        BinanceApi api,
        string symbol,
        DateTime h4TimeUtc,
        decimal requiredCurrentH4UpperBreakPct,
        CancellationToken ct)
    {
        DateTime startUtc = h4TimeUtc.AddDays(-30);
        DateTime endUtc = h4TimeUtc.AddHours(4).AddMinutes(1);
        var candles = await LoadCandlesAsync(api, symbol, Granularity.H4, startUtc, endUtc, null, ct);
        if (candles.Count < 20)
            return false;

        var bb = Bollinger.Compute(candles, 20, 2m).ToDictionary(p => p.TimeUtc);
        var current = candles.FirstOrDefault(c => c.TimeUtc == h4TimeUtc);
        var prev = candles
            .Where(c => c.TimeUtc < h4TimeUtc)
            .OrderByDescending(c => c.TimeUtc)
            .FirstOrDefault();

        if (current is null || prev is null ||
            !bb.TryGetValue(current.TimeUtc, out var currentBb) ||
            !bb.TryGetValue(prev.TimeUtc, out var prevBb))
        {
            return false;
        }

        bool oppositeBandTouched = _isLong
            ? prev.High > prevBb.Upper || current.High > currentBb.Upper
            : prev.Low < prevBb.Lower || current.Low < currentBb.Lower;

        if (!oppositeBandTouched)
            return true;

        return CalcBreakPct(currentBb, current.Close, _isLong) >= requiredCurrentH4UpperBreakPct;
    }

    // Deprecated: Custom2 lower-band handling must run at the resolved 1m entry time.
    private async Task<List<ScanResultRow>> FilterByCustom2H4D1LowerBandAsync(
        BinanceApi api,
        List<ScanResultRow> rows,
        CancellationToken ct)
    {
        var passed = new List<ScanResultRow>(rows.Count);
        var cache = new Dictionary<(string Symbol, DateTime TimeUtc), bool>();

        for (int i = 0; i < rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var row = rows[i];
            _resultText.Text = $"Custom2 H4/D1 하단 조건 확인 중... {i + 1}/{rows.Count} {row.Symbol} {row.WorstTimeKst:yyyy-MM-dd HH:mm}";

            var key = (row.Symbol, row.WorstTimeUtc);
            if (!cache.TryGetValue(key, out bool ok))
            {
                ok = await CheckCustom2H4D1LowerBandForceAsync(api, row.Symbol, row.WorstTimeUtc, ct);
                cache[key] = ok;
            }

            if (ok)
                passed.Add(row);
        }

        return passed;
    }

    private async Task<bool> CheckCustom2H4D1LowerBandForceAsync(
        BinanceApi api,
        string symbol,
        DateTime entryTimeUtc,
        CancellationToken ct)
    {
        const decimal requiredCurrentH4UpperBreakPct = 15m;
        DateTime h4TimeUtc = FloorToMinutes(entryTimeUtc, 240);
        DateTime d1TimeUtc = await ResolveFrameTimeUtcAsync(api, symbol, Granularity.D1, entryTimeUtc, null, ct);

        var h4State = await GetPrevCurrentLowAboveLowerStateAsync(api, symbol, Granularity.H4, h4TimeUtc, null, ct);
        if (!h4State.HasValue)
            return false;

        bool d1AnyAboveLower = await CheckPrevCurrentAnyLowAboveLowerAsync(api, symbol, Granularity.D1, d1TimeUtc, entryTimeUtc, ct);
        bool anyLowAboveLower = h4State.Value.AnyAboveLower || d1AnyAboveLower;

        if (!anyLowAboveLower)
            return true;

        return h4State.Value.CurrentUpperBreakPct >= requiredCurrentH4UpperBreakPct;
    }

    private async Task<(bool AnyAboveLower, decimal CurrentUpperBreakPct)?> GetPrevCurrentLowAboveLowerStateAsync(
        BinanceApi api,
        string symbol,
        Granularity granularity,
        DateTime currentTimeUtc,
        DateTime? currentEndTimeUtc,
        CancellationToken ct)
    {
        if (granularity == Granularity.D1)
        {
            DateTime endTimeUtc = currentEndTimeUtc ?? currentTimeUtc;
            DateTime currentH4TimeUtc = FloorToMinutes(endTimeUtc, 240);
            var d1Candles = await LoadCandlesAsync(api, symbol, Granularity.D1, currentTimeUtc.AddDays(-90), endTimeUtc.AddMinutes(1), null, ct);
            var h4Candles = await LoadCandlesAsync(api, symbol, Granularity.H4, currentTimeUtc, currentH4TimeUtc.AddMinutes(1), null, ct);
            var candles1m = await LoadCandlesAsync(api, symbol, Granularity.m1, currentH4TimeUtc, currentH4TimeUtc.AddHours(4).AddMinutes(1), null, ct);
            var current1m = candles1m
                .Where(c => c.TimeUtc <= endTimeUtc)
                .OrderByDescending(c => c.TimeUtc)
                .FirstOrDefault();

            if (current1m is null)
                return null;

            var series = BuildHybridD1CandleSeriesAtPrice(d1Candles, h4Candles, candles1m, currentTimeUtc, current1m.TimeUtc, current1m.Close);
            if (series.Count < 20)
                return null;

            var d1BbByTime = Bollinger.Compute(series, 20, 2m).ToDictionary(p => p.TimeUtc);
            var d1Current = series.FirstOrDefault(c => c.TimeUtc == currentTimeUtc);
            var d1Prev = series
                .Where(c => c.TimeUtc < currentTimeUtc)
                .OrderByDescending(c => c.TimeUtc)
                .FirstOrDefault();

            if (d1Current is null || d1Prev is null ||
                !d1BbByTime.TryGetValue(d1Current.TimeUtc, out var d1CurrentBb) ||
                !d1BbByTime.TryGetValue(d1Prev.TimeUtc, out var d1PrevBb))
            {
                return null;
            }

            bool d1AnyAboveLower = d1Prev.Low >= d1PrevBb.Lower || d1Current.Low >= d1CurrentBb.Lower;
            decimal d1CurrentUpperBreakPct = CalcShortBreakPct(d1CurrentBb.Upper, d1Current.Close);
            return (d1AnyAboveLower, d1CurrentUpperBreakPct);
        }

        TimeSpan duration = GetGranularityDuration(granularity);
        DateTime startUtc = currentTimeUtc.AddDays(-90);
        DateTime endUtc = currentTimeUtc.Add(duration).AddMinutes(1);
        var candles = await LoadCandlesAsync(api, symbol, granularity, startUtc, endUtc, null, ct);
        if (candles.Count < 20)
            return null;

        var bb = Bollinger.Compute(candles, 20, 2m).ToDictionary(p => p.TimeUtc);
        var current = candles.FirstOrDefault(c => c.TimeUtc == currentTimeUtc);
        var prev = candles
            .Where(c => c.TimeUtc < currentTimeUtc)
            .OrderByDescending(c => c.TimeUtc)
            .FirstOrDefault();

        if (current is null || prev is null ||
            !bb.TryGetValue(current.TimeUtc, out var currentBb) ||
            !bb.TryGetValue(prev.TimeUtc, out var prevBb))
        {
            return null;
        }

        bool anyAboveLower = prev.Low >= prevBb.Lower || current.Low >= currentBb.Lower;
        decimal currentUpperBreakPct = CalcShortBreakPct(currentBb.Upper, current.Close);
        return (anyAboveLower, currentUpperBreakPct);
    }

    private async Task<bool> CheckPrevCurrentAnyLowAboveLowerAsync(
        BinanceApi api,
        string symbol,
        Granularity granularity,
        DateTime currentTimeUtc,
        DateTime? currentEndTimeUtc,
        CancellationToken ct)
    {
        var state = await GetPrevCurrentLowAboveLowerStateAsync(api, symbol, granularity, currentTimeUtc, currentEndTimeUtc, ct);
        return state.HasValue && state.Value.AnyAboveLower;
    }

    private async Task<bool> CheckPrevCurrentLowAboveLowerAsync(
        BinanceApi api,
        string symbol,
        Granularity granularity,
        DateTime currentTimeUtc,
        CancellationToken ct)
    {
        if (granularity == Granularity.D1)
        {
            var state = await GetPrevCurrentLowAboveLowerStateAsync(api, symbol, granularity, currentTimeUtc, currentTimeUtc, ct);
            return state.HasValue && state.Value.AnyAboveLower;
        }

        TimeSpan duration = GetGranularityDuration(granularity);
        DateTime startUtc = currentTimeUtc.AddDays(-90);
        DateTime endUtc = currentTimeUtc.Add(duration).AddMinutes(1);
        var candles = await LoadCandlesAsync(api, symbol, granularity, startUtc, endUtc, null, ct);
        if (candles.Count < 20)
            return false;

        var bb = Bollinger.Compute(candles, 20, 2m).ToDictionary(p => p.TimeUtc);
        var current = candles.FirstOrDefault(c => c.TimeUtc == currentTimeUtc);
        var prev = candles
            .Where(c => c.TimeUtc < currentTimeUtc)
            .OrderByDescending(c => c.TimeUtc)
            .FirstOrDefault();

        if (current is null || prev is null ||
            !bb.TryGetValue(current.TimeUtc, out var currentBb) ||
            !bb.TryGetValue(prev.TimeUtc, out var prevBb))
        {
            return false;
        }

        return prev.Low >= prevBb.Lower && current.Low >= currentBb.Lower;
    }

    private static H4MiddleState GetH4MiddleState(
        IReadOnlyList<Candle> h4Candles,
        IReadOnlyList<Candle> oneMinuteCandles,
        DateTime entryTimeUtc,
        bool isLong)
    {
        DateTime h4TimeUtc = FloorToMinutes(entryTimeUtc, 240);
        var h4BbByTime = Bollinger.Compute(h4Candles, 20, 2m).ToDictionary(p => p.TimeUtc);
        var prevH4 = h4Candles
            .Where(c => c.TimeUtc < h4TimeUtc)
            .OrderByDescending(c => c.TimeUtc)
            .FirstOrDefault();

        BollingerPoint? prevBb = null;
        bool hasPrev = prevH4 is not null && h4BbByTime.TryGetValue(prevH4.TimeUtc, out prevBb);
        decimal? prevExtreme = hasPrev ? isLong ? prevH4!.High : prevH4!.Low : null;
        decimal? prevMiddle = hasPrev ? prevBb!.Middle : null;
        bool prevRiskSideMiddle = hasPrev && (isLong ? prevExtreme > prevMiddle : prevExtreme < prevMiddle);

        var currentBb = BuildRealtimeHigherBollinger(h4Candles, oneMinuteCandles, h4TimeUtc, entryTimeUtc);
        var currentOneMinutes = oneMinuteCandles
            .Where(c => c.TimeUtc >= h4TimeUtc && c.TimeUtc <= entryTimeUtc)
            .ToList();

        bool hasCurrent = currentBb is not null && currentOneMinutes.Count > 0;
        decimal? currentExtreme = hasCurrent
            ? isLong ? currentOneMinutes.Max(c => c.High) : currentOneMinutes.Min(c => c.Low)
            : null;
        decimal? currentMiddle = hasCurrent ? currentBb!.Middle : null;
        bool currentRiskSideMiddle = hasCurrent && (isLong ? currentExtreme > currentMiddle : currentExtreme < currentMiddle);

        return new H4MiddleState(
            hasPrev,
            prevRiskSideMiddle,
            prevExtreme,
            prevMiddle,
            hasCurrent,
            currentRiskSideMiddle,
            currentExtreme,
            currentMiddle);
    }

    private static string FormatMiddleSide(bool hasValue, bool belowMiddle)
    {
        if (!hasValue)
            return "NA";

        return belowMiddle ? "Below" : "Above";
    }

    private static string FormatBandDebug(Candle? candle, BollingerPoint? bb, decimal entryPrice, bool isLong)
    {
        if (candle is null || bb is null || GetBreakBand(bb, isLong) <= 0m)
            return "[-]";

        decimal breakPct = CalcBreakPct(bb, entryPrice, isLong);
        return $"[{Format(bb.Lower)}/{Format(bb.Middle)}/{Format(bb.Upper)}|{Format(candle.Open)}/{Format(candle.High)}/{Format(candle.Low)}/{Format(candle.Close)}|{Format(breakPct)}]";
    }

    private static string FormatWickDebug(Candle? candle)
    {
        if (candle is null || candle.Open <= 0m)
            return "-/-";

        decimal upper = (candle.High - Math.Max(candle.Open, candle.Close)) / candle.Open * 100m;
        decimal lower = (Math.Min(candle.Open, candle.Close) - candle.Low) / candle.Open * 100m;
        return $"{Format(Math.Max(0m, upper))}/{Format(Math.Max(0m, lower))}";
    }

    private static string FormatPreviousFifteenBreaks(
        IReadOnlyList<Candle> candles15m,
        IReadOnlyDictionary<DateTime, BollingerPoint> bb15m,
        DateTime current15TimeUtc,
        bool isLong)
    {
        var values = new List<string>(4);
        for (int i = 1; i <= 4; i++)
        {
            DateTime timeUtc = current15TimeUtc.AddMinutes(-15 * i);
            var candle = candles15m.FirstOrDefault(c => c.TimeUtc == timeUtc);
            if (candle is null || !bb15m.TryGetValue(timeUtc, out var bb) || GetBreakBand(bb, isLong) <= 0m)
            {
                values.Add("-");
                continue;
            }

            values.Add(Format(CalcBreakPct(bb, candle.Close, isLong)));
        }

        return string.Join("/", values);
    }

    private async Task<WeeklyRiskState> GetWeeklyRiskStateAsync(
        BinanceApi api,
        string symbol,
        DateTime entryTimeUtc,
        Dictionary<string, IReadOnlyList<Candle>> weeklyCandlesCache,
        Dictionary<string, IReadOnlyList<Candle>> weeklyOneMinuteCache,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        DateTime weekStartUtc = FloorToWeekUtc(entryTimeUtc);
        DateTime current1mTimeUtc = entryTimeUtc.AddMinutes(-1);
        string cacheKey = $"{symbol}_{weekStartUtc:yyyyMMddHHmm}";

        if (!weeklyCandlesCache.TryGetValue(cacheKey, out var weeklyCandles))
        {
            DateTime startUtc = weekStartUtc.AddDays(-210);
            DateTime endUtc = weekStartUtc.AddDays(7).AddMinutes(1);
            weeklyCandles = await LoadCandlesAsync(api, symbol, Granularity.W1, startUtc, endUtc, progress, ct);
            weeklyCandlesCache[cacheKey] = weeklyCandles;
        }

        var weeklyBbByTime = Bollinger.Compute(weeklyCandles, 20, 2m).ToDictionary(p => p.TimeUtc);
        var prevWeek = weeklyCandles
            .Where(c => c.TimeUtc < weekStartUtc)
            .OrderByDescending(c => c.TimeUtc)
            .FirstOrDefault();

        if (prevWeek is null || !weeklyBbByTime.TryGetValue(prevWeek.TimeUtc, out var prevWeekBb))
            return new WeeklyRiskState(false, false, false);

        if (!weeklyOneMinuteCache.TryGetValue(cacheKey, out var weekOneMinutes))
        {
            weekOneMinutes = await LoadCandlesAsync(
                api,
                symbol,
                Granularity.m1,
                weekStartUtc,
                weekStartUtc.AddDays(7).AddMinutes(1),
                progress,
                ct);
            weeklyOneMinuteCache[cacheKey] = weekOneMinutes;
        }

        var currentWeekBb = BuildRealtimeHigherBollinger(weeklyCandles, weekOneMinutes, weekStartUtc, current1mTimeUtc);
        if (currentWeekBb is null || GetBreakBand(currentWeekBb, _isLong) <= 0m)
            return new WeeklyRiskState(false, false, false);

        var currentWeekOneMinutes = weekOneMinutes
            .Where(c => c.TimeUtc >= weekStartUtc && c.TimeUtc <= current1mTimeUtc)
            .ToList();

        if (currentWeekOneMinutes.Count == 0)
            return new WeeklyRiskState(false, false, false);

        bool prevRiskSideBand = _isLong
            ? prevWeek.High > prevWeekBb.Upper
            : prevWeek.Low < prevWeekBb.Lower;
        bool currentRiskSideBand = _isLong
            ? currentWeekOneMinutes.Max(c => c.High) > currentWeekBb.Upper
            : currentWeekOneMinutes.Min(c => c.Low) < currentWeekBb.Lower;
        return new WeeklyRiskState(true, prevRiskSideBand, currentRiskSideBand);
    }

    private async Task<decimal?> GetCustom2LowerBandForceRequiredAsync(
        BinanceApi api,
        string symbol,
        DateTime entryTimeUtc,
        IReadOnlyList<Candle> h4Candles,
        IReadOnlyList<Candle> oneMinuteCandles,
        BollingerPoint? currentH4Bb,
        Dictionary<DateTime, IReadOnlyList<Candle>> d1CandlesCache,
        Dictionary<DateTime, IReadOnlyList<Candle>> d1OneMinuteCache,
        CancellationToken ct)
    {
        const decimal requiredCurrentH4BreakPct = 15m;
        if (currentH4Bb is null || GetBreakBand(currentH4Bb, _isLong) <= 0m)
            return null;

        DateTime h4TimeUtc = FloorToMinutes(entryTimeUtc, 240);
        var h4BbByTime = Bollinger.Compute(h4Candles, 20, 2m).ToDictionary(p => p.TimeUtc);
        var prevH4 = h4Candles
            .Where(c => c.TimeUtc < h4TimeUtc)
            .OrderByDescending(c => c.TimeUtc)
            .FirstOrDefault();

        if (prevH4 is null || !h4BbByTime.TryGetValue(prevH4.TimeUtc, out var prevH4Bb))
            return null;

        var currentH4OneMinutes = oneMinuteCandles
            .Where(c => c.TimeUtc >= h4TimeUtc && c.TimeUtc <= entryTimeUtc)
            .ToList();

        if (currentH4OneMinutes.Count == 0)
            return null;

        bool h4OppositeBandTouched = _isLong
            ? prevH4.High > prevH4Bb.Upper || currentH4OneMinutes.Max(c => c.High) > currentH4Bb.Upper
            : prevH4.Low < prevH4Bb.Lower || currentH4OneMinutes.Min(c => c.Low) < currentH4Bb.Lower;

        bool? d1OppositeBandTouched = await CheckRealtimeD1LowerBandBreakAsync(
            api,
            symbol,
            entryTimeUtc,
            d1CandlesCache,
            d1OneMinuteCache,
            ct);
        if (!d1OppositeBandTouched.HasValue)
            return null;

        if (!h4OppositeBandTouched && !d1OppositeBandTouched.Value)
            return 0m;

        return GetRequiredBreakPrice(currentH4Bb, requiredCurrentH4BreakPct, _isLong);
    }

    private async Task<bool?> CheckRealtimeD1LowerBandBreakAsync(
        BinanceApi api,
        string symbol,
        DateTime entryTimeUtc,
        Dictionary<DateTime, IReadOnlyList<Candle>> d1CandlesCache,
        Dictionary<DateTime, IReadOnlyList<Candle>> d1OneMinuteCache,
        CancellationToken ct)
    {
        DateTime d1TimeUtc = await ResolveFrameTimeUtcAsync(api, symbol, Granularity.D1, entryTimeUtc, null, ct);
        if (!d1OneMinuteCache.TryGetValue(d1TimeUtc, out var d1OneMinutes))
        {
            DateTime startUtc = d1TimeUtc.AddDays(-25);
            DateTime endUtc = d1TimeUtc.AddDays(1).AddMinutes(1);
            d1OneMinutes = await LoadCandlesAsync(api, symbol, Granularity.m1, startUtc, endUtc, null, ct);
            d1OneMinuteCache[d1TimeUtc] = d1OneMinutes;
        }

        DateTime currentBbTimeUtc = entryTimeUtc.AddMinutes(-1);
        var current1m = d1OneMinutes.FirstOrDefault(c => c.TimeUtc == currentBbTimeUtc);
        if (current1m is null)
            return null;

        var series = BuildSessionD1CandleSeriesAtPrice(d1OneMinutes, d1TimeUtc, currentBbTimeUtc, current1m.Close);
        if (series.Count < 20)
            return null;

        var bb = Bollinger.Compute(series, 20, 2m);
        if (bb.Count < 20)
            return null;

        var currentD1OneMinutes = d1OneMinutes
            .Where(c => c.TimeUtc >= d1TimeUtc && c.TimeUtc <= entryTimeUtc)
            .ToList();

        if (currentD1OneMinutes.Count == 0)
            return null;

        var prevD1 = series[^2];
        var prevD1Bb = bb[^2];
        var currentD1Bb = bb[^1];
        return _isLong
            ? prevD1.High > prevD1Bb.Upper || currentD1OneMinutes.Max(c => c.High) > currentD1Bb.Upper
            : prevD1.Low < prevD1Bb.Lower || currentD1OneMinutes.Min(c => c.Low) < currentD1Bb.Lower;
    }

    private async Task<EntryDecision> ResolveTradeEntryAsync(
        BinanceApi api,
        ScanResultRow row,
        int entryPriceMode,
        int entryTimingMode,
        decimal entryBreakPct,
        decimal minBandBreak,
        decimal maxH4Break,
        decimal minFifteenBreak,
        decimal minOneMinBreak,
        decimal maxRsi,
        decimal upperRsi,
        int oneMinFilterMode,
        int oneMinRsiDirection,
        bool ignoreH4InMax,
        bool useD1BreakFilter,
        decimal minD1Break,
        bool useD1HighBreakBlock,
        int d1HighLookback,
        bool useD1HighNearBlock,
        decimal d1HighNearPct,
        int d1CalculationMode,
        int currentH4LowMiddleMode,
        bool useWeeklyRiskFifteenAdjust,
        decimal weeklyNoBollingerFifteenBreak,
        decimal weeklyLowerBreakFifteenBreak,
        bool useH4NotCrossedFifteenAdjust,
        decimal h4NotCrossedFifteenBreak,
        bool useH4MiddleFifteenAdjust,
        decimal h4MiddleBelowFifteenBreak,
        Dictionary<string, IReadOnlyList<Candle>> weeklyRiskCandlesCache,
        Dictionary<string, IReadOnlyList<Candle>> weeklyRiskOneMinuteCache,
        bool useFifteenBodyFilter,
        decimal maxFifteenBodyPct,
        bool useH1BodyFilter,
        decimal maxH1BodyPct,
        bool useH4BodyFilter,
        decimal maxH4BodyPct,
        Action<DateTime>? progress,
        CancellationToken ct,
        DateTime? searchStartUtc)
    {
        if (entryPriceMode == 1)
        {
            decimal? signalPrice = row.EntrySignalPrice ?? row.EntryPriceUpperNPct;
            DateTime signalTime = row.EntrySignalTimeUtc ?? row.WorstTimeUtc;
            bool hasSignal = row.EntrySignalTimeUtc.HasValue && row.EntrySignalPrice.HasValue;
            return new EntryDecision(signalPrice, signalTime, hasSignal, "Saved 1m signal");
        }

        DateTime windowStartUtc = row.WorstTimeUtc;
        DateTime windowEndUtc = windowStartUtc + GetGranularityDuration(_granularity);
        DateTime effectiveSearchStartUtc = searchStartUtc.HasValue && searchStartUtc.Value > windowStartUtc
            ? searchStartUtc.Value
            : windowStartUtc;
        bool useH4EntryPrice = !ignoreH4InMax || entryTimingMode is 1 or 2;
        decimal? h4EntryPrice = useH4EntryPrice ? GetTradeEntryPrice(row, entryPriceMode, entryBreakPct, _isLong) : 0m;
        if (useH4EntryPrice && (!h4EntryPrice.HasValue || h4EntryPrice.Value <= 0m))
            return new EntryDecision(null, effectiveSearchStartUtc, false, "No H4 entry price");

        DateTime fetchStartUtc = windowStartUtc.AddHours(-12);
        var candles1m = await LoadCandlesAsync(api, row.Symbol, Granularity.m1, fetchStartUtc, windowEndUtc, progress, ct);
        var candles15m = await LoadCandlesAsync(api, row.Symbol, Granularity.m15, fetchStartUtc, windowEndUtc, progress, ct);
        var candlesH4 = await LoadCandlesAsync(api, row.Symbol, Granularity.H4, windowStartUtc.AddDays(-30), windowEndUtc, progress, ct);
        var candles1mByTime = candles1m.ToDictionary(c => c.TimeUtc);
        var candles15mByTime = candles15m.ToDictionary(c => c.TimeUtc);
        var bb1m = Bollinger.Compute(candles1m, 20, 2m).ToDictionary(p => p.TimeUtc);
        var bb15m = Bollinger.Compute(candles15m, 20, 2m).ToDictionary(p => p.TimeUtc);
        var rsi1m = ComputeRsi(candles1m, 14).ToDictionary(p => p.TimeUtc, p => p.Value);
        var rsi15m = ComputeRsi(candles15m, 14).ToDictionary(p => p.TimeUtc, p => p.Value);

        decimal maxSeenHigh = 0m;
        decimal maxSeenRequired = 0m;
        decimal maxSeenH4Required = 0m;
        decimal maxSeen15Required = 0m;
        decimal maxSeen1Required = 0m;
        decimal maxSeenLowerForceRequired = 0m;
        decimal? maxSeenPrev15CloseBreak = null;
        int customSeen = 0;
        int customH4Pass = 0;
        int custom15Pass = 0;
        int custom1Pass = 0;
        int customLowerForceMissing = 0;
        int customFillFail = 0;
        int h4MaxReject = 0;
        int d1BreakReject = 0;
        int d1HighBreakReject = 0;
        int d1HighNearReject = 0;
        int currentH4MiddleReject = 0;
        int fifteenBodyReject = 0;
        int h1BodyReject = 0;
        int h4BodyReject = 0;
        decimal? maxSeenD1Break = null;
        var d1SessionOneMinuteCache = new Dictionary<DateTime, IReadOnlyList<Candle>>();
        var custom2D1CandlesCache = new Dictionary<DateTime, IReadOnlyList<Candle>>();
        var custom2D1OneMinuteCache = new Dictionary<DateTime, IReadOnlyList<Candle>>();
        string maxSeenWeeklyAdjustInfo = string.Empty;

        async Task<bool> PassD1FiltersForEntryAsync(decimal candidatePrice, DateTime candidateTimeUtc)
        {
            if (useD1BreakFilter)
            {
                decimal? d1Break = await GetRealtimeD1BreakPctAsync(
                    api,
                    row.Symbol,
                    candidatePrice,
                    candidateTimeUtc,
                    d1SessionOneMinuteCache,
                    d1CalculationMode,
                    progress,
                    ct);

                if (d1Break.HasValue && (!maxSeenD1Break.HasValue || d1Break.Value > maxSeenD1Break.Value))
                    maxSeenD1Break = d1Break.Value;

                if (!d1Break.HasValue || d1Break.Value < minD1Break)
                {
                    d1BreakReject++;
                    return false;
                }
            }

            if (useD1HighBreakBlock || useD1HighNearBlock)
            {
                var state = await GetRealtimeD1ExtremeStateAsync(
                    api,
                    row.Symbol,
                    candidatePrice,
                    candidateTimeUtc,
                    d1HighLookback,
                    d1SessionOneMinuteCache,
                    progress,
                    ct);

                if (state is null)
                    return false;

                if (useD1HighBreakBlock && state.Value.BreaksRecentExtreme)
                {
                    d1HighBreakReject++;
                    return false;
                }

                if (useD1HighNearBlock &&
                    d1HighNearPct > 0m &&
                    state.Value.EntryDistanceFromCurrentExtremePct.HasValue &&
                    state.Value.EntryDistanceFromCurrentExtremePct.Value <= d1HighNearPct)
                {
                    d1HighNearReject++;
                    return false;
                }
            }

            return true;
        }

        bool PassCurrentH4LowMiddleForEntry(DateTime candidateTimeUtc)
        {
            if (currentH4LowMiddleMode <= 0)
                return true;

            DateTime h4TimeUtc = FloorToMinutes(candidateTimeUtc, 240);
            if (candlesH4.Count < 20)
            {
                currentH4MiddleReject++;
                return false;
            }

            var currentBb = BuildRealtimeHigherBollinger(candlesH4, candles1m, h4TimeUtc, candidateTimeUtc);
            if (currentBb is null)
            {
                currentH4MiddleReject++;
                return false;
            }

            var currentOneMinutes = candles1m
                .Where(c => c.TimeUtc >= h4TimeUtc && c.TimeUtc <= candidateTimeUtc)
                .ToList();
            if (currentOneMinutes.Count == 0)
            {
                currentH4MiddleReject++;
                return false;
            }

            decimal currentLow = currentOneMinutes.Min(c => c.Low);
            decimal currentHigh = currentOneMinutes.Max(c => c.High);
            bool ok = currentH4LowMiddleMode switch
            {
                1 => _isLong ? currentHigh < currentBb.Middle : currentLow > currentBb.Middle,
                2 => _isLong ? currentHigh > currentBb.Middle : currentLow < currentBb.Middle,
                _ => true
            };

            if (!ok)
                currentH4MiddleReject++;

            return ok;
        }

        foreach (var candle in candles1m.Where(c => c.TimeUtc >= effectiveSearchStartUtc && c.TimeUtc < windowEndUtc))
        {
            DateTime time15m = FloorToMinutes(candle.TimeUtc, 15);
            if (!bb1m.TryGetValue(candle.TimeUtc, out var bb1))
            {
                continue;
            }

            BollingerPoint? bb15 = null;
            List<Candle>? currentFifteenOneMinutes = null;
            if (entryTimingMode == 0 && !bb15m.TryGetValue(time15m, out bb15))
            {
                continue;
            }

            decimal requiredPrice = 0m;
            if (candle.High > maxSeenHigh)
                maxSeenHigh = candle.High;

            decimal h4Required = 0m;
            decimal custom2LowerForceRequired = 0m;
            BollingerPoint? currentRealtimeH4Bb = null;
            bool h4NotCrossedThisMinute = false;
            if (useH4EntryPrice)
            {
                DateTime h4Time = FloorToMinutes(candle.TimeUtc, 240);
                var realtimeH4FilterEntry = TryFindRealtimeHigherEntryPrice(
                    candlesH4,
                    candles1m,
                    h4Time,
                    candle.TimeUtc,
                    minBandBreak,
                    candle.Low,
                    candle.High,
                    _isLong);
                if (realtimeH4FilterEntry is null)
                {
                    if (!useH4NotCrossedFifteenAdjust)
                        continue;

                    h4NotCrossedThisMinute = true;
                }
                else
                {
                    var realtimeH4Entry = TryFindRealtimeHigherEntryPrice(
                        candlesH4,
                        candles1m,
                        h4Time,
                        candle.TimeUtc,
                        entryBreakPct,
                        candle.Low,
                        candle.High,
                        _isLong);
                    if (realtimeH4Entry is null)
                        continue;

                    currentRealtimeH4Bb = realtimeH4Entry.Value.Bollinger;
                    if (entryTimingMode is 1 or 2)
                    {
                        customSeen++;
                        customH4Pass++;
                    }
                    h4Required = realtimeH4Entry.Value.Price;
                    requiredPrice = h4Required;
                    if (h4Required > maxSeenH4Required)
                        maxSeenH4Required = h4Required;

                    if (entryTimingMode == 2)
                    {
                        var forceRequired = await GetCustom2LowerBandForceRequiredAsync(
                            api,
                            row.Symbol,
                            candle.TimeUtc,
                            candlesH4,
                            candles1m,
                            currentRealtimeH4Bb,
                            custom2D1CandlesCache,
                            custom2D1OneMinuteCache,
                            ct);

                        if (!forceRequired.HasValue)
                        {
                            customLowerForceMissing++;
                            continue;
                        }

                        custom2LowerForceRequired = forceRequired.Value;
                        if (custom2LowerForceRequired > maxSeenLowerForceRequired)
                            maxSeenLowerForceRequired = custom2LowerForceRequired;
                        if (custom2LowerForceRequired > maxSeenRequired)
                            maxSeenRequired = custom2LowerForceRequired;

                        if (custom2LowerForceRequired > 0m && !IsPriceTouched(candle.Low, candle.High, custom2LowerForceRequired, _isLong))
                        {
                            customFillFail++;
                            continue;
                        }
                    }
                }
            }

            if (entryTimingMode == 3)
            {
                currentFifteenOneMinutes = candles1m
                    .Where(c => c.TimeUtc >= time15m && c.TimeUtc <= candle.TimeUtc)
                    .OrderBy(c => c.TimeUtc)
                    .ToList();

                if (currentFifteenOneMinutes.Count == 0)
                    continue;
            }
            else
            {
                bb15 = BuildRealtimeFifteenBollinger(candles15m, candles1m, time15m, candle.TimeUtc.AddMinutes(-1));
                currentFifteenOneMinutes = candles1m
                    .Where(c => c.TimeUtc >= time15m && c.TimeUtc <= candle.TimeUtc)
                    .ToList();

                if (bb15 is null || currentFifteenOneMinutes.Count == 0)
                    continue;

                if (GetBreakBand(bb15, _isLong) <= 0m)
                    continue;
            }

            DateTime prev15RsiTime = time15m.AddMinutes(-15);
            DateTime prev1RsiTime = candle.TimeUtc.AddMinutes(-1);
            rsi15m.TryGetValue(time15m, out var current15Rsi);
            rsi15m.TryGetValue(prev15RsiTime, out var prev15Rsi);
            rsi1m.TryGetValue(candle.TimeUtc, out var current1RsiForLog);
            rsi1m.TryGetValue(prev1RsiTime, out var prev1RsiForLog);

            decimal effectiveMinFifteenBreak = minFifteenBreak;
            string weeklyAdjustInfo = string.Empty;
            if (useWeeklyRiskFifteenAdjust)
            {
                var weeklyRisk = await GetWeeklyRiskStateAsync(
                    api,
                    row.Symbol,
                    candle.TimeUtc,
                    weeklyRiskCandlesCache,
                    weeklyRiskOneMinuteCache,
                    progress,
                    ct);

                if (!weeklyRisk.HasBollinger)
                {
                    effectiveMinFifteenBreak = Math.Max(effectiveMinFifteenBreak, weeklyNoBollingerFifteenBreak);
                    weeklyAdjustInfo = $", W15Adj=NoBB->{Format(effectiveMinFifteenBreak)}";
                }
                else if (weeklyRisk.PrevBelowLower || weeklyRisk.CurrentBelowLower)
                {
                    effectiveMinFifteenBreak = Math.Max(effectiveMinFifteenBreak, weeklyLowerBreakFifteenBreak);
                    weeklyAdjustInfo = $", W15Adj=Lower({weeklyRisk.PrevBelowLower}/{weeklyRisk.CurrentBelowLower})->{Format(effectiveMinFifteenBreak)}";
                }
                else
                {
                    weeklyAdjustInfo = $", W15Adj=OK->{Format(effectiveMinFifteenBreak)}";
                }
            }
            string h4NotCrossedAdjustInfo = string.Empty;
            if (h4NotCrossedThisMinute && useH4NotCrossedFifteenAdjust)
            {
                effectiveMinFifteenBreak = Math.Max(effectiveMinFifteenBreak, h4NotCrossedFifteenBreak);
                h4NotCrossedAdjustInfo = $", H4NoCross15->{Format(effectiveMinFifteenBreak)}";
            }

            string h4MiddleAdjustInfo;
            var h4Middle = GetH4MiddleState(candlesH4, candles1m, candle.TimeUtc, _isLong);
            if (h4Middle.HasPrev || h4Middle.HasCurrent)
            {
                bool riskSideMiddle = h4Middle.PrevBelowMiddle || h4Middle.CurrentBelowMiddle;
                if (useH4MiddleFifteenAdjust && riskSideMiddle)
                    effectiveMinFifteenBreak = Math.Max(effectiveMinFifteenBreak, h4MiddleBelowFifteenBreak);

                h4MiddleAdjustInfo =
                    $", H4Mid=Prev({Format(h4Middle.PrevLow)}/{Format(h4Middle.PrevMiddle)}:{FormatMiddleSide(h4Middle.HasPrev, h4Middle.PrevBelowMiddle)})" +
                    $",Cur({Format(h4Middle.CurrentLow)}/{Format(h4Middle.CurrentMiddle)}:{FormatMiddleSide(h4Middle.HasCurrent, h4Middle.CurrentBelowMiddle)})";
                if (useH4MiddleFifteenAdjust)
                    h4MiddleAdjustInfo += $"->{Format(effectiveMinFifteenBreak)}";
            }
            else
            {
                h4MiddleAdjustInfo = ", H4Mid=NA";
            }

            decimal fifteenRequired;
            string prevFifteenCloseTimingInfo = string.Empty;
            if (entryTimingMode == 3)
            {
                DateTime prev15TimeForTiming = time15m.AddMinutes(-15);
                if (!bb15m.TryGetValue(prev15TimeForTiming, out var prev15BbForTiming) || GetBreakBand(prev15BbForTiming, _isLong) <= 0m)
                    continue;

                currentFifteenOneMinutes ??= candles1m
                    .Where(c => c.TimeUtc >= time15m && c.TimeUtc <= candle.TimeUtc)
                    .OrderBy(c => c.TimeUtc)
                    .ToList();

                if (currentFifteenOneMinutes.Count == 0)
                    continue;

                decimal currentFifteenCloseForTiming = currentFifteenOneMinutes[^1].Close;
                decimal prev15CloseBreak = CalcBreakPct(prev15BbForTiming, currentFifteenCloseForTiming, _isLong);
                maxSeenPrev15CloseBreak = !maxSeenPrev15CloseBreak.HasValue || prev15CloseBreak > maxSeenPrev15CloseBreak.Value
                    ? prev15CloseBreak
                    : maxSeenPrev15CloseBreak;

                fifteenRequired = GetRequiredBreakPrice(prev15BbForTiming, effectiveMinFifteenBreak, _isLong);
                bb15 = prev15BbForTiming;
                prevFifteenCloseTimingInfo = $", Prev15Upper={Format(prev15BbForTiming.Upper)}, Cur15Close={Format(currentFifteenCloseForTiming)}, Prev15CloseBr={Format(prev15CloseBreak)}";
                if (!IsPriceTouched(currentFifteenCloseForTiming, currentFifteenCloseForTiming, fifteenRequired, _isLong))
                    continue;
            }
            else
            {
                var realtimeFifteenEntry = TryFindRealtimeFifteenEntryPrice(
                    candles15m,
                    candles1m,
                    time15m,
                    candle.TimeUtc,
                    effectiveMinFifteenBreak,
                    candle.Low,
                    candle.High,
                    _isLong);
                if (realtimeFifteenEntry is null)
                    continue;

                fifteenRequired = realtimeFifteenEntry.Value.Price;
                bb15 = realtimeFifteenEntry.Value.Bollinger;
            }

            requiredPrice = CombineRequiredPrice(requiredPrice, fifteenRequired, _isLong);
            if (fifteenRequired > maxSeen15Required)
            {
                maxSeen15Required = fifteenRequired;
                maxSeenWeeklyAdjustInfo = weeklyAdjustInfo + h4NotCrossedAdjustInfo + h4MiddleAdjustInfo;
            }

            if (entryTimingMode is 1 or 2)
            {
                DateTime prev1Time = candle.TimeUtc.AddMinutes(-1);
                Candle? prev1 = null;
                BollingerPoint? prevBb1 = null;
                bool hasPrev1 =
                    candles1mByTime.TryGetValue(prev1Time, out prev1) &&
                    bb1m.TryGetValue(prev1Time, out prevBb1) &&
                    GetBreakBand(prevBb1, _isLong) > 0m;

                Candle? candle15 = null;
                bool hasCurrent15 = candles15mByTime.TryGetValue(time15m, out candle15) && candle15 is not null;
                decimal currentFifteenHigh = currentFifteenOneMinutes is { Count: > 0 }
                    ? currentFifteenOneMinutes.Max(c => c.High)
                    : candle15?.High ?? 0m;
                decimal currentFifteenLow = currentFifteenOneMinutes is { Count: > 0 }
                    ? currentFifteenOneMinutes.Min(c => c.Low)
                    : candle15?.Low ?? 0m;
                decimal currentFifteenExtreme = _isLong ? currentFifteenLow : currentFifteenHigh;
                decimal currentFifteenClose = currentFifteenOneMinutes is { Count: > 0 }
                    ? currentFifteenOneMinutes[^1].Close
                    : candle15?.Close ?? 0m;
                bool cond15_0 =
                    currentFifteenExtreme > 0m &&
                    CalcBreakPct(bb15, currentFifteenExtreme, _isLong) > effectiveMinFifteenBreak;
                bool cond15_1 = false;
                decimal prevFifteenRequired = 0m;
                Candle? prev15 = null;
                DateTime prev15Time = time15m.AddMinutes(-15);
                if (candles15mByTime.TryGetValue(prev15Time, out prev15) &&
                    bb15m.TryGetValue(prev15Time, out var prevBb15) &&
                    GetBreakBand(prevBb15, _isLong) > 0m &&
                    prev15.TimeUtc >= windowStartUtc)
                {
                    cond15_1 = CalcBreakPct(prevBb15, prev15.Close, _isLong) > effectiveMinFifteenBreak;
                    prevFifteenRequired = GetRequiredBreakPrice(prevBb15, effectiveMinFifteenBreak, _isLong);
                }

                bool cond1_0 = false;
                bool cond1_1 = false;
                bool cond1RsiDown = false;
                bool cond1RsiUp = false;
                decimal oneMinRequired = 0m;
                decimal prevOneMinRequired = 0m;

                if (GetBreakBand(bb1, _isLong) > 0m && candle.TimeUtc >= time15m)
                {
                    oneMinRequired = GetRequiredBreakPrice(bb1, minOneMinBreak, _isLong);
                    cond1_0 = CalcBreakPct(bb1, _isLong ? candle.Low : candle.High, _isLong) > minOneMinBreak;
                    if (oneMinRequired > maxSeen1Required)
                        maxSeen1Required = oneMinRequired;
                }

                if (entryTimingMode == 1 &&
                    currentFifteenClose > 0m &&
                    rsi1m.TryGetValue(candle.TimeUtc, out var custom1CurrentRsi))
                {
                    cond1RsiDown = custom1CurrentRsi <= upperRsi && (_isLong ? currentFifteenClose > candle.Low : currentFifteenClose < candle.High);
                }

                if (entryTimingMode == 2 && rsi1m.TryGetValue(candle.TimeUtc, out var custom2CurrentRsi))
                {
                    cond1RsiDown = custom2CurrentRsi <= upperRsi && (_isLong ? bb1.Lower > candle.Low : bb1.Upper < candle.High);
                }

                if (hasPrev1 && prev1 is not null && prevBb1 is not null && prev1.TimeUtc >= time15m)
                {
                    prevOneMinRequired = GetRequiredBreakPrice(prevBb1, minOneMinBreak, _isLong);
                    cond1_1 = CalcBreakPct(prevBb1, _isLong ? prev1.Low : prev1.High, _isLong) > minOneMinBreak;
                    if (prevOneMinRequired > maxSeen1Required)
                        maxSeen1Required = prevOneMinRequired;

                    if (entryTimingMode == 1 &&
                        prev15 is not null &&
                        rsi1m.TryGetValue(prev1Time, out var prevRsi))
                    {
                        cond1RsiUp = prevRsi <= upperRsi && (_isLong ? prev15!.Close > prev1.Low : prev15!.Close < prev1.High);
                    }

                    if (entryTimingMode == 2 &&
                        rsi1m.TryGetValue(prev1Time, out var prevCustom2Rsi))
                    {
                        cond1RsiUp = prevCustom2Rsi <= upperRsi && (_isLong ? prevBb1.Lower > prev1.Low : prevBb1.Upper < prev1.High);
                    }
                }

                bool cond15 = cond15_0;
                bool cond1 = cond1_0 || cond1_1 || cond1RsiDown || cond1RsiUp;
                if (cond15)
                    custom15Pass++;
                if (cond1)
                    custom1Pass++;
                if (!cond15 || !cond1)
                    continue;

                decimal customRequired = h4Required;
                if (cond15_0)
                    customRequired = CombineRequiredPrice(customRequired, fifteenRequired, _isLong);
                if (entryTimingMode == 1 && cond1_0 && oneMinRequired > 0m)
                    customRequired = CombineRequiredPrice(customRequired, oneMinRequired, _isLong);
                if (entryTimingMode == 1 && cond1_1 && prevOneMinRequired > 0m)
                    customRequired = CombineRequiredPrice(customRequired, prevOneMinRequired, _isLong);
                if (entryTimingMode == 2 && custom2LowerForceRequired > 0m)
                    customRequired = CombineRequiredPrice(customRequired, custom2LowerForceRequired, _isLong);

                if (customRequired > maxSeenRequired)
                    maxSeenRequired = customRequired;

                decimal fillHigh = candle.High;
                decimal fillLow = candle.Low;
                if (entryTimingMode == 1 &&
                    prev1 is not null &&
                    (cond15_0 || cond1_1 || cond1RsiDown || cond1RsiUp))
                {
                    fillHigh = Math.Max(fillHigh, prev1.High);
                    fillLow = Math.Min(fillLow, prev1.Low);
                }

                if (!IsPriceTouched(fillLow, fillHigh, customRequired, _isLong))
                {
                    customFillFail++;
                    continue;
                }

                if (!PassFifteenBodyFilter(candles1m, time15m, candle.TimeUtc, useFifteenBodyFilter, maxFifteenBodyPct))
                {
                    fifteenBodyReject++;
                    continue;
                }

                if (!PassHigherFrameBodyFilter(candles1m, candle.TimeUtc, customRequired, 60, useH1BodyFilter, maxH1BodyPct))
                {
                    h1BodyReject++;
                    continue;
                }

                if (!PassHigherFrameBodyFilter(candles1m, candle.TimeUtc, customRequired, 240, useH4BodyFilter, maxH4BodyPct))
                {
                    h4BodyReject++;
                    continue;
                }

                if (!await PassMaxH4BreakAsync(api, row.Symbol, candles1m, customRequired, candle.TimeUtc, maxH4Break, progress, ct))
                {
                    h4MaxReject++;
                    continue;
                }

                if (!await PassD1FiltersForEntryAsync(customRequired, candle.TimeUtc))
                    continue;

                if (!PassCurrentH4LowMiddleForEntry(candle.TimeUtc))
                    continue;

                string fifteenBreakInfo = BuildFifteenBreakDebug(candles15mByTime, bb15m, bb15, time15m, currentFifteenClose, _isLong);
                string trend15Info = BuildFifteenTrendDebug(candles15m, candles15mByTime, bb15m, candles1m, time15m, candle.TimeUtc, _isLong);
                string framesInfo = await BuildFramesDebugAsync(api, row.Symbol, candles1m, customRequired, candle.TimeUtc, d1CalculationMode, progress, ct);
                string extraDebugInfo = await BuildEntryExtraDebugAsync(api, row.Symbol, candles1m, candles15m, bb15m, candlesH4, time15m, customRequired, candle.TimeUtc, progress, ct);
                string customLabel = entryTimingMode == 2 ? "Custom2" : "Custom1";
                string custom15Info = $"{customLabel}15=({cond15_0})";
                return new EntryDecision(
                    customRequired,
                    candle.TimeUtc,
                    true,
                    $"{custom15Info}, {customLabel}1=({cond1_0}/{cond1_1}/{cond1RsiDown}/{cond1RsiUp}), H4Req={Format(h4Required)}, FifteenReq={Format(fifteenRequired)}, FifteenHigh={Format(currentFifteenHigh)}, Prev15Req={Format(prevFifteenRequired)}, OneReq={Format(oneMinRequired)}, PrevOneReq={Format(prevOneMinRequired)}, LowerForceReq={Format(custom2LowerForceRequired)}, FillHigh={Format(fillHigh)}, Low={Format(candle.Low)}, High={Format(candle.High)}, PrevHigh={Format(prev1?.High)}, Cur15Rsi={Format(current15Rsi)}, Prev15Rsi={Format(prev15Rsi)}, Cur1Rsi={Format(current1RsiForLog)}, Prev1Rsi={Format(prev1RsiForLog)}{weeklyAdjustInfo}{h4NotCrossedAdjustInfo}{h4MiddleAdjustInfo}{prevFifteenCloseTimingInfo}{fifteenBreakInfo}{trend15Info}{framesInfo}{extraDebugInfo}");
            }

            bool oneMinBreakPass = true;
            if (oneMinFilterMode is 0 or 2 or 3 or 5 or 6)
            {
                var realtimeOneEntry = TryFindRealtimeOneMinuteEntryPrice(candles1m, candle.TimeUtc, minOneMinBreak, candle.Low, candle.High, _isLong);
                if (realtimeOneEntry is null)
                {
                    oneMinBreakPass = false;
                }
                else
                {
                    decimal oneMinRequired = realtimeOneEntry.Value.Price;
                    oneMinBreakPass = true;
                    if (oneMinRequired > maxSeen1Required)
                        maxSeen1Required = oneMinRequired;
                    if (oneMinFilterMode is 0 or 2)
                        requiredPrice = CombineRequiredPrice(requiredPrice, oneMinRequired, _isLong);
                }
            }

            if (requiredPrice > maxSeenRequired)
                maxSeenRequired = requiredPrice;

            bool rsiPass = true;
            decimal? currentRsi = null;
            if (oneMinFilterMode is 1 or 2 or 3 or 4 or 5 or 6)
            {
                int effectiveRsiDirection = oneMinFilterMode is 4 or 5 or 6 ? 2 : oneMinRsiDirection;
                rsiPass = rsi1m.TryGetValue(candle.TimeUtc, out var rsi) && IsRsiPass(rsi, maxRsi, upperRsi, effectiveRsiDirection);
                if (rsi1m.TryGetValue(candle.TimeUtc, out var rsiValue))
                    currentRsi = rsiValue;
            }

            bool oneMinPass = oneMinFilterMode switch
            {
                0 => oneMinBreakPass,
                1 => rsiPass,
                2 => oneMinBreakPass && rsiPass,
                3 => oneMinBreakPass || rsiPass,
                4 => rsiPass,
                5 => oneMinBreakPass || rsiPass,
                6 => oneMinBreakPass && rsiPass,
                _ => oneMinBreakPass
            };

            if (!oneMinPass)
                continue;

            if (IsPriceTouched(candle.Low, candle.High, requiredPrice, _isLong))
            {
                if (!PassFifteenBodyFilter(candles1m, time15m, candle.TimeUtc, useFifteenBodyFilter, maxFifteenBodyPct))
                {
                    fifteenBodyReject++;
                    continue;
                }

                if (!PassHigherFrameBodyFilter(candles1m, candle.TimeUtc, requiredPrice, 60, useH1BodyFilter, maxH1BodyPct))
                {
                    h1BodyReject++;
                    continue;
                }

                if (!PassHigherFrameBodyFilter(candles1m, candle.TimeUtc, requiredPrice, 240, useH4BodyFilter, maxH4BodyPct))
                {
                    h4BodyReject++;
                    continue;
                }

                if (!await PassMaxH4BreakAsync(api, row.Symbol, candles1m, requiredPrice, candle.TimeUtc, maxH4Break, progress, ct))
                {
                    h4MaxReject++;
                    continue;
                }

                if (!await PassD1FiltersForEntryAsync(requiredPrice, candle.TimeUtc))
                    continue;

                if (!PassCurrentH4LowMiddleForEntry(candle.TimeUtc))
                    continue;

                decimal currentFifteenCloseForLog = candles1m
                    .Where(c => c.TimeUtc >= time15m && c.TimeUtc <= candle.TimeUtc)
                    .OrderBy(c => c.TimeUtc)
                    .LastOrDefault()?.Close ?? 0m;
                string fifteenBreakInfo = BuildFifteenBreakDebug(candles15mByTime, bb15m, bb15, time15m, currentFifteenCloseForLog, _isLong);
                string trend15Info = BuildFifteenTrendDebug(candles15m, candles15mByTime, bb15m, candles1m, time15m, candle.TimeUtc, _isLong);
                string framesInfo = await BuildFramesDebugAsync(api, row.Symbol, candles1m, requiredPrice, candle.TimeUtc, d1CalculationMode, progress, ct);
                string extraDebugInfo = await BuildEntryExtraDebugAsync(api, row.Symbol, candles1m, candles15m, bb15m, candlesH4, time15m, requiredPrice, candle.TimeUtc, progress, ct);
                return new EntryDecision(
                    requiredPrice,
                    candle.TimeUtc,
                    true,
                    $"H4Req={Format(h4Required)}, FifteenReq={Format(fifteenRequired)}, OneReq={Format(maxSeen1Required)}, Low={Format(candle.Low)}, High={Format(candle.High)}, Rsi={Format(currentRsi)}, Cur15Rsi={Format(current15Rsi)}, Prev15Rsi={Format(prev15Rsi)}, Cur1Rsi={Format(current1RsiForLog)}, Prev1Rsi={Format(prev1RsiForLog)}, BreakPass={oneMinBreakPass}, RsiPass={rsiPass}{weeklyAdjustInfo}{h4NotCrossedAdjustInfo}{h4MiddleAdjustInfo}{prevFifteenCloseTimingInfo}{fifteenBreakInfo}{trend15Info}{framesInfo}{extraDebugInfo}");
            }
        }

        return new EntryDecision(
            null,
            effectiveSearchStartUtc,
            false,
            $"No same-1m AND match. MaxHigh={Format(maxSeenHigh)}, MaxReq={Format(maxSeenRequired)}, H4Req={Format(maxSeenH4Required)}, Max15Req={Format(maxSeen15Required)}, Max1Req={Format(maxSeen1Required)}{maxSeenWeeklyAdjustInfo}, MaxPrev15CloseBr={Format(maxSeenPrev15CloseBreak)}, MaxLowerForceReq={Format(maxSeenLowerForceRequired)}, CustomSeen={customSeen}, H4Pass={customH4Pass}, C15Pass={custom15Pass}, C1Pass={custom1Pass}, H4MaxReject={h4MaxReject}, D1Reject={d1BreakReject}, D1LowReject={d1HighBreakReject}, D1NearReject={d1HighNearReject}, H4MidReject={currentH4MiddleReject}, BodyReject={fifteenBodyReject}, MaxD1Br={Format(maxSeenD1Break)}, LowerDataMiss={customLowerForceMissing}, FillFail={customFillFail}");
    }

    private async Task<bool> PassMaxH4BreakAsync(
        BinanceApi api,
        string symbol,
        IReadOnlyList<Candle> candles1m,
        decimal entryPrice,
        DateTime entryTimeUtc,
        decimal maxH4Break,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        if (maxH4Break <= 0m || entryPrice <= 0m)
            return true;

        var h4Break = await GetRealtimeFrameBreakPctAsync(api, symbol, Granularity.H4, entryPrice, entryTimeUtc, candles1m, progress, ct);
        return h4Break.HasValue && h4Break.Value < maxH4Break;
    }

    private static string BuildFifteenBreakDebug(
        IReadOnlyDictionary<DateTime, Candle> candles15mByTime,
        IReadOnlyDictionary<DateTime, BollingerPoint> bb15m,
        BollingerPoint currentBb15,
        DateTime current15TimeUtc,
        decimal current15Close,
        bool isLong)
    {
        decimal? currentBreak = GetBreakBand(currentBb15, isLong) > 0m && current15Close > 0m
            ? CalcBreakPct(currentBb15, current15Close, isLong)
            : null;

        decimal? prev1 = GetClosedFifteenBreak(candles15mByTime, bb15m, current15TimeUtc.AddMinutes(-15), isLong);
        decimal? prev2 = GetClosedFifteenBreak(candles15mByTime, bb15m, current15TimeUtc.AddMinutes(-30), isLong);
        decimal? prev3 = GetClosedFifteenBreak(candles15mByTime, bb15m, current15TimeUtc.AddMinutes(-45), isLong);

        decimal sum = 0m;
        int count = 0;
        foreach (var value in new[] { prev1, prev2, prev3 })
        {
            if (!value.HasValue)
                continue;

            sum += value.Value;
            count++;
        }

        decimal? average = count > 0 ? sum / count : null;
        decimal? gap = currentBreak.HasValue && average.HasValue
            ? currentBreak.Value - average.Value
            : null;

        return $" P15Br={Format(prev1)}/{Format(prev2)}/{Format(prev3)}, P15Avg={Format(average)}, C15Br={Format(currentBreak)}, C15Gap={Format(gap)}";
    }

    private static decimal? GetClosedFifteenBreak(
        IReadOnlyDictionary<DateTime, Candle> candles15mByTime,
        IReadOnlyDictionary<DateTime, BollingerPoint> bb15m,
        DateTime timeUtc,
        bool isLong)
    {
        if (!candles15mByTime.TryGetValue(timeUtc, out var candle))
            return null;

        if (!bb15m.TryGetValue(timeUtc, out var bb) || GetBreakBand(bb, isLong) <= 0m)
            return null;

        return CalcBreakPct(bb, candle.Close, isLong);
    }

    private async Task<DateTime> ResolveFrameTimeUtcAsync(
        BinanceApi api,
        string symbol,
        Granularity granularity,
        DateTime entryTimeUtc,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        if (granularity != Granularity.D1)
            return FloorToMinutes(entryTimeUtc, (int)GetGranularityDuration(granularity).TotalMinutes);

        // Binance daily candles start at UTC 00:00 (KST 09:00).
        return FloorToBinanceDailyUtc(entryTimeUtc);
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
            ? FloorToBinanceDailyUtc(entryTimeUtc)
            : FloorToMinutes(entryTimeUtc, (int)duration.TotalMinutes);
    }

    private static string BuildFifteenTrendDebug(
        IReadOnlyList<Candle> candles15m,
        IReadOnlyDictionary<DateTime, Candle> candles15mByTime,
        IReadOnlyDictionary<DateTime, BollingerPoint> bb15m,
        IReadOnlyList<Candle> candles1m,
        DateTime current15TimeUtc,
        DateTime entryTimeUtc,
        bool isLong)
    {
        int bandCloseCount = 0;
        int bandCloseTotal = 0;
        int extremeMa5Count = 0;
        int extremeMa5Total = 0;

        var ordered15m = candles15m.OrderBy(c => c.TimeUtc).ToList();
        var indexByTime = new Dictionary<DateTime, int>();
        for (int i = 0; i < ordered15m.Count; i++)
            indexByTime[ordered15m[i].TimeUtc] = i;

        for (int i = 1; i <= 4; i++)
        {
            DateTime timeUtc = current15TimeUtc.AddMinutes(-15 * i);
            if (!candles15mByTime.TryGetValue(timeUtc, out var candle))
                continue;

            if (bb15m.TryGetValue(timeUtc, out var bb) && GetBreakBand(bb, isLong) > 0m)
            {
                bandCloseTotal++;
                if (isLong ? candle.Close < bb.Lower : candle.Close > bb.Upper)
                    bandCloseCount++;
            }

            if (indexByTime.TryGetValue(timeUtc, out int index) && index >= 4)
            {
                decimal ma5 = ordered15m.Skip(index - 4).Take(5).Average(c => c.Close);
                extremeMa5Total++;
                if (isLong ? candle.High > ma5 : candle.Low < ma5)
                    extremeMa5Count++;
            }
        }

        var currentPartial15m = candles1m
            .Where(c => c.TimeUtc >= current15TimeUtc && c.TimeUtc <= entryTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        decimal? currentClosePos = null;
        decimal? currentBodyPct = null;
        decimal? previousVolume = null;
        decimal? currentVolume = null;
        decimal? currentVolumeRatio = null;

        if (currentPartial15m.Count > 0)
        {
            decimal open = currentPartial15m[0].Open;
            decimal high = currentPartial15m.Max(c => c.High);
            decimal low = currentPartial15m.Min(c => c.Low);
            decimal close = currentPartial15m[^1].Close;
            decimal volume = currentPartial15m.Sum(c => c.Volume);
            currentVolume = volume;

            if (high > low)
                currentClosePos = (close - low) / (high - low);

            if (open > 0m)
                currentBodyPct = Math.Abs(close - open) / open * 100m;

            if (candles15mByTime.TryGetValue(current15TimeUtc.AddMinutes(-15), out var previous15m))
                previousVolume = previous15m.Volume;

            var previousVolumes = ordered15m
                .Where(c => c.TimeUtc < current15TimeUtc && c.Volume > 0m)
                .TakeLast(20)
                .Select(c => c.Volume)
                .ToList();

            if (previousVolumes.Count > 0)
            {
                decimal averageVolume = previousVolumes.Average();
                if (averageVolume > 0m)
                    currentVolumeRatio = volume / averageVolume;
            }
        }

        return $" Trend15=BandCnt={bandCloseCount}/{bandCloseTotal}, ExtMA5={extremeMa5Count}/{extremeMa5Total}, CPos={Format(currentClosePos)}, Body={Format(currentBodyPct)}%, PrevVol={Format(previousVolume)}, CurVol={Format(currentVolume)}, VolX={Format(currentVolumeRatio)}";
    }

    private static bool PassFifteenBodyFilter(
        IReadOnlyList<Candle> candles1m,
        DateTime current15TimeUtc,
        DateTime entryTimeUtc,
        bool useFifteenBodyFilter,
        decimal maxFifteenBodyPct)
    {
        if (!useFifteenBodyFilter || maxFifteenBodyPct <= 0m)
            return true;

        decimal? bodyPct = CalculateCurrentFifteenBodyPct(candles1m, current15TimeUtc, entryTimeUtc);
        return bodyPct.HasValue && bodyPct.Value <= maxFifteenBodyPct;
    }

    private static bool PassHigherFrameBodyFilter(
        IReadOnlyList<Candle> candles1m,
        DateTime entryTimeUtc,
        decimal entryPrice,
        int frameMinutes,
        bool useBodyFilter,
        decimal maxBodyPct)
    {
        if (!useBodyFilter || maxBodyPct <= 0m)
            return true;

        decimal? bodyPct = CalculateCurrentHigherFrameBodyPctAtPrice(candles1m, entryTimeUtc, entryPrice, frameMinutes);
        return bodyPct.HasValue && bodyPct.Value <= maxBodyPct;
    }

    private static decimal? CalculateCurrentHigherFrameBodyPctAtPrice(
        IReadOnlyList<Candle> candles1m,
        DateTime entryTimeUtc,
        decimal entryPrice,
        int frameMinutes)
    {
        if (entryPrice <= 0m || frameMinutes <= 0)
            return null;

        DateTime frameStartUtc = FloorToMinutes(entryTimeUtc, frameMinutes);
        var current1m = candles1m.FirstOrDefault(c => c.TimeUtc == entryTimeUtc);
        if (current1m is null)
            return null;

        var previousInFrame = candles1m
            .Where(c => c.TimeUtc >= frameStartUtc && c.TimeUtc < entryTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        decimal open = previousInFrame.Count > 0 ? previousInFrame[0].Open : current1m.Open;
        if (open <= 0m)
            return null;

        return Math.Abs(entryPrice - open) / open * 100m;
    }

    private static decimal? CalculateCurrentFifteenBodyPct(
        IReadOnlyList<Candle> candles1m,
        DateTime current15TimeUtc,
        DateTime entryTimeUtc)
    {
        var currentPartial15m = candles1m
            .Where(c => c.TimeUtc >= current15TimeUtc && c.TimeUtc <= entryTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        if (currentPartial15m.Count == 0)
            return null;

        decimal open = currentPartial15m[0].Open;
        if (open <= 0m)
            return null;

        decimal close = currentPartial15m[^1].Close;
        return Math.Abs(close - open) / open * 100m;
    }

    private bool TryGetEarlyFifteenStopLossPct(
        IReadOnlyList<Candle> candles15m,
        IReadOnlyList<Candle> candlesH4,
        IReadOnlyList<Candle> candles1m,
        decimal entryPrice,
        DateTime current1mTimeUtc,
        bool useEarlyFifteenStop,
        decimal earlyFifteenStopBreakPct,
        decimal earlyFifteenStopBodyPct,
        decimal earlyFifteenStopProfitPct,
        decimal earlyFifteenStopH4BreakPct,
        decimal earlyFifteenStopCpos,
        out decimal lossPct,
        out decimal breakPct,
        out decimal bodyPct,
        out decimal? h4BreakPct,
        out decimal? cpos)
    {
        lossPct = 0m;
        breakPct = 0m;
        bodyPct = 0m;
        h4BreakPct = null;
        cpos = null;

        if (!useEarlyFifteenStop || earlyFifteenStopBreakPct <= 0m || earlyFifteenStopBodyPct <= 0m || entryPrice <= 0m)
            return false;

        var current1m = candles1m.FirstOrDefault(c => c.TimeUtc == current1mTimeUtc);
        if (current1m is null)
            return false;

        decimal currentProfitPct = CalcProfitPct(entryPrice, current1m.Close, _isLong);
        if (currentProfitPct >= 0m)
            return false;

        if (earlyFifteenStopProfitPct < 0m && currentProfitPct > earlyFifteenStopProfitPct)
            return false;

        DateTime current15TimeUtc = FloorToMinutes(current1mTimeUtc, 15);
        decimal? currentBodyPct = CalculateCurrentFifteenBodyPct(candles1m, current15TimeUtc, current1mTimeUtc);
        if (!currentBodyPct.HasValue || currentBodyPct.Value < earlyFifteenStopBodyPct)
            return false;

        cpos = CalculateCurrentFrameClosePosition(candles1m, current15TimeUtc, current1mTimeUtc);
        if (earlyFifteenStopCpos > 0m && (!cpos.HasValue || cpos.Value < earlyFifteenStopCpos))
            return false;

        var realtime15Bb = BuildRealtimeFifteenBollingerAtPrice(
            candles15m,
            candles1m,
            current15TimeUtc,
            current1mTimeUtc,
            current1m.Close);
        if (realtime15Bb is null)
            return false;

        decimal currentBreakPct = CalcBreakPct(realtime15Bb, current1m.Close, _isLong);
        if (currentBreakPct < earlyFifteenStopBreakPct)
            return false;

        if (earlyFifteenStopH4BreakPct > 0m)
        {
            DateTime h4TimeUtc = FloorToMinutes(current1mTimeUtc, 240);
            var realtimeH4Bb = BuildRealtimeHigherBollingerAtPrice(candlesH4, candles1m, h4TimeUtc, current1mTimeUtc, current1m.Close);
            if (realtimeH4Bb is null)
                return false;

            h4BreakPct = CalcBreakPct(realtimeH4Bb, current1m.Close, _isLong);
            if (h4BreakPct.Value < earlyFifteenStopH4BreakPct)
                return false;
        }

        lossPct = -currentProfitPct;
        breakPct = currentBreakPct;
        bodyPct = currentBodyPct.Value;
        return lossPct > 0m;
    }

    private static decimal? CalculateCurrentFrameClosePosition(
        IReadOnlyList<Candle> candles1m,
        DateTime frameStartUtc,
        DateTime current1mTimeUtc)
    {
        var currentPartial = candles1m
            .Where(c => c.TimeUtc >= frameStartUtc && c.TimeUtc <= current1mTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        if (currentPartial.Count == 0)
            return null;

        decimal low = currentPartial.Min(c => c.Low);
        decimal high = currentPartial.Max(c => c.High);
        if (high <= low)
            return null;

        decimal close = currentPartial[^1].Close;
        return (close - low) / (high - low);
    }

    private async Task<decimal?> GetRealtimeFrameBreakPctAsync(
        BinanceApi api,
        string symbol,
        Granularity granularity,
        decimal entryPrice,
        DateTime entryTimeUtc,
        IReadOnlyList<Candle> candles1m,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        DateTime frameTimeUtc = await ResolveFrameTimeUtcAsync(api, symbol, granularity, entryTimeUtc, progress, ct);
        DateTime current1mTimeUtc = entryTimeUtc;
        if (granularity == Granularity.D1)
        {
            DateTime currentH4TimeUtc = FloorToMinutes(entryTimeUtc, 240);
            var d1Candles = await LoadCandlesAsync(api, symbol, Granularity.D1, frameTimeUtc.AddDays(-90), entryTimeUtc.AddMinutes(1), progress, ct);
            var h4Candles = await LoadCandlesAsync(api, symbol, Granularity.H4, frameTimeUtc, currentH4TimeUtc.AddMinutes(1), progress, ct);
            var d1OneMinutes = await LoadCandlesAsync(api, symbol, Granularity.m1, currentH4TimeUtc, currentH4TimeUtc.AddHours(4).AddMinutes(1), progress, ct);
            var d1Bb = BuildHybridD1BollingerAtPrice(d1Candles, h4Candles, d1OneMinutes, frameTimeUtc, current1mTimeUtc, entryPrice);
            if (d1Bb is null || GetBreakBand(d1Bb, _isLong) <= 0m)
                return null;

            return CalcBreakPct(d1Bb, entryPrice, _isLong);
        }

        DateTime startUtc = frameTimeUtc.AddDays(-120);
        DateTime endUtc = frameTimeUtc.Add(GetGranularityDuration(granularity)).AddMinutes(1);

        var higherCandles = await LoadCandlesAsync(api, symbol, granularity, startUtc, endUtc, progress, ct);
        var bb = BuildRealtimeHigherBollingerAtPrice(higherCandles, candles1m, frameTimeUtc, current1mTimeUtc, entryPrice);
        if (bb is null || GetBreakBand(bb, _isLong) <= 0m)
            return null;

        return CalcBreakPct(bb, entryPrice, _isLong);
    }

    private async Task<string> BuildFramesDebugAsync(
        BinanceApi api,
        string symbol,
        IReadOnlyList<Candle> candles1m,
        decimal entryPrice,
        DateTime entryTimeUtc,
        int d1CalculationMode,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        if (entryPrice <= 0m)
            return string.Empty;

        var h1 = await BuildFrameDebugPartAsync(api, symbol, "H1", Granularity.H1, entryPrice, entryTimeUtc, candles1m, d1CalculationMode, progress, ct);
        var h4 = await BuildFrameDebugPartAsync(api, symbol, "H4", Granularity.H4, entryPrice, entryTimeUtc, candles1m, d1CalculationMode, progress, ct);
        var d1 = await BuildFrameDebugPartAsync(api, symbol, "D1", Granularity.D1, entryPrice, entryTimeUtc, candles1m, d1CalculationMode, progress, ct);

        return $" Frames={h1},{h4},{d1}";
    }

    private async Task<string> BuildEntryExtraDebugAsync(
        BinanceApi api,
        string symbol,
        IReadOnlyList<Candle> candles1m,
        IReadOnlyList<Candle> candles15m,
        IReadOnlyDictionary<DateTime, BollingerPoint> bb15m,
        IReadOnlyList<Candle> candlesH4,
        DateTime time15m,
        decimal entryPrice,
        DateTime entryTimeUtc,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        DateTime d1TimeUtc = await ResolveFrameTimeUtcAsync(api, symbol, Granularity.D1, entryTimeUtc, progress, ct);
        DateTime currentH4TimeUtc = FloorToMinutes(entryTimeUtc, 240);
        var d1Candles = await LoadCandlesAsync(api, symbol, Granularity.D1, d1TimeUtc.AddDays(-90), entryTimeUtc.AddMinutes(1), progress, ct);
        var d1H4Candles = await LoadCandlesAsync(api, symbol, Granularity.H4, d1TimeUtc, currentH4TimeUtc.AddMinutes(1), progress, ct);
        var d1Series = BuildHybridD1CandleSeriesAtPrice(d1Candles, d1H4Candles, candles1m, d1TimeUtc, entryTimeUtc, entryPrice);
        var d1Bb = d1Series.Count < 20 ? null : Bollinger.Compute(d1Series, 20, 2m).LastOrDefault();
        var d1Candle = d1Series.LastOrDefault();

        DateTime h4TimeUtc = FloorToMinutes(entryTimeUtc, 240);
        var h4Bb = BuildRealtimeHigherBollingerAtPrice(candlesH4, candles1m, h4TimeUtc, entryTimeUtc, entryPrice);
        var h4Candle = BuildRealtimeHigherCandleAtPrice(candles1m, h4TimeUtc, entryTimeUtc, entryPrice);

        var c15Bb = BuildRealtimeFifteenBollingerAtPrice(candles15m, candles1m, time15m, entryTimeUtc, entryPrice)
            ?? (bb15m.TryGetValue(time15m, out var stored15Bb) ? stored15Bb : null);
        var c15Candle = BuildRealtimeFifteenCandleAtPrice(candles1m, time15m, entryTimeUtc, entryPrice);

        var entry1m = candles1m.FirstOrDefault(c => c.TimeUtc == entryTimeUtc);
        string band = $" Band=D1{FormatBandDebug(d1Candle, d1Bb, entryPrice, _isLong)},H4{FormatBandDebug(h4Candle, h4Bb, entryPrice, _isLong)},C15{FormatBandDebug(c15Candle, c15Bb, entryPrice, _isLong)}";
        string wick = $" Wick={FormatWickDebug(entry1m)}";
        string p15 = $" P15X={FormatPreviousFifteenBreaks(candles15m, bb15m, time15m, _isLong)}";
        return band + wick + p15;
    }

    private async Task<string> BuildFrameDebugPartAsync(
        BinanceApi api,
        string symbol,
        string label,
        Granularity granularity,
        decimal entryPrice,
        DateTime entryTimeUtc,
        IReadOnlyList<Candle> candles1m,
        int d1CalculationMode,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        DateTime frameTimeUtc = await ResolveFrameTimeUtcAsync(api, symbol, granularity, entryTimeUtc, progress, ct);
        DateTime current1mTimeUtc = entryTimeUtc;
        if (granularity == Granularity.D1)
        {
            DateTime currentH4TimeUtc = FloorToMinutes(entryTimeUtc, 240);
            var d1Candles = await LoadCandlesAsync(api, symbol, Granularity.D1, frameTimeUtc.AddDays(-90), entryTimeUtc.AddMinutes(1), progress, ct);
            var h4Candles = await LoadCandlesAsync(api, symbol, Granularity.H4, frameTimeUtc, currentH4TimeUtc.AddMinutes(1), progress, ct);
            var d1OneMinutes = await LoadCandlesAsync(api, symbol, Granularity.m1, currentH4TimeUtc, currentH4TimeUtc.AddHours(4).AddMinutes(1), progress, ct);
            var d1Bb = BuildHybridD1BollingerAtPrice(d1Candles, h4Candles, d1OneMinutes, frameTimeUtc, current1mTimeUtc, entryPrice);
            var d1Series = BuildHybridD1CandleSeriesAtPrice(d1Candles, h4Candles, d1OneMinutes, frameTimeUtc, current1mTimeUtc, entryPrice);

            decimal? d1BreakPct = null;
            if (d1Bb is not null && GetBreakBand(d1Bb, _isLong) > 0m)
                d1BreakPct = CalcBreakPct(d1Bb, entryPrice, _isLong);

            decimal? d1Rsi = null;
            if (d1Series.Count >= 15)
                d1Rsi = ComputeRsi(d1Series, 14).LastOrDefault().Value;

            return $"{label}(Rsi={Format(d1Rsi)},Br={Format(d1BreakPct)})";
        }

        DateTime startUtc = frameTimeUtc.AddDays(-120);
        DateTime endUtc = frameTimeUtc.Add(GetGranularityDuration(granularity)).AddMinutes(1);

        var higherCandles = await LoadCandlesAsync(api, symbol, granularity, startUtc, endUtc, progress, ct);
        var bb = BuildRealtimeHigherBollingerAtPrice(higherCandles, candles1m, frameTimeUtc, current1mTimeUtc, entryPrice);
        var rsiSeries = BuildRealtimeHigherCandleSeries(higherCandles, candles1m, frameTimeUtc, current1mTimeUtc.AddMinutes(-1), 14);

        decimal? breakPct = null;
        if (bb is not null && GetBreakBand(bb, _isLong) > 0m)
            breakPct = CalcBreakPct(bb, entryPrice, _isLong);

        decimal? rsi = null;
        if (rsiSeries.Count >= 15)
            rsi = ComputeRsi(rsiSeries, 14).LastOrDefault().Value;

        return $"{label}(Rsi={Format(rsi)},Br={Format(breakPct)})";
    }

    private static List<Candle> BuildRealtimeHigherCandleSeries(
        IReadOnlyList<Candle> higherCandles,
        IReadOnlyList<Candle> candles1m,
        DateTime higherTimeUtc,
        DateTime current1mTimeUtc,
        int previousCount)
    {
        if (current1mTimeUtc < higherTimeUtc)
        {
            return higherCandles
                .Where(c => c.TimeUtc < higherTimeUtc)
                .OrderBy(c => c.TimeUtc)
                .TakeLast(previousCount + 1)
                .ToList();
        }

        var previous = higherCandles
            .Where(c => c.TimeUtc < higherTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .TakeLast(previousCount)
            .ToList();

        var partial1m = candles1m
            .Where(c => c.TimeUtc >= higherTimeUtc && c.TimeUtc <= current1mTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        if (partial1m.Count == 0)
            return previous;

        previous.Add(new Candle
        {
            TimeUtc = higherTimeUtc,
            Open = partial1m[0].Open,
            High = partial1m.Max(c => c.High),
            Low = partial1m.Min(c => c.Low),
            Close = partial1m[^1].Close,
            Volume = partial1m.Sum(c => c.Volume)
        });

        return previous;
    }

    private static (decimal Price, BollingerPoint Bollinger)? TryFindRealtimeFifteenEntryPrice(
        IReadOnlyList<Candle> candles15m,
        IReadOnlyList<Candle> candles1m,
        DateTime time15m,
        DateTime current1mTimeUtc,
        decimal breakPct,
        decimal lowLimit,
        decimal highLimit,
        bool isLong)
    {
        if (lowLimit <= 0m || highLimit <= 0m || lowLimit > highLimit)
            return null;

        var highBb = BuildRealtimeFifteenBollingerAtPrice(candles15m, candles1m, time15m, current1mTimeUtc, highLimit);
        if (highBb is null || GetBreakBand(highBb, isLong) <= 0m)
            return null;

        decimal multiplier = isLong ? 1m - breakPct / 100m : 1m + breakPct / 100m;

        var lowBb = BuildRealtimeFifteenBollingerAtPrice(candles15m, candles1m, time15m, current1mTimeUtc, lowLimit);
        if (lowBb is null || GetBreakBand(lowBb, isLong) <= 0m)
            return null;

        if (isLong)
        {
            if (lowLimit > GetBreakBand(lowBb, true) * multiplier)
                return null;

            if (highLimit <= GetBreakBand(highBb, true) * multiplier)
                return (highLimit, highBb);
        }
        else
        {
            if (highLimit < GetBreakBand(highBb, false) * multiplier)
                return null;

            if (lowLimit >= GetBreakBand(lowBb, false) * multiplier)
                return (lowLimit, lowBb);
        }

        decimal low = lowLimit;
        decimal high = highLimit;
        BollingerPoint bestBb = isLong ? lowBb : highBb;
        for (int i = 0; i < 32; i++)
        {
            decimal mid = (low + high) / 2m;
            var midBb = BuildRealtimeFifteenBollingerAtPrice(candles15m, candles1m, time15m, current1mTimeUtc, mid);
            decimal midBand = midBb is null ? 0m : GetBreakBand(midBb, isLong);
            if (midBb is null || midBand <= 0m)
                return null;

            if (isLong)
            {
                if (mid <= midBand * multiplier)
                {
                    low = mid;
                    bestBb = midBb;
                }
                else
                {
                    high = mid;
                }
            }
            else if (mid >= midBand * multiplier)
            {
                high = mid;
                bestBb = midBb;
            }
            else
            {
                low = mid;
            }
        }

        return isLong ? (low, bestBb) : (high, bestBb);
    }

    private static (decimal Price, BollingerPoint Bollinger)? TryFindRealtimeHigherEntryPrice(
        IReadOnlyList<Candle> higherCandles,
        IReadOnlyList<Candle> candles1m,
        DateTime higherTimeUtc,
        DateTime current1mTimeUtc,
        decimal breakPct,
        decimal lowLimit,
        decimal highLimit,
        bool isLong)
    {
        if (lowLimit <= 0m || highLimit <= 0m || lowLimit > highLimit)
            return null;

        var highBb = BuildRealtimeHigherBollingerAtPrice(higherCandles, candles1m, higherTimeUtc, current1mTimeUtc, highLimit);
        if (highBb is null || GetBreakBand(highBb, isLong) <= 0m)
            return null;

        decimal multiplier = isLong ? 1m - breakPct / 100m : 1m + breakPct / 100m;

        var lowBb = BuildRealtimeHigherBollingerAtPrice(higherCandles, candles1m, higherTimeUtc, current1mTimeUtc, lowLimit);
        if (lowBb is null || GetBreakBand(lowBb, isLong) <= 0m)
            return null;

        if (isLong)
        {
            if (lowLimit > GetBreakBand(lowBb, true) * multiplier)
                return null;

            if (highLimit <= GetBreakBand(highBb, true) * multiplier)
                return (highLimit, highBb);
        }
        else
        {
            if (highLimit < GetBreakBand(highBb, false) * multiplier)
                return null;

            if (lowLimit >= GetBreakBand(lowBb, false) * multiplier)
                return (lowLimit, lowBb);
        }

        decimal low = lowLimit;
        decimal high = highLimit;
        BollingerPoint bestBb = isLong ? lowBb : highBb;
        for (int i = 0; i < 32; i++)
        {
            decimal mid = (low + high) / 2m;
            var midBb = BuildRealtimeHigherBollingerAtPrice(higherCandles, candles1m, higherTimeUtc, current1mTimeUtc, mid);
            decimal midBand = midBb is null ? 0m : GetBreakBand(midBb, isLong);
            if (midBb is null || midBand <= 0m)
                return null;

            if (isLong)
            {
                if (mid <= midBand * multiplier)
                {
                    low = mid;
                    bestBb = midBb;
                }
                else
                {
                    high = mid;
                }
            }
            else if (mid >= midBand * multiplier)
            {
                high = mid;
                bestBb = midBb;
            }
            else
            {
                low = mid;
            }
        }

        return isLong ? (low, bestBb) : (high, bestBb);
    }

    private static (decimal Price, BollingerPoint Bollinger)? TryFindRealtimeOneMinuteEntryPrice(
        IReadOnlyList<Candle> candles1m,
        DateTime current1mTimeUtc,
        decimal breakPct,
        decimal lowLimit,
        decimal highLimit,
        bool isLong)
    {
        if (lowLimit <= 0m || highLimit <= 0m || lowLimit > highLimit)
            return null;

        var highBb = BuildRealtimeOneMinuteBollingerAtPrice(candles1m, current1mTimeUtc, highLimit);
        if (highBb is null || GetBreakBand(highBb, isLong) <= 0m)
            return null;

        decimal multiplier = isLong ? 1m - breakPct / 100m : 1m + breakPct / 100m;

        var lowBb = BuildRealtimeOneMinuteBollingerAtPrice(candles1m, current1mTimeUtc, lowLimit);
        if (lowBb is null || GetBreakBand(lowBb, isLong) <= 0m)
            return null;

        if (isLong)
        {
            if (lowLimit > GetBreakBand(lowBb, true) * multiplier)
                return null;

            if (highLimit <= GetBreakBand(highBb, true) * multiplier)
                return (highLimit, highBb);
        }
        else
        {
            if (highLimit < GetBreakBand(highBb, false) * multiplier)
                return null;

            if (lowLimit >= GetBreakBand(lowBb, false) * multiplier)
                return (lowLimit, lowBb);
        }

        decimal low = lowLimit;
        decimal high = highLimit;
        BollingerPoint bestBb = isLong ? lowBb : highBb;
        for (int i = 0; i < 32; i++)
        {
            decimal mid = (low + high) / 2m;
            var midBb = BuildRealtimeOneMinuteBollingerAtPrice(candles1m, current1mTimeUtc, mid);
            decimal midBand = midBb is null ? 0m : GetBreakBand(midBb, isLong);
            if (midBb is null || midBand <= 0m)
                return null;

            if (isLong)
            {
                if (mid <= midBand * multiplier)
                {
                    low = mid;
                    bestBb = midBb;
                }
                else
                {
                    high = mid;
                }
            }
            else if (mid >= midBand * multiplier)
            {
                high = mid;
                bestBb = midBb;
            }
            else
            {
                low = mid;
            }
        }

        return isLong ? (low, bestBb) : (high, bestBb);
    }

    private static BollingerPoint? BuildRealtimeOneMinuteBollingerAtPrice(
        IReadOnlyList<Candle> candles1m,
        DateTime current1mTimeUtc,
        decimal candidatePrice)
    {
        var previous1m = candles1m
            .Where(c => c.TimeUtc < current1mTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .TakeLast(19)
            .ToList();

        if (previous1m.Count < 19)
            return null;

        var current1m = candles1m.FirstOrDefault(c => c.TimeUtc == current1mTimeUtc);
        if (current1m is null)
            return null;

        previous1m.Add(new Candle
        {
            TimeUtc = current1mTimeUtc,
            Open = current1m.Open,
            High = Math.Max(current1m.High, candidatePrice),
            Low = Math.Min(current1m.Low, candidatePrice),
            Close = candidatePrice,
            Volume = current1m.Volume
        });

        return Bollinger.Compute(previous1m, 20, 2m).LastOrDefault();
    }

    private static BollingerPoint? BuildRealtimeFifteenBollingerAtPrice(
        IReadOnlyList<Candle> candles15m,
        IReadOnlyList<Candle> candles1m,
        DateTime time15m,
        DateTime current1mTimeUtc,
        decimal candidatePrice)
    {
        var previous15m = candles15m
            .Where(c => c.TimeUtc < time15m)
            .OrderBy(c => c.TimeUtc)
            .TakeLast(19)
            .ToList();

        if (previous15m.Count < 19)
            return null;

        var partial1m = candles1m
            .Where(c => c.TimeUtc >= time15m && c.TimeUtc <= current1mTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        if (partial1m.Count == 0)
            return null;

        var partial15m = new Candle
        {
            TimeUtc = time15m,
            Open = partial1m[0].Open,
            High = Math.Max(partial1m.Max(c => c.High), candidatePrice),
            Low = Math.Min(partial1m.Min(c => c.Low), candidatePrice),
            Close = candidatePrice,
            Volume = partial1m.Sum(c => c.Volume)
        };

        previous15m.Add(partial15m);
        return Bollinger.Compute(previous15m, 20, 2m).LastOrDefault();
    }

    private static Candle? BuildRealtimeFifteenCandleAtPrice(
        IReadOnlyList<Candle> candles1m,
        DateTime time15m,
        DateTime current1mTimeUtc,
        decimal candidatePrice)
    {
        if (candidatePrice <= 0m)
            return null;

        var partial1m = candles1m
            .Where(c => c.TimeUtc >= time15m && c.TimeUtc <= current1mTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        if (partial1m.Count == 0)
            return null;

        return new Candle
        {
            TimeUtc = time15m,
            Open = partial1m[0].Open,
            High = Math.Max(partial1m.Max(c => c.High), candidatePrice),
            Low = Math.Min(partial1m.Min(c => c.Low), candidatePrice),
            Close = candidatePrice,
            Volume = partial1m.Sum(c => c.Volume)
        };
    }

    private static BollingerPoint? BuildRealtimeFifteenBollinger(
        IReadOnlyList<Candle> candles15m,
        IReadOnlyList<Candle> candles1m,
        DateTime time15m,
        DateTime current1mTimeUtc)
    {
        if (current1mTimeUtc < time15m)
        {
            var completed15m = candles15m
                .Where(c => c.TimeUtc < time15m)
                .OrderBy(c => c.TimeUtc)
                .TakeLast(20)
                .ToList();

            return completed15m.Count < 20
                ? null
                : Bollinger.Compute(completed15m, 20, 2m).LastOrDefault();
        }

        var previous15m = candles15m
            .Where(c => c.TimeUtc < time15m)
            .OrderBy(c => c.TimeUtc)
            .TakeLast(19)
            .ToList();

        if (previous15m.Count < 19)
            return null;

        var partial1m = candles1m
            .Where(c => c.TimeUtc >= time15m && c.TimeUtc <= current1mTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        if (partial1m.Count == 0)
            return null;

        var partial15m = new Candle
        {
            TimeUtc = time15m,
            Open = partial1m[0].Open,
            High = partial1m.Max(c => c.High),
            Low = partial1m.Min(c => c.Low),
            Close = partial1m[^1].Close,
            Volume = partial1m.Sum(c => c.Volume)
        };

        previous15m.Add(partial15m);
        return Bollinger.Compute(previous15m, 20, 2m).LastOrDefault();
    }

    private static BollingerPoint? BuildRealtimeHigherBollingerAtPrice(
        IReadOnlyList<Candle> higherCandles,
        IReadOnlyList<Candle> candles1m,
        DateTime higherTimeUtc,
        DateTime current1mTimeUtc,
        decimal candidatePrice)
    {
        if (candidatePrice <= 0m)
            return null;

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

    private static Candle? BuildRealtimeHigherCandleAtPrice(
        IReadOnlyList<Candle> candles1m,
        DateTime higherTimeUtc,
        DateTime current1mTimeUtc,
        decimal candidatePrice)
    {
        if (candidatePrice <= 0m)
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

        return new Candle
        {
            TimeUtc = higherTimeUtc,
            Open = open,
            High = Math.Max(high, candidatePrice),
            Low = Math.Min(low, candidatePrice),
            Close = candidatePrice,
            Volume = volume
        };
    }

    private static BollingerPoint? BuildSessionD1BollingerAtPrice(
        IReadOnlyList<Candle> candles1m,
        DateTime d1TimeUtc,
        DateTime current1mTimeUtc,
        decimal candidatePrice)
    {
        var series = BuildSessionD1CandleSeriesAtPrice(candles1m, d1TimeUtc, current1mTimeUtc, candidatePrice);
        return series.Count < 20 ? null : Bollinger.Compute(series, 20, 2m).LastOrDefault();
    }

    private static List<Candle> BuildSessionD1CandleSeriesAtPrice(
        IReadOnlyList<Candle> candles1m,
        DateTime d1TimeUtc,
        DateTime current1mTimeUtc,
        decimal candidatePrice)
    {
        var series = new List<Candle>(20);
        for (int i = 19; i >= 1; i--)
        {
            DateTime dayStartUtc = d1TimeUtc.AddDays(-i);
            var completed = BuildSessionCandle(candles1m, dayStartUtc, dayStartUtc.AddDays(1));
            if (completed is null)
                return series;

            series.Add(completed);
        }

        var current = BuildCurrentSessionCandleAtPrice(candles1m, d1TimeUtc, current1mTimeUtc, candidatePrice);
        if (current is not null)
            series.Add(current);

        return series;
    }

    private static BollingerPoint? BuildHybridD1BollingerAtPrice(
        IReadOnlyList<Candle> apiD1Candles,
        IReadOnlyList<Candle> h4Candles,
        IReadOnlyList<Candle> currentH4OneMinutes,
        DateTime d1TimeUtc,
        DateTime current1mTimeUtc,
        decimal candidatePrice)
    {
        var series = BuildHybridD1CandleSeriesAtPrice(apiD1Candles, h4Candles, currentH4OneMinutes, d1TimeUtc, current1mTimeUtc, candidatePrice);
        return series.Count < 20 ? null : Bollinger.Compute(series, 20, 2m).LastOrDefault();
    }

    private static List<Candle> BuildHybridD1CandleSeriesAtPrice(
        IReadOnlyList<Candle> apiD1Candles,
        IReadOnlyList<Candle> h4Candles,
        IReadOnlyList<Candle> currentH4OneMinutes,
        DateTime d1TimeUtc,
        DateTime current1mTimeUtc,
        decimal candidatePrice,
        int previousCount = 19)
    {
        previousCount = Math.Max(1, previousCount);
        var previous = apiD1Candles
            .Where(c => c.TimeUtc.AddDays(1) <= current1mTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .TakeLast(previousCount)
            .ToList();

        if (previous.Count < previousCount)
            return previous;

        var current = BuildCurrentD1FromH4AndOneMinuteAtPrice(h4Candles, currentH4OneMinutes, d1TimeUtc, current1mTimeUtc, candidatePrice);
        if (current is not null)
            previous.Add(current);

        return previous;
    }

    private static Candle? BuildCurrentD1FromH4AndOneMinuteAtPrice(
        IReadOnlyList<Candle> h4Candles,
        IReadOnlyList<Candle> currentH4OneMinutes,
        DateTime d1TimeUtc,
        DateTime current1mTimeUtc,
        decimal candidatePrice)
    {
        if (candidatePrice <= 0m)
            return null;

        DateTime currentH4TimeUtc = FloorToMinutes(current1mTimeUtc, 240);
        var completedH4 = h4Candles
            .Where(c => c.TimeUtc >= d1TimeUtc && c.TimeUtc < currentH4TimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();
        var partialBeforeCurrent = currentH4OneMinutes
            .Where(c => c.TimeUtc >= currentH4TimeUtc && c.TimeUtc < current1mTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();
        var current1m = currentH4OneMinutes.FirstOrDefault(c => c.TimeUtc == current1mTimeUtc);

        if (current1m is null)
            return null;

        decimal open = completedH4.Count > 0
            ? completedH4[0].Open
            : partialBeforeCurrent.Count > 0 ? partialBeforeCurrent[0].Open : current1m.Open;
        decimal high = completedH4.Count > 0 ? completedH4.Max(c => c.High) : open;
        decimal low = completedH4.Count > 0 ? completedH4.Min(c => c.Low) : open;
        decimal volume = completedH4.Sum(c => c.Volume) + partialBeforeCurrent.Sum(c => c.Volume) + current1m.Volume;

        if (partialBeforeCurrent.Count > 0)
        {
            high = Math.Max(high, partialBeforeCurrent.Max(c => c.High));
            low = Math.Min(low, partialBeforeCurrent.Min(c => c.Low));
        }

        high = Math.Max(high, candidatePrice);
        low = Math.Min(low, candidatePrice);

        return new Candle
        {
            TimeUtc = d1TimeUtc,
            Open = open,
            High = high,
            Low = low,
            Close = candidatePrice,
            Volume = volume
        };
    }

    private static Candle? BuildSessionCandle(
        IReadOnlyList<Candle> candles1m,
        DateTime startUtc,
        DateTime endUtc)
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

    private static Candle? BuildCurrentSessionCandleAtPrice(
        IReadOnlyList<Candle> candles1m,
        DateTime startUtc,
        DateTime current1mTimeUtc,
        decimal candidatePrice)
    {
        if (candidatePrice <= 0m)
            return null;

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

    private static BollingerPoint? BuildRealtimeHigherBollinger(
        IReadOnlyList<Candle> higherCandles,
        IReadOnlyList<Candle> candles1m,
        DateTime higherTimeUtc,
        DateTime current1mTimeUtc)
    {
        if (current1mTimeUtc < higherTimeUtc)
        {
            var completed = higherCandles
                .Where(c => c.TimeUtc < higherTimeUtc)
                .OrderBy(c => c.TimeUtc)
                .TakeLast(20)
                .ToList();

            return completed.Count < 20
                ? null
                : Bollinger.Compute(completed, 20, 2m).LastOrDefault();
        }

        var previous = higherCandles
            .Where(c => c.TimeUtc < higherTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .TakeLast(19)
            .ToList();

        if (previous.Count < 19)
            return null;

        var partial1m = candles1m
            .Where(c => c.TimeUtc >= higherTimeUtc && c.TimeUtc <= current1mTimeUtc)
            .OrderBy(c => c.TimeUtc)
            .ToList();

        if (partial1m.Count == 0)
            return null;

        var partial = new Candle
        {
            TimeUtc = higherTimeUtc,
            Open = partial1m[0].Open,
            High = partial1m.Max(c => c.High),
            Low = partial1m.Min(c => c.Low),
            Close = partial1m[^1].Close,
            Volume = partial1m.Sum(c => c.Volume)
        };

        previous.Add(partial);
        return Bollinger.Compute(previous, 20, 2m).LastOrDefault();
    }

    private async Task<List<Candle>> LoadCandlesAsync(
        BinanceApi api,
        string symbol,
        Granularity granularity,
        DateTime startUtc,
        DateTime endUtc,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        var candles = new List<Candle>();
        await foreach (var candle in ReadCandlesForwardAsync(api, symbol, granularity, startUtc, endUtc, progress, ct))
            candles.Add(candle);

        return candles.OrderBy(c => c.TimeUtc).ToList();
    }

    private async Task<TradeCheckResult> RecheckTradeAsync(
        BinanceApi api,
        ScanResultRow row,
        decimal? entryPrice,
        DateTime entryTimeUtc,
        bool skipEntryCandle,
        decimal targetTpPct,
        decimal dieMaePct,
        bool useStopLoss,
        decimal stopLossPct,
        decimal maxHoldingDays,
        bool useEarlyFifteenStop,
        decimal earlyFifteenStopBreakPct,
        decimal earlyFifteenStopBodyPct,
        decimal earlyFifteenStopProfitPct,
        decimal earlyFifteenStopH4BreakPct,
        decimal earlyFifteenStopCpos,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        if (!entryPrice.HasValue || entryPrice.Value <= 0m)
            return new TradeCheckResult(TradeOutcome.NoTp, null, null, null, null);

        DateTime endUtc = DateTime.UtcNow;
        DateTime? holdingStopUtc = maxHoldingDays > 0m ? entryTimeUtc.AddDays((double)maxHoldingDays) : null;
        Granularity checkGranularity = skipEntryCandle ? Granularity.m1 : _granularity;
        if (useEarlyFifteenStop)
            checkGranularity = Granularity.m1;
        bool entered = skipEntryCandle;
        DateTime fifteenFetchStartUtc = FloorToMinutes(entryTimeUtc, 15).AddMinutes(-15 * 25);
        var fifteenCandles = useEarlyFifteenStop
            ? await LoadCandlesAsync(api, row.Symbol, Granularity.m15, fifteenFetchStartUtc, endUtc, progress, ct)
            : new List<Candle>();
        DateTime h4FetchStartUtc = FloorToMinutes(entryTimeUtc, 240).AddHours(-4 * 25);
        var h4Candles = useEarlyFifteenStop && earlyFifteenStopH4BreakPct > 0m
            ? await LoadCandlesAsync(api, row.Symbol, Granularity.H4, h4FetchStartUtc, endUtc, progress, ct)
            : new List<Candle>();
        var oneMinuteHistory = new List<Candle>();

        decimal targetPrice = _isLong
            ? entryPrice.Value * (1m + targetTpPct / 100m)
            : entryPrice.Value * (1m - targetTpPct / 100m);
        decimal diePrice = _isLong
            ? entryPrice.Value * (1m - dieMaePct / 100m)
            : entryPrice.Value * (1m + dieMaePct / 100m);
        decimal? stopLossPrice = useStopLoss
            ? _isLong
                ? entryPrice.Value * (1m - stopLossPct / 100m)
                : entryPrice.Value * (1m + stopLossPct / 100m)
            : null;
        decimal adverseExtreme = entryPrice.Value;
        decimal? bestProfitPct = null;

        await foreach (var candle in ReadCandlesForwardAsync(api, row.Symbol, checkGranularity, entryTimeUtc, endUtc, progress, ct))
        {
            if (checkGranularity == Granularity.m1)
                oneMinuteHistory.Add(candle);

            if (skipEntryCandle && candle.TimeUtc <= entryTimeUtc)
                continue;

            if (!skipEntryCandle && candle.TimeUtc < entryTimeUtc)
                continue;

            if (!entered)
            {
                if (!IsPriceTouched(candle.Low, candle.High, entryPrice.Value, _isLong))
                    continue;

                entered = true;
            }

            if (_isLong)
                adverseExtreme = Math.Min(adverseExtreme, candle.Low);
            else
                adverseExtreme = Math.Max(adverseExtreme, candle.High);

            if (stopLossPrice.HasValue && IsStopTouched(candle, stopLossPrice.Value, _isLong))
                return new TradeCheckResult(TradeOutcome.Loss, CalcMaePct(entryPrice.Value, adverseExtreme, _isLong), bestProfitPct, candle.TimeUtc.AddHours(9), null, stopLossPct);

            if (TryGetEarlyFifteenStopLossPct(
                    fifteenCandles,
                    h4Candles,
                    oneMinuteHistory,
                    entryPrice.Value,
                    candle.TimeUtc,
                    useEarlyFifteenStop,
                    earlyFifteenStopBreakPct,
                    earlyFifteenStopBodyPct,
                    earlyFifteenStopProfitPct,
                    earlyFifteenStopH4BreakPct,
                    earlyFifteenStopCpos,
                    out var earlyLossPct,
                    out var earlyBreakPct,
                    out var earlyBodyPct,
                    out var earlyH4BreakPct,
                    out var earlyCpos))
            {
                return new TradeCheckResult(
                    TradeOutcome.Loss,
                    CalcMaePct(entryPrice.Value, adverseExtreme, _isLong),
                    bestProfitPct,
                    candle.TimeUtc.AddHours(9),
                    null,
                    earlyLossPct,
                    DebugExitPrice: candle.Close,
                    DebugExitOpen: candle.Open,
                    DebugExitHigh: candle.High,
                    DebugExitLow: candle.Low,
                    DebugExitClose: candle.Close,
                    DebugEarlyStopBreak: earlyBreakPct,
                    DebugEarlyStopBody: earlyBodyPct,
                    DebugEarlyStopH4Break: earlyH4BreakPct,
                    DebugEarlyStopCpos: earlyCpos,
                    IsEarlyStop: true);
            }

            decimal favorable = _isLong ? candle.High : candle.Low;
            if ((_isLong && favorable > entryPrice.Value) || (!_isLong && favorable < entryPrice.Value))
            {
                decimal profitPct = CalcProfitPct(entryPrice.Value, favorable, _isLong);
                if (!bestProfitPct.HasValue || profitPct > bestProfitPct.Value)
                    bestProfitPct = profitPct;
            }

            // 같은 캔들 안에서 TP와 Die가 모두 닿으면 보수적으로 Die를 먼저 본다.
            if (IsStopTouched(candle, diePrice, _isLong))
                return new TradeCheckResult(TradeOutcome.Die, CalcMaePct(entryPrice.Value, adverseExtreme, _isLong), bestProfitPct, candle.TimeUtc.AddHours(9), null);

            if (IsTargetTouched(candle, targetPrice, _isLong))
                return new TradeCheckResult(
                    TradeOutcome.Win,
                    CalcMaePct(entryPrice.Value, adverseExtreme, _isLong),
                    bestProfitPct,
                    candle.TimeUtc.AddHours(9),
                    targetTpPct,
                    DebugExitPrice: targetPrice,
                    DebugExitOpen: candle.Open,
                    DebugExitHigh: candle.High,
                    DebugExitLow: candle.Low,
                    DebugExitClose: candle.Close);

            if (holdingStopUtc.HasValue && candle.TimeUtc >= holdingStopUtc.Value)
                return new TradeCheckResult(TradeOutcome.TimeStop, CalcMaePct(entryPrice.Value, adverseExtreme, _isLong), bestProfitPct, candle.TimeUtc.AddHours(9), CalcProfitPct(entryPrice.Value, candle.Close, _isLong));
        }

        return new TradeCheckResult(TradeOutcome.NoTp, CalcMaePct(entryPrice.Value, adverseExtreme, _isLong), bestProfitPct, null, null);
    }

    private async Task<TradeCheckResult> RecheckTrailingTradeAsync(
        BinanceApi api,
        ScanResultRow row,
        decimal? entryPrice,
        DateTime entryTimeUtc,
        bool skipEntryCandle,
        decimal minProfitPct,
        decimal trailingStopPct,
        int maPeriod,
        int maCondition,
        decimal dieMaePct,
        bool useStopLoss,
        decimal stopLossPct,
        decimal maxHoldingDays,
        bool useEarlyFifteenStop,
        decimal earlyFifteenStopBreakPct,
        decimal earlyFifteenStopBodyPct,
        decimal earlyFifteenStopProfitPct,
        decimal earlyFifteenStopH4BreakPct,
        decimal earlyFifteenStopCpos,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        if (!entryPrice.HasValue || entryPrice.Value <= 0m)
            return new TradeCheckResult(TradeOutcome.NoTp, null, null, null, null);

        DateTime endUtc = DateTime.UtcNow;
        DateTime? holdingStopUtc = maxHoldingDays > 0m ? entryTimeUtc.AddDays((double)maxHoldingDays) : null;
        DateTime fetchStartUtc = entryTimeUtc.AddMinutes(-Math.Max(maPeriod * 2, maPeriod + 10));
        bool entered = skipEntryCandle;

        decimal diePrice = _isLong
            ? entryPrice.Value * (1m - dieMaePct / 100m)
            : entryPrice.Value * (1m + dieMaePct / 100m);
        decimal? stopLossPrice = useStopLoss
            ? _isLong
                ? entryPrice.Value * (1m - stopLossPct / 100m)
                : entryPrice.Value * (1m + stopLossPct / 100m)
            : null;
        decimal adverseExtreme = entryPrice.Value;
        decimal? bestProfitPct = null;
        decimal? bestPrice = null;
        DateTime? bestLowTimeKst = null;
        var closes = new Queue<decimal>(maPeriod);
        DateTime fifteenFetchStartUtc = FloorToMinutes(entryTimeUtc, 15).AddMinutes(-15 * 25);
        var fifteenCandles = useEarlyFifteenStop
            ? await LoadCandlesAsync(api, row.Symbol, Granularity.m15, fifteenFetchStartUtc, endUtc, progress, ct)
            : new List<Candle>();
        DateTime h4FetchStartUtc = FloorToMinutes(entryTimeUtc, 240).AddHours(-4 * 25);
        var h4Candles = useEarlyFifteenStop && earlyFifteenStopH4BreakPct > 0m
            ? await LoadCandlesAsync(api, row.Symbol, Granularity.H4, h4FetchStartUtc, endUtc, progress, ct)
            : new List<Candle>();
        var oneMinuteHistory = new List<Candle>();

        await foreach (var candle in ReadCandlesForwardAsync(api, row.Symbol, Granularity.m1, fetchStartUtc, endUtc, progress, ct))
        {
            oneMinuteHistory.Add(candle);
            closes.Enqueue(candle.Close);
            while (closes.Count > maPeriod)
                closes.Dequeue();

            decimal? ma = closes.Count == maPeriod ? closes.Sum() / maPeriod : null;

            if (skipEntryCandle && candle.TimeUtc <= entryTimeUtc)
                continue;

            if (!skipEntryCandle && candle.TimeUtc < entryTimeUtc)
                continue;

            if (!entered)
            {
                if (!IsPriceTouched(candle.Low, candle.High, entryPrice.Value, _isLong))
                    continue;

                entered = true;
            }

            if (_isLong)
                adverseExtreme = Math.Min(adverseExtreme, candle.Low);
            else
                adverseExtreme = Math.Max(adverseExtreme, candle.High);

            if (stopLossPrice.HasValue && IsStopTouched(candle, stopLossPrice.Value, _isLong))
                return new TradeCheckResult(TradeOutcome.Loss, CalcMaePct(entryPrice.Value, adverseExtreme, _isLong), bestProfitPct, candle.TimeUtc.AddHours(9), null, stopLossPct);

            if (TryGetEarlyFifteenStopLossPct(
                    fifteenCandles,
                    h4Candles,
                    oneMinuteHistory,
                    entryPrice.Value,
                    candle.TimeUtc,
                    useEarlyFifteenStop,
                    earlyFifteenStopBreakPct,
                    earlyFifteenStopBodyPct,
                    earlyFifteenStopProfitPct,
                    earlyFifteenStopH4BreakPct,
                    earlyFifteenStopCpos,
                    out var earlyLossPct,
                    out var earlyBreakPct,
                    out var earlyBodyPct,
                    out var earlyH4BreakPct,
                    out var earlyCpos))
            {
                return new TradeCheckResult(
                    TradeOutcome.Loss,
                    CalcMaePct(entryPrice.Value, adverseExtreme, _isLong),
                    bestProfitPct,
                    candle.TimeUtc.AddHours(9),
                    null,
                    earlyLossPct,
                    DebugExitPrice: candle.Close,
                    DebugExitOpen: candle.Open,
                    DebugExitHigh: candle.High,
                    DebugExitLow: candle.Low,
                    DebugExitClose: candle.Close,
                    DebugEarlyStopBreak: earlyBreakPct,
                    DebugEarlyStopBody: earlyBodyPct,
                    DebugEarlyStopH4Break: earlyH4BreakPct,
                    DebugEarlyStopCpos: earlyCpos,
                    IsEarlyStop: true);
            }

            if (IsStopTouched(candle, diePrice, _isLong))
                return new TradeCheckResult(TradeOutcome.Die, CalcMaePct(entryPrice.Value, adverseExtreme, _isLong), bestProfitPct, candle.TimeUtc.AddHours(9), null);

            bool bestProfitUpdatedThisCandle = false;
            decimal favorable = _isLong ? candle.High : candle.Low;
            if ((_isLong && favorable > entryPrice.Value) || (!_isLong && favorable < entryPrice.Value))
            {
                decimal profitPct = CalcProfitPct(entryPrice.Value, favorable, _isLong);
                if (!bestProfitPct.HasValue || profitPct > bestProfitPct.Value)
                {
                    bestProfitPct = profitPct;
                    bestPrice = favorable;
                    bestLowTimeKst = candle.TimeUtc.AddHours(9);
                    bestProfitUpdatedThisCandle = true;
                }
            }

            decimal activationPct = minProfitPct + trailingStopPct;
            if (!bestProfitUpdatedThisCandle && (maCondition == 0 || ma.HasValue) && bestProfitPct.HasValue && bestProfitPct.Value >= activationPct)
            {
                decimal exitProfitPct = bestProfitPct.Value - trailingStopPct;
                decimal trailingStopPrice = _isLong
                    ? entryPrice.Value * (1m + exitProfitPct / 100m)
                    : entryPrice.Value * (1m - exitProfitPct / 100m);
                decimal exitPrice = trailingStopPrice;
                bool maPass = maCondition switch
                {
                    0 => true,
                    1 => _isLong ? candle.Close < ma!.Value : candle.Close > ma!.Value,
                    2 => _isLong ? candle.Close > ma!.Value : candle.Close < ma!.Value,
                    _ => true
                };

                bool exitPriceTouched;
                if (maCondition == 0)
                {
                    exitPriceTouched = candle.Low <= trailingStopPrice && candle.High >= trailingStopPrice;
                }
                else
                {
                    exitPrice = ma!.Value;
                    exitPriceTouched =
                        (_isLong ? candle.Low <= trailingStopPrice : candle.High >= trailingStopPrice) &&
                        candle.Low <= exitPrice &&
                        candle.High >= exitPrice;
                    exitProfitPct = CalcProfitPct(entryPrice.Value, exitPrice, _isLong);
                }

                if (exitPriceTouched && maPass && exitProfitPct > 0m)
                {
                    return new TradeCheckResult(
                        TradeOutcome.Win,
                        CalcMaePct(entryPrice.Value, adverseExtreme, _isLong),
                        bestProfitPct,
                        candle.TimeUtc.AddHours(9),
                        exitProfitPct,
                        DebugExitPrice: exitPrice,
                        DebugTrailPrice: trailingStopPrice,
                        DebugBestLowPrice: bestPrice,
                        DebugBestLowTimeKst: bestLowTimeKst,
                        DebugExitOpen: candle.Open,
                        DebugExitHigh: candle.High,
                        DebugExitLow: candle.Low,
                        DebugExitClose: candle.Close,
                        DebugMa: ma);
                }
            }

            if (holdingStopUtc.HasValue && candle.TimeUtc >= holdingStopUtc.Value)
                return new TradeCheckResult(TradeOutcome.TimeStop, CalcMaePct(entryPrice.Value, adverseExtreme, _isLong), bestProfitPct, candle.TimeUtc.AddHours(9), CalcProfitPct(entryPrice.Value, candle.Close, _isLong));
        }

        return new TradeCheckResult(TradeOutcome.NoTp, CalcMaePct(entryPrice.Value, adverseExtreme, _isLong), bestProfitPct, null, null);
    }

    private async Task<PostExitAnalysis?> AnalyzePostExitAsync(
        BinanceApi api,
        string symbol,
        decimal entryPrice,
        DateTime exitTimeKst,
        decimal? exitProfitPct,
        Action<DateTime>? progress,
        CancellationToken ct)
    {
        if (entryPrice <= 0m)
            return null;

        DateTime startUtc = exitTimeKst.AddHours(-9).AddMinutes(1);
        DateTime endUtc = startUtc.AddHours(24);
        DateTime nowUtc = DateTime.UtcNow;
        if (endUtc > nowUtc)
            endUtc = nowUtc;
        if (startUtc >= endUtc)
            return null;

        decimal? bestProfitPct = null;
        DateTime? bestTimeKst = null;

        await foreach (var candle in ReadCandlesForwardAsync(api, symbol, Granularity.m1, startUtc, endUtc, progress, ct))
        {
            decimal favorable = _isLong ? candle.High : candle.Low;
            if ((_isLong && favorable <= entryPrice) || (!_isLong && favorable >= entryPrice))
                continue;

            decimal profitPct = CalcProfitPct(entryPrice, favorable, _isLong);
            if (!bestProfitPct.HasValue || profitPct > bestProfitPct.Value)
            {
                bestProfitPct = profitPct;
                bestTimeKst = candle.TimeUtc.AddHours(9);
            }
        }

        if (!bestProfitPct.HasValue || !bestTimeKst.HasValue)
            return null;

        decimal? missedProfitPct = exitProfitPct.HasValue
            ? bestProfitPct.Value - exitProfitPct.Value
            : null;

        return new PostExitAnalysis(bestProfitPct.Value, missedProfitPct, bestTimeKst.Value);
    }

    private async IAsyncEnumerable<Candle> ReadCandlesForwardAsync(
        BinanceApi api,
        string symbol,
        Granularity granularity,
        DateTime startUtc,
        DateTime endUtc,
        Action<DateTime>? progress,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        DateTime cursor = startUtc;
        TimeSpan step = GetGranularityDuration(granularity);
        TimeSpan chunk = TimeSpan.FromTicks(step.Ticks * 190);
        TimeSpan maxWindow = TimeSpan.FromDays(89);
        if (chunk > maxWindow)
            chunk = maxWindow;

        while (cursor < endUtc)
        {
            ct.ThrowIfCancellationRequested();
            DateTime requestStart = FloorToChunk(cursor, chunk);
            DateTime chunkEnd = requestStart + chunk;
            if (chunkEnd > endUtc)
                chunkEnd = endUtc;

            progress?.Invoke(cursor);

            long startMs = new DateTimeOffset(DateTime.SpecifyKind(requestStart, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
            long endMs = new DateTimeOffset(DateTime.SpecifyKind(chunkEnd, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
            var cachedBatch = await GetHistoryCandlesCachedAsync(api, symbol, granularity, startMs, endMs, 200, ct);

            foreach (var candle in cachedBatch.Candles.OrderBy(c => c.TimeUtc))
            {
                if (candle.TimeUtc >= cursor && candle.TimeUtc <= chunkEnd)
                    yield return candle;
            }

            cursor = chunkEnd.AddMilliseconds(1);
            if (!cachedBatch.FromCache)
            {
                await Task.Delay(60, ct);
            }
            else
            {
                await Task.Yield();
            }
        }
    }

    private static DateTime FloorToChunk(DateTime timeUtc, TimeSpan chunk)
    {
        timeUtc = DateTime.SpecifyKind(timeUtc, DateTimeKind.Utc);
        if (chunk <= TimeSpan.Zero)
            return timeUtc;

        long offsetTicks = timeUtc.Ticks - DateTime.UnixEpoch.Ticks;
        long chunkTicks = chunk.Ticks;
        long flooredTicks = offsetTicks - (offsetTicks % chunkTicks);
        return new DateTime(DateTime.UnixEpoch.Ticks + flooredTicks, DateTimeKind.Utc);
    }

    private async Task<CandleCacheResult> GetHistoryCandlesCachedAsync(
        BinanceApi api,
        string symbol,
        Granularity granularity,
        long startMs,
        long endMs,
        int limit,
        CancellationToken ct)
    {
        string key = BuildCandleCacheKey(_productType, symbol, granularity, startMs, endMs, limit);
        bool allowCache = !TouchesRecentMarketData(endMs);
        string path = GetCandleCachePath(key);

        if (allowCache)
        {
            lock (CandleCacheLock)
            {
                if (CandleMemoryCache.TryGetValue(key, out var cached))
                    return new CandleCacheResult(cached.ToList(), true);
            }

            if (System.IO.File.Exists(path) && BinanceCandleCachePolicy.IsFinalSnapshot(
                System.IO.File.GetLastWriteTimeUtc(path), endMs, GetGranularityDuration(granularity)))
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

        List<Candle> fresh;
        try
        {
            fresh = await api.GetHistoryCandlesAsync(_productType, symbol, granularity, startMs, endMs, limit, ct);
        }
        catch (BinanceApiException ex) when (ex.IsInvalidSymbol)
        {
            return new CandleCacheResult(new List<Candle>(), false);
        }

        fresh.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));

        if (!allowCache || !BinanceCandleCachePolicy.IsFinalSnapshot(DateTime.UtcNow, endMs, GetGranularityDuration(granularity)))
            return new CandleCacheResult(fresh.ToList(), false);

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
            // Cache write failures should never break backtesting.
        }

        return new CandleCacheResult(fresh.ToList(), false);
    }

    private readonly record struct CandleCacheResult(List<Candle> Candles, bool FromCache);

    private static bool TouchesRecentMarketData(long endMs)
    {
        long freshBoundaryMs = DateTimeOffset.UtcNow.AddDays(-3).ToUnixTimeMilliseconds();
        return endMs >= freshBoundaryMs;
    }

    private readonly record struct WeeklyRiskState(
        bool HasBollinger,
        bool PrevBelowLower,
        bool CurrentBelowLower);

    private readonly record struct D1ExtremeState(
        decimal CurrentExtreme,
        decimal RecentExtreme,
        bool BreaksRecentExtreme,
        decimal? EntryDistanceFromCurrentExtremePct);

    private readonly record struct H4MiddleState(
        bool HasPrev,
        bool PrevBelowMiddle,
        decimal? PrevLow,
        decimal? PrevMiddle,
        bool HasCurrent,
        bool CurrentBelowMiddle,
        decimal? CurrentLow,
        decimal? CurrentMiddle);

    private static string BuildCandleCacheKey(ProductType productType, string symbol, Granularity granularity, long startMs, long endMs, int limit)
    {
        string safeSymbol = string.Concat(symbol.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));
        return $"{productType}_{safeSymbol}_{granularity}_{limit}_{startMs}_{endMs}";
    }

    private static string GetCandleCachePath(string key)
    {
        return System.IO.Path.Combine(CandleCacheDirectory, key + ".json");
    }

    private static TimeSpan GetGranularityDuration(Granularity granularity) => granularity switch
    {
        Granularity.m1 => TimeSpan.FromMinutes(1),
        Granularity.m3 => TimeSpan.FromMinutes(3),
        Granularity.m5 => TimeSpan.FromMinutes(5),
        Granularity.m15 => TimeSpan.FromMinutes(15),
        Granularity.H1 => TimeSpan.FromHours(1),
        Granularity.H4 => TimeSpan.FromHours(4),
        Granularity.D1 => TimeSpan.FromDays(1),
        Granularity.W1 => TimeSpan.FromDays(7),
        _ => TimeSpan.FromMinutes(1)
    };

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

    private static DateTime FloorToMinutes(DateTime time, int minutes)
    {
        long ticks = TimeSpan.FromMinutes(minutes).Ticks;
        return new DateTime(time.Ticks / ticks * ticks, time.Kind);
    }

    private static DateTime FloorToWeekUtc(DateTime time)
    {
        var date = time.Date;
        int daysFromMonday = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-daysFromMonday);
    }

    private static DateTime FloorToBinanceDailyUtc(DateTime time)
    {
        return time.Date;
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

    private static decimal? CalcMaePct(decimal entryPrice, decimal? adverseExtreme, bool isLong) =>
        isLong ? CalcLongMaePct(entryPrice, adverseExtreme) : CalcShortMaePct(entryPrice, adverseExtreme);

    private static decimal CalcShortProfitPct(decimal entryPrice, decimal exitPrice)
    {
        if (entryPrice <= 0m)
            return 0m;

        return (entryPrice - exitPrice) / entryPrice * 100m;
    }

    private static decimal CalcLongProfitPct(decimal entryPrice, decimal exitPrice)
    {
        if (entryPrice <= 0m)
            return 0m;

        return (exitPrice - entryPrice) / entryPrice * 100m;
    }

    private static decimal CalcProfitPct(decimal entryPrice, decimal exitPrice, bool isLong) =>
        isLong ? CalcLongProfitPct(entryPrice, exitPrice) : CalcShortProfitPct(entryPrice, exitPrice);

    private static bool IsStopTouched(Candle candle, decimal stopPrice, bool isLong) =>
        isLong ? candle.Low <= stopPrice : candle.High >= stopPrice;

    private static bool IsTargetTouched(Candle candle, decimal targetPrice, bool isLong) =>
        isLong ? candle.High >= targetPrice : candle.Low <= targetPrice;

    private static decimal CalcShortBreakPct(decimal upper, decimal price)
    {
        if (upper <= 0m)
            return 0m;

        return (price - upper) / upper * 100m;
    }

    private static decimal CalcLongBreakPct(decimal lower, decimal price)
    {
        if (lower <= 0m)
            return 0m;

        return (lower - price) / lower * 100m;
    }

    private static decimal GetBreakBand(BollingerPoint bb, bool isLong) =>
        isLong ? bb.Lower : bb.Upper;

    private static decimal CalcBreakPct(BollingerPoint bb, decimal price, bool isLong) =>
        isLong ? CalcLongBreakPct(bb.Lower, price) : CalcShortBreakPct(bb.Upper, price);

    private static decimal GetRequiredBreakPrice(BollingerPoint bb, decimal breakPct, bool isLong) =>
        isLong
            ? bb.Lower * (1m - breakPct / 100m)
            : bb.Upper * (1m + breakPct / 100m);

    private static decimal CombineRequiredPrice(decimal current, decimal next, bool isLong)
    {
        if (next <= 0m)
            return current;
        if (current <= 0m)
            return next;

        return isLong ? Math.Min(current, next) : Math.Max(current, next);
    }

    private static bool IsPriceTouched(decimal low, decimal high, decimal price, bool isLong)
    {
        if (price <= 0m)
            return false;

        return isLong ? low <= price : high >= price;
    }

    private static string FormatTime(DateTime? value) => value.HasValue ? value.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "-";

    private static TimeSpan? GetHoldDuration(DateTime entryTimeUtc, DateTime? hitTimeKst, TradeOutcome outcome)
    {
        DateTime endKst = hitTimeKst ?? DateTime.UtcNow.AddHours(9);
        if (outcome == TradeOutcome.NoEntry)
            return null;

        TimeSpan duration = endKst - entryTimeUtc.AddHours(9);
        return duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
    }

    private static DateTime GetPositionEndUtc(DateTime? hitTimeKst) =>
        hitTimeKst.HasValue ? hitTimeKst.Value.AddHours(-9) : DateTime.UtcNow;

    private static string FormatDuration(TimeSpan? duration)
    {
        if (!duration.HasValue)
            return "-";

        var value = duration.Value;
        if (value.TotalDays >= 1)
            return $"{(int)value.TotalDays}d {value.Hours}h {value.Minutes}m";

        if (value.TotalHours >= 1)
            return $"{(int)value.TotalHours}h {value.Minutes}m";

        return $"{Math.Max(0, (int)value.TotalMinutes)}m";
    }

    private static string FormatTradeDebug(TradeCheckResult tradeCheck)
    {
        if (!tradeCheck.DebugExitPrice.HasValue &&
            !tradeCheck.DebugTrailPrice.HasValue &&
            !tradeCheck.DebugBestLowPrice.HasValue &&
            !tradeCheck.DebugExitOpen.HasValue &&
            !tradeCheck.DebugMa.HasValue &&
            !tradeCheck.DebugEarlyStopBreak.HasValue &&
            !tradeCheck.DebugEarlyStopBody.HasValue &&
            !tradeCheck.DebugEarlyStopH4Break.HasValue &&
            !tradeCheck.DebugEarlyStopCpos.HasValue)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.Append($" ExitPx={Format(tradeCheck.DebugExitPrice)}");

        if (tradeCheck.DebugTrailPrice.HasValue)
            sb.Append($" TrailPx={Format(tradeCheck.DebugTrailPrice)}");

        if (tradeCheck.DebugBestLowPrice.HasValue)
            sb.Append($" BestLow={Format(tradeCheck.DebugBestLowPrice)}");

        if (tradeCheck.DebugBestLowTimeKst.HasValue)
            sb.Append($" BestLowTime={FormatTime(tradeCheck.DebugBestLowTimeKst)}");

        if (tradeCheck.DebugExitOpen.HasValue ||
            tradeCheck.DebugExitHigh.HasValue ||
            tradeCheck.DebugExitLow.HasValue ||
            tradeCheck.DebugExitClose.HasValue)
        {
            sb.Append(
                $" ExitOHLC={Format(tradeCheck.DebugExitOpen)}/{Format(tradeCheck.DebugExitHigh)}/{Format(tradeCheck.DebugExitLow)}/{Format(tradeCheck.DebugExitClose)}");
        }

        if (tradeCheck.DebugMa.HasValue)
            sb.Append($" MA20={Format(tradeCheck.DebugMa)}");

        if (tradeCheck.DebugEarlyStopBreak.HasValue)
            sb.Append($" Early15Br={Format(tradeCheck.DebugEarlyStopBreak)}");

        if (tradeCheck.DebugEarlyStopBody.HasValue)
            sb.Append($" Early15Body={Format(tradeCheck.DebugEarlyStopBody)}");

        if (tradeCheck.DebugEarlyStopH4Break.HasValue)
            sb.Append($" EarlyH4Br={Format(tradeCheck.DebugEarlyStopH4Break)}");

        if (tradeCheck.DebugEarlyStopCpos.HasValue)
            sb.Append($" EarlyCPos={Format(tradeCheck.DebugEarlyStopCpos)}");

        return sb.ToString();
    }

    private static string FormatPostExit(TradeCheckResult tradeCheck)
    {
        if (!tradeCheck.PostExitMaxProfitPct.HasValue)
            return string.Empty;

        return $" PostExit24hMaxProfit={Format(tradeCheck.PostExitMaxProfitPct)}% MissedAfterExit={Format(tradeCheck.MissedAfterExitPct)}% PostExitLow={FormatTime(tradeCheck.PostExitLowTimeKst)}";
    }

    private static void AddTradeSummary(List<TradeSummary> summaries, DateTime entryTimeKst, string symbol, string outcome, TimeSpan? holdDuration, TradeCheckResult tradeCheck)
    {
        summaries.Add(new TradeSummary(
            entryTimeKst,
            symbol,
            outcome,
            holdDuration,
            tradeCheck.MaePct,
            tradeCheck.MaxProfitPct));
    }

    private static void AppendTopSections(StringBuilder sb, IReadOnlyList<TradeSummary> summaries)
    {
        AppendTopHold(sb, summaries);
        AppendTopMetric(sb, "MIN LOSS TOP 5", summaries, s => s.MinLossPct, "MinLoss");
        AppendTopMetric(sb, "MAX Profit TOP 5", summaries, s => s.MaxProfitPct, "MaxProfit");
    }

    private static void AppendTopHold(StringBuilder sb, IReadOnlyList<TradeSummary> summaries)
    {
        sb.AppendLine("최대보유기간 TOP 5");
        var rows = summaries
            .Where(s => s.HoldDuration.HasValue)
            .OrderByDescending(s => s.HoldDuration!.Value)
            .Take(5)
            .ToList();

        if (rows.Count == 0)
        {
            sb.AppendLine("-");
            return;
        }

        foreach (var row in rows)
            sb.AppendLine($"{row.EntryTimeKst:yyyy-MM-dd HH:mm} {row.Symbol} {row.Outcome} Hold={FormatDuration(row.HoldDuration)} MinLoss={Format(row.MinLossPct)}% MaxProfit={Format(row.MaxProfitPct)}%");
    }

    private static void AppendTopMetric(StringBuilder sb, string title, IReadOnlyList<TradeSummary> summaries, Func<TradeSummary, decimal?> selector, string label)
    {
        sb.AppendLine(title);
        var rows = summaries
            .Where(s => selector(s).HasValue)
            .OrderByDescending(s => selector(s)!.Value)
            .Take(5)
            .ToList();

        if (rows.Count == 0)
        {
            sb.AppendLine("-");
            return;
        }

        foreach (var row in rows)
            sb.AppendLine($"{row.EntryTimeKst:yyyy-MM-dd HH:mm} {row.Symbol} {row.Outcome} {label}={Format(selector(row))}% Hold={FormatDuration(row.HoldDuration)}");
    }

    private enum TradeOutcome
    {
        Win,
        Loss,
        TimeStop,
        Die,
        NoTp,
        NoEntry
    }

    private sealed record TradeCheckResult(
        TradeOutcome Outcome,
        decimal? MaePct,
        decimal? MaxProfitPct,
        DateTime? HitTimeKst,
        decimal? ExitProfitPct,
        decimal? StopLossPct = null,
        decimal? PostExitMaxProfitPct = null,
        decimal? MissedAfterExitPct = null,
        DateTime? PostExitLowTimeKst = null,
        decimal? DebugExitPrice = null,
        decimal? DebugTrailPrice = null,
        decimal? DebugBestLowPrice = null,
        DateTime? DebugBestLowTimeKst = null,
        decimal? DebugExitOpen = null,
        decimal? DebugExitHigh = null,
        decimal? DebugExitLow = null,
        decimal? DebugExitClose = null,
        decimal? DebugMa = null,
        decimal? DebugEarlyStopBreak = null,
        decimal? DebugEarlyStopBody = null,
        decimal? DebugEarlyStopH4Break = null,
        decimal? DebugEarlyStopCpos = null,
        bool IsEarlyStop = false);

    private sealed record PostExitAnalysis(decimal MaxProfitPct, decimal? MissedProfitPct, DateTime LowTimeKst);

    private sealed record EntryDecision(decimal? Price, DateTime TimeUtc, bool SkipEntryCandle, string DebugInfo);

    private sealed record ResolvedTradeCandidate(ScanResultRow Row, EntryDecision Entry);

    private sealed record TradeSummary(DateTime EntryTimeKst, string Symbol, string Outcome, TimeSpan? HoldDuration, decimal? MinLossPct, decimal? MaxProfitPct);

    private sealed record ActivePosition(string Symbol, DateTime EndUtc);

    private sealed record PendingSettlement(
        DateTime EndUtc,
        DateTime EntryTimeKst,
        string Symbol,
        TradeOutcome Outcome,
        decimal? EntryPrice,
        decimal BaseCapital,
        decimal EntryMargin,
        decimal Notional,
        TimeSpan? HoldDuration,
        string EntryDebugInfo,
        TradeCheckResult TradeCheck);

    private static DateTime GetEntryTimeUtc(ScanResultRow row) => row.EntrySignalTimeUtc ?? row.WorstTimeUtc;

    private static DateTime GetEntryTimeKst(ScanResultRow row) => row.EntrySignalTimeKst ?? row.WorstTimeKst;

    private static DateTime GetTradeEntryTimeUtc(ScanResultRow row, int entryPriceMode) =>
        entryPriceMode == 1 && row.EntrySignalTimeUtc.HasValue
            ? row.EntrySignalTimeUtc.Value
            : row.WorstTimeUtc;

    private static DateTime GetTradeEntryTimeKst(ScanResultRow row, int entryPriceMode) =>
        entryPriceMode == 1 && row.EntrySignalTimeKst.HasValue
            ? row.EntrySignalTimeKst.Value
            : row.WorstTimeKst;

    private static bool PassExtractionDateRange(DateTime timeKst, DateTime? startKst, DateTime? endExclusiveKst)
    {
        if (startKst.HasValue && timeKst < startKst.Value)
            return false;

        if (endExclusiveKst.HasValue && timeKst >= endExclusiveKst.Value)
            return false;

        return true;
    }

    private static string FormatDateRange(DateTime? startKst, DateTime? endExclusiveKst)
    {
        string start = startKst.HasValue ? startKst.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "전체";
        string end = endExclusiveKst.HasValue ? endExclusiveKst.Value.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "전체";
        return $"{start} ~ {end}";
    }

    private static decimal? GetTradeEntryPrice(ScanResultRow row, int entryPriceMode, decimal entryBreakPct, bool isLong)
    {
        if (entryPriceMode == 1)
            return row.EntrySignalPrice ?? row.EntryPriceUpperNPct;

        if (isLong)
        {
            if (row.Lower > 0m)
                return row.Lower * (1m - entryBreakPct / 100m);
        }
        else if (row.Upper > 0m)
        {
            return row.Upper * (1m + entryBreakPct / 100m);
        }

        return row.EntryPriceUpperNPct;
    }

    private static decimal? GetFilterFifteenMinBreakPct(ScanResultRow row) =>
        row.EntrySignalFifteenMinBandBreakPct ?? row.FifteenMinBandBreakPct;

    private static decimal? GetFilterPrevFifteenMinRsi(ScanResultRow row) =>
        row.EntrySignalFifteenMinPrevRsi ?? row.FifteenMinPrevRsiAtBreak;

    private static decimal? GetFilterOneMinBreakPct(ScanResultRow row) =>
        row.EntrySignalOneMinBandBreakPct ?? row.OneMinBandBreakPctAtFifteenMinBreak;

    private static decimal? GetFilterOneMinRsi(ScanResultRow row) =>
        row.EntrySignalOneMinRsi ?? row.OneMinRsiMinAtFifteenMinBreak;

    private static bool PassBandBreakFilter(ScanResultRow row, decimal minBandBreak, bool isLong)
    {
        if (minBandBreak >= 0m)
            return row.BandBreakPct >= minBandBreak;

        if (isLong)
        {
            if (row.Lower <= 0m)
                return false;

            decimal lowerPositionPct = (row.Lower - row.Close) / row.Lower * 100m;
            return lowerPositionPct >= minBandBreak;
        }

        if (row.Upper <= 0m)
            return false;

        decimal upperPositionPct = (row.Close - row.Upper) / row.Upper * 100m;
        return upperPositionPct >= minBandBreak;
    }

    private static bool IsRsiPass(decimal rsi, decimal lowerThreshold, decimal upperThreshold, int direction) =>
        direction switch
        {
            1 => rsi >= lowerThreshold,
            2 => rsi <= lowerThreshold || rsi >= upperThreshold,
            _ => rsi <= lowerThreshold
        };

    private static string FormatRsiFilter(decimal lowerThreshold, decimal upperThreshold, int direction) =>
        direction switch
        {
            1 => $"1mRSI>={lowerThreshold:0.####}",
            2 => $"1mRSI<={lowerThreshold:0.####} OR >= {upperThreshold:0.####}",
            _ => $"1mRSI<={lowerThreshold:0.####}"
        };

    private static string FormatD1CalculationMode() =>
        "API 1D 세션 + 현재 D1 H4/1m 재구성";

    private static bool PassOneMinuteFilter(ScanResultRow row, decimal minOneMinBreak, decimal maxRsi, decimal upperRsi, int mode, int rsiDirection)
    {
        var oneMinBreak = GetFilterOneMinBreakPct(row);
        var oneMinRsi = GetFilterOneMinRsi(row);

        bool breakPass =
            oneMinBreak.HasValue &&
            oneMinBreak.Value >= minOneMinBreak;

        int effectiveRsiDirection = mode is 4 or 5 or 6 ? 2 : rsiDirection;

        // Stored scan rows only keep a compact 1m RSI stat, usually the low/min RSI.
        // For RSI >= N or range-out modes, prefilter broadly and let the 1m re-scan decide exactly.
        bool rsiPass =
            effectiveRsiDirection == 0
                ? oneMinRsi.HasValue && IsRsiPass(oneMinRsi.Value, maxRsi, upperRsi, effectiveRsiDirection)
                : true;

        return mode switch
        {
            0 => breakPass,
            1 => rsiPass,
            2 => breakPass && rsiPass,
            3 => breakPass || rsiPass,
            4 => rsiPass,
            5 => breakPass || rsiPass,
            6 => breakPass && rsiPass,
            _ => breakPass
        };
    }

    private static decimal ParseDecimal(string? text, decimal fallback, decimal min, decimal max)
    {
        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var value) &&
            !decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value))
        {
            value = fallback;
        }

        if (value < min) value = min;
        if (value > max) value = max;
        return value;
    }

    private static decimal Percent(decimal value, decimal baseValue)
    {
        if (baseValue == 0m)
            return 0m;

        return (value - baseValue) / baseValue * 100m;
    }

    private static string Format(decimal? value)
    {
        if (!value.HasValue)
            return "-";

        decimal scale = 100000000m;
        decimal truncated = decimal.Truncate(value.Value * scale) / scale;
        return truncated.ToString("0.########", CultureInfo.InvariantCulture);
    }
}

