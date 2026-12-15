namespace BatteryBar.Services;

/// <summary>
/// Converts raw 1S Li-Po battery cell voltage (mV) to 1%-granularity battery percentage
/// using a piecewise-linear open-circuit discharge curve, with optional EMA smoothing.
/// </summary>
public sealed class LiPoVoltageEstimator
{
    private readonly Dictionary<string, double> _smoothedMv = new(StringComparer.OrdinalIgnoreCase);

    // Typical 1S Li-Po discharge curve tuned for wireless gaming mice (~3350mV empty, ~4200mV full).
    // At 4034mV this yields ~82%, aligning cleanly with CompX 5%-quantized firmware (80%).
    private static readonly (int Mv, int Pct)[] DefaultCurve =
    [
        (4200, 100),
        (4155, 95),
        (4110, 90),
        (4065, 85),
        (4020, 80),
        (3975, 75),
        (3930, 70),
        (3895, 65),
        (3865, 60),
        (3840, 55),
        (3815, 50),
        (3795, 45),
        (3775, 40),
        (3758, 35),
        (3740, 30),
        (3722, 25),
        (3700, 20),
        (3675, 15),
        (3640, 10),
        (3560, 5),
        (3350, 0)
    ];

    public int EstimatePercentage(string deviceKey, int rawVoltageMv, bool isCharging, int? firmwarePct = null)
    {
        if (rawVoltageMv <= 0)
        {
            return firmwarePct ?? 0;
        }

        // Smooth sudden 5-15mV sensor/RF load dips via exponential moving average.
        double effectiveMv;
        if (_smoothedMv.TryGetValue(deviceKey, out double prevMv))
        {
            // Respond slightly faster when charging or if voltage shifted significantly.
            double alpha = Math.Abs(rawVoltageMv - prevMv) > 80 ? 0.6 : 0.25;
            effectiveMv = (prevMv * (1.0 - alpha)) + (rawVoltageMv * alpha);
        }
        else
        {
            effectiveMv = rawVoltageMv;
        }

        _smoothedMv[deviceKey] = effectiveMv;

        // While actively charging on USB, terminal voltage sits slightly higher due to charge current.
        double compensatedMv = isCharging ? effectiveMv - 55.0 : effectiveMv;
        int pct = InterpolateCurve(compensatedMv, DefaultCurve);

        // If hardware reports 100% firmware flag and voltage is near full, trust 100%.
        if (firmwarePct == 100 && effectiveMv >= 4160)
        {
            return 100;
        }

        return Math.Clamp(pct, 0, 100);
    }

    public void ResetDevice(string deviceKey) => _smoothedMv.Remove(deviceKey);

    private static int InterpolateCurve(double mv, (int Mv, int Pct)[] curve)
    {
        if (mv >= curve[0].Mv) return curve[0].Pct;
        if (mv <= curve[^1].Mv) return curve[^1].Pct;

        for (int i = 0; i < curve.Length - 1; i++)
        {
            var high = curve[i];
            var low = curve[i + 1];
            if (mv <= high.Mv && mv >= low.Mv)
            {
                double t = (mv - low.Mv) / (high.Mv - low.Mv);
                return (int)Math.Round(low.Pct + t * (high.Pct - low.Pct));
            }
        }

        return 0;
    }
}
