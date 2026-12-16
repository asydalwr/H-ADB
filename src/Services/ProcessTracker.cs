using System;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace H_ADB.Services;

/// <summary>
/// Tracks child processes spawned by H-ADB and ensures clean termination on app shutdown.
/// </summary>
public static class ProcessTracker
{
    private static readonly ConcurrentDictionary<int, Process> Tracked = new();

    public static void Register(Process process)
    {
        try
        {
            if (process.HasExited) return;
            Tracked[process.Id] = process;
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) => Tracked.TryRemove(process.Id, out _);
        }
        catch
        {
            // Ignore race if process already exited
        }
    }

    public static void Unregister(Process? process)
    {
        if (process == null) return;
        try { Tracked.TryRemove(process.Id, out _); } catch { }
    }

    public static void CleanupAll()
    {
        foreach (var kv in Tracked)
        {
            try
            {
                if (!kv.Value.HasExited)
                    kv.Value.Kill(entireProcessTree: true);
            }
            catch
            {
                // Best effort cleanup
            }
        }
        Tracked.Clear();
    }
}
