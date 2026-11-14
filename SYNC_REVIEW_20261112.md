# Bybit Parity Update - 2026-11-12

- Synchronized current Bybit UI, all preset values/order/names, BTC/ETH presets,
  symbol selection, 3m/5m tabs, result extraction, sweep controls, MA20 distance,
  entry/exit calculations, reset and temporary save/load buttons.
- Seven shared source files match Bybit after exchange-name normalization and
  the intentional Binance scan-cache version change.
- BinanceApi transport retained; only native 3m/5m interval mappings added.
- BinanceRequestBudget and BinanceCandleCachePolicy are byte-identical to backup.
- Binance UTC daily/weekly boundaries and inverse-product exclusion verified.
- App resources, project settings, candle caches and result files were not replaced.
- Scan-cache key bumped to v14: old caches remain on disk but are not reused under
  the new key. A fresh scan may be required.
- Pre-edit source backup:
  D:/project/BitgetBollingerScanner/artifacts/binance-sync-backup-1794472590686

## Verification

- Normal Debug solution build: zero warnings/errors.
- BinanceScanner.Tests: 79 assertions including mocked rate-limit, retry,
  cancellation, pagination, presets and UTC boundaries.
- CloseMa20Checks: 289 assertions; rendered short UI inspected.
- PrimaryBandChecks: 92 assertions including indicator regressions.
- No live Binance scan or full historical backtest was run. Matching defaults
  do not imply matching exchange results.
