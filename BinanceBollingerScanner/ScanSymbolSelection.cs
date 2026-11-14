using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace BinanceBollingerScanner;

public sealed partial class MainVm
{
    private static readonly string SymbolSelectionPath = Path.Combine(
        AppContext.BaseDirectory, "scan-symbol-selection.json");
    private List<string> _selectedScanSymbols = new();
    private bool _useSelectedSymbols;
    private bool _loadingSymbolSelection;
    public ICommand SelectScanSymbolsCommand { get; private set; } = null!;
    public bool CanEditScanOptions => _cts == null;
    public bool UseAllSymbols
    {
        get => !UseSelectedSymbols;
        set { if (value) UseSelectedSymbols = false; }
    }
    public bool UseSelectedSymbols
    {
        get => _useSelectedSymbols;
        set
        {
            _useSelectedSymbols = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(UseAllSymbols));
            SaveSymbolSelection();
        }
    }
    public string SelectedScanSymbolsSummary => _selectedScanSymbols.Count == 0
        ? "선택 없음"
        : $"{_selectedScanSymbols.Count}개: {string.Join(", ", _selectedScanSymbols)}";

    private void InitializeSymbolSelection()
    {
        SelectScanSymbolsCommand = new RelayCommand(async _ => await SelectScanSymbolsAsync(), _ => _cts == null);
        _loadingSymbolSelection = true;
        try
        {
            if (File.Exists(SymbolSelectionPath))
            {
                var saved = JsonSerializer.Deserialize<SymbolSelectionSettings>(File.ReadAllText(SymbolSelectionPath));
                if (saved != null)
                {
                    _selectedScanSymbols = NormalizeSymbols(saved.Symbols ?? new());
                    _useSelectedSymbols = saved.SelectedOnly;
                }
            }
        }
        catch (Exception ex) { StatusText = $"종목 선택 설정 불러오기 실패: {ex.Message}"; }
        finally { _loadingSymbolSelection = false; }
    }

    private void SaveSymbolSelection()
    {
        if (_loadingSymbolSelection) return;
        try
        {
            string temp = SymbolSelectionPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new SymbolSelectionSettings
            {
                SelectedOnly = UseSelectedSymbols, Symbols = _selectedScanSymbols
            }));
            File.Move(temp, SymbolSelectionPath, true);
        }
        catch (Exception ex) { StatusText = $"종목 선택 설정 저장 실패: {ex.Message}"; }
    }

    private async Task SelectScanSymbolsAsync()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        RaiseCanExecChanged();
        try
        {
            StatusText = $"종목 목록 불러오는 중... ({SelectedProductType})";
            using var api = new BinanceApi();
            var symbols = await api.GetAllSymbolsAsync(SelectedProductType, _cts.Token);
            var dialog = new ScanSymbolSelectionWindow(symbols, _selectedScanSymbols)
            {
                Owner = Application.Current.MainWindow
            };
            if (dialog.ShowDialog() == true)
            {
                _selectedScanSymbols = dialog.SelectedSymbols;
                UseSelectedSymbols = true;
                OnPropertyChanged(nameof(SelectedScanSymbolsSummary));
            }
            StatusText = "대기";
        }
        catch (OperationCanceledException) { StatusText = "종목 조회 취소"; }
        catch (Exception ex) { StatusText = $"종목 조회 실패: {ex.Message}"; }
        finally
        {
            _cts.Dispose();
            _cts = null;
            RaiseCanExecChanged();
        }
    }

    private static List<string> NormalizeSymbols(IEnumerable<string> symbols) => symbols
        .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim().ToUpperInvariant())
        .Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList();

    private static List<string> ResolveScanSymbols(IReadOnlyList<string> available,
        IReadOnlyList<string>? selected, int limit)
    {
        if (selected == null)
            return limit > 0 ? available.Take(limit).ToList() : available.ToList();
        var requested = NormalizeSymbols(selected);
        if (requested.Count == 0)
            throw new InvalidOperationException("스캔할 종목을 선택해 주세요.");
        var missing = requested.Except(available, StringComparer.OrdinalIgnoreCase).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"현재 상품에서 조회할 수 없는 종목: {string.Join(", ", missing)}");
        return requested;
    }

    private static string ScopeScanCacheKey(string key, IReadOnlyList<string>? selected) => selected == null
        ? key : BuildStringHash(key + "|selected-v1|" + string.Join(",", NormalizeSymbols(selected)));

    private sealed class SymbolSelectionSettings
    {
        public bool SelectedOnly { get; set; }
        public List<string>? Symbols { get; set; }
    }
}

