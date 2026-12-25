using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using LaunchDeck.Companion;
using LaunchDeck.Shared;

// Does what the companion does, without the package and the App Service: listens for shutdown, loads a config and
// its icons. "inside" then opens and closes the editor in this process, "separate" in a process of its own.
static class Probe
{
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);

    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static string _run = "";

    static void Main(string[] args)
    {
        var sinceStart = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        _run = $"{args[0]}#{args[1]}";
        var folder = Path.GetDirectoryName(typeof(Probe).Assembly.Location)!;
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "probe-" + Guid.NewGuid())).FullName;
        var configPath = Path.Combine(dir, "config.json");
        var exes = Directory.GetFiles(Environment.SystemDirectory, "*.exe").Take(24).ToArray();
        File.WriteAllText(configPath, "{\"schemaVersion\":2,\"defaultPageId\":\"home\",\"pages\":[{\"id\":\"home\",\"name\":\"Home\",\"items\":["
            + string.Join(",", exes.Select((p, i) => $"{{\"id\":\"i{i}\",\"name\":\"App {i}\",\"type\":\"Exe\",\"path\":\"{p.Replace("\\", "\\\\")}\"}}")) + "]}]}");

        ShutdownListener.Start(() => true, () => { });
        var load = ConfigLoader.Load(configPath);
        if (load.Status != ConfigLoadStatus.Success) throw new Exception($"{load.Status} {load.ErrorMessage}");
        foreach (var exe in exes) IconExtractor.ExtractFromExe(exe, dir);
        Console.WriteLine($"{_run} | managed entry after {sinceStart:F0} ms, tiles ready after {sinceStart + Clock.ElapsedMilliseconds:F0} ms");
        Thread.Sleep(3000);
        Report("tiles loaded", Process.GetCurrentProcess());

        var inside = args[0] == "inside";
        var start = Clock.ElapsedMilliseconds;
        Thread? thread = null;
        if (inside)
        {
            thread = new Thread(() => EditorManager.Run(configPath));
            thread.Start();
        }
        else
            EditorProcess.Open(configPath, () => { }, Path.Combine(folder, "LaunchDeck.Companion.exe"));

        var editor = Process.GetProcessById(inside ? Process.GetCurrentProcess().Id : EditorProcess.ProcessId!.Value);
        while (editor.MainWindowHandle == IntPtr.Zero) { Thread.Sleep(10); editor.Refresh(); }
        Console.WriteLine($"{_run} | editor window after {Clock.ElapsedMilliseconds - start} ms");
        Thread.Sleep(5000);
        Report("editor open, its process", editor);
        if (!inside) Report("editor open, companion", Process.GetCurrentProcess());
        PostMessage(editor.MainWindowHandle, 0x10, IntPtr.Zero, IntPtr.Zero);
        if (inside) { if (!thread!.Join(20000)) throw new Exception("not closed"); }
        else if (!EditorProcess.Closed.WaitOne(20000) || EditorProcess.LastExitCode != 0) throw new Exception("not closed");
        Thread.Sleep(3000);
        Report("closed 3 s", Process.GetCurrentProcess());
        Thread.Sleep(20000);
        Report("closed 23 s", Process.GetCurrentProcess());
        Environment.Exit(0);
    }

    static void Report(string step, Process p)
    {
        p.Refresh();
        Console.WriteLine($"{_run} | {step}: private {p.PrivateMemorySize64 / 1048576.0:F1} MB, working set {p.WorkingSet64 / 1048576.0:F1} MB, threads {p.Threads.Count}, handles {p.HandleCount}, cpu {p.TotalProcessorTime.TotalSeconds:F2} s");
    }
}
