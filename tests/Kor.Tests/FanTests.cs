using Kor.Core;

namespace Kor.Tests;

public class FanTests
{
    private static readonly (float, float)[] Curve = [(30, 20), (50, 40), (80, 100)];

    [Theory]
    [InlineData(10, 20)]   // ilk noktanın altında düz
    [InlineData(30, 20)]
    [InlineData(40, 30)]   // doğrusal ara değer
    [InlineData(65, 70)]
    [InlineData(95, 100)]  // son noktanın üstünde düz
    public void Curve_interpolates_and_clamps(float temp, float expected)
        => Assert.Equal(expected, FanCurve.Evaluate(Curve, temp), 3);

    [Fact]
    public void Empty_curve_runs_full_speed() => Assert.Equal(100, FanCurve.Evaluate([], 20));

    [Fact]
    public void Two_points_at_the_same_temperature_do_not_divide_by_zero()
        => Assert.True(float.IsFinite(FanCurve.Evaluate([(40, 20), (40, 80), (60, 100)], 41)));

    private sealed class FakeFan(float min = 0, float max = 100) : IFanControl
    {
        public List<float> Writes { get; } = [];
        public int Defaults { get; private set; }
        public bool Throw { get; set; }
        public float Min => min;
        public float Max => max;
        public void SetSoftware(float percent)
        {
            if (Throw) throw new InvalidOperationException("sürücü hatası");
            Writes.Add(percent);
        }
        public void SetDefault() => Defaults++;
    }

    private static FanControlRule CurveRule => new("fan", FanMode.Curve, 0, "cpu", Curve);
    private static FanControlRule Fixed(float pct) => new("fan", FanMode.Fixed, pct, null, []);

    [Fact]
    public void Unreadable_source_ramps_to_full_speed()
    {
        var fan = new FakeFan();
        var c = new FanController();
        c.Apply([CurveRule], _ => 40, _ => fan);
        Assert.Equal(30, fan.Writes[^1]);
        for (var i = 0; i < 10; i++) c.Apply([CurveRule], _ => null, _ => fan);
        Assert.Equal(100, fan.Writes[^1]);
    }

    [Fact]
    public void Speed_changes_are_smoothed_faster_up_than_down()
    {
        var fan = new FakeFan();
        var c = new FanController();
        c.Apply([Fixed(50)], _ => null, _ => fan);
        c.Apply([Fixed(90)], _ => null, _ => fan);
        Assert.Equal(65, fan.Writes[^1]);
        c.Apply([Fixed(20)], _ => null, _ => fan);
        Assert.Equal(60, fan.Writes[^1]);
    }

    [Fact]
    public void Small_drops_are_ignored()
    {
        var fan = new FakeFan();
        var c = new FanController();
        c.Apply([Fixed(50)], _ => null, _ => fan);
        c.Apply([Fixed(48.5f)], _ => null, _ => fan);
        Assert.Single(fan.Writes);
    }

    [Fact]
    public void Target_respects_hardware_minimum()
    {
        var fan = new FakeFan(min: 30);
        new FanController().Apply([Fixed(5)], _ => null, _ => fan);
        Assert.Equal(30, fan.Writes[^1]);
    }

    [Fact]
    public void Removing_the_rule_returns_control_once()
    {
        var fan = new FakeFan();
        var c = new FanController();
        c.Apply([Fixed(50)], _ => null, _ => fan);
        c.Apply([], _ => null, _ => fan);
        c.Apply([], _ => null, _ => fan);
        c.RestoreAll(_ => fan);
        Assert.Equal(1, fan.Defaults);
    }

    [Fact]
    public void After_restore_the_plan_is_written_again()
    {
        // Uykudan uyanma: değer aynı kalsa bile donanıma yeniden yazılmalı
        var fan = new FakeFan();
        var c = new FanController();
        c.Apply([Fixed(50)], _ => null, _ => fan);
        c.RestoreAll(_ => fan);
        c.Apply([Fixed(50)], _ => null, _ => fan);
        Assert.Equal([50f, 50f], fan.Writes);
    }

    [Fact]
    public void Failed_write_is_retried_and_still_restored_on_exit()
    {
        var fan = new FakeFan { Throw = true };
        var c = new FanController();
        c.Apply([Fixed(50)], _ => null, _ => fan);
        fan.Throw = false;
        c.Apply([Fixed(50)], _ => null, _ => fan);
        Assert.Equal([50f], fan.Writes);

        var broken = new FakeFan { Throw = true };
        var c2 = new FanController();
        c2.Apply([Fixed(50)], _ => null, _ => broken);
        c2.RestoreAll(_ => broken);
        Assert.Equal(1, broken.Defaults);
    }
}
