using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace System;

/// <summary>
/// Members of newer .NET versions that .NET Framework doesn't have, with the same names and results,
/// so that the rest of the code reads like current C#.
/// </summary>
internal static class MissingMembers
{
    extension(Math)
    {
        public static int Clamp(int value, int min, int max) => Math.Max(min, Math.Min(max, value));

        public static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));
    }

    extension(Environment)
    {
        public static int ProcessId => Process.GetCurrentProcess().Id;

        public static string ProcessPath => Process.GetCurrentProcess().MainModule.FileName;

        public static long TickCount64 => Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000);
    }

    extension(Enum)
    {
        public static T[] GetValues<T>() where T : struct, Enum => (T[])Enum.GetValues(typeof(T));
    }

    extension(Stopwatch)
    {
        public static TimeSpan GetElapsedTime(long started) =>
            TimeSpan.FromSeconds((Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency);
    }

    extension(Convert)
    {
        public static string ToHexString(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "");
    }

    extension(SHA256)
    {
        public static byte[] HashData(byte[] data)
        {
            using var sha = SHA256.Create();
            return sha.ComputeHash(data);
        }
    }

    public static bool Contains(this string text, char value) => text.IndexOf(value) >= 0;

    public static bool Contains(this string text, string value, StringComparison comparison) =>
        text.IndexOf(value, comparison) >= 0;

    public static void Deconstruct<TKey, TValue>(this KeyValuePair<TKey, TValue> pair, out TKey key, out TValue value)
    {
        key = pair.Key;
        value = pair.Value;
    }

    public static bool Remove<TKey, TValue>(this Dictionary<TKey, TValue> dictionary, TKey key, out TValue value) =>
        dictionary.TryGetValue(key, out value) && dictionary.Remove(key);

    public static IEnumerable<T> Order<T>(this IEnumerable<T> items) => items.OrderBy(item => item);

    public static IEnumerable<T> Order<T>(this IEnumerable<T> items, IComparer<T> comparer) => items.OrderBy(item => item, comparer);

    /// <summary>Stops waiting on cancellation. The task itself goes on.</summary>
    public static Task<T> WaitAsync<T>(this Task<T> task, CancellationToken cancellation)
    {
        if (task.IsCompleted || !cancellation.CanBeCanceled) return task;

        var result = new TaskCompletionSource<T>();
        var registration = cancellation.Register(() => result.TrySetCanceled(cancellation));
        task.ContinueWith(done =>
        {
            registration.Dispose();
            if (done.IsFaulted)
                result.TrySetException(done.Exception!.InnerExceptions);
            else if (done.IsCanceled)
                result.TrySetCanceled();
            else
                result.TrySetResult(done.Result);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return result.Task;
    }

    public static async Task<byte[]> GetByteArrayAsync(this HttpClient client, string url, CancellationToken cancellation)
    {
        using var response = await client.GetAsync(url, cancellation).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
    }
}
