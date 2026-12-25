using System.Windows;
using LaunchDeck.Companion.Editor;

namespace LaunchDeck.Tests;

public class GamepadTests
{
    [Theory]
    [InlineData(0, 0, GamepadButtons.None)]
    // A worn stick doesn't rest at exactly zero.
    [InlineData(9000, -9000, GamepadButtons.None)]
    [InlineData(32767, 0, GamepadButtons.Right)]
    [InlineData(-32768, 32767, GamepadButtons.Left)]
    [InlineData(-20000, 25000, GamepadButtons.Up)]
    [InlineData(0, -32768, GamepadButtons.Down)]
    public void TheStick_CountsAsOneDirection(short x, short y, GamepadButtons expected) =>
        Assert.Equal(expected, Gamepad.GetStickDirection(x, y));

    [Fact]
    public void AHeldDirection_RepeatsAndAHeldButtonDoesNot()
    {
        var presses = new GamepadPresses();
        presses.Update(GamepadButtons.None, true, TimeSpan.Zero);

        int[] Count(GamepadButtons button)
        {
            var count = Enumerable.Range(0, 41)
                .Select(i => presses.Update(button, true, TimeSpan.FromMilliseconds(i * 25)).Count).ToArray();
            presses.Update(GamepadButtons.None, true, TimeSpan.FromSeconds(1));
            return count;
        }

        Assert.Equal(1, Count(GamepadButtons.A).Sum());
        var down = Count(GamepadButtons.Down);
        // Once at first, so that a short press moves one place.
        Assert.Equal(1, down[..16].Sum());
        Assert.InRange(down.Sum(), 5, 8);
    }

    // Prevents: the A that opened the editor in Game Bar, or one for a game, also pressing something in the editor.
    [Fact]
    public void AButtonHeldWhileTheEditorComesToTheFront_DoesNothingUntilItIsReleased()
    {
        var presses = new GamepadPresses();
        Assert.Empty(presses.Update(GamepadButtons.A, true, TimeSpan.Zero));
        presses.Update(GamepadButtons.None, true, TimeSpan.Zero);
        Assert.Equal([GamepadButtons.A], presses.Update(GamepadButtons.A, true, TimeSpan.Zero));

        presses.Update(GamepadButtons.None, true, TimeSpan.Zero);
        Assert.Empty(presses.Update(GamepadButtons.B, false, TimeSpan.Zero));
        Assert.Empty(presses.Update(GamepadButtons.B, true, TimeSpan.Zero));
        // Another button isn't held back by it.
        Assert.Equal([GamepadButtons.X], presses.Update(GamepadButtons.B | GamepadButtons.X, true, TimeSpan.Zero));
    }

    [Theory]
    // The one in the same row, although another is closer.
    [InlineData(GamepadButtons.Right, 1)]
    // Straight below, before one that is nearer but to the side.
    [InlineData(GamepadButtons.Down, 2)]
    // Nothing straight above, but still reachable.
    [InlineData(GamepadButtons.Up, 4)]
    [InlineData(GamepadButtons.Left, -1)]
    public void MovingTheFocus_FindsTheControlInThatDirection(GamepadButtons direction, int expected)
    {
        Rect[] candidates =
        [
            new(120, 160, 80, 20), // to the side, below
            new(300, 100, 80, 40), // same row
            new(0, 200, 80, 40), // straight below
            new(0, 400, 80, 40), // further below
            new(500, 0, 80, 40) // above, far to the side
        ];
        Assert.Equal(expected, SpatialFocus.Find(new Rect(0, 100, 80, 40), candidates, direction));
    }
}
