# Binance Scanner Sync and Review (2026-09-20)

## Scope

- Synced the scanner, current result-extraction engine, long/short UI, presets 1-6,
  sweep controls, diagnostics, previous-H4 direction filter, models and indicators
  from the current Bitget working tree (not an older Git commit).
- Kept Binance transport and daily UTC 00:00 / weekly Monday UTC 00:00 boundaries.
- Preserved existing App.xaml and MainWindow.xaml user changes.
- Did not modify the Bitget project, delete candle caches, or delete result files.
- The legacy LongResultExtractionWindow source is also synced, but normal long
  navigation now opens the current unified result-extraction engine, like Bitget.
- COIN-M is explicitly unsupported and excluded from the selector. Its inverse
  PnL requires a separate model; silently sending it through linear USD-M was wrong.

## API Changes

- One weighted request budget and transport gate shared by windows in this process.
- Kline request costs: limit 1-99 = 1, 100-499 = 2, 500-1000 = 5, 1001-1500 = 10.
- Reads exchangeInfo rateLimits; reserves 20% headroom and observes
  X-MBX-USED-WEIGHT interval headers. Uses conservative pacing between requests.
- HTTP 429 honors Retry-After seconds or HTTP date; without it waits 60 seconds.
- HTTP 418 stops the operation and makes other windows report the shared ban
  immediately. Parses known ban expiry; unknown expiry uses a conservative
  three-day in-process cooldown. Does not keep automatically probing the ban.
- Maximum eight attempts, no extra unthrottled final request.
- Cancellation interrupts limiter and retry waits. Exhausted transport timeouts
  are reported as TimeoutException, not user cancellation.
- Scan-level fatal API/network failures cancel pending symbol tasks and surface
  the failure instead of silently marking the scan successful.
- Only an explicit Binance -1121 invalid-symbol response is treated as unavailable
  historical symbol data. Other bad requests are not hidden as empty candles.
- BinanceConditionExplorer reuses the same API implementation rather than a
  separate retry-only HttpClient.

## Data Correctness Fixes

- Backward pagination omits startTime and advances endTime to oldest minus 1 ms.
  The old 90-day start/end window could skip data because Binance returns the
  earliest limited page in that range.
- Explicit scan start dates now override the old maximum candle count and include
  Bollinger warmup history. Large old ranges may therefore take longer to scan.
- Auxiliary queries request enough bars even with Bollinger period 200.
- Recent/unfinished candle snapshots are not persisted. Older raw cache files are
  accepted only if their saved timestamp is later than request end plus one frame.
  This relies on original file timestamps; manually copied/retimestamped caches
  cannot prove their original acquisition time.
- Scan-result cache version is binance-scan-v13-date-coverage-final-candles.
  Old scan outputs remain on disk but are not reused as current scan results.
  Valid historical candle cache files can still be reused.

## Independent Reviews

Three read-only reviewers examined:
1. API budgets, window rollover, error types, cancellation and pagination.
2. Source parity, frame boundaries, scan completeness and cache integrity.
3. CLI integration, UI wiring and scan-level fatal-error handling.

The initial two review attempts hit a usage limit and produced no findings.
The three later reviews completed. Their actionable findings were fixed, including
the final recommendation to bump the cache version after data-integrity changes.

## Verification

- Full Debug solution build: zero errors, zero warnings.
- git diff --check: passed (Git reports line-ending conversion notices only).
- BinanceScanner.Tests: 75 assertions passed, including four live public-API checks.
- Offline checks cover preset values, long settings, day/week alignment, high/low
  stop touches, endpoint weights, minute rollover, Retry-After, ban sharing,
  bounded retry, timeout classification, cancellation during waits, pagination,
  actual MainVm history fetching, and cache-finalization policy.
- Live checks: exchangeInfo symbols; 520 BTCUSDT one-minute candles across pages;
  minute continuity; daily UTC 00:00 alignment. No orders or account APIs used.

Run regression checks:

    dotnet run --project BinanceScanner.Tests/BinanceScanner.Tests.csproj

Add -- --live for a few public API requests.

## Remaining Limits

- Same-IP limits apply across other processes and PCs too. The in-process gate
  cannot coordinate unrelated bots or separate scanner processes. Response
  headers and server cooldowns help, but do not guarantee zero 429 responses.
- No full multi-symbol historical backtest was rerun. Live smoke checks are not
  proof that all strategy outcomes match; Binance and Bitget prices differ.
- Inherited strategy assumptions are retained: one-minute OHLC does not reveal
  tick order; entry-minute skipping exists in some exit paths; historical scan
  candidate selection may depend on completed higher-timeframe bars.
- Stops are price-change percentages, not leveraged margin ROE. The simulated Die
  threshold is not an exchange-specific mark-price/maintenance-margin liquidation
  model. Strategy sync does not remove these backtest limitations.
- End-to-end UI scan failure propagation and disk-cache filesystem scenarios were
  statically reviewed but not exercised through a full live GUI scan.

## Official References

- https://developers.binance.com/docs/derivatives/usds-margined-futures/general-info
- https://developers.binance.com/docs/derivatives/usds-margined-futures/market-data/rest-api/Kline-Candlestick-Data
- https://developers.binance.com/docs/derivatives/usds-margined-futures/market-data/rest-api/Exchange-Information
