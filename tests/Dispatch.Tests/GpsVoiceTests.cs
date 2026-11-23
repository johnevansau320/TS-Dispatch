using Dispatch.Core.Cb;

namespace Dispatch.Tests;

public class GpsVoiceTests : IDisposable
{
    readonly string _file = Path.Combine(Path.GetTempPath(), "gpsvoice-" + Guid.NewGuid().ToString("N") + ".json");
    public void Dispose() { try { File.Delete(_file); } catch { } }

    [Fact]
    public void ReadsTheGpsAppsVoice()
    {
        File.WriteAllText(_file, "﻿{\"VoiceOn\":true,\"VoiceName\":\"Voicebox: GPS Onyx\",\"VoiceRate\":0}");
        Assert.Equal("Voicebox: GPS Onyx", GpsVoice.Read(_file));
    }

    [Theory]
    [InlineData(null)]                         // no GPS app settings
    [InlineData("not json")]
    [InlineData("{\"VoiceOn\":true}")]
    [InlineData("{\"VoiceName\":42}")]
    public void MissingOrBroken_GivesNull(string? content)
    {
        if (content != null) File.WriteAllText(_file, content);
        Assert.Null(GpsVoice.Read(_file));
    }

    [Fact]
    public void GpsDefaultVoice_ResolvesLikeTheDispatchers()
    {
        File.WriteAllText(_file, "{\"VoiceName\":\"\"}");
        var v = new CbVoices(new[] { "Microsoft David", "Microsoft Zira", "Microsoft Mark" },
            new[] { "Microsoft Zira", GpsVoice.Read(_file) ?? "x" }, defaultVoice: "Microsoft David");
        Assert.Equal(new[] { "Microsoft Mark" }, v.Pool);
    }
}
