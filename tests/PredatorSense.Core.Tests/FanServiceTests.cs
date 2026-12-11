using PredatorSense.Core.Hardware;
using PredatorSense.Core.Profiles;

namespace PredatorSense.Core.Tests;

public class FanServiceTests
{
    private readonly FakeFanController _hw = new() { CpuTemp = 60, GpuTemp = 50 };
    private readonly HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);

    private FanService Create(string defaultProfile = "Silent")
    {
        var s = Defaults.CreateSettings();
        s.DefaultProfile = defaultProfile;
        s.Find("Gaming")!.Executables.Add("game.exe");
        return new FanService(_hw, s, () => _running);
    }

    [Fact]
    public void Curve_profile_sets_custom_mode_and_duty()
    {
        var svc = Create();
        svc.Tick();
        Assert.Equal((FanMode.Custom, FanMode.Custom), _hw.GetModes());
        Assert.Equal(Defaults.SilentCpu().Evaluate(60), _hw.CpuDuty);
        Assert.Equal("Silent", svc.LastStatus!.ActiveProfile);
    }

    [Fact]
    public void Auto_profile_hands_control_to_ec()
    {
        var svc = Create("Default");
        svc.Tick();
        Assert.Equal((FanMode.Auto, FanMode.Auto), _hw.GetModes());
        Assert.DoesNotContain(_hw.Calls, c => c.StartsWith("duty"));
    }

    [Fact]
    public void Game_launch_switches_profile_and_exit_reverts()
    {
        var svc = Create();
        svc.Tick();
        _running.Add("game");
        for (int i = 0; i < FanService.GameCheckEveryTicks; i++) svc.Tick();
        Assert.Equal("Gaming", svc.LastStatus!.ActiveProfile);
        Assert.Equal("Game: game.exe", svc.LastStatus.ActiveReason);

        _running.Clear();
        for (int i = 0; i < FanService.GameCheckEveryTicks; i++) svc.Tick();
        Assert.Equal("Silent", svc.LastStatus!.ActiveProfile);
    }

    [Fact]
    public void Manual_selection_applies_immediately_when_no_game()
    {
        var svc = Create();
        svc.Tick();
        svc.SelectProfile("Max");
        svc.Tick();
        Assert.Equal((FanMode.Max, FanMode.Max), _hw.GetModes());
        Assert.Equal("Manual", svc.LastStatus!.ActiveReason);
    }

    [Fact]
    public void Read_failures_force_max_then_recover()
    {
        var svc = Create();
        svc.Tick();
        _hw.FailReads = true;
        for (int i = 0; i < 3; i++) svc.Tick();
        Assert.True(svc.LastStatus!.FailSafeEngaged);
        Assert.Equal((FanMode.Max, FanMode.Max), _hw.GetModes());

        _hw.FailReads = false;
        for (int i = 0; i < 5; i++) svc.Tick();
        Assert.False(svc.LastStatus!.FailSafeEngaged);
        Assert.Equal((FanMode.Custom, FanMode.Custom), _hw.GetModes());
    }

    [Fact]
    public void Ec_reset_is_detected_and_custom_mode_reapplied()
    {
        var svc = Create();
        svc.Tick();
        _hw.SimulateEcReset();
        for (int i = 0; i < FanService.ModeVerifyEveryTicks; i++) svc.Tick();
        Assert.Equal((FanMode.Custom, FanMode.Custom), _hw.GetModes());
    }

    [Fact]
    public void Stop_restores_auto_and_further_ticks_do_nothing()
    {
        var svc = Create();
        svc.Tick();
        svc.Stop();
        Assert.Equal((FanMode.Auto, FanMode.Auto), _hw.GetModes());
        var calls = _hw.Calls.Count;
        svc.Tick();
        Assert.Equal(calls, _hw.Calls.Count);
    }

    [Fact]
    public void Updating_settings_reapplies_edited_curve()
    {
        var svc = Create();
        svc.Tick();
        var s = svc.Settings;
        s.Find("Silent")!.Mode = Core.Profiles.ProfileMode.Auto;
        svc.UpdateSettings(s);
        svc.Tick();
        Assert.Equal((FanMode.Auto, FanMode.Auto), _hw.GetModes());
    }
}
