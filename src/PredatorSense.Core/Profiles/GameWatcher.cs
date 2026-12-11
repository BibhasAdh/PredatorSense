using System.Diagnostics;

namespace PredatorSense.Core.Profiles;

/// <summary>Finds which game profile (if any) should be active given the running processes.</summary>
public static class GameWatcher
{
    /// <summary>Running process names (without ".exe"), lower-cased.</summary>
    public static HashSet<string> RunningProcessNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { set.Add(p.ProcessName); }
            catch { /* process exited */ }
            finally { p.Dispose(); }
        }
        return set;
    }

    /// <summary>"C:\Games\Foo.exe" / "foo.exe" / "foo" → "foo".</summary>
    public static string NormalizeExe(string exe)
    {
        var name = Path.GetFileName(exe.Trim().Trim('"'));
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    /// <summary>Highest-priority profile with a running executable (ties: first in list).</summary>
    public static (Profile Profile, string Exe)? FindMatch(IEnumerable<Profile> profiles, ISet<string> running)
    {
        (Profile, string)? best = null;
        foreach (var p in profiles)
        {
            if (best is { } b && p.Priority <= b.Item1.Priority) continue;
            foreach (var exe in p.Executables)
            {
                var n = NormalizeExe(exe);
                if (n.Length > 0 && running.Contains(n))
                {
                    best = (p, n + ".exe");
                    break;
                }
            }
        }
        return best;
    }
}
