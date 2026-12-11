namespace PredatorSense.Core.Curves;

/// <summary>
/// Per-fan smoothing: EMA on temperature, hysteresis before lowering duty,
/// and a per-tick step limit so the fans ramp instead of jumping.
/// </summary>
public sealed class FanChannel
{
    public double Alpha { get; init; } = 0.3;
    public double HysteresisC { get; init; } = 3;
    public int MaxStepPerTick { get; init; } = 10;

    private double? _ema;
    private int _duty = -1;
    private double _tempAtLastRaise;

    public int CurrentDuty => _duty;
    public double? SmoothedTemp => _ema;

    public void Reset()
    {
        _ema = null;
        _duty = -1;
    }

    public int Update(double rawTemp, FanCurve curve)
    {
        _ema = _ema is null ? rawTemp : Alpha * rawTemp + (1 - Alpha) * _ema.Value;
        var temp = _ema.Value;

        // Raw temperature at/above the force-full threshold bypasses smoothing and step limits.
        if (rawTemp >= FanCurve.ForceFullTemp)
        {
            _duty = 100;
            _tempAtLastRaise = Math.Max(temp, rawTemp);
            return _duty;
        }

        var target = curve.Evaluate(temp);
        if (_duty < 0)
        {
            _duty = target;
            _tempAtLastRaise = temp;
        }
        else if (target > _duty)
        {
            _duty = Math.Min(target, _duty + MaxStepPerTick);
            _tempAtLastRaise = temp;
        }
        else if (target < _duty && temp <= _tempAtLastRaise - HysteresisC)
        {
            _duty = Math.Max(target, _duty - MaxStepPerTick);
        }
        return _duty;
    }
}
