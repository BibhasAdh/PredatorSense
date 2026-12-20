using PredatorSense.Core.Safety;
using PredatorSense.Core.Hardware;
using PredatorSense.Core.Profiles;

namespace PredatorSense.Core.Tests;

public class WmiPowerControllerTests
{
    /// <summary>In-memory AcerGamingFunction misc setting 0x05, as seen on the PH317-53.</summary>
    private sealed class FakeFirmware
    {
        public byte Level;
        public bool IgnoreWrites;
        public ulong SetStatus;
        public List<(string Method, ulong Input)> Calls { get; } = new();

        public ulong Invoke(string method, ulong input)
        {
            Calls.Add((method, input));
            if (method == WmiCommands.GetMiscSetting) return input == 0x05 ? (ulong)Level << 8 : 0x2;
            if (method == WmiCommands.SetMiscSetting)
            {
                if (SetStatus == 0 && !IgnoreWrites && (input & 0xFF) == 0x05) Level = (byte)(input >> 8);
                return SetStatus;
            }
            throw new InvalidOperationException(method);
        }
    }

    [Fact]
    public void Encodes_exactly_what_PredatorSense_sends()
    {
        Assert.Equal(0x205UL, WmiCommands.MiscSettingInput(WmiCommands.OverclockSetting, WmiCommands.OverclockExtreme));
        Assert.Equal(0x005UL, WmiCommands.MiscSettingInput(WmiCommands.OverclockSetting, WmiCommands.OverclockNormal));
    }

    [Fact]
    public void SetTurbo_switches_level_and_verifies()
    {
        var fw = new FakeFirmware();
        var pc = new WmiPowerController(fw.Invoke);
        Assert.False(pc.GetTurbo());

        pc.SetTurbo(true);
        Assert.Contains((WmiCommands.SetMiscSetting, 0x205UL), fw.Calls);
        Assert.True(pc.GetTurbo());

        pc.SetTurbo(false);
        Assert.Contains((WmiCommands.SetMiscSetting, 0x005UL), fw.Calls);
        Assert.False(pc.GetTurbo());
    }

    [Fact]
    public void Failed_status_throws()
    {
        var fw = new FakeFirmware { SetStatus = 0x3 };
        Assert.Throws<InvalidOperationException>(() => new WmiPowerController(fw.Invoke).SetTurbo(true));
    }

    [Fact]
    public void Write_that_did_not_stick_throws()
    {
        var fw = new FakeFirmware { IgnoreWrites = true };
        Assert.Throws<InvalidOperationException>(() => new WmiPowerController(fw.Invoke).SetTurbo(true));
    }

    [Fact]
    public void Failed_read_throws() =>
        Assert.Throws<InvalidOperationException>(() => new WmiPowerController((_, _) => 0x2).GetTurbo());
}

