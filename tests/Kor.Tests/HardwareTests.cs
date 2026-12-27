using System.Collections.Concurrent;
using Kor.Core;

namespace Kor.Tests;

/// <summary>Gerçek kütüphanelerle duman testleri: paket yükseltmeleri çalışma anında bir şeyi bozduysa burada görünür.</summary>
public class HardwareTests
{
    [Fact]
    public void Real_sensors_are_read_and_come_back_after_sleep()
    {
        using var service = new SensorService(250);
        using var snapshots = new BlockingCollection<HardwareSnapshot>();
        service.SnapshotReady += s => { try { snapshots.Add(s, CancellationToken.None); } catch (InvalidOperationException) { } };
        service.Start();
        Assert.True(snapshots.TryTake(out var first, 60_000, TestContext.Current.CancellationToken), "İlk ölçüm gelmedi");
        Assert.Contains(first.Hardware, h => h.Kind == HwKind.Memory && h.Sensors.Any(s => s.Value > 0));

        service.SetSuspended(true);
        while (snapshots.TryTake(out _, 700, TestContext.Current.CancellationToken)) { }
        Assert.False(snapshots.TryTake(out _, 1000, TestContext.Current.CancellationToken), "Uykudayken ölçüm yapılmamalı");

        service.SetSuspended(false);
        Assert.True(snapshots.TryTake(out var after, 60_000, TestContext.Current.CancellationToken), "Uyanınca ölçüm başlamadı");
        Assert.Equal(first.Hardware.Select(h => h.Id).Order(), after.Hardware.Select(h => h.Id).Order());
    }

    [Fact]
    public void Etw_fps_session_starts_and_toggles_providers()
    {
        Assert.SkipUnless(Elevation.IsAdministrator, "ETW yönetici izni ister");
        using var fps = new EtwFpsMonitor(isAdmin: true);
        Assert.True(fps.IsRunning, fps.Status);
        fps.SetGameActive(true);
        Assert.Null(fps.Read(new GameInfo("yok", -1, true)));
        fps.SetGameActive(false);
        Assert.True(fps.IsRunning, fps.Status);
    }

    [Fact]
    public void Etw_without_admin_reports_why() => Assert.Equal("Yönetici izni gerekli", new EtwFpsMonitor(isAdmin: false).Status);
}
