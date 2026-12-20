namespace PredatorSense.Core.Hardware;

public readonly record struct SensorReading(
    double CpuTemp, double GpuTemp, double SystemTemp, int CpuRpm, int GpuRpm, DateTime Time);

/// <summary>Hardware abstraction. All methods throw on hardware/WMI failure.</summary>
public interface IFanController
{
    SensorReading ReadSensors();
    void SetMode(Fan fan, FanMode mode);
    void SetDuty(Fan fan, int percent);
    (FanMode Cpu, FanMode Gpu) GetModes();
}

public sealed class AcerFanController : IFanController, IDisposable
{
    private readonly AcerWmi _wmi;

    public AcerFanController() : this(new AcerWmi()) { }

    /// <summary>Share one AcerWmi with other controllers so every EC call is serialized by the same lock.</summary>
    public AcerFanController(AcerWmi wmi) => _wmi = wmi;

    public SensorReading ReadSensors() => new(
        Read(Sensor.CpuTemp), Read(Sensor.GpuTemp), Read(Sensor.SystemTemp),
        Read(Sensor.CpuFanRpm), Read(Sensor.GpuFanRpm), DateTime.Now);

    private int Read(Sensor sensor)
    {
        var raw = _wmi.Invoke(WmiCommands.GetSysInfo, WmiCommands.SensorInput(sensor));
        if (!WmiCommands.TryDecodeSensor(raw, out var value))
            throw new InvalidOperationException($"Sensor {sensor} read failed (0x{raw:X})");
        return value;
    }

    public void SetMode(Fan fan, FanMode mode) =>
        Check(WmiCommands.SetFanBehavior, WmiCommands.FanBehaviorInput(fan, mode));

    public void SetDuty(Fan fan, int percent) =>
        Check(WmiCommands.SetFanSpeed, WmiCommands.FanSpeedInput(fan, percent));

    public (FanMode Cpu, FanMode Gpu) GetModes()
    {
        var raw = _wmi.Invoke(WmiCommands.GetFanBehavior, WmiCommands.FanBehaviorQueryAll);
        if (!WmiCommands.TryDecodeFanBehavior(raw, out var cpu, out var gpu))
            throw new InvalidOperationException($"GetGamingFanBehavior failed (0x{raw:X})");
        return (cpu, gpu);
    }

    private void Check(string method, ulong input)
    {
        var raw = _wmi.Invoke(method, input);
        if (!WmiCommands.IsSuccess(raw))
            throw new InvalidOperationException($"{method}(0x{input:X}) failed (0x{raw:X})");
    }

    public void Dispose() => _wmi.Dispose();
}

/// <summary>Simulated hardware for UI development (--fake) and tests.</summary>
public sealed class FakeFanController : IFanController
{
    private readonly object _lock = new();
    private readonly Random _rng = new(1);
    public FanMode CpuMode { get; private set; } = FanMode.Auto;
    public FanMode GpuMode { get; private set; } = FanMode.Auto;
    public int CpuDuty { get; private set; }
    public int GpuDuty { get; private set; }
    public double CpuTemp { get; set; } = 50;
    public double GpuTemp { get; set; } = 40;
    public bool FailReads { get; set; }
    public bool Simulate { get; set; }
    public List<string> Calls { get; } = new();

    public SensorReading ReadSensors()
    {
        lock (_lock)
        {
            if (FailReads) throw new InvalidOperationException("simulated read failure");
            if (Simulate)
            {
                CpuTemp = Math.Clamp(CpuTemp + (_rng.NextDouble() - 0.5) * 4, 35, 92);
                GpuTemp = Math.Clamp(GpuTemp + (_rng.NextDouble() - 0.5) * 3, 30, 85);
            }
            return new(CpuTemp, GpuTemp, 38, Rpm(CpuMode, CpuDuty, 6000), Rpm(GpuMode, GpuDuty, 4900), DateTime.Now);
        }
    }

    private static int Rpm(FanMode mode, int duty, int max) => mode switch
    {
        FanMode.Max => max,
        FanMode.Custom => max * duty / 100,
        _ => max / 2,
    };

    public void SetMode(Fan fan, FanMode mode)
    {
        lock (_lock)
        {
            Calls.Add($"mode {fan} {mode}");
            if (fan == Fan.Cpu) CpuMode = mode; else GpuMode = mode;
        }
    }

    public void SetDuty(Fan fan, int percent)
    {
        lock (_lock)
        {
            Calls.Add($"duty {fan} {percent}");
            if (fan == Fan.Cpu) CpuDuty = percent; else GpuDuty = percent;
        }
    }

    public (FanMode Cpu, FanMode Gpu) GetModes()
    {
        lock (_lock) return (CpuMode, GpuMode);
    }

    /// <summary>Simulates the EC dropping back to Auto (e.g. after sleep/resume).</summary>
    public void SimulateEcReset()
    {
        lock (_lock) { CpuMode = FanMode.Auto; GpuMode = FanMode.Auto; }
    }
}
