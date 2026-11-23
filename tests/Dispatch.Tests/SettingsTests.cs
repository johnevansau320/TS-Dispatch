using Dispatch.Core.Settings;

namespace Dispatch.Tests;

[Collection("Settings")]
public class SettingsTests
{
    [Fact]
    public void Defaults_AreFromSpec()
    {
        var s = new AppSettings();
        Assert.Equal(ChatLevel.Normal, s.Level);
        Assert.Equal("claude-haiku-5-5", s.Model);
        Assert.Equal("127.0.0.1:31377", s.TelemetryHost);
        Assert.True(s.RadioEffect);
        Assert.Equal("Mike", s.AtsDispatcher.Name);
        Assert.Equal("Sarah", s.Ets2Dispatcher.Name);
        Assert.True(double.IsNaN(s.Left));
    }

    [Theory]
    [InlineData(80, 31379)]
    [InlineData(70000, 31379)]
    [InlineData(31400, 31400)]
    public void TabletPortClamped(int input, int expected)
    {
        var s = new AppSettings { TabletPort = input }.Normalized();
        Assert.Equal(expected, s.TabletPort);
        Assert.True(new AppSettings().TabletServer);
    }

    [Fact]
    public void SaveLoad_RoundTrips()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json");
        AppSettings.PathOverride = path;
        try
        {
            var s = new AppSettings { DriverName = "Mark", Level = ChatLevel.Busy, Left = 12.5 };
            s.Save();
            var l = AppSettings.Load();
            Assert.Equal("Mark", l.DriverName);
            Assert.Equal(ChatLevel.Busy, l.Level);
            Assert.Equal(12.5, l.Left);
            Assert.Equal("Mike", l.AtsDispatcher.Name);
        }
        finally
        {
            AppSettings.PathOverride = null;
            try { Directory.Delete(Path.GetDirectoryName(path)!, true); } catch { }
        }
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, "{not json");
        AppSettings.PathOverride = path;
        try
        {
            var l = AppSettings.Load();
            Assert.Equal("claude-haiku-5-5", l.Model);
            Assert.Equal("", l.DriverName);
        }
        finally
        {
            AppSettings.PathOverride = null;
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_NullsInFile_BecomeDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, """
            { "DriverName": null, "AtsDispatcher": null, "Ets2Dispatcher": { "Name": "Jo", "Region": null, "Manner": null, "Voice": null },
              "PttBinding": null, "Microphone": null, "TelemetryHost": null, "ApiKeyProtected": null, "Model": null, "Units": null }
            """);
        AppSettings.PathOverride = path;
        try
        {
            var l = AppSettings.Load();
            Assert.Equal("", l.DriverName);
            Assert.Equal("Mike", l.AtsDispatcher.Name);
            Assert.Equal("Jo", l.Ets2Dispatcher.Name);
            Assert.Equal("Midlands Depot", l.Ets2Dispatcher.Region);
            Assert.Equal("friendly", l.Ets2Dispatcher.Manner);
            Assert.Equal("", l.Ets2Dispatcher.Voice);
            Assert.Equal("", l.PttBinding);
            Assert.Equal("", l.Microphone);
            Assert.Equal("127.0.0.1:31377", l.TelemetryHost);
            Assert.Equal("", l.ApiKeyProtected);
            Assert.Equal("claude-haiku-5-5", l.Model);
            Assert.Equal("game", l.Units);
        }
        finally
        {
            AppSettings.PathOverride = null;
            File.Delete(path);
        }
    }

    [Fact]
    public void Clone_IsIndependent()
    {
        var s = new AppSettings { DriverName = "Mark" };
        var c = s.Clone();
        c.DriverName = "Other";
        c.AtsDispatcher.Name = "Bob";
        Assert.Equal("Mark", s.DriverName);
        Assert.Equal("Mike", s.AtsDispatcher.Name);
    }

    [Fact]
    public void ApiKey_RoundTrips_AndIsNotPlainText()
    {
        var p = ApiKeyStore.Protect("sk-ant-test");
        Assert.DoesNotContain("sk-ant", p);
        Assert.Equal("sk-ant-test", ApiKeyStore.Unprotect(p));
        Assert.Null(ApiKeyStore.Unprotect("garbage"));
    }
}

public class CbSettingsTests
{
    [Fact]
    public void Defaults()
    {
        var s = new AppSettings();
        Assert.True(s.CbEnabled);
        Assert.Equal(ChatLevel.Normal, s.CbLevel);
        Assert.Equal(70, s.CbVolume);
    }

    [Theory]
    [InlineData(150, 100)]
    [InlineData(-5, 0)]
    [InlineData(40, 40)]
    public void Normalized_ClampsVolume(int given, int expected) =>
        Assert.Equal(expected, new AppSettings { CbVolume = given }.Normalized().CbVolume);

    [Fact]
    public void Clone_CopiesCbSettings()
    {
        var c = new AppSettings { CbEnabled = false, CbLevel = ChatLevel.Busy, CbVolume = 33 }.Clone();
        Assert.False(c.CbEnabled);
        Assert.Equal(ChatLevel.Busy, c.CbLevel);
        Assert.Equal(33, c.CbVolume);
    }
}
