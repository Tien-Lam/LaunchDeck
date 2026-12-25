using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace LaunchDeck.Companion.Editor;

/// <summary>The controller buttons, with the values that Windows uses.</summary>
[Flags]
public enum GamepadButtons : ushort
{
    None = 0,
    Up = 0x1,
    Down = 0x2,
    Left = 0x4,
    Right = 0x8,
    Menu = 0x10,
    View = 0x20,
    LeftShoulder = 0x100,
    RightShoulder = 0x200,
    A = 0x1000,
    B = 0x2000,
    X = 0x4000,
    Directions = Up | Down | Left | Right
}

/// <summary>Reads the connected controllers. Windows has no events for them in a desktop app.</summary>
internal sealed class Gamepad
{
    private const int MaxControllers = 4;
    private const int StickThreshold = 16000;
    // Asking for a controller that isn't there is slow, so that is not done every time.
    private static readonly TimeSpan SearchInterval = TimeSpan.FromSeconds(2);

    private readonly bool[] _connected = new bool[MaxControllers];
    private TimeSpan _nextSearch;
    private bool _unavailable;

    /// <summary>What is held on any controller. The left stick counts as the direction buttons.</summary>
    public GamepadButtons Read(TimeSpan now)
    {
        if (_unavailable) return GamepadButtons.None;
        var search = now >= _nextSearch;
        if (search) _nextSearch = now + SearchInterval;

        var held = GamepadButtons.None;
        try
        {
            for (var i = 0; i < MaxControllers; i++)
            {
                if (!_connected[i] && !search) continue;
                _connected[i] = XInputGetState((uint)i, out var state) == 0;
                if (_connected[i])
                    held |= (GamepadButtons)state.Buttons | GetStickDirection(state.LeftX, state.LeftY);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _unavailable = true;
        }
        return held;
    }

    internal static GamepadButtons GetStickDirection(short x, short y)
    {
        // As int, because the lowest value has no positive counterpart.
        if (Math.Max(Math.Abs((int)x), Math.Abs((int)y)) < StickThreshold) return GamepadButtons.None;
        return Math.Abs((int)x) > Math.Abs((int)y)
            ? x > 0 ? GamepadButtons.Right : GamepadButtons.Left
            : y > 0 ? GamepadButtons.Up : GamepadButtons.Down;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint index, out State state);

    [StructLayout(LayoutKind.Sequential)]
    private struct State
    {
        public uint Packet;
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short LeftX;
        public short LeftY;
        public short RightX;
        public short RightY;
    }
}

/// <summary>Turns the buttons that are held into presses. A held direction repeats, like a key.</summary>
internal sealed class GamepadPresses
{
    private static readonly TimeSpan RepeatDelay = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan RepeatInterval = TimeSpan.FromMilliseconds(110);

    private static readonly GamepadButtons[] Buttons = Enum.GetValues<GamepadButtons>()
        .Where(b => b != GamepadButtons.None && b != GamepadButtons.Directions).ToArray();

    private const GamepadButtons All = (GamepadButtons)ushort.MaxValue;

    private GamepadButtons _held;
    // Held since before the editor listened, for example the A that opened it. Nothing until it is released.
    private GamepadButtons _ignored = All;
    private TimeSpan _repeatAt;

    /// <param name="buttons">What is held now, or null while the editor isn't in front.</param>
    public IReadOnlyList<GamepadButtons> Update(GamepadButtons? buttons, TimeSpan now)
    {
        if (buttons is not { } held)
        {
            (_held, _ignored) = (GamepadButtons.None, All);
            return [];
        }

        _ignored &= held;
        held &= ~_ignored;
        var pressed = held & ~_held;
        _held = held;

        if ((pressed & GamepadButtons.Directions) != 0)
        {
            _repeatAt = now + RepeatDelay;
        }
        else if ((held & GamepadButtons.Directions) != 0 && now >= _repeatAt)
        {
            pressed |= held & GamepadButtons.Directions;
            _repeatAt = now + RepeatInterval;
        }
        return Buttons.Where(b => (pressed & b) != 0).ToList();
    }
}
