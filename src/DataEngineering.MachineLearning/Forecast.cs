using DataEngineering.Domain;

namespace DataEngineering.Intelligence;

public enum ForecastMethod { Naive, SeasonalNaive, Holt, HoltWinters, DampedHolt, Arima, GradientBoosting }

public sealed record ForecastPoint(DateTime Period, double Value, double Low, double High);

public sealed record ForecastBacktest(ForecastMethod Method, double Mae, double Rmse, double Mape, string Detail = "")
{
    /// <summary>The method as people read it, e.g. "ARIMA(1,1,1)".</summary>
    public string Label => Detail.Length > 0 ? Detail : Forecasting.Label(Method);
}

public sealed record ForecastResult(ForecastMethod Method, IReadOnlyList<SeriesPoint> History, IReadOnlyList<ForecastPoint> Forecast,
    IReadOnlyList<ForecastBacktest> Backtests, int Holdout, int Season, string Note);

/// <summary>
/// Exponential smoothing (Holt, damped Holt, Holt–Winters), automatic ARIMA and gradient boosting on lagged values,
/// compared on a holdout against naive baselines. The method with the lowest holdout MAE is refitted on all data.
/// Intervals are ±1.96·σ·√h from in-sample one-step residuals (approximate 95%).
/// </summary>
public static class Forecasting
{
    public static int DefaultSeason(TimeGrain g) => g switch { TimeGrain.Day => 7, TimeGrain.Week => 52, TimeGrain.Month => 12, TimeGrain.Quarter => 4, _ => 0 };

    public static ForecastResult Run(IReadOnlyList<SeriesPoint> history, TimeGrain grain, int horizon, int? season = null)
    {
        var y = history.Select(p => p.Value).ToArray();
        if (y.Length < 8) throw new ArgumentException($"Forecasting needs at least 8 periods; this series has {y.Length}.");
        horizon = Math.Clamp(horizon, 1, 120);
        var m = season ?? DefaultSeason(grain);
        if (m > 0 && y.Length < 2 * m + 2) m = 0; // not enough history for seasonality
        var holdout = Math.Clamp(y.Length / 5, 1, Math.Max(1, Math.Min(horizon, 24)));
        var train = y[..^holdout];
        var test = y[^holdout..];

        var candidates = new List<ForecastMethod> { ForecastMethod.Naive, ForecastMethod.Holt, ForecastMethod.DampedHolt };
        if (m > 0 && train.Length >= 2 * m) { candidates.Add(ForecastMethod.SeasonalNaive); candidates.Add(ForecastMethod.HoltWinters); }
        if (train.Length >= 16) candidates.Add(ForecastMethod.Arima);
        if (train.Length >= BoostMinRows + BoostLags(m, train.Length) + 1) candidates.Add(ForecastMethod.GradientBoosting);
        var backtests = new List<ForecastBacktest>();
        foreach (var method in candidates)
        {
            double[] fc;
            string detail;
            try { (fc, _) = Fit(method, train, m, holdout, out detail); }
            catch (ArgumentException) { continue; } // e.g. no ARIMA order fits this series
            if (fc.Any(v => double.IsNaN(v) || double.IsInfinity(v))) continue;
            var err = test.Select((a, i) => a - fc[i]).ToArray();
            var mape = test.Where(a => a != 0).Any() ? 100 * test.Select((a, i) => a == 0 ? double.NaN : Math.Abs(err[i] / a)).Where(v => !double.IsNaN(v)).Average() : double.NaN;
            backtests.Add(new(method, err.Average(Math.Abs), Math.Sqrt(err.Average(e => e * e)), mape, detail));
        }
        // Ties (e.g. a flat series) go to the simpler method, which comes first in the list.
        var best = backtests.MinBy(b => b.Mae)!.Method;
        var (values, sigma) = Fit(best, y, m, horizon, out var bestDetail);
        var last = history[^1].Period;
        var floor = y.Min() >= 0 ? 0 : double.NegativeInfinity; // a never-negative measure cannot go below zero
        var forecast = values.Select((v, h) => new ForecastPoint(Stats.Next(last, grain, h + 1), Math.Max(floor, v),
            Math.Max(floor, v - 1.96 * sigma * Math.Sqrt(h + 1)), v + 1.96 * sigma * Math.Sqrt(h + 1))).ToList();
        var note = $"{(bestDetail.Length > 0 ? bestDetail : Label(best))} chosen: lowest error on the last {holdout} period(s) held out" + (m > 0 ? $"; season length {m}." : "; no seasonality (not enough history or not applicable).");
        return new(best, history, forecast, backtests.OrderBy(b => b.Mae).ToList(), holdout, m, note);
    }

