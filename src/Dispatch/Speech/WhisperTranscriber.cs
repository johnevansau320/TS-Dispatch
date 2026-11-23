using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Dispatch.Core.Session;
using Whisper.net;

namespace Dispatch.Speech;

public sealed class WhisperTranscriber : ITranscriber, IDisposable
{
    const int SampleRate = 16000;
    const int MinSamples = (int)(0.3 * SampleRate);

    static readonly Regex Markers = new(@"\[[^\]]*\]|\([^)]*\)", RegexOptions.Compiled);
    static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    readonly string _modelPath;
    readonly object _lock = new();
    WhisperFactory? _factory;
    bool _disposed;

    public WhisperTranscriber(string modelPath) { _modelPath = modelPath; }

    /// <summary>The latest exception swallowed by TranscribeAsync (cleared by the next successful transcription).</summary>
    public Exception? LastError { get; private set; }

    public const long MinModelBytes = 100_000_000;
    const string PathProblem = "The speech engine could not load. Move the app to a shorter folder, e.g. C:\\Games\\Dispatch.";
    const string ModelProblem = "The speech model file is damaged. Download it again in Settings.";
    const string EngineProblem = "The speech engine could not load. Reinstall the app or check that the Microsoft Visual C++ runtime is installed.";

    static readonly Lazy<string?> NativeProblem = new(() => CheckNative(AppContext.BaseDirectory));

    /// <summary>Why speech to text cannot work right now, or else its latest failure (null when fine).</summary>
    public string? Problem
    {
        get
        {
            var setup = SetupProblem;
            if (setup != null) return setup;
            var last = LastError;
            return last == null ? null : "Speech to text failed: " + last.Message;
        }
    }

    /// <summary>Why speech to text cannot work at all (model missing or damaged, engine not loadable).</summary>
    string? SetupProblem
    {
        get
        {
            if (!File.Exists(_modelPath)) return "The speech model is not downloaded yet.";
            long len; try { len = new FileInfo(_modelPath).Length; } catch (IOException) { return ModelProblem; }
            if (len < MinModelBytes) return ModelProblem;
            return NativeProblem.Value;
        }
    }

    public bool Ready => SetupProblem == null;

    /// <summary>One-time check that the Whisper native library can be loaded; a failed native load would abort the process.</summary>
    public static string? CheckNative(string baseDir)
    {
        try
        {
            var rid = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture switch
            {
                System.Runtime.InteropServices.Architecture.Arm64 => "win-arm64",
                System.Runtime.InteropServices.Architecture.X86 => "win-x86",
                _ => "win-x64"
            };
            string? dir = null;
            foreach (var d in new[] { baseDir, Path.Combine(baseDir, "runtimes", rid) })
                if (File.Exists(Path.Combine(d, "whisper.dll"))) { dir = d; break; }
            if (dir == null) return EngineProblem;
            // Dependencies first, so a missing one is caught here rather than inside native code.
            foreach (var name in new[] { "ggml-base-whisper.dll", "ggml-cpu-whisper.dll", "ggml-whisper.dll", "whisper.dll" })
            {
                var full = Path.Combine(dir, name);
                if (!File.Exists(full)) continue;
                if (Path.GetFullPath(full).Length >= 260) return PathProblem;
                // Handles are deliberately never freed: ggml installs a terminate handler on load and crashes if unloaded and reloaded.
                if (!System.Runtime.InteropServices.NativeLibrary.TryLoad(full, out _)) return EngineProblem;
                }
            return null;
        }
        catch (Exception) { return EngineProblem; }
    }

    WhisperFactory Factory()
    {
        lock (_lock)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(WhisperTranscriber));
            var problem = SetupProblem;
            if (problem != null) throw new InvalidOperationException(problem);
            return _factory ??= WhisperFactory.FromPath(_modelPath);
        }
    }

    public async Task<string> TranscribeAsync(float[] samples16kMono, CancellationToken ct)
    {
        if (samples16kMono == null || samples16kMono.Length < MinSamples) return "";
        try
        {
            var factory = Factory();
            await using var processor = factory.CreateBuilder().WithLanguage("en").Build();
            var sb = new StringBuilder();
            await foreach (var seg in processor.ProcessAsync(samples16kMono, ct))
            {
                var t = Clean(seg.Text);
                if (t.Length > 0) { if (sb.Length > 0) sb.Append(' '); sb.Append(t); }
            }
            LastError = null;
            return sb.ToString();
        }
        catch (Exception ex)
        {
            LastError = ex;
            return "";
        }
    }

    /// <summary>Drops [..] and (..) non-speech markers, collapses whitespace and trims.</summary>
    public static string Clean(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        return Spaces.Replace(Markers.Replace(raw, " "), " ").Trim();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            _factory?.Dispose();
            _factory = null;
        }
    }
}
