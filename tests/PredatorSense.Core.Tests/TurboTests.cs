using PredatorSense.Core.Hardware;
using PredatorSense.Core.Profiles;

namespace PredatorSense.Core.Tests;

public class EcProbePowerControllerTests
{
    /// <summary>In-memory ec-probe: emulates "read 0x83" → "21 (0x15)" and "write 0x83 0x35".</summary>
    private sealed class FakeEcProbe
    {
        public byte Value;
        public bool IgnoreWrites;
        public List<string> Commands { get; } = new();

        public (int, string) Run(string[] args)
        {
            Commands.Add(string.Join(' ', args));
            if (args[0] == "read") return (0, $"{Value} (0x{Value:X2})\r\n");
            if (!IgnoreWrites) Value = Convert.ToByte(args[2], 16);
            return (0, "");
        }
    }

    [Theory]
    [InlineData("21 (0x15)\r\n", 0x15)]
    [InlineData("53 (0x35)", 0x35)]
    [InlineData("0x83: 0x15", 0x15)]
    public void ParseReadOutput_takes_last_hex_value(string output, byte expected) =>
        Assert.Equal(expected, EcProbePowerController.ParseReadOutput(output));

    [Fact]
    public void ParseReadOutput_rejects_garbage() =>
        Assert.Throws<FormatException>(() => EcProbePowerController.ParseReadOutput("Error: driver not loaded"));

    [Fact]
    public void SetTurbo_flips_only_bit5_and_verifies()
    {
        var ec = new FakeEcProbe { Value = 0x15 };
        var pc = new EcProbePowerController("ec-probe.exe", ec.Run);

        Assert.False(pc.GetTurbo());
        pc.SetTurbo(true);
        Assert.Equal(0x35, ec.Value);
        Assert.Contains("write 0x83 0x35", ec.Commands);
        Assert.True(pc.GetTurbo());

        pc.SetTurbo(false);
        Assert.Equal(0x15, ec.Value);
    }

    [Fact]
    public void SetTurbo_is_a_no_op_when_already_in_mode()
    {
        var ec = new FakeEcProbe { Value = 0x35 };
        new EcProbePowerController("ec-probe.exe", ec.Run).SetTurbo(true);
        Assert.DoesNotContain(ec.Commands, c => c.StartsWith("write"));
    }

    [Fact]
    public void Refuses_to_write_when_register_has_unknown_value()
    {
        var ec = new FakeEcProbe { Value = 0x17 };
        var pc = new EcProbePowerController("ec-probe.exe", ec.Run);
        Assert.Throws<InvalidOperationException>(() => pc.SetTurbo(true));
        Assert.Throws<InvalidOperationException>(() => pc.GetTurbo());
        Assert.DoesNotContain(ec.Commands, c => c.StartsWith("write"));
        Assert.Equal(0x17, ec.Value);
    }

    [Fact]
    public void Reports_write_that_did_not_stick()
    {
        var ec = new FakeEcProbe { Value = 0x15, IgnoreWrites = true };
        var pc = new EcProbePowerController("ec-probe.exe", ec.Run);
        Assert.Throws<InvalidOperationException>(() => pc.SetTurbo(true));
    }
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
    public void Manual_turbo_sets_56W_and_forces_max_fans()
    {
        var svc = Create();
        svc.Tick();
        Assert.Equal(EcRegisters.NormalValue, _power.Register);
        Assert.Equal((FanMode.Custom, FanMode.Custom), _hw.GetModes());

        svc.SetTurboEnabled(true);
        svc.Tick();
        Assert.Equal(EcRegisters.TurboValue, _power.Register);
        Assert.Equal((FanMode.Max, FanMode.Max), _hw.GetModes());
        Assert.True(svc.LastStatus!.TurboActive);

        svc.SetTurboEnabled(false);
        svc.Tick();
        Assert.Equal(EcRegisters.NormalValue, _power.Register);
        Assert.Equal((FanMode.Custom, FanMode.Custom), _hw.GetModes());
    }

    [Fact]
    public void Profile_turbo_follows_game_launch_and_exit()
    {
        var svc = Create(s => s.Find("Gaming")!.Turbo = true);
        svc.Tick();
        Assert.Equal(EcRegisters.NormalValue, _power.Register);

        _running.Add("game");
        for (int i = 0; i < FanService.GameCheckEveryTicks; i++) svc.Tick();
        Assert.Equal(EcRegisters.TurboValue, _power.Register);

        _running.Clear();
        for (int i = 0; i < FanService.GameCheckEveryTicks; i++) svc.Tick();
        Assert.Equal(EcRegisters.NormalValue, _power.Register);
    }

    [Fact]
    public void Fail_safe_drops_turbo_and_keeps_fans_at_max()
    {
        var svc = Create(s => s.TurboEnabled = true);
        svc.Tick();
        Assert.Equal(EcRegisters.TurboValue, _power.Register);

        _hw.CpuTemp = 97;
        svc.Tick();
        Assert.True(svc.LastStatus!.FailSafeEngaged);
        Assert.Equal(EcRegisters.NormalValue, _power.Register);
        Assert.Equal((FanMode.Max, FanMode.Max), _hw.GetModes());
    }

    [Fact]
    public void Stop_returns_to_45W()
    {
        var svc = Create(s => s.TurboEnabled = true);
        svc.Tick();
        svc.Stop();
        Assert.Equal(EcRegisters.NormalValue, _power.Register);
        Assert.Equal((FanMode.Auto, FanMode.Auto), _hw.GetModes());
    }

    [Fact]
    public void Ec_reset_is_detected_and_turbo_reapplied()
    {
        var svc = Create(s => s.TurboEnabled = true);
        svc.Tick();
        _power.Register = EcRegisters.NormalValue; // EC dropped back (e.g. after sleep)
        for (int i = 0; i < FanService.ModeVerifyEveryTicks; i++) svc.Tick();
        Assert.Equal(EcRegisters.TurboValue, _power.Register);
    }

    [Fact]
    public void Turbo_errors_do_not_break_fan_control()
    {
        _power.Fail = true;
        var svc = Create(s => s.TurboEnabled = true);
        svc.Tick();
        Assert.NotNull(svc.LastStatus!.TurboError);
        Assert.Null(svc.LastStatus.TurboActive);
        Assert.Equal((FanMode.Max, FanMode.Max), _hw.GetModes());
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
        Assert.Equal(EcRegisters.TurboValue, _power.Register);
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
