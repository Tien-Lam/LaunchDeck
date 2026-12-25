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
    private readonly nint _window;
    private readonly IFrameworkInputPane? _pane;
    private readonly uint _cookie;

    /// <param name="changed">
    /// Gets the keyboard's place on the screen in physical pixels, or an empty rectangle when it closes or floats.
    /// </param>
    public OnScreenKeyboard(nint window, Action<Rect> changed)
    {
        _window = window;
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
    public bool IsVisible => Use(pane => pane.Visible);

    public void Show() => Use(pane => pane.TryShow());

    public void Dispose()
    {
        if (_pane == null) return;
        try
        {
            _pane.Unadvise(_cookie);
        }
        catch (COMException ex)
        {
            Log.Write($"OnScreenKeyboard: {Log.Describe(ex)}");
        }
        Marshal.ReleaseComObject(_pane);
    }

    private bool Use(Func<InputPane, bool> action)
    {
        try
        {
            return action(InputPaneInterop.GetForWindow(_window));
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
