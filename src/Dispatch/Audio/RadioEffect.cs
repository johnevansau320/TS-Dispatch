namespace Dispatch.Audio;

/// <summary>The two-way radio sound: 300-3,400 Hz band, light soft clipping, squelch bursts at each end.</summary>
public static class RadioEffect
{
    const double HighPassHz = 300, LowPassHz = 3400, Drive = 1.5, PeakLimit = 0.9, MaxGain = 4, NoiseFloor = 0.01;

    public static float[] Apply(float[] mono, int rate)
    {
        var hp = Biquad.HighPass(rate, HighPassHz);
        var lp = Biquad.LowPass(rate, LowPassHz);
        var norm = Math.Tanh(Drive);
        mono = NormaliseInput(mono);
        var outp = new float[mono.Length];
        float peak = 0;
        for (int i = 0; i < mono.Length; i++)
        {
            double x = lp.Process(hp.Process(mono[i]));
            var y = (float)(Math.Tanh(Drive * x) / norm);
            outp[i] = y;
            peak = Math.Max(peak, Math.Abs(y));
        }
        // keep headroom: only ever scales down here
        if (peak > PeakLimit)
        {
            var g = PeakLimit / peak;
            for (int i = 0; i < outp.Length; i++) outp[i] = (float)(outp[i] * g);
        }
        return outp;
    }

    /// <summary>Scales speech up to a peak of about 0.9 (gain at most 4x; nothing is boosted below the noise floor).</summary>
    static float[] NormaliseInput(float[] mono)
    {
        float peak = 0;
        foreach (var v in mono) peak = Math.Max(peak, Math.Abs(v));
        if (peak < NoiseFloor) return mono;
        var g = Math.Min(MaxGain, PeakLimit / peak);
        if (g <= 1) return mono;
        var r = new float[mono.Length];
        for (int i = 0; i < r.Length; i++) r[i] = (float)(mono[i] * g);
        return r;
    }

    /// <summary>60 ms of quiet seeded white noise with a short click at the start.</summary>
    public static float[] Squelch(int rate)
    {
        int n = (int)Math.Round(rate * 0.06);
        var rng = new Random(2026);
        var s = new float[n];
        int click = Math.Max(1, rate / 1000 * 2);   // about 2 ms
        for (int i = 0; i < n; i++)
        {
            float noise = (float)(rng.NextDouble() * 2 - 1) * 0.06f;
            if (i < click) noise += 0.5f * (1f - (float)i / click) * (i % 2 == 0 ? 1 : -1);
            s[i] = noise;
        }
        return s;
    }

    sealed class Biquad
    {
        readonly double _b0, _b1, _b2, _a1, _a2;
        double _x1, _x2, _y1, _y2;

        Biquad(double b0, double b1, double b2, double a0, double a1, double a2)
        { _b0 = b0 / a0; _b1 = b1 / a0; _b2 = b2 / a0; _a1 = a1 / a0; _a2 = a2 / a0; }

        public static Biquad LowPass(int rate, double hz)
        {
            var (c, alpha) = Parts(rate, hz);
            return new Biquad((1 - c) / 2, 1 - c, (1 - c) / 2, 1 + alpha, -2 * c, 1 - alpha);
        }

        public static Biquad HighPass(int rate, double hz)
        {
            var (c, alpha) = Parts(rate, hz);
            return new Biquad((1 + c) / 2, -(1 + c), (1 + c) / 2, 1 + alpha, -2 * c, 1 - alpha);
        }

        static (double cos, double alpha) Parts(int rate, double hz)
        {
            var w = 2 * Math.PI * Math.Min(hz, rate * 0.45) / rate;
            return (Math.Cos(w), Math.Sin(w) / (2 * 0.7071));
        }

        public double Process(double x)
        {
            var y = _b0 * x + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
            _x2 = _x1; _x1 = x; _y2 = _y1; _y1 = y;
            return y;
        }
    }
}
