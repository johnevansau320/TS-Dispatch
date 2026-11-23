using Dispatch.Core.Session;

namespace Dispatch.Tests;

public class HostSlotTests
{
    sealed class Host { }

    [Fact]
    public void SecondApply_IsRefusedUntilTheFirstEnds()
    {
        var slot = new HostSlot<Host>();
        Assert.True(slot.TryBeginApply());
        Assert.False(slot.TryBeginApply());
        slot.EndApply();
        Assert.True(slot.TryBeginApply());
    }

    [Fact]
    public void Rebuild_KeepsTheOldHostUntilRetired_AndNeverRunsTwo()
    {
        var slot = new HostSlot<Host>();
        var a = new Host();
        slot.Start(a);
        Assert.Throws<InvalidOperationException>(() => slot.Start(new Host()));

        Assert.Same(a, slot.Retire());
        Assert.Null(slot.Current);
        Assert.Same(a, Assert.Single(slot.Retiring));

        var b = new Host();
        slot.Start(b);
        slot.Retired(a);
        Assert.Empty(slot.Retiring);
        Assert.Same(b, slot.Current);
    }

    [Fact]
    public void CloseDuringRebuild_TakesTheRetiringHostToo()
    {
        var slot = new HostSlot<Host>();
        var a = new Host();
        slot.Start(a);
        slot.TryBeginApply();
        slot.Retire();                    // apply is now awaiting a's shutdown

        var all = slot.TakeAll();         // the window closes
        Assert.Same(a, Assert.Single(all));
        Assert.Null(slot.Current);
        Assert.Empty(slot.Retiring);
        slot.Retired(a);                  // the apply finishing later is harmless
    }

    [Fact]
    public void TakeAll_ReturnsRetiringThenCurrent()
    {
        var slot = new HostSlot<Host>();
        Host a = new(), b = new();
        slot.Start(a);
        slot.Retire();
        slot.Start(b);
        Assert.Equal(new[] { a, b }, slot.TakeAll());
    }
}
