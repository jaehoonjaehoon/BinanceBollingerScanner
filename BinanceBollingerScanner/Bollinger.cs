namespace BinanceBollingerScanner;

public sealed class BollingerPoint
{
    public DateTime TimeUtc { get; init; }
    public decimal Close { get; init; }
    public decimal Middle { get; init; }
    public decimal Upper { get; init; }
    public decimal Lower { get; init; }
}

public static class Bollinger
{
    public static List<BollingerPoint> Compute(IReadOnlyList<Candle> candles, int period = 20, decimal k = 2m)
    {
        // candles: 시간 오름차순 가정
        if (candles.Count < period) return new List<BollingerPoint>();

        var closes = candles.Select(c => c.Close).ToArray();
        var result = new List<BollingerPoint>(candles.Count - period + 1);

        for (int i = period - 1; i < candles.Count; i++)
        {
            int start = i - (period - 1);
            decimal mean = 0m;
            for (int j = start; j <= i; j++) mean += closes[j];
            mean /= period;

            // 표준편차(모집단)
            decimal var = 0m;
            for (int j = start; j <= i; j++)
            {
                var d = closes[j] - mean;
                var += d * d;
            }
            var /= period;

            // decimal sqrt
            decimal std = Sqrt(var);

            var upper = mean + k * std;
            var lower = mean - k * std;

            result.Add(new BollingerPoint
            {
                TimeUtc = candles[i].TimeUtc,
                Close = candles[i].Close,
                Middle = mean,
                Upper = upper,
                Lower = lower
            });
        }

        return result;
    }

    // Newton-Raphson
    private static decimal Sqrt(decimal x)
    {
        if (x <= 0m) return 0m;
        decimal g = (decimal)Math.Sqrt((double)x);
        for (int i = 0; i < 12; i++)
        {
            if (g == 0m) break;
            g = (g + x / g) / 2m;
        }
        return g;
    }
}
