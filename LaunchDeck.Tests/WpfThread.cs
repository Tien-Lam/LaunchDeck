using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;

namespace LaunchDeck.Tests;

/// <summary>WPF allows one Application per process and needs an STA thread, so all window tests share this one.</summary>
internal static class WpfThread
{
    private static readonly Lazy<Dispatcher> Shared = new(Start);

    public static void Run(Action test)
    {
        Exception? failure = null;
        Shared.Value.Invoke(() =>
        {
            try
            {
                test();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static Dispatcher Start()
    {
        var started = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            started.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        var dispatcher = started.Task.Result;
        // .NET Framework runs the tests in an AppDomain, and unloading it can hang while WPF still runs.
        AppDomain.CurrentDomain.DomainUnload += (_, _) =>
        {
            dispatcher.InvokeShutdown();
            thread.Join(TimeSpan.FromSeconds(10));
        };
        return dispatcher;
    }
}

/// <summary>Collects WPF binding errors, which are otherwise only written to the debugger.</summary>
internal sealed class BindingErrors : TraceListener
{
    public List<string> Messages { get; } = new();

    public BindingErrors()
    {
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        PresentationTraceSources.DataBindingSource.Listeners.Add(this);
    }

    public override void Write(string? message)
    {
    }

    public override void WriteLine(string? message)
    {
        if (message != null) Messages.Add(message);
    }

    protected override void Dispose(bool disposing)
    {
        PresentationTraceSources.DataBindingSource.Listeners.Remove(this);
        base.Dispose(disposing);
    }
}
