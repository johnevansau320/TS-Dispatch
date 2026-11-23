using System.IO;
using Dispatch.Core.Session;
using NAudio.Wave;

namespace Dispatch.Audio;

/// <summary>Speaks the dispatcher's lines: Voicebox or Windows voice, optional radio effect, one speaking turn at a time with the GPS.</summary>
public sealed class RadioSpeaker : ISpeaker
{
    readonly Func<bool> _radioEffect;
    readonly VoiceboxSpeaker _voicebox = new();
    readonly WindowsSpeaker _windows = new();
    readonly object _gate = new();
    CancellationTokenSource? _current;
    volatile bool _speaking;

    /// <summary>Longest the dispatcher waits for one GPS prompt before deciding the flag is stuck.</summary>
    static readonly TimeSpan GpsMaxWait = TimeSpan.FromSeconds(20);

    readonly Func<float> _gain;

    public RadioSpeaker(Func<bool> radioEffect) : this(radioEffect, () => 1f) { }

    /// <param name="gain">Volume 0-1 applied to every line (the CB's own volume); the dispatcher uses 1.</param>
    public RadioSpeaker(Func<bool> radioEffect, Func<float> gain) { _radioEffect = radioEffect; _gain = gain; }

    /// <summary>The samples scaled by <paramref name="g"/> (clamped 0-1), as a new array; at 1 the input itself.</summary>
    internal static float[] ApplyGain(float[] s, float g)
    {
        g = Math.Clamp(g, 0f, 1f);
        if (g >= 1f) return s;
        var r = new float[s.Length];
        for (int i = 0; i < s.Length; i++) r[i] = s[i] * g;
        return r;
    }
    public RadioSpeaker(bool radioEffect) : this(() => radioEffect) { }

    public bool Speaking => _speaking;
    public string? Problem { get; private set; }

    /// <summary>Voicebox profiles (when Voicebox answers within 1 s), prefixed "Voicebox: ", then the Windows voices.</summary>
    public static IReadOnlyList<string> Voices()
    {
        var list = new List<string>();
        try
        {
            foreach (var n in Task.Run(() => VoiceboxSpeaker.ProfileNamesAsync(1000)).GetAwaiter().GetResult())
                list.Add(VoiceboxSpeaker.Prefix + n);
        }
        catch (Exception) { }
        list.AddRange(WindowsSpeaker.VoiceNames());
        return list;
    }

    public void Stop()
    {
        CancellationTokenSource? c;
        lock (_gate) c = _current;
        try { c?.Cancel(); } catch (ObjectDisposedException) { }
    }