internal sealed class ScanSymbolSelectionWindow : Window
{
    private readonly List<SymbolChoice> _choices;
    public List<string> SelectedSymbols => _choices.Where(s => s.IsSelected).Select(s => s.Symbol).ToList();

    public ScanSymbolSelectionWindow(IEnumerable<string> available, IEnumerable<string> selected)
    {
        Title = "스캔 종목 선택";
        Width = 480; Height = 620; MinWidth = 360; MinHeight = 350;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var selectedSet = selected.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _choices = available.Distinct().OrderBy(s => s).Select(s => new SymbolChoice
        {
            Symbol = s, IsSelected = selectedSet.Contains(s)
        }).ToList();
        var root = new DockPanel { Margin = new Thickness(12), Background = SystemColors.WindowBrush };
        Content = root;
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);
        var apply = new Button { Content = "적용", MinWidth = 80, Margin = new Thickness(4), IsDefault = true };
        var cancel = new Button { Content = "취소", MinWidth = 80, Margin = new Thickness(4), IsCancel = true };
        bottom.Children.Add(apply); bottom.Children.Add(cancel);
        apply.Click += (_, _) =>
        {
            if (SelectedSymbols.Count == 0) { MessageBox.Show(this, "종목을 하나 이상 선택해 주세요."); return; }
            DialogResult = true;
        };
        var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        var search = new TextBox { Margin = new Thickness(0, 0, 0, 8), ToolTip = "종목 검색", MinHeight = 28 };
        top.Children.Add(search);
        var actions = new WrapPanel(); top.Children.Add(actions);
        var count = new TextBlock { Margin = new Thickness(0, 6, 0, 6) }; top.Children.Add(count);
        void UpdateCount() => count.Text = $"선택 {SelectedSymbols.Count}개 / 전체 {_choices.Count}개";
        var view = CollectionViewSource.GetDefaultView(_choices);
        view.Filter = item => ((SymbolChoice)item).Symbol.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase);
        search.TextChanged += (_, _) => view.Refresh();
        foreach (var choice in _choices) choice.PropertyChanged += (_, _) => UpdateCount();
        void AddAction(string label, Action action)
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 4, 8, 4) };
            button.Click += (_, _) => action(); actions.Children.Add(button);
        }
        AddAction("BTC / ETH", () =>
        {
            foreach (var choice in _choices) choice.IsSelected = choice.Symbol is "BTCUSDT" or "ETHUSDT";
        });
        AddAction("검색 결과 선택", () => { foreach (SymbolChoice choice in view) choice.IsSelected = true; });
        AddAction("선택 해제", () => { foreach (var choice in _choices) choice.IsSelected = false; });
        var list = new ListBox { ItemsSource = view };
        var factory = new FrameworkElementFactory(typeof(CheckBox));
        factory.SetBinding(ContentControl.ContentProperty, new Binding(nameof(SymbolChoice.Symbol)));
        factory.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
            new Binding(nameof(SymbolChoice.IsSelected)) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        list.ItemTemplate = new DataTemplate { VisualTree = factory };
        root.Children.Add(list); UpdateCount();
    }

    private sealed class SymbolChoice : INotifyPropertyChanged
    {
        public string Symbol { get; init; } = "";
        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set { _isSelected = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected))); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
