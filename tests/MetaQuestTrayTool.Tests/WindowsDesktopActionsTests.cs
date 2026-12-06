#nullable enable
using MetaQuestTrayTool.Overlay;
using System.Windows;

namespace MetaQuestTrayTool.Tests;

public sealed class WindowsDesktopActionsTests
{
    [Fact]
    public void CapturedPixelsMapToThePhysicalExtendedFrameOnNegativeCoordinates()
    {
        var frame = new WindowsDesktopActions.ScreenRect(-1920, -150, -1120, 450);
        Assert.True(WindowsDesktopActions.TryMapPoint(frame, 0, 0, 800, 600, out var topLeft));
        Assert.Equal(new Point(-1920, -150), topLeft);
        Assert.True(WindowsDesktopActions.TryMapPoint(frame, 799, 599, 800, 600, out var bottomRight));
        Assert.Equal(new Point(-1121, 449), bottomRight);
    }

    [Theory]
    [InlineData(800, 0, 800, 600)]
    [InlineData(-1, 0, 800, 600)]
    [InlineData(0, -1, 800, 600)]
    [InlineData(0, 600, 800, 600)]
    [InlineData(50, 50, 799, 600)]
    [InlineData(50, 50, 800, 599)]
    [InlineData(50, 50, 400, 300)]
    public void StaleFrameSizesAndOutOfFramePointsAreRefused(int x, int y, int width, int height)
    {
        var frame = new WindowsDesktopActions.ScreenRect(0, 0, 800, 600);
        Assert.False(WindowsDesktopActions.TryMapPoint(frame, x, y, width, height, out _));
    }

    [Fact]
    public void KeyboardTextIsSingleLineAndBounded()
    {
        Assert.True(WindowsDesktopActions.IsAllowedText("フィールド 🎮"));
        Assert.True(WindowsDesktopActions.IsAllowedText(new string('x', WindowsDesktopActions.MaxTextLength)));
        Assert.False(WindowsDesktopActions.IsAllowedText(new string('x', WindowsDesktopActions.MaxTextLength + 1)));
        Assert.False(WindowsDesktopActions.IsAllowedText("entry\n"));
        Assert.False(WindowsDesktopActions.IsAllowedText("entry\0"));
        Assert.False(WindowsDesktopActions.IsAllowedText("entry\t"));
        Assert.False(WindowsDesktopActions.IsAllowedText(null));
        Assert.False(WindowsDesktopActions.IsAllowedText(string.Empty));
    }

    [Fact]
    public void CancelledOrInvalidActionsReturnWithoutLookingUpWindows()
    {
        var provider = new WindowsDesktopActions();
        Assert.False(provider.Execute(default, new(DesktopActionKind.Invoke, 0, 0, 1, 1), default));
        Assert.False(provider.Execute(new(1, 1, 1, 1), new(DesktopActionKind.Invoke, 0, 0, 1, 1), new(true)));
        Assert.False(provider.Execute(new(1, 1, 1, 1), new(DesktopActionKind.ReplaceText, Text: "\r"), default));
        Assert.False(provider.Execute(new(1, 1, 1, 1), new(DesktopActionKind.BeginText, ExpiresAt: Environment.TickCount64 - 1), default));
    }

    [Fact]
    public void KeyboardBindingCannotTransferToAnotherFieldWindowOrGrant()
    {
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        MetaQuestTrayTool.Bridge.Dashboard.DesktopWindowKey target = new(1, 2, 3, 4);
        var binding = new WindowsDesktopActions.FocusedTextBinding(target, first.Token, [42, 18, 9]);
        Assert.True(binding.Matches(target, first.Token, [42, 18, 9]));
        Assert.False(binding.Matches(target, first.Token, [42, 18, 10]));
        Assert.False(binding.Matches(target with { Created = 5 }, first.Token, [42, 18, 9]));
        Assert.False(binding.Matches(target, second.Token, [42, 18, 9]));
        first.Cancel();
        Assert.False(binding.Matches(target, first.Token, [42, 18, 9]));
    }
}
