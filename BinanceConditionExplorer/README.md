# BinanceConditionExplorer

Isolated research console for finding condition sets by symbol, side, target profit, stop loss, and holding window.

The main `BinanceBollingerScanner` WPF project stays independent. This project should be used for experiments such as:

- BTCUSDT short condition search
- 15m Bollinger break threshold sweeps
- RSI / H1 / H4 / D1 filter comparisons
- yearly split validation to reduce overfitting

Current first version sweeps 15m Bollinger break thresholds for one symbol.
The output is intentionally named around `BinanceBollingerScanner` result-extraction UI fields so a promising row can be copied back into the scanner.

Example:

```powershell
dotnet run --project .\BinanceConditionExplorer -- --symbol BTCUSDT --side Short --from 2025-01-01 --target 2 --stop 2 --min-break 0 --max-break 10 --step 0.5 --hold-minutes 240
```

UI-style filter sweeps:

```powershell
dotnet run --project .\BinanceConditionExplorer -- --symbol BTCUSDT --side Short --from 2025-01-01 --target 2 --stop 2 --min-break 0 --max-break 10 --step 1 --prev15-rsi 0,70,80 --one-rsi 0,80,90 --h1-break 0,5 --h4-break 0,5,10 --d1-break 0,2,3 --volx 2,5,10 --body 5,10
```

Supported scanner-oriented filters:

- `--min-break`, `--max-break`, `--step`: result-extraction `15분봉 ?�탈�?최소%`
- `--prev15-rsi`: result-extraction `직전15m RSI최소`
- `--one-rsi`: result-extraction `1분봉 RSI ?�한`
- `--h1-break`: log `Frames=H1(...,Br=...)`
- `--h4-break`: result-extraction style `4?�간�??�탈�?최소%`
- `--d1-break`: result-extraction `D1 ?�탈 최소%`
- `--volx`: log `Trend15 ... VolX`
- `--body`: log `Trend15 ... Body`
