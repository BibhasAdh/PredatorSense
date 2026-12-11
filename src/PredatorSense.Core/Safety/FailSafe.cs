using PredatorSense.Core.Hardware;

namespace PredatorSense.Core.Safety;

/// <summary>
/// Decides when software control must be abandoned in favour of full fan speed.
/// Triggers: 3 consecutive failed/implausible reads, or any temp ≥ 95 °C.
/// Latches until temps are below 85 °C with 5 consecutive healthy reads.
/// </summary>
public sealed class FailSafe
{
    public const int MaxConsecutiveFailures = 3;
    public const double CriticalTemp = 95;
    public const double ReleaseTemp = 85;
    public const int HealthyReadsToRelease = 5;

    private int _failures;
    private int _healthy;

    public bool Engaged { get; private set; }
    public string? Reason { get; private set; }

    /// <summary>Feed one reading (null = read threw). Returns true while fans must be at Max.</summary>
    public bool Evaluate(SensorReading? reading)
    {
        if (reading is not { } r || !IsPlausible(r))
        {
            _healthy = 0;
            if (++_failures >= MaxConsecutiveFailures)
                Engage(reading is null ? "Sensor reads failing" : "Implausible sensor values");
            return Engaged;
        }

        _failures = 0;
        var hottest = Math.Max(r.CpuTemp, r.GpuTemp);
        if (hottest >= CriticalTemp)
        {
            _healthy = 0;
            Engage($"Critical temperature {hottest:0} °C");
            return true;
        }

        if (Engaged)
        {
            _healthy = hottest < ReleaseTemp ? _healthy + 1 : 0;
            if (_healthy >= HealthyReadsToRelease)
            {
                Engaged = false;
                Reason = null;
                _healthy = 0;
            }
        }
        return Engaged;
    }

    /// <summary>
    /// CPU must read 1..120 °C. GPU may read 0 (dGPU powered down under Optimus) but not &gt; 120.
    /// </summary>
    public static bool IsPlausible(SensorReading r) =>
        r.CpuTemp > 0 && r.CpuTemp <= 120 && r.GpuTemp >= 0 && r.GpuTemp <= 120;

    private void Engage(string reason)
    {
        Engaged = true;
        Reason = reason;
    }
}
