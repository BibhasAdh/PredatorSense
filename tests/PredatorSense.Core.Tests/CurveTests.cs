using PredatorSense.Core.Curves;

namespace PredatorSense.Core.Tests;

public class FanCurveTests
{
    private static FanCurve Linear() => new(new[] { new CurvePoint(40, 0), new CurvePoint(80, 80) });

    [Theory]
    [InlineData(30, 0)]
    [InlineData(50, 20)]
    [InlineData(60, 40)]
    [InlineData(85, 80)]
    public void Evaluate_interpolates_and_clamps_to_end_points(double temp, int expected) =>
        Assert.Equal(expected, Linear().Evaluate(temp));

    [Fact]
    public void Evaluate_forces_full_speed_at_90C() => Assert.Equal(100, Linear().Evaluate(90));

    [Fact]
    public void Evaluate_enforces_warm_floor()
    {
        var flat = new FanCurve(new[] { new CurvePoint(40, 0), new CurvePoint(100, 0) });
        Assert.Equal(0, flat.Evaluate(55));
        Assert.Equal(FanCurve.WarmFloorDuty, flat.Evaluate(65));
    }

    [Fact]
    public void Normalize_sorts_dedupes_and_makes_duty_monotonic()
    {
        var c = new FanCurve(new[]
        {
            new CurvePoint(70, 50), new CurvePoint(40, 30), new CurvePoint(60, 20), new CurvePoint(60, 10), new CurvePoint(150, 120),
        });
        Assert.Equal(new[] { new CurvePoint(40, 30), new CurvePoint(60, 30), new CurvePoint(70, 50), new CurvePoint(100, 100) }, c.Points);
    }

    [Fact]
    public void Empty_curve_is_full_speed() => Assert.Equal(100, new FanCurve().Evaluate(40));
}

public class FanChannelTests
{
    private static readonly FanCurve Curve = new(new[] { new CurvePoint(40, 20), new CurvePoint(80, 100) });

    [Fact]
    public void Ramps_up_by_at_most_step_per_tick()
    {
        var ch = new FanChannel();
        Assert.Equal(20, ch.Update(40, Curve));
        Assert.Equal(30, ch.Update(80, Curve)); // EMA 52 → target 44, limited to +10
        Assert.Equal(40, ch.Update(80, Curve));
    }

    [Fact]
    public void Holds_duty_until_temperature_drops_past_hysteresis()
    {
        var ch = new FanChannel();
        for (int i = 0; i < 30; i++) ch.Update(60, Curve);
        Assert.Equal(60, ch.CurrentDuty);

        for (int i = 0; i < 30; i++) ch.Update(58.5, Curve); // only 1.5 °C lower
        Assert.Equal(60, ch.CurrentDuty);

        for (int i = 0; i < 30; i++) ch.Update(50, Curve);
        Assert.Equal(40, ch.CurrentDuty);
    }

    [Fact]
    public void Ramps_down_by_at_most_step_per_tick()
    {
        var ch = new FanChannel();
        for (int i = 0; i < 30; i++) ch.Update(80, Curve);
        var before = ch.CurrentDuty;
        var after = ch.Update(30, Curve);
        Assert.True(before - after <= ch.MaxStepPerTick);
    }

    [Fact]
    public void Critical_raw_temperature_jumps_straight_to_full()
    {
        var ch = new FanChannel();
        ch.Update(40, Curve);
        Assert.Equal(100, ch.Update(91, Curve));
    }
}
