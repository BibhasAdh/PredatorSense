using PredatorSense.Core.Hardware;

namespace PredatorSense.Core.Tests;

/// <summary>Expected values were verified on the PH317-53 with tools/WmiProbe.</summary>
public class WmiCommandsTests
{
    [Theory]
    [InlineData(Fan.Cpu, FanMode.Auto, 0x10001UL)]
    [InlineData(Fan.Cpu, FanMode.Max, 0x20001UL)]
    [InlineData(Fan.Cpu, FanMode.Custom, 0x30001UL)]
    [InlineData(Fan.Gpu, FanMode.Auto, 0x400008UL)]
    [InlineData(Fan.Gpu, FanMode.Max, 0x800008UL)]
    [InlineData(Fan.Gpu, FanMode.Custom, 0xC00008UL)]
    public void FanBehaviorInput_matches_verified_encoding(Fan fan, FanMode mode, ulong expected) =>
        Assert.Equal(expected, WmiCommands.FanBehaviorInput(fan, mode));

    [Theory]
    [InlineData(Fan.Cpu, 40, 0x2801UL)]
    [InlineData(Fan.Gpu, 80, 0x5004UL)]
    [InlineData(Fan.Cpu, 150, 0x6401UL)] // clamped to 100
    [InlineData(Fan.Gpu, -5, 0x0004UL)]  // clamped to 0
    public void FanSpeedInput_encodes_and_clamps(Fan fan, int pct, ulong expected) =>
        Assert.Equal(expected, WmiCommands.FanSpeedInput(fan, pct));

    [Fact]
    public void SensorInput_uses_subcommand_01()
    {
        Assert.Equal(0x0101UL, WmiCommands.SensorInput(Sensor.CpuTemp));
        Assert.Equal(0x0A01UL, WmiCommands.SensorInput(Sensor.GpuTemp));
    }

    [Fact]
    public void TryDecodeSensor_reads_value_and_rejects_unsupported_subcommand()
    {
        Assert.True(WmiCommands.TryDecodeSensor(0x3B00, out var t));
        Assert.Equal(59, t);
        Assert.True(WmiCommands.TryDecodeSensor(0xB7C00, out var rpm));
        Assert.Equal(2940, rpm);
        Assert.False(WmiCommands.TryDecodeSensor(0x0000010000000000, out _));
        Assert.False(WmiCommands.TryDecodeSensor(0x3B01, out _));
    }

    [Theory]
    [InlineData(0x4100UL, FanMode.Auto, FanMode.Auto)]
    [InlineData(0x8200UL, FanMode.Max, FanMode.Max)]
    [InlineData(0xC300UL, FanMode.Custom, FanMode.Custom)]
    public void TryDecodeFanBehavior_matches_observed_outputs(ulong raw, FanMode cpu, FanMode gpu)
    {
        Assert.True(WmiCommands.TryDecodeFanBehavior(raw, out var c, out var g));
        Assert.Equal(cpu, c);
        Assert.Equal(gpu, g);
    }
}
