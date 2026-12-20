using PredatorSense.Core.Hardware;

namespace PredatorSense.Core.Safety;

/// <summary>
/// Decides when software control must be abandoned in favour of full fan speed.
/// Triggers: 3 consecutive failed/implausible reads, or any temp ≥ 95 °C (98 °C while turbo is requested).
/// Latches until temps are below 85 °C (90 °C in turbo) with 5 consecutive healthy reads.
/// </summary>
public sealed class FailSafe
{
    public const int MaxConsecutiveFailures = 3;
    public const double CriticalTemp = 95;
    public const double ReleaseTemp = 85;
    /// <summary>Turbo may run closer to the CPU's own 100 °C throttle point (curves already give 100 % fan at ≥ 90 °C).</summary>
    public const double TurboCriticalTemp = 98;
    /// <summary>At 45 W with fans at Max the PH317-53 idles around 86-87 °C under load, so 85 °C would never release.</summary>
    public const double TurboReleaseTemp = 90;
    public const int HealthyReadsToRelease = 5;

    private int _failures;
    private int _healthy;

    public bool Engaged { get; private set; }
    public string? Reason { get; private set; }

    /// <summary>Feed one reading (null = read threw). Returns true while fans must be at Max (and turbo is off).</summary>
    public bool Evaluate(SensorReading? reading, bool turbo = false)
    {
        var critical = turbo ? TurboCriticalTemp : CriticalTemp;
        var release = turbo ? TurboReleaseTemp : ReleaseTemp;

        if (reading is not { } r || !IsPlausible(r))
        {
            _healthy = 0;
            if (++_failures >= MaxConsecutiveFailures)
                Engage(reading is null ? "Sensor reads failing" : "Implausible sensor values");
            return Engaged;
        }

        _failures = 0;
        var hottest = Math.Max(r.CpuTemp, r.GpuTemp);
        if (hottest >= critical)
        {
            _healthy = 0;
            Engage($"Critical temperature {hottest:0} °C");
            return true;
        }

        if (Engaged)
        {
            _healthy = hottest < release ? _healthy + 1 : 0;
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
