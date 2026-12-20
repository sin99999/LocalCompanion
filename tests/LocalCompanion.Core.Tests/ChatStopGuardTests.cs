using LocalCompanion.Services;

namespace LocalCompanion.Core.Tests;

public sealed class ChatStopGuardTests
{
    [Theory]
    [InlineData(ChatStopReason.ButtonClick, 0, true)]
    [InlineData(ChatStopReason.ButtonClick, 190, true)]
    [InlineData(ChatStopReason.ButtonClick, 599, true)]
    [InlineData(ChatStopReason.ButtonClick, 600, false)]
    [InlineData(ChatStopReason.ButtonClick, 1500, false)]
    [InlineData(ChatStopReason.EscapeKey, 0, true)]
    [InlineData(ChatStopReason.EscapeKey, 250, true)]
    [InlineData(ChatStopReason.EscapeKey, 599, true)]
    [InlineData(ChatStopReason.EscapeKey, 600, false)]
    public void ShouldIgnoreAccidentalStop_AppliesGraceOnlyToInteractiveReasons(
        ChatStopReason reason,
        long elapsedMs,
        bool expected)
    {
        const long started = 10_000;
        var actual = ChatStopGuard.ShouldIgnoreAccidentalStop(reason, started, started + elapsedMs);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(ChatStopReason.WindowClosing, 0)]
    [InlineData(ChatStopReason.WindowClosing, 100)]
    [InlineData(ChatStopReason.NewSend, 0)]
    [InlineData(ChatStopReason.NewSend, 100)]
    public void ShouldIgnoreAccidentalStop_NeverBlocksLifecycleOrNewSend(
        ChatStopReason reason,
        long elapsedMs)
    {
        const long started = 10_000;
        Assert.False(ChatStopGuard.ShouldIgnoreAccidentalStop(reason, started, started + elapsedMs));
    }

    [Fact]
    public void ShouldIgnoreAccidentalStop_DoesNotIgnoreWhenStartTickUnsetOrClockRewound()
    {
        Assert.False(ChatStopGuard.ShouldIgnoreAccidentalStop(ChatStopReason.ButtonClick, 0, 100));
        Assert.False(ChatStopGuard.ShouldIgnoreAccidentalStop(ChatStopReason.ButtonClick, 10_000, 9_999));
    }
}
