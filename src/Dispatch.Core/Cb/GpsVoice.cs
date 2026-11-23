using System.Text.Json;

namespace Dispatch.Core.Cb;

/// <summary>The voice the ETS2-ATS GPS app speaks with (read-only, from its settings), so CB drivers never sound like the GPS.</summary>
public static class GpsVoice
{
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ETS2-GPS", "windows_app.json");

    /// <summary>The GPS app's "VoiceName" ("" = Windows default voice), or null when its settings are missing or unreadable.</summary>
    public static string? Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path).TrimStart('﻿'));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("VoiceName", out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;
        }
        catch (Exception) { return null; }
    }
}
