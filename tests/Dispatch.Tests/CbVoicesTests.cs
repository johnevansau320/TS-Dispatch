using Dispatch.Core.Cb;

namespace Dispatch.Tests;

public class CbVoicesTests
{
    static readonly string[] All =
    {
        "Voicebox: GPS Eric", "Voicebox: GPS Adam", "Voicebox: GPS Michael", "Voicebox: GPS Fenrir", "Voicebox: GPS Onyx",
        "Microsoft David Desktop", "Microsoft Zira Desktop",
    };

    [Fact]
    public void ExcludesDispatcherVoices()
    {
        var v = new CbVoices(All, new[] { "Voicebox: GPS Onyx", "Voicebox: GPS Eric" });
        Assert.DoesNotContain("Voicebox: GPS Onyx", v.Pool);
        Assert.DoesNotContain("Voicebox: GPS Eric", v.Pool);
        Assert.Equal(new[] { "Voicebox: GPS Adam", "Voicebox: GPS Michael", "Voicebox: GPS Fenrir" }, v.Pool);
    }

    [Fact]
    public void SameHandleKeepsItsVoice()
    {
        var v = new CbVoices(All, Array.Empty<string>());
        var a = v.For("Night Owl");
        v.For("Dusty"); v.For("Bandit");
        Assert.Equal(a, v.For("night owl"));
    }

    [Fact]
    public void ThreeHandlesGetThreeVoices()
    {
        var v = new CbVoices(All, Array.Empty<string>());
        Assert.Equal(3, new[] { v.For("A"), v.For("B"), v.For("C") }.Distinct().Count());
    }

    [Fact]
    public void FourthHandleSharesTheLeastUsed()
    {
        var v = new CbVoices(new[] { "Voicebox: A", "Voicebox: B", "Voicebox: C" }, Array.Empty<string>());
        v.For("1"); v.For("2"); v.For("3");
        Assert.Equal("Voicebox: A", v.For("4"));
        Assert.Equal("Voicebox: B", v.For("5"));
    }

    [Fact]
    public void WindowsVoicesOnlyWhenVoiceboxPoolSmall()
    {
        Assert.DoesNotContain("Microsoft David Desktop", new CbVoices(All, Array.Empty<string>()).Pool);
        var small = new CbVoices(new[] { "Voicebox: A", "Microsoft David Desktop", "Microsoft Zira Desktop", "Microsoft Hazel Desktop" },
            new[] { "Microsoft Zira Desktop" });
        Assert.Equal(new[] { "Voicebox: A", "Microsoft David Desktop", "Microsoft Hazel Desktop" }, small.Pool);
    }

    [Fact]
    public void EmptyPool_UsesDefaultVoice()
    {
        var v = new CbVoices(Array.Empty<string>(), Array.Empty<string>());
        Assert.Equal("", v.For("Anyone"));
    }

    [Fact]
    public void DefaultVoice_IsExcluded_WhenADispatcherUsesIt()
    {
        var v = new CbVoices(new[] { "Microsoft David", "Microsoft Zira", "Microsoft Mark" }, new[] { "" }, defaultVoice: "Microsoft David");
        Assert.Equal(new[] { "Microsoft Zira", "Microsoft Mark" }, v.Pool);
    }

    [Fact]
    public void DefaultVoice_IsKept_WhenNoDispatcherUsesIt()
    {
        var v = new CbVoices(new[] { "Microsoft David", "Microsoft Zira" }, new[] { "Microsoft Zira" }, defaultVoice: "Microsoft David");
        Assert.Equal(new[] { "Microsoft David" }, v.Pool);
    }
}
