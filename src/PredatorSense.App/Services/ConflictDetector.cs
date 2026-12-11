using System.Diagnostics;

namespace PredatorSense.App.Services;

/// <summary>Detects Acer's own PredatorSense / NitroSense, which would fight us for the fans.</summary>
public static class ConflictDetector
{
    private static readonly string[] Prefixes = { "PredatorSense", "NitroSense" };
    private static readonly HashSet<string> Exact = new(StringComparer.OrdinalIgnoreCase)
    {
        "PSAgent", "PSSvc", "PSLauncher", "PSAdminAgent", "PSCenter",
    };

    public static string? FindConflict()
    {
        var self = Environment.ProcessId;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == self) continue;
                var name = p.ProcessName;
                if (name.Equals("PredatorSenseFanControl", StringComparison.OrdinalIgnoreCase)) continue;
                if (Exact.Contains(name) || Prefixes.Any(x => name.StartsWith(x, StringComparison.OrdinalIgnoreCase)))
                    return name;
            }
            catch { /* exited */ }
            finally { p.Dispose(); }
        }
        return null;
    }
}
