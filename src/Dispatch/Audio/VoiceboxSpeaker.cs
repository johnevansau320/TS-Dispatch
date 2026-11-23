using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Dispatch.Audio;

/// <summary>Speech from the Voicebox app running on this PC (local API, port 17493).</summary>
public sealed class VoiceboxSpeaker
{
    public const string Prefix = "Voicebox: ";
    const string Url = "http://127.0.0.1:17493";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static async Task<IReadOnlyList<string>> ProfileNamesAsync(int timeoutMs, CancellationToken ct = default)
    {
        var list = new List<string>();
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            var json = await Http.GetStringAsync(Url + "/profiles", cts.Token).ConfigureAwait(false);
            foreach (var p in JsonDocument.Parse(json).RootElement.EnumerateArray())
                if (p.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name) list.Add(name);
        }
        catch (Exception) { /* Voicebox is not running */ }
        return list;
    }

    /// <summary>WAV bytes for the text, or null when Voicebox does not answer within the time allowed (or the profile is unknown).</summary>
    public async Task<byte[]?> SynthesizeAsync(string profileName, string text, int timeoutMs, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            string? id = null, engine = null;
            var json = await Http.GetStringAsync(Url + "/profiles", cts.Token).ConfigureAwait(false);
            foreach (var p in JsonDocument.Parse(json).RootElement.EnumerateArray())
                if (p.TryGetProperty("name", out var n) && n.GetString() == profileName)
                {
                    engine = p.TryGetProperty("default_engine", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
                    id = p.GetProperty("id").GetString();
                    break;
                }
            if (id == null) return null;
            var body = JsonSerializer.Serialize(new Dictionary<string, object?> { ["profile_id"] = id, ["text"] = text, ["engine"] = engine ?? "kokoro" });
            using var res = await Http.PostAsync(Url + "/generate/stream", new StringContent(body, Encoding.UTF8, "application/json"), cts.Token).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) return null;
            var wav = await res.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);
            return wav.Length < 100 ? null : wav;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return null; }
    }
}
