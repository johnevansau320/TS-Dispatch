using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dispatch.Core.Settings;

public enum ChatLevel { Quiet, Normal, Busy }

public sealed class PersonaSettings
{
    public string Name { get; set; } = "";
    public string Region { get; set; } = "";
    /// <summary>"friendly" | "gruff" | "by-the-book".</summary>
    public string Manner { get; set; } = "friendly";
    /// <summary>"" = default, "Voicebox: X", or a Windows voice name.</summary>
    public string Voice { get; set; } = "";
}

public sealed class AppSettings
{
    public string DriverName { get; set; } = "";
    public PersonaSettings AtsDispatcher { get; set; } = new() { Name = "Mike", Region = "West Coast Operations", Manner = "friendly" };
    public PersonaSettings Ets2Dispatcher { get; set; } = new() { Name = "Sarah", Region = "Midlands Depot", Manner = "friendly" };
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ChatLevel Level { get; set; } = ChatLevel.Normal;
    public string PttBinding { get; set; } = "";
    /// <summary>CB radio chatter (separate from the dispatcher's level); volume 0-100 % applies to CB lines only.</summary>
    public bool CbEnabled { get; set; } = true;
    public ChatLevel CbLevel { get; set; } = ChatLevel.Normal;
    public int CbVolume { get; set; } = 70;
    public string Microphone { get; set; } = "";
    public bool RadioEffect { get; set; } = true;
    public string TelemetryHost { get; set; } = "127.0.0.1:31377";
    public string ApiKeyProtected { get; set; } = "";
    public string Model { get; set; } = "claude-haiku-5-5";
    /// <summary>"game" | "metric" | "imperial".</summary>
    public string Units { get; set; } = "game";
    public bool CheckUpdates { get; set; } = true;
    /// <summary>Serve the read-only tablet mirror (/state) on the LAN.</summary>
    public bool TabletServer { get; set; } = true;
    public int TabletPort { get; set; } = 31379;
    /// <summary>UTC ticks of the last automatic update check (0 = never).</summary>
    public long LastUpdateCheckUtc { get; set; }
    /// <summary>NaN = window not yet placed.</summary>
    public double Left { get; set; } = double.NaN;
    public double Top { get; set; } = double.NaN;
    public double Width { get; set; } = 900;
    public double Height { get; set; } = 420;

    public static string Dir { get; } = ResolveDir(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    /// <summary>The data folder under <paramref name="root"/>: "TS-Dispatch". Before the rename it was "ETS2-ATS-Dispatch";
    /// that folder is moved across once, so settings (and the saved API key), the radio log and the speech model carry over.
    /// If the move fails (a file in use), the old folder keeps being used and the move is tried again next start.</summary>
    public static string ResolveDir(string root)
    {
        var dir = Path.Combine(root, "TS-Dispatch");
        var old = Path.Combine(root, "ETS2-ATS-Dispatch");
        if (!Directory.Exists(dir) && Directory.Exists(old))
        {
            try { Directory.Move(old, dir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return old; }
        }
        return dir;
    }

    public static string? PathOverride { get; set; }

    private static string FilePath => PathOverride ?? Path.Combine(Dir, "settings.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static AppSettings Load()
    {
        try
        {
            var path = FilePath;
            if (!File.Exists(path)) return new AppSettings();
            return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings()).Normalized();
        }
        catch (Exception)
        {
            return new AppSettings();
        }
    }

    /// <summary>Replaces nulls (a hand-edited or older file) with the defaults.</summary>
    public AppSettings Normalized()
    {
        var d = new AppSettings();
        DriverName ??= d.DriverName;
        AtsDispatcher = Fix(AtsDispatcher, d.AtsDispatcher);
        Ets2Dispatcher = Fix(Ets2Dispatcher, d.Ets2Dispatcher);
        PttBinding ??= d.PttBinding;
        Microphone ??= d.Microphone;
        TelemetryHost = string.IsNullOrWhiteSpace(TelemetryHost) ? d.TelemetryHost : TelemetryHost;
        ApiKeyProtected ??= d.ApiKeyProtected;
        Model = string.IsNullOrWhiteSpace(Model) ? d.Model : Model;
        Units = string.IsNullOrWhiteSpace(Units) ? d.Units : Units;
        if (TabletPort < 1024 || TabletPort > 65535) TabletPort = d.TabletPort;
        CbVolume = Math.Clamp(CbVolume, 0, 100);
        return this;

        static PersonaSettings Fix(PersonaSettings? p, PersonaSettings def)
        {
            if (p == null) return def;
            p.Name ??= def.Name;
            p.Region ??= def.Region;
            p.Manner = string.IsNullOrWhiteSpace(p.Manner) ? def.Manner : p.Manner;
            p.Voice ??= def.Voice;
            return p;
        }
    }

    /// <summary>A deep copy (for editing in the settings window).</summary>
    public AppSettings Clone() =>
        (JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, Options), Options) ?? new AppSettings()).Normalized();

    public void Save()
    {
        var path = FilePath;
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
        if (File.Exists(path)) File.Replace(tmp, path, null);
        else File.Move(tmp, path);
    }
}
