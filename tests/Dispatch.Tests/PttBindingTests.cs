using Dispatch.Input;

namespace Dispatch.Tests;

public class PttBindingTests
{
    [Fact]
    public void Parse_Hid_RoundTrips()
    {
        var b = PttBinding.Parse("hid:41:346E:0006:MOZA R12 Base");
        Assert.NotNull(b);
        Assert.Equal("hid", b!.Kind);
        Assert.Equal(41, b.Button);
        Assert.Equal("346E:0006", b.DeviceId);
        Assert.Equal("MOZA R12 Base", b.DeviceName);
        Assert.Equal("hid:41:346E:0006:MOZA R12 Base", b.Serialize());
        Assert.Equal(b, PttBinding.Parse(b.Serialize()));
    }

    [Fact]
    public void Parse_Hid_NameMayContainColons_AndHexIsUpperCased()
    {
        var b = PttBinding.Parse("hid:7:ddfd:6012:Pad: left");
        Assert.NotNull(b);
        Assert.Equal("DDFD:6012", b!.DeviceId);
        Assert.Equal("Pad: left", b.DeviceName);
        Assert.Equal("hid:7:DDFD:6012:Pad: left", b.Serialize());
    }

    [Fact]
    public void Parse_Key_RoundTrips()
    {
        var b = PttBinding.Parse("key:120");
        Assert.NotNull(b);
        Assert.Equal("key", b!.Kind);
        Assert.Equal(120, b.Button);
        Assert.Equal("key:120", b.Serialize());
        Assert.Equal(b, PttBinding.Parse(b.Serialize()));
        Assert.False(string.IsNullOrWhiteSpace(b.Describe()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("garbage")]
    [InlineData("key:")]
    [InlineData("key:abc")]
    [InlineData("key:0")]
    [InlineData("key:256")]
    [InlineData("key:-5")]
    [InlineData("hid:41:346E:0006")]
    [InlineData("hid:0:346E:0006:MOZA R12 Base")]
    [InlineData("hid:x:346E:0006:MOZA R12 Base")]
    [InlineData("hid:41:346:0006:MOZA R12 Base")]
    [InlineData("hid:41:ZZZZ:0006:MOZA R12 Base")]
    [InlineData("hid:41:346E:00G6:MOZA R12 Base")]
    [InlineData("joy:20:346E:0006:MOZA R12 Base")]
    public void Parse_Garbage_IsNull(string? s)
    {
        Assert.Null(PttBinding.Parse(s));
    }

    [Fact]
    public void Describe_UsesDeviceName()
    {
        Assert.Equal("MOZA R12 Base button 41", PttBinding.Parse("hid:41:346E:0006:MOZA R12 Base")!.Describe());
        Assert.Equal("SIMSONN Pro X Ultra button 3", new PttBinding("hid", 3, "DDFD:6012", "SIMSONN Pro X Ultra").Describe());
    }

    [Fact]
    public void Describe_HidWithoutName_UsesGenericName()
    {
        Assert.Equal("Game controller button 5", PttBinding.Parse("hid:5:346E:0024:")!.Describe());
    }
}