    public static string Label(ForecastMethod m) => m switch
    {
        ForecastMethod.SeasonalNaive => "Seasonal naive",
        ForecastMethod.HoltWinters => "Holt-Winters",
        ForecastMethod.DampedHolt => "Damped Holt",
        ForecastMethod.Arima => "ARIMA",
        ForecastMethod.GradientBoosting => "Gradient boosting on lags",
        _ => m.ToString(),
    };

    /// <summary>Forecast <paramref name="h"/> steps after <paramref name="y"/>, and the in-sample one-step residual standard deviation.</summary>
    public static (double[] Forecast, double Sigma) Fit(ForecastMethod method, double[] y, int m, int h) => Fit(method, y, m, h, out _);

    /// <summary>As <see cref="Fit(ForecastMethod, double[], int, int)"/>; <paramref name="detail"/> names the fitted form, e.g. "ARIMA(1,1,0)".</summary>
    public static (double[] Forecast, double Sigma) Fit(ForecastMethod method, double[] y, int m, int h, out string detail)
    {
        detail = "";
        switch (method)
        {
            case ForecastMethod.DampedHolt:
            {
                var best = (Sse: double.MaxValue, A: 0.0, B: 0.0, P: 0.0);
                foreach (var a in Grid) foreach (var b in Grid.Where(g => g <= a)) foreach (var p in DampGrid)
                {
                    var sse = DampedRun(y, a, b, p, 0, out _, out _);
                    if (sse < best.Sse) best = (sse, a, b, p);
                }
                var s = DampedRun(y, best.A, best.B, best.P, h, out var fc, out var n);
                return (fc, Math.Sqrt(s / Math.Max(1, n)));
            }
            case ForecastMethod.Arima:
                return Arima.Fit(y, m, h, out detail);
            case ForecastMethod.GradientBoosting:
                return BoostFit(y, m, h, out detail);
            case ForecastMethod.Naive:
                return (Enumerable.Repeat(y[^1], h).ToArray(), Sd(y.Skip(1).Select((v, i) => v - y[i])));
            case ForecastMethod.SeasonalNaive:
                return (Enumerable.Range(0, h).Select(i => y[y.Length - m + i % m]).ToArray(), Sd(y.Skip(m).Select((v, i) => v - y[i])));
            case ForecastMethod.Holt:
            {
                var best = (Sse: double.MaxValue, A: 0.0, B: 0.0);
                foreach (var a in Grid) foreach (var b in Grid.Where(g => g <= a))
                {
                    var sse = HoltRun(y, a, b, 0, out _, out _);
                    if (sse < best.Sse) best = (sse, a, b);
                }
                var s = HoltRun(y, best.A, best.B, h, out var fc, out var n);
                return (fc, Math.Sqrt(s / Math.Max(1, n)));
            }
            default:
            {
                var best = (Sse: double.MaxValue, A: 0.0, B: 0.0, G: 0.0);
                foreach (var a in Grid) foreach (var b in Grid.Where(g => g <= a)) foreach (var g in Grid)
                {
                    var sse = HwRun(y, m, a, b, g, 0, out _, out _);
                    if (sse < best.Sse) best = (sse, a, b, g);
                }
                var s = HwRun(y, m, best.A, best.B, best.G, h, out var fc, out var n);
                return (fc, Math.Sqrt(s / Math.Max(1, n)));
            }
        }
    }

    private static readonly double[] Grid = [0.01, 0.05, 0.1, 0.2, 0.3, 0.5, 0.7, 0.9];
    private static readonly double[] DampGrid = [0.8, 0.9, 0.95, 0.98];
    private const int BoostMinRows = 24;

    private static int BoostLags(int m, int n) => Math.Clamp(m > 0 ? m : 6, 1, Math.Max(1, n / 3));

