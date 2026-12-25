using System;
using System.Runtime.InteropServices;
using System.Windows;
using Windows.UI.ViewManagement;

namespace LaunchDeck.Companion.Editor;

/// <summary>
/// Windows' touch keyboard. It lies over the lower part of the screen without moving anything, so the editor
/// has to make room itself.
/// </summary>
internal sealed class OnScreenKeyboard : IDisposable
{
    private readonly IFrameworkInputPane? _pane;
    private readonly uint _cookie;

    /// <param name="changed">
    /// Gets the keyboard's place on the screen in physical pixels, or an empty rectangle when it closes or floats.
    /// </param>
    public OnScreenKeyboard(nint window, Action<Rect> changed)
    {
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("D5120AA3-46BA-44C5-822D-CA8092C1FC72"), throwOnError: true)!;
            _pane = (IFrameworkInputPane)Activator.CreateInstance(type)!;
            _pane.AdviseWithHWND(window, new Handler(changed), out _cookie);
        }
        catch (Exception ex)
        {
            // Not on every edition of Windows. The editor works as before, without making room.
            _pane = null;
            Log.Write($"OnScreenKeyboard: not followed — {Log.Describe(ex)}");
        }
    }

    /// <summary>Also true while it floats.</summary>
    /// <param name="window">The window in front, which the keyboard types into.</param>
    public static bool IsVisible(nint window) => Use(window, pane => pane.Visible);

    public static void Show(nint window) => Use(window, pane => pane.TryShow());

    public static void Hide(nint window) => Use(window, pane => pane.TryHide());

    public void Dispose()
    {
        if (_pane == null) return;
        try
        {
            _pane.Unadvise(_cookie);
        }
        catch (Exception ex)
        {
            // Windows can already have forgotten the window, which is being destroyed, and then reports a bad argument.
            Log.Write($"OnScreenKeyboard: {Log.Describe(ex)}");
        }
        Marshal.ReleaseComObject(_pane);
    }

    private static bool Use(nint window, Func<InputPane, bool> action)
    {
        try
        {
            return action(InputPaneInterop.GetForWindow(window));
        }
        catch (Exception ex)
        {
            Log.Write($"OnScreenKeyboard: not available — {Log.Describe(ex)}");
            return false;
        }
    }

    [ComVisible(true)]
    private sealed class Handler(Action<Rect> changed) : IFrameworkInputPaneHandler
    {
        public void Showing(ref ScreenRect location, bool ensureFocusedElementInView) =>
            changed(location.Right > location.Left && location.Bottom > location.Top
                ? new Rect(new Point(location.Left, location.Top), new Point(location.Right, location.Bottom))
                : Rect.Empty);

        public void Hiding(bool ensureFocusedElementInView) => changed(Rect.Empty);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ScreenRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [ComImport, Guid("5752238B-24F0-495A-82F1-2FD593056796"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFrameworkInputPane
    {
        void Advise([MarshalAs(UnmanagedType.IUnknown)] object window, IFrameworkInputPaneHandler handler, out uint cookie);
        void AdviseWithHWND(nint window, IFrameworkInputPaneHandler handler, out uint cookie);
        void Unadvise(uint cookie);
        void Location(out ScreenRect location);
    }

    [ComImport, Guid("226C537B-1E76-4D9E-A760-33DB29922F18"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFrameworkInputPaneHandler
    {
        void Showing(ref ScreenRect location, [MarshalAs(UnmanagedType.Bool)] bool ensureFocusedElementInView);
        void Hiding([MarshalAs(UnmanagedType.Bool)] bool ensureFocusedElementInView);
    }
}