    public async Task SpeakAsync(string text, string voice, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_gate) { _current?.Cancel(); _current = cts; }
        SpeakingTurn? turn = null;
        GpsPriority? gps = null;
        Problem = null;
        try
        {
            var wav = await SynthesizeAsync(text, voice ?? "", cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            var (samples, rate) = Decode(wav);
            if (_radioEffect())
            {
                var body = RadioEffect.Apply(samples, rate);
                var sq = RadioEffect.Squelch(rate);
                var all = new float[sq.Length * 2 + body.Length];
                sq.CopyTo(all, 0); body.CopyTo(all, sq.Length); sq.CopyTo(all, sq.Length + body.Length);
                samples = all;
            }
            samples = ApplyGain(samples, _gain());
            try { turn = new SpeakingTurn(); }
            catch (Exception e) { Problem = "Speaking turn unavailable: " + e.Message; }
            gps = GpsPriority.TryCreate();
            // The GPS goes first: wait while it has something to say, and stop mid-line when it cuts in, then pick the line back up
            // at the last pause. A flag left up longer than GpsMaxWait (GPS app died mid-prompt) is ignored until it drops.
            bool stale = false;
            bool GpsWants()
            {
                bool up = gps?.Raised == true;
                if (!up) stale = false;
                return up && !stale;
            }
            int from = 0;
            while (true)
            {
                if (!await GiveWay.WaitWhileRaised(GpsWants, GpsMaxWait, cts.Token).ConfigureAwait(false)) stale = true;
                if (turn != null) await turn.AcquireAsync(TimeSpan.FromSeconds(20), cts.Token).ConfigureAwait(false); // false: speak anyway (the turn then does not release)
                cts.Token.ThrowIfCancellationRequested();
                if (GpsWants()) { turn?.Release(); continue; }   // the GPS spoke up while we waited for the turn
                int heard = await PlayAsync(samples, rate, from, GpsWants, cts.Token);
                if (heard < 0) break;
                turn?.Release();   // hand the turn to the GPS straight away
                from = GiveWay.ResumePoint(samples, rate, heard, from);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Problem = "Speech failed: " + e.Message; }
        finally
        {
            _speaking = false;
            try { turn?.Release(); turn?.Dispose(); } catch (Exception) { }
            gps?.Dispose();
            lock (_gate) { if (ReferenceEquals(_current, cts)) _current = null; }
        }
    }

    async Task<byte[]> SynthesizeAsync(string text, string voice, CancellationToken ct)
    {
        if (voice.StartsWith(VoiceboxSpeaker.Prefix, StringComparison.Ordinal))
        {
            var wav = await _voicebox.SynthesizeAsync(voice[VoiceboxSpeaker.Prefix.Length..], text, 3000, ct);
            if (wav != null) return wav;
            Problem = "Voicebox is not answering: using the Windows voice";
            voice = "";
        }
        return await _windows.SynthesizeAsync(text, voice);
    }

    static (float[] samples, int rate) Decode(byte[] wav)
    {
        using var reader = new WaveFileReader(new MemoryStream(wav));
        var sp = reader.ToSampleProvider();
        int ch = sp.WaveFormat.Channels, rate = sp.WaveFormat.SampleRate;
        var all = new List<float>();
        var buf = new float[4096 * ch];
        int n;
        while ((n = sp.Read(buf, 0, buf.Length)) > 0)
            for (int i = 0; i + ch <= n; i += ch)
            {
                float sum = 0;
                for (int c = 0; c < ch; c++) sum += buf[i + c];
                all.Add(sum / ch);
            }
        return (all.ToArray(), rate);
    }

    static void StopQuietly(WaveOutEvent wo, TaskCompletionSource done)
    {
        try { wo.Stop(); } catch (Exception) { done.TrySetResult(); }
    }

    /// <summary>Plays from sample <paramref name="from"/>. Returns -1 when it played to the end (or was stopped), or the sample reached
    /// when <paramref name="yieldNow"/> turned true and playback was cut so the GPS can speak.</summary>
    internal async Task<int> PlayAsync(float[] samples, int rate, int from, Func<bool> yieldNow, CancellationToken ct)
    {
        from = Math.Clamp(from, 0, samples.Length);
        var bytes = new byte[(samples.Length - from) * 4];
        Buffer.BlockCopy(samples, from * 4, bytes, 0, bytes.Length);
        using var src = new RawSourceWaveStream(new MemoryStream(bytes), WaveFormat.CreateIeeeFloatWaveFormat(rate, 1));
        using var wo = new WaveOutEvent();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        wo.PlaybackStopped += (_, e) => { if (e.Exception != null) done.TrySetException(e.Exception); else done.TrySetResult(); };
        wo.Init(src);
        _speaking = true;
        wo.Play();
        using var reg = ct.Register(() => { StopQuietly(wo, done); });
        // Safety timeout: a hung WaveOut must not hold the speaking count and the GPS turn forever.
        var limit = Environment.TickCount64 + (long)((samples.Length - from) * 1000.0 / rate) + 2000;
        try
        {
            while (!done.Task.IsCompleted)
            {
                if (yieldNow())
                {
                    long played;
                    try { played = wo.GetPosition() / 4; } catch (Exception) { played = 0; }
                    StopQuietly(wo, done);
                    try { await done.Task.ConfigureAwait(false); } catch (Exception) { }
                    return from + (int)Math.Min(samples.Length - from, played);
                }
                if (Environment.TickCount64 > limit) { StopQuietly(wo, done); done.TrySetResult(); break; }
                await Task.WhenAny(done.Task, Task.Delay(50)).ConfigureAwait(false);
            }
            await done.Task.ConfigureAwait(false);
            return -1;
        }
        finally { _speaking = false; }
    }
}
