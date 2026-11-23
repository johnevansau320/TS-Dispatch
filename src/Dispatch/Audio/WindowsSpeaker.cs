using System.IO;
using Windows.Media.SpeechSynthesis;

namespace Dispatch.Audio;

/// <summary>Speech from the installed Windows voices (Windows.Media.SpeechSynthesis).</summary>
public sealed class WindowsSpeaker
{
    public static IReadOnlyList<string> VoiceNames()
    {
        try { return SpeechSynthesizer.AllVoices.Select(v => v.DisplayName).ToList(); }
        catch (Exception) { return Array.Empty<string>(); }
    }

    /// <summary>The Windows default voice's name ("" when unknown).</summary>
    public static string DefaultVoiceName()
    {
        try { return SpeechSynthesizer.DefaultVoice?.DisplayName ?? ""; }
        catch (Exception) { return ""; }
    }

    /// <summary>WAV bytes. "" or an unknown voice name uses the default voice.</summary>
    public async Task<byte[]> SynthesizeAsync(string text, string voiceName)
    {
        using var synth = new SpeechSynthesizer();
        if (!string.IsNullOrEmpty(voiceName))
        {
            var v = SpeechSynthesizer.AllVoices.FirstOrDefault(x => x.DisplayName == voiceName);
            if (v != null) synth.Voice = v;
        }
        using var stream = await synth.SynthesizeTextToStreamAsync(text).AsTask().ConfigureAwait(false);
        using var ms = new MemoryStream();
        using (var s = stream.AsStreamForRead()) await s.CopyToAsync(ms).ConfigureAwait(false);
        return ms.ToArray();
    }
}
