using System.Globalization;
using Kor.Core;
using Kor.ViewModels;
using LibreHardwareMonitor.Hardware;

namespace Kor.Tests;

public class FormattingAndFpsTests
{
    [Theory]
    [InlineData(SensorType.Temperature, 45.4, false, "45 °C")]
    [InlineData(SensorType.Temperature, 100, true, "212 °F")]
    [InlineData(SensorType.Load, 45, false, "%45")]
    [InlineData(SensorType.Clock, 4200, false, "4,20 GHz")]
    [InlineData(SensorType.Fan, 1450, false, "1.450 RPM")]
    [InlineData(SensorType.Throughput, 1572864, false, "1,5 MB/s")]
    public void Values_are_formatted_in_turkish(SensorType type, double value, bool fahrenheit, string expected)
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            Assert.Equal(expected, Formatting.Join(Formatting.Format(type, value, fahrenheit)));
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void Fps_counts_last_second_and_finds_the_slowest_frames()
    {
        var times = Enumerable.Range(0, 300).Select(i => i * 10.0).ToList(); // 100 FPS
        times.Add(times[^1] + 50); // tek takılma
        var r = EtwFpsMonitor.Compute("oyun", [.. times])!;
        Assert.InRange(r.Fps, 95, 101);
        Assert.InRange(r.Low1, 40, 60); // en yavaş 3 kare: 50, 10, 10 ms
        Assert.Null(EtwFpsMonitor.Compute("oyun", [1]));
    }

    [Theory]
    [InlineData("0.3", "0.3.0")]
    [InlineData("0.4.1", "0.4.1")]
    [InlineData("1.2.3.4", "1.2.3")]
    public void Versions_are_normalized(string input, string expected)
        => Assert.Equal(Version.Parse(expected), UpdateChecker.Normalize(Version.Parse(input)));

    [Fact]
    public void Session_extremes_survive_a_hardware_reset()
    {
        var s = new SensorSample("/cpu/t", "CPU", SensorType.Temperature, 0, 60, 30, 90);
        var item = new SensorItem(s, new HardwareSample("/cpu", "CPU", HwKind.Cpu, HardwareType.Cpu, null, [s]), new AppSettings());
        item.Apply(s, DateTime.Now);
        item.Apply(s with { Value = 50, Min = 50, Max = 50 }, DateTime.Now); // uyanınca kütüphane sıfırladı
        Assert.Equal(90, item.SessionMax);
        item.Apply(s with { Value = 95, Min = 50, Max = 95 }, DateTime.Now);
        Assert.Equal(95, item.SessionMax);
    }
}
