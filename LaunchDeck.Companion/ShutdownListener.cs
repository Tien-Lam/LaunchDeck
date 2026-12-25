using System;
using System.Threading;
using System.Windows.Forms;

namespace LaunchDeck.Companion;

/// <summary>
/// A hidden window through which Windows asks the companion to close, for example to update or remove
/// the package. Without a window that answers, Windows waits 30 seconds and then ends the process.
/// </summary>
internal sealed class ShutdownListener : NativeWindow
{
    internal const int WM_CLOSE = 0x0010;
    internal const int WM_QUERYENDSESSION = 0x0011;
    internal const int WM_ENDSESSION = 0x0016;

    private readonly Func<bool> _canClose;
    private readonly Action _close;

    private ShutdownListener(Func<bool> canClose, Action close)
    {
        _canClose = canClose;
        _close = close;
        // A message-only window would not get these messages.
        CreateHandle(new CreateParams { Caption = "LaunchDeck" });
    }

    internal static ShutdownListener Start(Func<bool> canClose, Action close)
    {
        ShutdownListener? listener = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            listener = new ShutdownListener(canClose, close);
            ready.Set();
            Application.Run();
            GC.KeepAlive(listener);
        })
        { IsBackground = true, Name = "Shutdown listener" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return listener!;
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_QUERYENDSESSION:
                m.Result = new IntPtr(_canClose() ? 1 : 0);
                return;
            case WM_ENDSESSION:
                if (m.WParam != IntPtr.Zero) _close();
                m.Result = IntPtr.Zero;
                return;
            case WM_CLOSE:
                if (_canClose()) _close();
                return;
        }

        base.WndProc(ref m);
    }
}
