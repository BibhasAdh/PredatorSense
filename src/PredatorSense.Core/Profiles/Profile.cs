using PredatorSense.Core.Curves;

namespace PredatorSense.Core.Profiles;

public enum ProfileMode { Auto, Max, Curve }

public sealed class Profile
{
    public string Name { get; set; } = "New profile";
    public ProfileMode Mode { get; set; } = ProfileMode.Curve;
    public FanCurve CpuCurve { get; set; } = Defaults.BalancedCpu();
    public FanCurve GpuCurve { get; set; } = Defaults.BalancedGpu();
    /// <summary>Game executables (file names like "game.exe") that activate this profile.</summary>
    public List<string> Executables { get; set; } = new();
    /// <summary>When several games run, the matching profile with the highest priority wins.</summary>
    public int Priority { get; set; }
    /// <summary>Raise the CPU limit to 56 W (EC turbo) while this profile is active. Fans run at Max.</summary>
    public bool Turbo { get; set; }

    public Profile Clone() => new()
    {
        Name = Name,
        Mode = Mode,
        Turbo = Turbo,
        CpuCurve = CpuCurve.Clone(),
        GpuCurve = GpuCurve.Clone(),
        Executables = new(Executables),
        Priority = Priority,
    };

    public override string ToString() => Name;
}

public sealed class AppSettings
{
    public List<Profile> Profiles { get; set; } = new();
    /// <summary>Profile used when no game profile matches.</summary>
    public string DefaultProfile { get; set; } = "Default";
    /// <summary>Profile last picked manually (dashboard/tray); restored on startup. Null = use DefaultProfile.</summary>
    public string? LastProfile { get; set; }
    public int PollIntervalMs { get; set; } = 1000;
    public bool GameSwitchingEnabled { get; set; } = true;
    /// <summary>Manual 56 W turbo toggle (dashboard/tray); restored on startup.</summary>
    public bool TurboEnabled { get; set; }
    /// <summary>Path to NBFC's ec-probe.exe; null = auto-detect.</summary>
    public string? EcProbePath { get; set; }

    public Profile? Find(string? name) =>
        Profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    public AppSettings Clone() => new()
    {
        Profiles = Profiles.Select(p => p.Clone()).ToList(),
        DefaultProfile = DefaultProfile,
        LastProfile = LastProfile,
        PollIntervalMs = PollIntervalMs,
        GameSwitchingEnabled = GameSwitchingEnabled,
        TurboEnabled = TurboEnabled,
        EcProbePath = EcProbePath,
    };
}

public static class Defaults
{
    private static FanCurve C(params (int t, int d)[] pts) => new(pts.Select(p => new CurvePoint(p.t, p.d)));

    public static FanCurve SilentCpu() => C((45, 20), (60, 30), (70, 45), (80, 70), (88, 100));
    public static FanCurve SilentGpu() => C((45, 20), (60, 30), (70, 45), (78, 70), (85, 100));
    public static FanCurve BalancedCpu() => C((40, 25), (55, 35), (65, 50), (75, 70), (85, 100));
    public static FanCurve BalancedGpu() => C((40, 25), (55, 35), (65, 50), (72, 70), (82, 100));
    public static FanCurve GamingCpu() => C((40, 30), (55, 45), (65, 60), (75, 80), (85, 100));
    public static FanCurve GamingGpu() => C((40, 30), (55, 45), (62, 60), (70, 80), (80, 100));

    public static AppSettings CreateSettings() => new()
    {
        DefaultProfile = "Default",
        Profiles =
        {
            new Profile { Name = "Default", Mode = ProfileMode.Auto },
            new Profile { Name = "Silent", Mode = ProfileMode.Curve, CpuCurve = SilentCpu(), GpuCurve = SilentGpu() },
            new Profile { Name = "Gaming", Mode = ProfileMode.Curve, CpuCurve = GamingCpu(), GpuCurve = GamingGpu(), Priority = 10 },
            new Profile { Name = "Max", Mode = ProfileMode.Max, Priority = 20 },
        },
    };
}
