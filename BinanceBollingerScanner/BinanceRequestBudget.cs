using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BinanceBollingerScanner;

// Shared by all scanner windows in this process. Other processes still share the IP quota.
internal sealed class BinanceRequestBudget
{
    private sealed class Window(TimeSpan duration, int limit, bool rawRequests)
    {
        public TimeSpan Duration = duration;
        public int Limit = limit;
        public bool RawRequests = rawRequests;
        public Queue<(DateTimeOffset Time, int Cost)> Requests = new();
        public int LocalUsed;
        public int ServerUsed;
        public long ServerWindow = -1;
        public DateTimeOffset ServerExpires;
    }

    private readonly object _sync = new();
    private readonly Dictionary<string, Window> _windows = new()
    {
        ["REQUEST_WEIGHT:1M"] = new(TimeSpan.FromMinutes(1), 2400, false)
    };
    private DateTimeOffset _blockedUntil;
    private DateTimeOffset _bannedUntil;
    private DateTimeOffset _nextRequest;

    internal static int KlineWeight(int limit) => limit < 100 ? 1 : limit < 500 ? 2 : limit <= 1000 ? 5 : 10;

    internal void Configure(JsonElement root)
    {
        if (!root.TryGetProperty("rateLimits", out var rates) || rates.ValueKind != JsonValueKind.Array)
            return;
        lock (_sync)
        {
            foreach (var rate in rates.EnumerateArray())
            {
                if (!rate.TryGetProperty("rateLimitType", out var typeValue) ||
                    !rate.TryGetProperty("interval", out var intervalValue) ||
                    !rate.TryGetProperty("intervalNum", out var numberValue) || !numberValue.TryGetInt32(out int n) ||
                    !rate.TryGetProperty("limit", out var limitValue) || !limitValue.TryGetInt32(out int limit) || n <= 0 || limit <= 0)
                    continue;
                string? type = typeValue.GetString();
                if (type is not ("REQUEST_WEIGHT" or "RAW_REQUESTS" or "RAW_REQUEST")) continue;
                string unit = intervalValue.GetString() switch { "SECOND" => "S", "MINUTE" => "M", "HOUR" => "H", "DAY" => "D", _ => "" };
                if (unit.Length == 0) continue;
                string key = $"{(type == "REQUEST_WEIGHT" ? type : "RAW_REQUESTS")}:{n}{unit}";
                if (_windows.TryGetValue(key, out var window)) window.Limit = limit;
                else _windows[key] = new Window(Duration(n, unit), limit, type != "REQUEST_WEIGHT");
            }
        }
    }

    internal TimeSpan GetDelay(DateTimeOffset now, int weight)
    {
        lock (_sync)
        {
            DateTimeOffset until = _blockedUntil > _nextRequest ? _blockedUntil : _nextRequest;
            foreach (var window in _windows.Values)
            {
                while (window.Requests.TryPeek(out var first) && first.Time + window.Duration + TimeSpan.FromSeconds(1) <= now)
                    window.LocalUsed -= window.Requests.Dequeue().Cost;
                int cost = window.RawRequests ? 1 : weight;
                int budget = Math.Max(1, (int)(window.Limit * 0.8m));
                if (cost > budget) throw new InvalidOperationException("Request weight exceeds the configured Binance budget.");
                if (window.LocalUsed + cost > budget && window.Requests.TryPeek(out var oldest))
                    until = Max(until, oldest.Time + window.Duration + TimeSpan.FromSeconds(1));
                if (window.ServerExpires > now && window.ServerUsed + cost > budget)
                    until = Max(until, window.ServerExpires);
            }
            return until > now ? until - now : TimeSpan.Zero;
        }
    }

    internal void Reserve(DateTimeOffset now, int weight)
    {
        lock (_sync)
        {
            double spacingMs = 100;
            foreach (var window in _windows.Values)
            {
                int cost = window.RawRequests ? 1 : weight;
                window.Requests.Enqueue((now, cost));
                window.LocalUsed += cost;
                if (window.ServerExpires > now) window.ServerUsed += cost;
                spacingMs = Math.Max(spacingMs, window.Duration.TotalMilliseconds * cost / Math.Max(1, window.Limit * 0.8));
            }
            _nextRequest = now.AddMilliseconds(spacingMs);
        }
    }

    internal void Observe(HttpResponseMessage response, DateTimeOffset now)
    {
        lock (_sync)
        {
            DateTimeOffset serverNow = response.Headers.Date ?? now;
            foreach (var header in response.Headers)
            {
                var match = Regex.Match(header.Key, @"^X-MBX-USED-WEIGHT-(\d+)([SMHD])$", RegexOptions.IgnoreCase);
                if (!match.Success || !int.TryParse(match.Groups[1].Value, out int n) || n <= 0) continue;
                string unit = match.Groups[2].Value.ToUpperInvariant();
                if (!_windows.TryGetValue($"REQUEST_WEIGHT:{n}{unit}", out var window)) continue;
                if (!int.TryParse(header.Value.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int used) || used < 0) continue;
                long durationMs = (long)window.Duration.TotalMilliseconds;
                long serverWindow = serverNow.ToUnixTimeMilliseconds() / durationMs;
                long remainingMs = durationMs - serverNow.ToUnixTimeMilliseconds() % durationMs;
                if (serverWindow < window.ServerWindow) continue;
                window.ServerUsed = serverWindow == window.ServerWindow ? Math.Max(window.ServerUsed, used) : used;
                window.ServerWindow = serverWindow;
                window.ServerExpires = now.AddMilliseconds(remainingMs + 1000);
            }
        }
    }

    internal void BlockUntil(DateTimeOffset until, bool isBan = false)
    {
        lock (_sync)
        {
            _blockedUntil = Max(_blockedUntil, until);
            if (isBan) _bannedUntil = Max(_bannedUntil, until);
        }
    }

    internal TimeSpan BanRemaining(DateTimeOffset now)
    {
        lock (_sync) return _bannedUntil > now ? _bannedUntil - now : TimeSpan.Zero;
    }

    internal static TimeSpan RetryDelay(HttpResponseMessage response, string body, DateTimeOffset now)
    {
        var retry = response.Headers.RetryAfter;
        if (retry?.Delta is { } delta) return delta > TimeSpan.Zero ? delta : TimeSpan.FromSeconds(1);
        if (retry?.Date is { } date)
        {
            TimeSpan remaining = date - (response.Headers.Date ?? now);
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.FromSeconds(1);
        }
        var match = Regex.Match(body, @"banned until\s+(\d{13})", RegexOptions.IgnoreCase);
        if (match.Success && long.TryParse(match.Groups[1].Value, out long banMs))
        {
            TimeSpan remaining = DateTimeOffset.FromUnixTimeMilliseconds(banMs) - (response.Headers.Date ?? now);
            if (remaining > TimeSpan.Zero) return remaining + TimeSpan.FromSeconds(1);
        }
        // An unknown 418 ban duration must not trigger aggressive automatic retries.
        return (int)response.StatusCode == 418 ? TimeSpan.FromDays(3) : TimeSpan.FromSeconds(60);
    }

    private static TimeSpan Duration(int n, string unit) => unit switch
    {
        "S" => TimeSpan.FromSeconds(n), "M" => TimeSpan.FromMinutes(n),
        "H" => TimeSpan.FromHours(n), _ => TimeSpan.FromDays(n)
    };
    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
