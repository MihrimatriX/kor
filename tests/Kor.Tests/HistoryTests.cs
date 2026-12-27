using System.Globalization;
using System.IO;
using Kor.Core;

namespace Kor.Tests;

public class HistoryTests
{
    private static DateTime Minute(int offset)
    {
        var now = DateTime.Now;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute)).AddMinutes(offset);
    }

    [Fact]
    public void Completed_minute_returns_its_average()
    {
        var h = new SensorHistory();
        var m = Minute(1);
        Assert.Null(h.Add(m.AddSeconds(1), 10));
        Assert.Null(h.Add(m.AddSeconds(2), 20));
        var done = h.Add(m.AddMinutes(1), 99);
        Assert.Equal(new MinuteValue(m, 15), done);
    }

    [Fact]
    public void Second_buffer_wraps_and_keeps_the_newest_hour()
    {
        var h = new SensorHistory();
        var start = Minute(1);
        for (var i = 0; i < 4000; i++) h.Add(start.AddSeconds(i), i);
        Assert.Equal(3600, h.Count);
        Assert.Equal(400, h[0]);
        Assert.Equal(3999, h[3599]);

        var now = start.AddSeconds(3999);
        var points = h.GetPoints(TimeSpan.FromMinutes(5), now);
        Assert.InRange(points.Count, 300, 302);
        Assert.Equal(3999, points[^1].Value);
        Assert.True(points.Zip(points.Skip(1)).All(p => p.First.Time < p.Second.Time));
    }

    [Fact]
    public void Prefill_adds_only_minutes_older_than_own_data()
    {
        var h = new SensorHistory();
        var m = Minute(0);
        h.Add(m, 50);
        h.Add(m.AddMinutes(1), 60); // m tamamlandı
        h.Prefill([new(m.AddMinutes(-2), 1), new(m.AddMinutes(-1), 2), new(m, 3)]);
        Assert.Equal([1f, 2f, 50f], h.Minutes(m.AddHours(-1)).Select(x => x.Avg));
    }

    [Fact]
    public void Recorder_round_trips_through_csv()
    {
        var folder = Directory.CreateTempSubdirectory("kor-test-").FullName;
        try
        {
            var m = Minute(-1);
            using (var r = new HistoryRecorder(folder))
            {
                r.Append(m, [("/cpu,0", 41.5f), ("/gpu", float.NaN)]);
                r.Append(m.AddMinutes(1), [("/gpu", 60f)]); // sütunlar değişti → yeni başlık
            }
            var data = HistoryRecorder.Load(folder, m.AddMinutes(-5));
            Assert.Equal([new MinuteValue(m, 41.5f)], data["/cpu,0"]);
            Assert.Equal([new MinuteValue(m.AddMinutes(1), 60f)], data["/gpu"]);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Csv_export_uses_turkish_separators()
    {
        var file = Path.GetTempFileName();
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            CsvExport.Write(file, ["a;b"], [(new DateTime(2026, 1, 2, 3, 4, 5), [1.5f]), (new DateTime(2026, 1, 2, 3, 4, 6), [null])]);
            Assert.Equal(["Zaman;\"a;b\"", "2026-01-02 03:04:05;1,5", "2026-01-02 03:04:06;"], File.ReadAllLines(file));
        }
        finally { CultureInfo.CurrentCulture = old; File.Delete(file); }
    }
}
