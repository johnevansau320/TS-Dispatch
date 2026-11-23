using System.IO;
using Whisper.net.Ggml;

namespace Dispatch.Speech;

/// <summary>Fetches the Whisper base.en model. Only call DownloadAsync after the owner agrees to the ~150 MB download.</summary>
public static class ModelDownloader
{
    const double ApproxBytes = 147_951_465; // ggml-base.en.bin, for progress only

    static string? _override;

    /// <summary>Test hook: redirect the model path (null restores the default).</summary>
    public static void OverridePath(string? path) => _override = path;

    public static string ModelPath => _override ?? Path.Combine(
        Dispatch.Core.Settings.AppSettings.Dir, "models", "ggml-base.en.bin");

    public static bool Present => File.Exists(ModelPath);

    public static async Task DownloadAsync(IProgress<double> p, CancellationToken ct)
    {
        var target = ModelPath;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var part = target + ".part";
        try
        {
            using (var src = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(GgmlType.BaseEn, cancellationToken: ct))
            using (var dst = File.Create(part))
            {
                var buf = new byte[81920];
                long total = 0; int n;
                while ((n = await src.ReadAsync(buf, 0, buf.Length, ct)) > 0)
                {
                    await dst.WriteAsync(buf, 0, n, ct);
                    total += n;
                    p.Report(Math.Min(1.0, total / ApproxBytes));
                }
            }
            if (new FileInfo(part).Length < WhisperTranscriber.MinModelBytes)
                throw new IOException("The downloaded speech model is incomplete.");
            File.Move(part, target, overwrite: true);
            p.Report(1.0);
        }
        catch
        {
            try { File.Delete(part); } catch (IOException) { }
            throw;
        }
    }
}
