using Dispatch.Audio;

namespace Dispatch.Tests;

public class AudioTests
{
    static float[] Sine(double hz, int rate, double seconds)
    {
        var a = new float[(int)(rate * seconds)];
        for (int i = 0; i < a.Length; i++) a[i] = (float)Math.Sin(2 * Math.PI * hz * i / rate);
        return a;
    }

    static double Rms(float[] a, int skip)
    {
        double s = 0; int n = 0;
        for (int i = skip; i < a.Length; i++) { s += a[i] * a[i]; n++; }
        return Math.Sqrt(s / n);
    }

    [Fact]
    public async Task SpeakingTurn_SecondWaitsUntilFirstReleases()
    {
        using var first = new SpeakingTurn();
        using var second = new SpeakingTurn();
        Assert.True(await first.AcquireAsync(TimeSpan.FromSeconds(2), CancellationToken.None));
        Assert.False(await second.AcquireAsync(TimeSpan.FromMilliseconds(300), CancellationToken.None));
        first.Release();
        Assert.True(await second.AcquireAsync(TimeSpan.FromSeconds(2), CancellationToken.None));
        second.Release();
    }

    [Fact]
    public void RadioEffect_RemovesLowRumble()
    {
        const int rate = 22050;
        var low = RadioEffect.Apply(Sine(50, rate, 1), rate);
        var mid = RadioEffect.Apply(Sine(1000, rate, 1), rate);
        Assert.True(Rms(low, rate / 10) < 0.1, "50 Hz rms " + Rms(low, rate / 10));
        Assert.True(Rms(mid, rate / 10) > 0.4, "1 kHz rms " + Rms(mid, rate / 10));
    }

    [Fact]
    public void RadioEffect_BoostsQuietSpeech()
    {
        const int rate = 22050;
        var quiet = Sine(1000, rate, 1);
        for (int i = 0; i < quiet.Length; i++) quiet[i] *= 0.1f;
        var o = RadioEffect.Apply(quiet, rate);
        Assert.True(o.Skip(rate / 10).Max(Math.Abs) >= 0.5f);
    }

    [Fact]
    public void Squelch_Is60ms()
    {
        foreach (var rate in new[] { 22050, 24000, 44100 })
            Assert.InRange(RadioEffect.Squelch(rate).Length, rate * 0.06 - 1, rate * 0.06 + 1);
    }

    [Fact]
    public void ApplyGain_ScalesAmplitude()
    {
        var x = new[] { 0.8f, -0.4f, 0f };
        Assert.Equal(new[] { 0.4f, -0.2f, 0f }, RadioSpeaker.ApplyGain(x, 0.5f));
        Assert.Same(x, RadioSpeaker.ApplyGain(x, 1f));
        Assert.All(RadioSpeaker.ApplyGain(x, 0f), v => Assert.Equal(0f, v));
        Assert.Equal(x, RadioSpeaker.ApplyGain(x, 3f));          // clamped to 1
        Assert.Equal(new[] { 0.8f, -0.4f, 0f }, x);               // input untouched
    }
}
