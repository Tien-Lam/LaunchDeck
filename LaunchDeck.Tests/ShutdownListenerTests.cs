using System.Runtime.InteropServices;
using LaunchDeck.Companion;
using Xunit;

namespace LaunchDeck.Tests;

public class ShutdownListenerTests
{
    [DllImport("user32.dll")]
    private static extern nint SendMessage(nint hWnd, int message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(nint hWnd, int message, nint wParam, nint lParam);

    /// <summary>Ends the listener's thread. A thread that is left waiting for messages can keep the tests from ending.</summary>
    private static void Stop(ShutdownListener listener) => PostMessage(listener.Handle, 0x0012 /* WM_QUIT */, 0, 0);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hWnd, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetDesktopWindow();

    // Prevents: Windows waiting 30 seconds for the companion each time LaunchDeck is updated or removed.
    [Fact]
    public void WindowsAsksToClose_ClosesOnlyAfterTheSessionReallyEnds()
    {
        var closed = 0;
        var listener = ShutdownListener.Start(() => true, () => Interlocked.Increment(ref closed));

        // Windows does not ask message-only windows, whose parent is not the desktop.
        Assert.Equal(GetDesktopWindow(), GetAncestor(listener.Handle, 1));
        Assert.Equal(1, SendMessage(listener.Handle, ShutdownListener.WM_QUERYENDSESSION, 0, 1));
        SendMessage(listener.Handle, ShutdownListener.WM_ENDSESSION, 0, 1);
        Assert.Equal(0, closed);
        SendMessage(listener.Handle, ShutdownListener.WM_ENDSESSION, 1, 1);
        Assert.Equal(1, closed);
        Stop(listener);
    }

    // Prevents: losing unsaved changes in the editor when something asks the companion to close.
    [Fact]
    public void UnsavedChanges_RefusesToClose()
    {
        var closed = 0;
        var listener = ShutdownListener.Start(() => false, () => Interlocked.Increment(ref closed));

        Assert.Equal(0, SendMessage(listener.Handle, ShutdownListener.WM_QUERYENDSESSION, 0, 1));
        SendMessage(listener.Handle, ShutdownListener.WM_CLOSE, 0, 0);
        Assert.Equal(0, closed);
        Stop(listener);
    }
}
