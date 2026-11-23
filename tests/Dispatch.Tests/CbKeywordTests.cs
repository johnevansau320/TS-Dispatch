using Dispatch.Core.Cb;

namespace Dispatch.Tests;

public class CbKeywordTests
{
    [Theory]
    [InlineData("Radio, anybody got a twenty on the scales?", "anybody got a twenty on the scales?")]
    [InlineData("radio check", "check")]
    [InlineData("Radio.", "")]
    [InlineData("Radio, radio, you copy?", "you copy?")]
    [InlineData("Breaker, breaker one-nine, eastbound?", "eastbound?")]
    [InlineData("Uh, breaker 19 how's it look", "how's it look")]
    [InlineData("BREAKER", "")]
    [InlineData(" ...Radio: hello there.", "hello there.")]
    [InlineData("Okay radio, anyone awake?", "anyone awake?")]
    [InlineData("Breaker one nine for a westbound report", "for a westbound report")]
    public void GoesToCb(string heard, string rest)
    {
        Assert.True(CbKeyword.TrySplit(heard, out var r));
        Assert.Equal(rest, r);
    }

    [Theory]
    [InlineData("Can you radio the depot?")]
    [InlineData("Radiohead is on")]
    [InlineData("Breakers ahead")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Dispatch, radio check")]
    [InlineData("So, radio the depot and tell them I'm late")]
    public void StaysWithDispatcher(string heard)
    {
        Assert.False(CbKeyword.TrySplit(heard, out var r));
        Assert.Equal("", r);
    }
}
