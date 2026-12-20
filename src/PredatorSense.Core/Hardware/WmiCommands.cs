namespace PredatorSense.Core.Hardware;

public enum Fan { Cpu, Gpu }

public enum FanMode { Auto = 1, Max = 2, Custom = 3 }

public enum Sensor : byte
{
    CpuTemp = 0x01,
    CpuFanRpm = 0x02,
    SystemTemp = 0x03,
    GpuFanRpm = 0x06,
    GpuTemp = 0x0A,
}

/// <summary>
/// Single source of truth for AcerGamingFunction argument encodings.
/// Taken from the Linux acer-wmi "Predator v4" driver and community tools.
/// Must be verified on the PH317-53 with tools/WmiProbe before being trusted.
/// </summary>
public static class WmiCommands
{
    public const string GetSysInfo = "GetGamingSysInfo";
    public const string SetFanBehavior = "SetGamingFanBehavior";
    public const string GetFanBehavior = "GetGamingFanBehavior";
    public const string SetFanSpeed = "SetGamingFanSpeed";
    public const string GetFanSpeed = "GetGamingFanSpeed";

    /// <summary>
    /// Sub-command byte for sensor reads in GetGamingSysInfo.
    /// Verified on PH317-53 (BIOS V1.12): 0x01 works; 0x02 (Predator v4) returns 0x0000010000000000.
    /// </summary>
    public static byte SensorReadCommand { get; set; } = 0x01;

    // Fan bitmask used by SetGamingFanBehavior / SetGamingFanSpeed.
    private const ulong CpuFanBit = 0x01;
    private const ulong GpuFanBit = 0x08;

    // Fan-speed selector byte for SetGamingFanSpeed.
    private const ulong CpuSpeedSelector = 0x01;
    private const ulong GpuSpeedSelector = 0x04;

    public static ulong SensorInput(Sensor sensor) => ((ulong)sensor << 8) | SensorReadCommand;

    /// <summary>
    /// Byte 0 = status (0 ok), bits 8..23 = value. Any bit above 23 set means the
    /// sub-command was not understood (seen as 0x0000010000000000 on PH317-53).
    /// </summary>
    public static bool TryDecodeSensor(ulong output, out int value)
    {
        value = (int)((output >> 8) & 0xFFFF);
        return (output & 0xFF) == 0 && (output >> 24) == 0;
    }

    /// <summary>
    /// Fan behaviour set: low 16 bits select fans; 2-bit mode fields at bits 16-17 (CPU)
    /// and 22-23 (GPU) => Auto = 0x10001 / 0x400008.
    /// Verified on PH317-53: CPU writes change RPM. GPU field mirrors the getter layout below.
    /// </summary>
    public static ulong FanBehaviorInput(Fan fan, FanMode mode) => fan switch
    {
        Fan.Cpu => CpuFanBit | ((ulong)mode << 16),
        Fan.Gpu => GpuFanBit | ((ulong)mode << 22),
        _ => throw new ArgumentOutOfRangeException(nameof(fan)),
    };

    /// <summary>GetGamingFanBehavior input that queries both fans.</summary>
    public const ulong FanBehaviorQueryAll = CpuFanBit | GpuFanBit;

    /// <summary>
    /// Decode GetGamingFanBehavior(0x9) output: status byte 0, CPU mode bits 8-9, GPU mode bits 14-15
    /// (PH317-53 returns 0x4100 with both fans in Auto).
    /// </summary>
    public static bool TryDecodeFanBehavior(ulong output, out FanMode cpu, out FanMode gpu)
    {
        cpu = (FanMode)((output >> 8) & 0x3);
        gpu = (FanMode)((output >> 14) & 0x3);
        return (output & 0xFF) == 0;
    }

    public static ulong FanSpeedInput(Fan fan, int percent)
    {
        var pct = (ulong)Math.Clamp(percent, 0, 100);
        return (pct << 8) | (fan == Fan.Cpu ? CpuSpeedSelector : GpuSpeedSelector);
    }

    /// <summary>Set* methods return a status in the low byte; 0 means success.</summary>
    public static bool IsSuccess(ulong output) => (output & 0xFF) == 0;

    public const string SetMiscSetting = "SetGamingMiscSetting";
    public const string GetMiscSetting = "GetGamingMiscSetting";

    /// <summary>
    /// Misc setting 0x05 = CPU/GPU overclock level (Linux acer-wmi "OC_1"). Input = (level &lt;&lt; 8) | 0x05.
    /// Verified on PH317-53 (BIOS V1.12) by tracing PredatorSense 3.0: Normal = 0x005 (45 W sustained),
    /// Extreme = 0x205 (56 W sustained). GetGamingMiscSetting(0x05) returns the level in bits 8-15.
    /// </summary>
    public const byte OverclockSetting = 0x05;
    public const byte OverclockNormal = 0x00;
    public const byte OverclockExtreme = 0x02;

    public static ulong MiscSettingInput(byte setting, byte value) => ((ulong)value << 8) | setting;

    public static bool TryDecodeMiscSetting(ulong output, out byte value)
    {
        value = (byte)((output >> 8) & 0xFF);
        return (output & 0xFF) == 0;
    }
}
