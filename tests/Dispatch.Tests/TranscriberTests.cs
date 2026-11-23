using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using Dispatch.Audio;
using Dispatch.Speech;

namespace Dispatch.Tests;

public sealed class WhisperModelFactAttribute : FactAttribute
{
    public static string? ModelFile()
    {
        var env = Environment.GetEnvironmentVariable("DISPATCH_TEST_WHISPER_MODEL");
        var path = string.IsNullOrWhiteSpace(env) ? ModelDownloader.ModelPath : env;
        return File.Exists(path) ? path : null;
    }

    public WhisperModelFactAttribute()
    {
        if (ModelFile() == null)
            Skip = "Whisper model not present (set DISPATCH_TEST_WHISPER_MODEL or download ggml-base.en.bin); not downloaded automatically.";
    }
}

public class TranscriberTests
{
    [Fact]
    public void Mic_UnknownDevice_SetsProblem()
    {
        using var mic = new MicRecorder("No Such Microphone 12345");
        Assert.NotNull(mic.Problem);
        mic.Start();
        var samples = mic.Stop();
        Assert.Empty(samples);
        Assert.NotNull(mic.Problem);
    }

    [Fact]
    public void Mic_EmptyName_UsesWindowsDefaultDevice()
    {
        Assert.Equal(-1, MicRecorder.DefaultDevice);
        using var mic = new MicRecorder("");
        Assert.Equal(MicRecorder.DefaultDevice, mic.DeviceNumber);   // WAVE_MAPPER, not device 0
    }

    [Theory]
    [InlineData("[BLANK_AUDIO]", "")]
    [InlineData(" Hello  there. ", "Hello there.")]
    [InlineData("(music)", "")]
    [InlineData("[ Silence ]", "")]
    [InlineData("", "")]
    public void Clean_StripsMarkersAndWhitespace(string raw, string expected)
        => Assert.Equal(expected, WhisperTranscriber.Clean(raw));

    [Fact]
    public async Task TooShortAudio_ReturnsEmptyWithoutModel()
    {
        using var t = new WhisperTranscriber(Path.Combine(Path.GetTempPath(), "missing-model.bin"));
        Assert.False(t.Ready);
        Assert.Equal("", await t.TranscribeAsync(Array.Empty<float>(), CancellationToken.None));
        Assert.Equal("", await t.TranscribeAsync(new float[1000], CancellationToken.None));
    }

    [WhisperModelFact]
    public async Task Whisper_RecognisesSynthesisedPhrase()
    {
        using var t = new WhisperTranscriber(WhisperModelFactAttribute.ModelFile()!);
        var text = await t.TranscribeAsync(Synthesise("How far to the delivery"), CancellationToken.None);
        Assert.True(t.LastError == null, t.LastError?.ToString());
        Assert.Contains("far", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("delivery", text, StringComparison.OrdinalIgnoreCase);
    }

    static float[] Synthesise(string phrase)
    {
        using var ms = new MemoryStream();
        using (var synth = new SpeechSynthesizer())
        {
            synth.SetOutputToAudioStream(ms, new SpeechAudioFormatInfo(16000, AudioBitsPerSample.Sixteen, AudioChannel.Mono));
            synth.Speak(phrase);
        }
        var bytes = ms.ToArray();
        var f = new float[bytes.Length / 2];
        for (int i = 0; i < f.Length; i++) f[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
        return f;
    }
}

public class TranscriberGuardTests
{
    [Fact]
    public async Task TruncatedModel_NotReady_ProblemMentionsModel_ReturnsEmpty()
    {
        var path = Path.Combine(Path.GetTempPath(), "truncated-" + Guid.NewGuid().ToString("N") + ".bin");
        File.WriteAllBytes(path, new byte[1024]);
        try
        {
            using var t = new WhisperTranscriber(path);
            Assert.False(t.Ready);
            Assert.Contains("model", t.Problem, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("", await t.TranscribeAsync(new float[16000], CancellationToken.None));
            Assert.NotNull(t.LastError);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void CheckNative_NoLibrary_ReportsProblem()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nonative-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { Assert.NotNull(WhisperTranscriber.CheckNative(dir)); }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void CheckNative_PathTooLong_ReportsShorterFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "lp-" + Guid.NewGuid().ToString("N"));
        var dir = Path.Combine(root, new string('a', 100), new string('b', 100), new string('c', 40));
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "whisper.dll"), new byte[8]);
            var p = WhisperTranscriber.CheckNative(dir);
            Assert.NotNull(p);
            Assert.Contains("shorter folder", p);
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    [Fact]
    public void CheckNative_RealRuntimeInTestOutput_Loads()
        => Assert.Null(WhisperTranscriber.CheckNative(AppContext.BaseDirectory));
}
