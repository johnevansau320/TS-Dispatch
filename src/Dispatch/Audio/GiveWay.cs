namespace Dispatch.Audio;

/// <summary>How the dispatcher gives way to the GPS: waiting for its flag to drop, and where to pick a cut-off line back up.</summary>
public static class GiveWay
{
    /// <summary>Waits while <paramref name="raised"/> is true. False when it is still up after <paramref name="max"/>
    /// (the GPS app died mid-prompt and left the flag up): the caller then stops giving way to it.</summary>
    public static async Task<bool> WaitWhileRaised(Func<bool> raised, TimeSpan max, CancellationToken ct)
    {
        var deadline = Environment.TickCount64 + (long)max.TotalMilliseconds;
        while (raised())
        {
            ct.ThrowIfCancellationRequested();
            if (Environment.TickCount64 >= deadline) return false;
            await Task.Delay(50, ct).ConfigureAwait(false);
        }
        return true;
    }

    /// <summary>Where to resume after being cut off at sample <paramref name="heard"/>: just before the word that follows the last
    /// pause (150 ms or more of near silence) at or before that point, never earlier than <paramref name="floor"/>.
    /// With no pause in between, it goes back to <paramref name="floor"/>.</summary>
    public static int ResumePoint(float[] s, int rate, int heard, int floor)
    {
        floor = Math.Clamp(floor, 0, s.Length);
        heard = Math.Clamp(heard, floor, s.Length);
        float peak = 0;
        foreach (var v in s) peak = Math.Max(peak, Math.Abs(v));
        if (peak <= 0) return heard;
        float quiet = peak * 0.04f;
        int need = rate * 15 / 100, lead = rate * 5 / 100;
        int run = 0, gapEnd = heard;
        for (int i = heard - 1; i >= floor; i--)
        {
            if (Math.Abs(s[i]) < quiet)
            {
                if (run++ == 0) gapEnd = i + 1;
                if (run >= need) return Math.Max(floor, gapEnd - lead);
            }
            else run = 0;
        }
        return floor;
    }
}
