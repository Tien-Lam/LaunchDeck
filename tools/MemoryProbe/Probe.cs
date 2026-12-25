using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using LaunchDeck.Companion;
using LaunchDeck.Shared;

// Does what the companion does, without the package and the App Service: listens for shutdown, loads a
// config and its icons, and with "editor" also opens and closes the editor. Prints memory at each step.
static class Probe
{
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static string _run = "";

    static void Main(string[] args)
    {
        var sinceStart = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        _run = $"{args[0]}#{args[1]}";
        var dir = Directory.CreateTempSubdirectory("launchdeck-probe-").FullName;
        var configPath = Path.Combine(dir, "config.json");
        var exes = Directory.GetFiles(Environment.SystemDirectory, "*.exe").Take(24).ToArray();
        File.WriteAllText(configPath, JsonSerializer.Serialize(new
        {
            schemaVersion = 2, defaultPageId = "home",
            pages = new[] { new { id = "home", name = "Home",
                items = exes.Select((p, i) => new { id = $"i{i}", name = $"App {i}", type = "Exe", path = p }) } }
        }));

        ShutdownListener.Start(() => true, () => { });
        var load = ConfigLoader.Load(configPath);
        if (load.Status != ConfigLoadStatus.Success) throw new Exception($"{load.Status} {load.ErrorMessage}");
        foreach (var exe in exes) IconExtractor.ExtractFromExe(exe, dir);
        IconExtractor.ExtractStoreAppIcon("NonExistent.Package_12345!App");
        Console.WriteLine($"{_run} | managed entry after {sinceStart:F0} ms, tiles ready after {sinceStart + Clock.ElapsedMilliseconds:F0} ms");
        Thread.Sleep(5000);
        Report("tiles loaded");

        if (args[0] == "editor")
        {
            Open(configPath, "first open");
            Thread.Sleep(5000);
            Report("editor open");
            Close();
            Thread.Sleep(5000);
            Report("closed 5 s");
            Thread.Sleep(25000);
            Report("closed 30 s");
            Open(configPath, "second open");
            Thread.Sleep(5000);
            Close();
            Thread.Sleep(5000);
            Report("closed again");
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            Thread.Sleep(2000);
            Report("after full GC");
        }
        Environment.Exit(0);
    }

    static System.Windows.Window Window => (System.Windows.Window)typeof(EditorManager)
        .GetField("_editorWindow", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    static void Open(string configPath, string label)
    {
        var start = Clock.ElapsedMilliseconds;
        EditorManager.OpenEditor(configPath, null);
        var shown = Clock.ElapsedMilliseconds;
        Window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        Console.WriteLine($"{_run} | {label}: shown {shown - start} ms, idle {Clock.ElapsedMilliseconds - start} ms");
    }

    static void Close()
    {
        var window = Window;
        window.Dispatcher.Invoke(() => window.Close());
        if (!EditorManager.Closed.WaitOne(5000)) throw new Exception("editor did not close");
    }

    static void Report(string step)
    {
        using var p = Process.GetCurrentProcess();
        var wpf = p.Modules.Cast<ProcessModule>().Any(m => m.ModuleName.StartsWith("wpfgfx"));
        Console.WriteLine($"{_run} | {step}: private {p.PrivateMemorySize64 / 1048576.0:F1} MB, working set {p.WorkingSet64 / 1048576.0:F1} MB, managed heap {GC.GetTotalMemory(false) / 1048576.0:F1} MB, threads {p.Threads.Count}, handles {p.HandleCount}, cpu {p.TotalProcessorTime.TotalSeconds:F2} s, wpfgfx {wpf}");
    }
}
