namespace PredatorSense.Core.Hardware;

/// <summary>CPU power-limit mode (45 W normal / 56 W turbo). Methods throw on failure.</summary>
public interface IPowerController
{
    /// <summary>True if the firmware is in 56 W (Extreme) mode.</summary>
    bool GetTurbo();
    void SetTurbo(bool on);
}

/// <summary>
/// Switches Acer's firmware overclock level through AcerGamingFunction.SetGamingMiscSetting,
/// exactly as PredatorSense's Normal / Extreme buttons do. Needs administrator rights.
/// </summary>
public sealed class WmiPowerController : IPowerController
{
    private readonly Func<string, ulong, ulong> _invoke;

    public WmiPowerController(AcerWmi wmi) : this(wmi.Invoke) { }

    /// <summary>Test seam: invoke(method, input) → gmOutput.</summary>
    public WmiPowerController(Func<string, ulong, ulong> invoke) => _invoke = invoke;

    public byte ReadLevel()
    {
        var output = _invoke(WmiCommands.GetMiscSetting, WmiCommands.OverclockSetting);
        if (!WmiCommands.TryDecodeMiscSetting(output, out var level))
            throw new InvalidOperationException($"GetGamingMiscSetting(0x05) failed (0x{output:X})");
        return level;
    }

    public bool GetTurbo() => ReadLevel() == WmiCommands.OverclockExtreme;

    public void SetTurbo(bool on)
    {
        var level = on ? WmiCommands.OverclockExtreme : WmiCommands.OverclockNormal;
        var status = _invoke(WmiCommands.SetMiscSetting, WmiCommands.MiscSettingInput(WmiCommands.OverclockSetting, level));
        if (!WmiCommands.IsSuccess(status))
            throw new InvalidOperationException($"SetGamingMiscSetting failed (status 0x{status:X})");

        var after = ReadLevel();
        if (after != level)
            throw new InvalidOperationException($"Overclock level did not stick (wanted {level}, read {after})");
    }
}

/// <summary>Simulated power mode for tests and --fake mode.</summary>
public sealed class FakePowerController : IPowerController
{
    public bool Turbo { get; set; }
    public bool Fail { get; set; }
    public int Writes { get; private set; }

    public bool GetTurbo()
    {
        if (Fail) throw new InvalidOperationException("simulated WMI failure");
        return Turbo;
    }

    public void SetTurbo(bool on)
    {
        if (Fail) throw new InvalidOperationException("simulated WMI failure");
        if (Turbo == on) return;
        Turbo = on;
        Writes++;
    }
}