    /// <summary>
    /// Damped additive trend: the trend's effect fades by φ each step, so long horizons level off instead of
    /// extending a straight line (often the most accurate choice for business series).
    /// </summary>
    private static double DampedRun(double[] y, double a, double b, double phi, int h, out double[] fc, out int n)
    {
        double level = y[0], trend = y[1] - y[0], sse = 0;
        n = 0;
        for (var t = 1; t < y.Length; t++)
        {
            var pred = level + phi * trend;
            sse += (y[t] - pred) * (y[t] - pred); n++;
            var prev = level;
            level = a * y[t] + (1 - a) * (level + phi * trend);
            trend = b * (level - prev) + (1 - b) * phi * trend;
        }
        var l = level; var tr = trend;
        fc = new double[h];
        double damp = 0, pk = 1;
        for (var k = 0; k < h; k++) { pk *= phi; damp += pk; fc[k] = l + damp * tr; }
        return sse;
    }

    /// <summary>
    /// Gradient-boosted trees on the period-to-period changes: each change is predicted from the previous
    /// <c>L</c> changes (a full season when there is one) and the position in the season, then forecasts are
    /// built one step at a time. Modelling the changes rather than the level lets the trees follow a trend.
    /// </summary>
    private static (double[] Forecast, double Sigma) BoostFit(double[] y, int m, int h, out string detail)
    {
        var d = y.Skip(1).Select((v, i) => v - y[i]).ToList();
        var lags = BoostLags(m, y.Length);
        if (d.Count - lags < BoostMinRows) throw new ArgumentException("Not enough history for gradient boosting.");
        double[] Row(IReadOnlyList<double> series, int t) // features for predicting series[t]; t counts in d
        {
            var r = new double[lags + (m > 0 ? 1 : 0)];
            for (var k = 1; k <= lags; k++) r[k - 1] = series[t - k];
            if (m > 0) r[lags] = (t + 1) % m; // position in the season of y[t + 1]
            return r;
        }
        var x = new List<double[]>(); var target = new List<double>();
        for (var t = lags; t < d.Count; t++) { x.Add(Row(d, t)); target.Add(d[t]); }
        var (model, rounds) = TreeLearners.Boost([.. x], [.. target], ScoreTask.Regression, 1,
            new BoostOptions(MaxRounds: 200, LearningRate: 0.1, MaxDepth: 3, MinLeaf: Math.Max(2, x.Count / 20), Patience: 15, Seed: 42));
        var resid = x.Select((r, i) => target[i] - model.Predict(r)[0]);
        var sigma = Sd(resid);
        var level = y[^1];
        var fc = new double[h];
        for (var k = 0; k < h; k++)
        {
            var step = model.Predict(Row(d, d.Count))[0];
            d.Add(step);
            level += step;
            fc[k] = level;
        }
        detail = $"Gradient boosting on lags ({lags} lag{(lags == 1 ? "" : "s")}, {rounds} rounds)";
        return (fc, sigma);
    }

    private static double Sd(IEnumerable<double> e)
    {
        var v = e.ToArray();
        return v.Length < 2 ? 0 : Math.Sqrt(v.Sum(x => x * x) / v.Length);
    }

    private static double HoltRun(double[] y, double a, double b, int h, out double[] fc, out int n)
    {
        double level = y[0], trend = y[1] - y[0], sse = 0;
        n = 0;
        for (var t = 1; t < y.Length; t++)
        {
            var pred = level + trend;
            sse += (y[t] - pred) * (y[t] - pred); n++;
            var prev = level;
            level = a * y[t] + (1 - a) * (level + trend);
            trend = b * (level - prev) + (1 - b) * trend;
        }
        var l = level; var tr = trend;
        fc = Enumerable.Range(1, h).Select(k => l + k * tr).ToArray();
        return sse;
    }

    /// <summary>Additive Holt–Winters. Initial level, trend and seasonal indices come from a line through the first two seasons.</summary>
    private static double HwRun(double[] y, int m, double a, double b, double g, int h, out double[] fc, out int n)
    {
        var first = y.Take(m).Average(); var second = y.Skip(m).Take(m).Average();
        var trend = (second - first) / m;
        var season = new double[m];
        for (var i = 0; i < 2 * m; i++) season[i % m] += (y[i] - (first + trend * (i - (m - 1) / 2.0))) / 2;
        var meanSeason = season.Average();
        for (var i = 0; i < m; i++) season[i] -= meanSeason;
        var level = first + trend * (m - 1) / 2.0; // the line's value at the end of the first season
        double sse = 0;
        n = 0;
        for (var t = m; t < y.Length; t++)
        {
            var s = season[t % m];
            var pred = level + trend + s;
            sse += (y[t] - pred) * (y[t] - pred); n++;
            var prev = level;
            level = a * (y[t] - s) + (1 - a) * (level + trend);
            trend = b * (level - prev) + (1 - b) * trend;
            season[t % m] = g * (y[t] - level) + (1 - g) * s;
        }
        var l = level; var tr = trend; var len = y.Length;
        fc = Enumerable.Range(1, h).Select(k => l + k * tr + season[(len + k - 1) % m]).ToArray();
        return sse;
    }
}