public class FanServiceTurboTests
{
    private readonly FakeFanController _hw = new() { CpuTemp = 60, GpuTemp = 50 };
    private readonly FakePowerController _power = new();
    private readonly HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);

    private FanService Create(Action<AppSettings>? configure = null)
    {
        var s = Defaults.CreateSettings();
        s.DefaultProfile = "Silent";
        s.Find("Gaming")!.Executables.Add("game.exe");
        configure?.Invoke(s);
        return new FanService(_hw, s, () => _running, _power);
    }

    [Fact]
    public void Manual_turbo_sets_56W_and_leaves_fans_on_the_profile()
    {
        var svc = Create();
        svc.Tick();
        Assert.False(_power.Turbo);
        Assert.Equal((FanMode.Custom, FanMode.Custom), _hw.GetModes());

        svc.SetTurboEnabled(true);
        svc.Tick();
        Assert.True(_power.Turbo);
        Assert.Equal((FanMode.Custom, FanMode.Custom), _hw.GetModes());
        Assert.True(svc.LastStatus!.TurboActive);

        svc.SetTurboEnabled(false);
        svc.Tick();
        Assert.False(_power.Turbo);
        Assert.Equal((FanMode.Custom, FanMode.Custom), _hw.GetModes());
    }

    [Fact]
    public void Profile_turbo_follows_game_launch_and_exit()
    {
        var svc = Create(s => s.Find("Gaming")!.Turbo = true);
        svc.Tick();
        Assert.False(_power.Turbo);

        _running.Add("game");
        for (int i = 0; i < FanService.GameCheckEveryTicks; i++) svc.Tick();
        Assert.True(_power.Turbo);

        _running.Clear();
        for (int i = 0; i < FanService.GameCheckEveryTicks; i++) svc.Tick();
        Assert.False(_power.Turbo);
    }

    [Fact]
    public void Fail_safe_drops_turbo_and_keeps_fans_at_max()
    {
        var svc = Create(s => s.TurboEnabled = true);
        svc.Tick();
        Assert.True(_power.Turbo);

        _hw.CpuTemp = 96; // above the normal 95 °C cutoff, below the 98 °C turbo cutoff
        svc.Tick();
        Assert.False(svc.LastStatus!.FailSafeEngaged);
        Assert.True(_power.Turbo);

        _hw.CpuTemp = 98;
        svc.Tick();
        Assert.True(svc.LastStatus!.FailSafeEngaged);
        Assert.False(_power.Turbo);
        Assert.Equal((FanMode.Max, FanMode.Max), _hw.GetModes());
    }

    [Fact]
    public void Turbo_resumes_once_cooled_below_90()
    {
        var svc = Create(s => s.TurboEnabled = true);
        _hw.CpuTemp = 98;
        svc.Tick();
        Assert.False(_power.Turbo);

        _hw.CpuTemp = 91;
        for (int i = 0; i < 10; i++) svc.Tick();
        Assert.False(_power.Turbo); // still too hot to release

        _hw.CpuTemp = 89;
        for (int i = 0; i < FailSafe.HealthyReadsToRelease; i++) svc.Tick();
        Assert.True(_power.Turbo);
    }

    [Fact]
    public void Without_turbo_the_cutoff_stays_at_95()
    {
        var svc = Create();
        _hw.CpuTemp = 95;
        svc.Tick();
        Assert.True(svc.LastStatus!.FailSafeEngaged);
    }

    [Fact]
    public void Stop_returns_to_45W()
    {
        var svc = Create(s => s.TurboEnabled = true);
        svc.Tick();
        svc.Stop();
        Assert.False(_power.Turbo);
        Assert.Equal((FanMode.Auto, FanMode.Auto), _hw.GetModes());
    }

    [Fact]
    public void Ec_reset_is_detected_and_turbo_reapplied()
    {
        var svc = Create(s => s.TurboEnabled = true);
        svc.Tick();
        _power.Turbo = false; // firmware dropped back (e.g. after sleep)
        for (int i = 0; i < FanService.ModeVerifyEveryTicks; i++) svc.Tick();
        Assert.True(_power.Turbo);
    }

    [Fact]
    public void Turbo_errors_do_not_break_fan_control()
    {
        _power.Fail = true;
        var svc = Create(s => s.TurboEnabled = true);
        svc.Tick();
        Assert.NotNull(svc.LastStatus!.TurboError);
        Assert.Null(svc.LastStatus.TurboActive);
        Assert.Equal((FanMode.Custom, FanMode.Custom), _hw.GetModes());
    }

    [Fact]
    public void Turbo_toggle_raises_event_and_persists_in_settings()
    {
        var svc = Create();
        bool? raised = null;
        svc.TurboToggled += on => raised = on;
        svc.SetTurboEnabled(true);
        Assert.True(raised);
        Assert.True(svc.Settings.TurboEnabled);

        var restarted = new FanService(new FakeFanController { CpuTemp = 60, GpuTemp = 50 }, svc.Settings, () => _running, _power);
        restarted.Tick();
        Assert.True(_power.Turbo);
    }

    [Fact]
    public void Without_power_controller_turbo_is_unavailable_and_ignored()
    {
        var s = Defaults.CreateSettings();
        s.DefaultProfile = "Silent";
        s.TurboEnabled = true;
        var svc = new FanService(_hw, s, () => _running);
        svc.Tick();
        Assert.False(svc.LastStatus!.TurboAvailable);
        Assert.Equal((FanMode.Custom, FanMode.Custom), _hw.GetModes());
    }
}


