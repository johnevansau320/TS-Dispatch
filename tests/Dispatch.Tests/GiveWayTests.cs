using Dispatch.Audio;

namespace Dispatch.Tests;

public class GiveWayTests
{
    const int Rate = 1000;   // 1 sample per ms keeps the numbers readable

    /// <summary>Speech (loud) and pauses (silent), each given in ms.</summary>
    static float[] Clip(params (bool loud, int ms)[] parts)
    {
        var l = new List<float>();
        foreach (var (loud, ms) in parts)
            for (int i = 0; i < ms; i++) l.Add(loud ? (i % 2 == 0 ? 0.8f : -0.8f) : 0f);
        return l.ToArray();
    }

    [Fact]
    public void CutMidWord_ResumesJustBeforeThatWord()
    {
        // "word" 0-500, pause 500-800, "word" 800-1500; cut at 1200
        var s = Clip((true, 500), (false, 300), (true, 700));
        Assert.Equal(750, GiveWay.ResumePoint(s, Rate, 1200, 0));
    }

    [Fact]
    public void CutDuringPause_ResumesThere()
    {
        var s = Clip((true, 500), (false, 300), (true, 700));
        Assert.Equal(650, GiveWay.ResumePoint(s, Rate, 700, 0));
    }

    [Fact]
    public void ShortGapsBetweenSyllablesDoNotCount()
    {
        var s = Clip((true, 400), (false, 100), (true, 400));   // 100 ms is too short to be a pause
        Assert.Equal(0, GiveWay.ResumePoint(s, Rate, 850, 0));
    }

    [Fact]
    public void NeverEarlierThanFloor()
    {
        var s = Clip((true, 500), (false, 300), (true, 700));
        Assert.Equal(1000, GiveWay.ResumePoint(s, Rate, 1300, 1000));
    }

    [Fact]
    public void CutAtEnd_IsClamped()
    {
        var s = Clip((true, 500), (false, 300), (true, 200));
        Assert.Equal(750, GiveWay.ResumePoint(s, Rate, 99999, 0));
    }

    [Fact]
    public async Task WaitWhileRaised_ReturnsTrueWhenFlagDrops()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(await GiveWay.WaitWhileRaised(() => sw.ElapsedMilliseconds < 200, TimeSpan.FromSeconds(5), CancellationToken.None));
        Assert.True(sw.ElapsedMilliseconds < 2000);
    }

    [Fact]
    public async Task WaitWhileRaised_GivesUpOnStuckFlag()
    {
        Assert.False(await GiveWay.WaitWhileRaised(() => true, TimeSpan.FromMilliseconds(200), CancellationToken.None));
    }

    [Fact]
    public async Task WaitWhileRaised_HonoursCancel()
    {
        using var cts = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GiveWay.WaitWhileRaised(() => true, TimeSpan.FromSeconds(10), cts.Token));
    }

    [Fact]
    public void GpsPriority_IsSharedBetweenHandles()
    {
        using var gps = new GpsPriority();
        using var dispatcher = new GpsPriority();
        gps.Lower();
        Assert.False(dispatcher.Raised);
        gps.Raise();
        Assert.True(dispatcher.Raised);
        gps.Lower();
        Assert.False(dispatcher.Raised);
    }
}

public class GiveWayPlaybackTests
{
    // Plays silence, so nothing is heard; skipped on a machine with no audio output.
    static bool NoAudio => NAudio.Wave.WaveOut.DeviceCount == 0;

    [Fact]
    public async Task Playback_StopsWhenGpsCutsIn_AndReportsWhereItGot()
    {
        if (NoAudio) return;
        const int rate = 8000;
        var silence = new float[rate * 3];
        var speaker = new RadioSpeaker(false);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int heard = await speaker.PlayAsync(silence, rate, 0, () => sw.ElapsedMilliseconds > 500, CancellationToken.None);
        Assert.True(sw.ElapsedMilliseconds < 1500, "took " + sw.ElapsedMilliseconds);
        Assert.InRange(heard, rate / 10, rate * 2);   // somewhere around half a second in, not the start or the end
        Assert.False(speaker.Speaking);
    }

    [Fact]
    public async Task Playback_ResumesFromOffset_AndFinishes()
    {
        if (NoAudio) return;
        const int rate = 8000;
        var silence = new float[rate * 2];
        var speaker = new RadioSpeaker(false);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int r = await speaker.PlayAsync(silence, rate, rate * 3 / 2, () => false, CancellationToken.None);   // last half second only
        Assert.Equal(-1, r);
        Assert.True(sw.ElapsedMilliseconds < 1500, "took " + sw.ElapsedMilliseconds);
    }
}