/// <summary>
/// Automatic ARIMA(p,d,q)(0,D,0)m. Differencing is chosen by simple autocorrelation tests (d: lag-1 autocorrelation
/// above 0.8 and differencing lowers the spread; D: seasonal autocorrelation above 0.5). The p and q orders (0–2)
/// are estimated by the Hannan–Rissanen method (a long autoregression gives residuals, then least squares on lagged
/// values and lagged residuals) and the order with the lowest AIC on conditional sum of squares wins. Only
/// stationary and invertible fits are kept. A constant (or drift, when differenced once) is included.
/// </summary>
public static class Arima
{
    public static (double[] Forecast, double Sigma) Fit(double[] y, int m, int h, out string detail)
    {
        var bigD = 0;
        if (m > 1 && y.Length >= 3 * m + 8 && Acf(y, m) > 0.5 && Acf(SeasonalDiff(y, m), m) < Acf(y, m)) bigD = 1;
        var z = bigD == 1 ? SeasonalDiff(y, m) : y;
        var d = 0;
        if (Acf(z, 1) > 0.8 && Sd(Diff(z)) < Sd(z)) d = 1;
        var w = d == 1 ? Diff(z) : z;
        if (w.Length < 12) throw new ArgumentException("Not enough history for ARIMA.");

        // Step 1: long autoregression for residual estimates.
        var k = Math.Clamp(w.Length / 4, 2, 10);
        var longAr = Ols(Enumerable.Range(k, w.Length - k).Select(t => Enumerable.Range(1, k).Select(j => w[t - j]).Prepend(1.0).ToArray()).ToArray(),
                         w.Skip(k).ToArray());
        var e0 = new double[w.Length];
        if (longAr is not null)
            for (var t = k; t < w.Length; t++) e0[t] = w[t] - longAr[0] - Enumerable.Range(1, k).Sum(j => longAr[j] * w[t - j]);

        (double Aic, int P, int Q, double C, double[] Phi, double[] Theta, double Sse, int N)? best = null;
        for (var p = 0; p <= 2; p++)
        for (var q = 0; q <= 2; q++)
        {
            var start = k + Math.Max(p, q);
            if (w.Length - start < 8) continue;
            double[] coef;
            if (p == 0 && q == 0) coef = [w.Skip(start).Average()];
            else
            {
                var rows = Enumerable.Range(start, w.Length - start).Select(t =>
                    new[] { 1.0 }.Concat(Enumerable.Range(1, p).Select(j => w[t - j])).Concat(Enumerable.Range(1, q).Select(j => e0[t - j])).ToArray()).ToArray();
                var c = Ols(rows, w.Skip(start).ToArray());
                if (c is null) continue;
                coef = c;
            }
            var phi = coef.Skip(1).Take(p).ToArray();
            var theta = coef.Skip(1 + p).Take(q).ToArray();
            if (!Stable(phi) || !Stable(theta.Select(v => -v).ToArray())) continue;
            var (sse, n) = Css(w, coef[0], phi, theta, out _);
            if (n < 8 || sse <= 0) { if (sse == 0 && n >= 8) sse = 1e-12; else continue; }
            var aic = n * Math.Log(sse / n) + 2 * (p + q + 1);
            if (best is null || aic < best.Value.Aic - 1e-9) best = (aic, p, q, coef[0], phi, theta, sse, n);
        }
        if (best is not { } b) throw new ArgumentException("No ARIMA order fits this series.");

        Css(w, b.C, b.Phi, b.Theta, out var resid);
        // Forecast the differenced series (future shocks are zero), then undo the differencing.
        var wf = w.ToList(); var ef = resid.ToList();
        for (var s = 0; s < h; s++)
        {
            var t = wf.Count;
            var v = b.C;
            for (var j = 1; j <= b.P; j++) v += b.Phi[j - 1] * wf[t - j];
            for (var j = 1; j <= b.Q; j++) v += b.Theta[j - 1] * ef[t - j];
            wf.Add(v); ef.Add(0);
        }
        var fw = wf.Skip(w.Length).ToArray();
        var fz = fw;
        if (d == 1) { fz = new double[h]; var last = z[^1]; for (var s = 0; s < h; s++) { last += fw[s]; fz[s] = last; } }
        var fy = fz;
        if (bigD == 1)
        {
            var all = y.ToList();
            for (var s = 0; s < h; s++) all.Add(fz[s] + all[all.Count - m]);
            fy = all.Skip(y.Length).ToArray();
        }
        detail = bigD == 1 ? $"ARIMA({b.P},{d},{b.Q})(0,1,0){m}" : $"ARIMA({b.P},{d},{b.Q})";
        return (fy, Math.Sqrt(b.Sse / b.N));
    }

