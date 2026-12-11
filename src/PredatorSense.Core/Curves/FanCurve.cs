namespace PredatorSense.Core.Curves;

public record struct CurvePoint(int TempC, int Duty);

/// <summary>Temperature → duty% curve with linear interpolation and hard safety floors.</summary>
public sealed class FanCurve
{
    public const int MinTemp = 30;
    public const int MaxTemp = 100;
    /// <summary>At or above this temperature the curve always returns 100 %.</summary>
    public const int ForceFullTemp = 90;
    /// <summary>At or above this temperature duty is never below <see cref="WarmFloorDuty"/>.</summary>
    public const int WarmFloorTemp = 60;
    public const int WarmFloorDuty = 30;

    public List<CurvePoint> Points { get; set; } = new();

    public FanCurve() { }
    public FanCurve(IEnumerable<CurvePoint> points) { Points = points.ToList(); Normalize(); }

    public FanCurve Clone() => new(Points);

    /// <summary>Sort, clamp ranges, drop duplicate temps and force duty to be non-decreasing.</summary>
    public void Normalize()
    {
        var sorted = Points
            .Select(p => new CurvePoint(Math.Clamp(p.TempC, MinTemp, MaxTemp), Math.Clamp(p.Duty, 0, 100)))
            .GroupBy(p => p.TempC).Select(g => g.Last())
            .OrderBy(p => p.TempC).ToList();
        for (int i = 1; i < sorted.Count; i++)
            if (sorted[i].Duty < sorted[i - 1].Duty)
                sorted[i] = sorted[i] with { Duty = sorted[i - 1].Duty };
        Points = sorted;
    }

    /// <summary>Lowest duty the safety rules allow at the given temperature.</summary>
    public static int SafetyFloor(double temp) =>
        temp >= ForceFullTemp ? 100 : temp >= WarmFloorTemp ? WarmFloorDuty : 0;

    public int Evaluate(double temp)
    {
        int raw;
        if (Points.Count == 0) raw = 100;
        else if (temp <= Points[0].TempC) raw = Points[0].Duty;
        else if (temp >= Points[^1].TempC) raw = Points[^1].Duty;
        else
        {
            raw = Points[^1].Duty;
            for (int i = 1; i < Points.Count; i++)
            {
                var a = Points[i - 1];
                var b = Points[i];
                if (temp <= b.TempC)
                {
                    var t = (temp - a.TempC) / (b.TempC - a.TempC);
                    raw = (int)Math.Round(a.Duty + t * (b.Duty - a.Duty));
                    break;
                }
            }
        }
        return Math.Max(raw, SafetyFloor(temp));
    }
}
