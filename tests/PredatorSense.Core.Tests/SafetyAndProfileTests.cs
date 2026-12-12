using PredatorSense.Core.Curves;
using PredatorSense.Core.Hardware;
using PredatorSense.Core.Profiles;
using PredatorSense.Core.Safety;

namespace PredatorSense.Core.Tests;

public class FailSafeTests
{
    private static SensorReading R(double cpu, double gpu = 40) => new(cpu, gpu, 38, 3000, 3000, DateTime.Now);

    [Fact]
    public void Engages_after_three_consecutive_failures_only()
    {
        var fs = new FailSafe();
        Assert.False(fs.Evaluate(null));
        Assert.False(fs.Evaluate(null));
        Assert.False(fs.Evaluate(R(50)));   // healthy read resets the counter
        Assert.False(fs.Evaluate(null));
        Assert.False(fs.Evaluate(null));
        Assert.True(fs.Evaluate(null));
    }

    [Fact]
    public void Engages_immediately_at_critical_temp_and_releases_after_cooldown()
    {
        var fs = new FailSafe();
        Assert.True(fs.Evaluate(R(96)));
        Assert.True(fs.Evaluate(R(88)));    // still above release temp
        for (int i = 0; i < FailSafe.HealthyReadsToRelease - 1; i++) Assert.True(fs.Evaluate(R(70)));
        Assert.False(fs.Evaluate(R(70)));
    }

    [Fact]
    public void Gpu_reading_zero_is_plausible_cpu_zero_is_not()
    {
        Assert.True(FailSafe.IsPlausible(R(50, 0)));
        Assert.False(FailSafe.IsPlausible(R(0, 40)));
        Assert.False(FailSafe.IsPlausible(R(50, 130)));
    }
}

public class GameWatcherTests
{
    [Theory]
    [InlineData(@"C:\Games\Foo\Game.EXE", "Game")]
    [InlineData("\"cyberpunk2077.exe\"", "cyberpunk2077")]
    [InlineData("valorant", "valorant")]
    public void NormalizeExe(string input, string expected) => Assert.Equal(expected, GameWatcher.NormalizeExe(input));

    [Fact]
    public void FindMatch_prefers_highest_priority()
    {
        var profiles = new[]
        {
            new Profile { Name = "A", Priority = 1, Executables = { "a.exe" } },
            new Profile { Name = "B", Priority = 5, Executables = { @"D:\x\B.exe" } },
            new Profile { Name = "C", Priority = 3, Executables = { "c.exe" } },
        };
        var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a", "b", "c", "explorer" };
        var match = GameWatcher.FindMatch(profiles, running);
        Assert.Equal("B", match?.Profile.Name);
        Assert.Equal("B.exe", match?.Exe);

        Assert.Null(GameWatcher.FindMatch(profiles, new HashSet<string> { "explorer" }));
    }
}

public class ProfileStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ps-tests-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_dir, "profiles.json");

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var s = new ProfileStore(FilePath).Load();
        Assert.Contains(s.Profiles, p => p.Name == "Gaming" && p.Mode == ProfileMode.Curve);
        Assert.Equal("Default", s.DefaultProfile);
    }

    [Fact]
    public void Round_trips_profiles()
    {
        var store = new ProfileStore(FilePath);
        var s = Defaults.CreateSettings();
        s.Profiles[2].Executables.Add("eldenring.exe");
        s.LastProfile = "Silent";
        s.Profiles[2].CpuCurve = new FanCurve(new[] { new CurvePoint(50, 33), new CurvePoint(70, 66) });
        store.Save(s);

        var loaded = store.Load();
        var gaming = loaded.Find("Gaming")!;
        Assert.Equal(new[] { "eldenring.exe" }, gaming.Executables);
        Assert.Equal(new[] { new CurvePoint(50, 33), new CurvePoint(70, 66) }, gaming.CpuCurve.Points);
        Assert.Equal(ProfileMode.Max, loaded.Find("Max")!.Mode);
        Assert.Equal("Silent", loaded.LastProfile);
    }

    [Fact]
    public void Corrupt_file_is_backed_up_and_defaults_returned()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");
        var s = new ProfileStore(FilePath).Load();
        Assert.NotEmpty(s.Profiles);
        Assert.Single(Directory.GetFiles(_dir, "profiles.json.corrupt-*"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }
}