    /// <summary>Conditional sum of squares: one-step errors with pre-sample shocks set to zero.</summary>
    private static (double Sse, int N) Css(double[] w, double c, double[] phi, double[] theta, out double[] e)
    {
        e = new double[w.Length];
        var start = Math.Max(phi.Length, theta.Length);
        double sse = 0; var n = 0;
        for (var t = start; t < w.Length; t++)
        {
            var pred = c;
            for (var j = 1; j <= phi.Length; j++) pred += phi[j - 1] * w[t - j];
            for (var j = 1; j <= theta.Length; j++) pred += theta[j - 1] * e[t - j];
            e[t] = w[t] - pred;
            sse += e[t] * e[t]; n++;
        }
        return (sse, n);
    }

    /// <summary>Stationarity of 1 − a1·B − a2·B² (orders up to 2).</summary>
    internal static bool Stable(double[] a) => a.Length switch
    {
        0 => true,
        1 => Math.Abs(a[0]) < 0.99,
        _ => a[0] + a[1] < 0.99 && a[1] - a[0] < 0.99 && Math.Abs(a[1]) < 0.99,
    };

    private static double[] Diff(double[] y) => y.Skip(1).Select((v, i) => v - y[i]).ToArray();
    private static double[] SeasonalDiff(double[] y, int m) => y.Skip(m).Select((v, i) => v - y[i]).ToArray();

    private static double Sd(double[] y)
    {
        if (y.Length < 2) return 0;
        var mean = y.Average();
        return Math.Sqrt(y.Sum(v => (v - mean) * (v - mean)) / (y.Length - 1));
    }

    internal static double Acf(double[] y, int lag)
    {
        if (y.Length <= lag + 1) return 0;
        var mean = y.Average();
        double num = 0, den = 0;
        for (var t = 0; t < y.Length; t++) den += (y[t] - mean) * (y[t] - mean);
        for (var t = lag; t < y.Length; t++) num += (y[t] - mean) * (y[t - lag] - mean);
        return den == 0 ? 0 : num / den;
    }

    /// <summary>Least squares via the normal equations with a tiny ridge for stability; null when singular.</summary>
    private static double[]? Ols(double[][] x, double[] y)
    {
        if (x.Length == 0) return null;
        var p = x[0].Length;
        var a = new double[p, p + 1];
        for (var i = 0; i < x.Length; i++)
            for (var r = 0; r < p; r++)
            {
                for (var c = 0; c < p; c++) a[r, c] += x[i][r] * x[i][c];
                a[r, p] += x[i][r] * y[i];
            }
        for (var r = 1; r < p; r++) a[r, r] += 1e-8 * (1 + a[r, r]);
        for (var col = 0; col < p; col++)
        {
            var piv = Enumerable.Range(col, p - col).MaxBy(r => Math.Abs(a[r, col]));
            if (Math.Abs(a[piv, col]) < 1e-12) return null;
            for (var c = 0; c <= p; c++) (a[col, c], a[piv, c]) = (a[piv, c], a[col, c]);
            for (var r = 0; r < p; r++)
            {
                if (r == col) continue;
                var f = a[r, col] / a[col, col];
                for (var c = col; c <= p; c++) a[r, c] -= f * a[col, c];
            }
        }
        return Enumerable.Range(0, p).Select(r => a[r, p] / a[r, r]).ToArray();
    }
}
